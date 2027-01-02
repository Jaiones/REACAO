using System.Globalization;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Concrete.Beams;
using Reacao.Codes.Concrete.Columns;
using Reacao.Codes.Concrete.Detailing;
using Reacao.Codes.Concrete.Slabs;
using Reacao.Codes.Design;
using Reacao.Core.Model;
using ColumnDetailing = Reacao.Codes.Concrete.Detailing.ColumnDetailing;
using ColumnLimits = Reacao.Codes.Concrete.Columns.ColumnDetailing;

namespace Reacao.Codes.Concrete;

public sealed partial class ConcreteMemberDesigner
{
    /// <summary>Lâmina do pilar composto nos eixos locais (y, z) a partir do centroide, de ponta a ponta: as que se encontram se sobrepõem no canto.</summary>
    /// <param name="AlongY">O comprimento corre em y local; senão, em z.</param>
    /// <param name="Free">Comprimento da lâmina para a Figura 15.4, entre os eixos das vizinhas ou até o bordo livre.</param>
    /// <param name="Flange">Mesa; senão, a alma.</param>
    private sealed record CoreWall(double Y0, double Y1, double Z0, double Z1, bool AlongY, WallEdges Edges, double Free, bool Flange)
    {
        public double Length => AlongY ? Y1 - Y0 : Z1 - Z0;
        public double Thickness => AlongY ? Z1 - Z0 : Y1 - Y0;
        public double From => AlongY ? Y0 : Z0;
        /// <summary>Distância do eixo da lâmina ao centroide da seção.</summary>
        public double Off => Math.Abs(AlongY ? Z0 + Z1 : Y0 + Y1) / 2;
        /// <summary>Ponto a <paramref name="along"/> do começo da lâmina e <paramref name="across"/> da face de menor coordenada.</summary>
        public (double Y, double Z) At(double along, double across) => AlongY ? (Y0 + along, Z0 + across) : (Y0 + across, Z0 + along);
    }

    /// <summary>Barra vertical da lâmina: posição e o sentido, no plano da cortina, em que a emenda encosta.</summary>
    private sealed record CoreBar(double Y, double Z, double SideY, double SideZ);

    /// <summary>
    /// Pilar de seção L, T ou U: as lâminas, os retângulos sem sobreposição e as inércias, com a origem no centroide. Vem da
    /// designação do catálogo, e a posição (em pé ou deitada) da própria seção.
    /// </summary>
    private sealed record CoreShape(ProfileShape Kind, IReadOnlyList<CoreWall> Walls, IReadOnlyList<(double Y0, double Y1, double Z0, double Z1)> Parts,
        IReadOnlyList<(double Y0, double Y1, double Z0, double Z1)> Wings, double Area, double Iy, double Iz, double Iyz, double Perimeter)
    {
        public double Width => Parts.Max(p => p.Y1) - Parts.Min(p => p.Y0);
        public double Height => Parts.Max(p => p.Z1) - Parts.Min(p => p.Z0);
        /// <summary>Lado do quadrado com a folga que a perna de uma barra tem no plano da lâmina mais curta: ela dobra para a ponta mais longe.</summary>
        public double LegRoom => Walls.Min(w => w.Length) / 2;
        public double Thinnest => Walls.Min(w => w.Thickness);
        public bool Skew => Math.Abs(Iyz) > 1e-6 * Math.Max(Iy, Iz);

        /// <summary>Derivadas da tensão elástica em z e em y para os momentos dados: σ = N/A + a·z + b·y, compressão positiva.</summary>
        public (double A, double B) Slope(double my, double mz) =>
            Iy * Iz - Iyz * Iyz is var det ? ((my * Iz - mz * Iyz) / det, (mz * Iy - my * Iyz) / det) : default;

        /// <summary>Barras das duas cortinas de cada lâmina: nas pontas, nas quatro quinas de cada encontro e, entre elas, a até <paramref name="spacing"/>.</summary>
        public IReadOnlyList<CoreBar> Bars(double inset, double spacing)
        {
            var list = new List<CoreBar>();
            foreach (var w in Walls)
                foreach (var at in Lines(w, inset, spacing))
                    foreach (var across in new[] { inset, w.Thickness - inset })
                    {
                        var (y, z) = w.At(at, across);
                        var side = at < w.Length / 2 ? 1 : -1;
                        if (list.All(b => Math.Abs(b.Y - y) > 1e-6 || Math.Abs(b.Z - z) > 1e-6))
                            list.Add(new(y, z, w.AlongY ? side : 0, w.AlongY ? 0 : side));
                    }

            return list;
        }

        /// <summary>Posições das barras de uma lâmina ao longo dela, do começo.</summary>
        public IReadOnlyList<double> Lines(CoreWall w, double inset, double spacing)
        {
            var fixedAt = new List<double> { inset, w.Length - inset };
            foreach (var o in Walls.Where(o => o.AlongY != w.AlongY))
            {
                var from = (w.AlongY ? o.Y0 : o.Z0) - w.From;
                fixedAt.AddRange([from + inset, from + o.Thickness - inset]);
            }

            var stops = fixedAt.Order().Aggregate(new List<double>(), (l, x) => { if (l.Count == 0 || x - l[^1] > 1e-6) l.Add(x); return l; });
            return [.. stops.Zip(stops.Skip(1)).SelectMany(g => (int)Math.Ceiling((g.Second - g.First) / spacing - 1e-9) is var n
                ? Enumerable.Range(0, n).Select(i => g.First + i * (g.Second - g.First) / n) : []), stops[^1]];
        }
    }

    /// <summary>Barra com seção em L, T ou U pela designação do catálogo: a caixa da seção não é o contorno dela.</summary>
    public static bool IsComposite(Member m) => CoreOf(m) is not null;

    /// <summary>Vértices das lâminas do pilar em L, T ou U no plano da seção (y e z locais), com a origem no centroide; nulo nos outros.</summary>
    public static IReadOnlyList<(double Y, double Z)>? CompositeCorners(Member m) =>
        CoreOf(m)?.Parts.SelectMany(p => new[] { (p.Y0, p.Z0), (p.Y1, p.Z0), (p.Y1, p.Z1), (p.Y0, p.Z1) }).ToList();

    /// <summary>
    /// Retângulo que dá na fundação o mesmo tirante do pilar em L, T ou U, com a carga uniforme na seção: M(x) = N·[(a/2 − x)²/(2a) − S(x)/A],
    /// S o momento estático da parte além de x, e ap = a − 8·Mmáx/N; no retângulo dá o próprio lado, e nos outros não passa do lado da caixa nem, na soma, do perímetro do polígono circunscrito (19.5.2.6). EndsA e EndsB: as pontas da seção a partir do centroide. Nulo nas outras seções.
    /// shortcut: a é a menor base que cobre o pilar, a favor da segurança nas maiores (até 4·x²/a no lado).
    /// </summary>
    public static (double Ap, double Bp, double Area, (double From, double To) EndsA, (double From, double To) EndsB)? EqualColumn(Member m, double rotation)
    {
        ArgumentNullException.ThrowIfNull(m);
        if (CoreOf(m) is not { } shape)
            return null;
        const int n = 20;
        var axes = m.LocalAxes();
        var (cos, sin) = (Math.Cos(rotation), Math.Sin(rotation));
        var cells = shape.Parts.SelectMany(p => from i in Enumerable.Range(0, n) from j in Enumerable.Range(0, n)
            select (Y: p.Y0 + (i + 0.5) * (p.Y1 - p.Y0) / n, Z: p.Z0 + (j + 0.5) * (p.Z1 - p.Z0) / n, Area: (p.Y1 - p.Y0) * (p.Z1 - p.Z0) / n / n)).ToList();
        var corners = CompositeCorners(m)!;
        (double Side, (double From, double To) Ends) Of(double ux, double uy)
        {
            double U(double y, double z) => (axes[1, 0] * ux + axes[1, 1] * uy) * y + (axes[2, 0] * ux + axes[2, 1] * uy) * z;
            (double From, double To) ends = (corners.Min(c => U(c.Y, c.Z)), corners.Max(c => U(c.Y, c.Z)));
            var reach = Math.Max(-ends.From, ends.To);
            var at = cells.Select(c => (U: U(c.Y, c.Z), c.Area)).ToList();
            var a = 2 * reach;
            return (Math.Min(ends.To - ends.From, a - 8 * Enumerable.Range(-50, 101).Select(k => k * reach / 50)
                .Max(x => (a / 2 - x) * (a / 2 - x) / (2 * a) - at.Sum(c => Math.Max(c.U - x, 0) * c.Area) / shape.Area)), ends);
        }

        var ((ap, ea), (bp, eb)) = (Of(cos, sin), Of(-sin, cos));
        var hull = Punching.Hull([.. corners.Select(c => (c.Y, c.Z))]);
        var around = hull.Select((p, i) => hull[(i + 1) % hull.Count] is var q ? Math.Sqrt((q.X - p.X) * (q.X - p.X) + (q.Y - p.Y) * (q.Y - p.Y)) : 0).Sum();
        var k = Math.Min(1, around / (2 * (ap + bp)));
        return (k * ap, k * bp, shape.Area, ea, eb);
    }

    /// <summary>Vão livre entre as mesas do pilar em U, m; zero nas outras seções.</summary>
    public static double CompositeGap(Member m) => CoreOf(m) is { } core && core.Walls.Where(w => w.Flange).ToList() is [var one, _]
        ? (one.AlongY ? core.Height : core.Width) - 2 * one.Thickness : 0;

    /// <summary>As mesas do pilar em U nos eixos de uma base girada de <paramref name="rotation"/> (<see cref="Reacao.Core.Model.FoundationColumn.Flanges"/>).</summary>
    public static (bool AlongA, double First, double Second, double Thickness)? CompositeFlanges(Member m, double rotation)
    {
        ArgumentNullException.ThrowIfNull(m);
        if (CoreOf(m) is not { } core || core.Walls.Where(w => w.Flange).ToList() is not [var one, var two])
            return null;
        // A normal das mesas é o eixo local em que elas são finas.
        var (axes, row) = (m.LocalAxes(), one.AlongY ? 2 : 1);
        var (a, b) = (axes[row, 0] * Math.Cos(rotation) + axes[row, 1] * Math.Sin(rotation), axes[row, 1] * Math.Cos(rotation) - axes[row, 0] * Math.Sin(rotation));
        if (Math.Min(Math.Abs(a), Math.Abs(b)) > 1e-3)
            return null;
        double At(CoreWall w) => (one.AlongY ? w.Z0 + w.Z1 : w.Y0 + w.Y1) / 2 * (Math.Abs(a) > Math.Abs(b) ? a : b);
        return (Math.Abs(a) > Math.Abs(b), Math.Min(At(one), At(two)), Math.Max(At(one), At(two)), one.Thickness);
    }

    /// <summary>Ponto em planta, a (x, y) do eixo do pilar em L, T ou U, dentro da caixa da seção e fora do concreto dela.</summary>
    public static bool InCompositeNotch(Member m, double x, double y)
    {
        if (CoreOf(m) is not { } core)
            return false;
        var axes = m.LocalAxes();
        var (v, w) = (axes[1, 0] * x + axes[1, 1] * y, axes[2, 0] * x + axes[2, 1] * y);
        return v > core.Parts.Min(p => p.Y0) && v < core.Parts.Max(p => p.Y1) && w > core.Parts.Min(p => p.Z0) && w < core.Parts.Max(p => p.Z1)
            && !core.Parts.Any(p => v >= p.Y0 && v <= p.Y1 && w >= p.Z0 && w <= p.Z1);
    }

    private static CoreShape? CoreOf(Member m)
    {
        if (m.Section.Bounds is not { } box || !ConcreteSections.TryParse(m.Section.Name, out var p)
            || p!.Shape is not (ProfileShape.ConcreteL or ProfileShape.ConcreteTee or ProfileShape.ConcreteU))
            return null;
        double D(string name) => p.Dimensions[name] / 1000;
        var (bw, h, bf, hf) = (D("bw"), D("h"), D("bf"), D("hf"));
        var (tee, u) = (p.Shape == ProfileShape.ConcreteTee, p.Shape == ProfileShape.ConcreteU);
        var xw = tee ? (bf - bw) / 2 : 0;
        if (bf - bw < 1e-6 || Math.Abs(m.Section.Area - (bw * h + (bf - bw) * hf * (u ? 2 : 1))) > 0.02 * m.Section.Area)
            return null;
        // Eixos do desenho da seção: origem no canto de baixo à esquerda da caixa.
        List<(double X0, double X1, double Y0, double Y1)> wings = [(xw + bw, bf, h - hf, h)];
        if (tee) wings.Add((0, xw, h - hf, h));
        if (u) wings.Add((bw, bf, 0, hf));
        List<(double X0, double X1, double Y0, double Y1)> parts = [(xw, xw + bw, 0, h), .. wings];
        double Of((double X0, double X1, double Y0, double Y1) r) => (r.X1 - r.X0) * (r.Y1 - r.Y0);
        var area = parts.Sum(Of);
        var (cx, cy) = (parts.Sum(r => Of(r) * (r.X0 + r.X1) / 2) / area, parts.Sum(r => Of(r) * (r.Y0 + r.Y1) / 2) / area);
        // Em pé, x vai no y local e y no z local; deitada, x vai no z e y no −y (CoreAdapters.ToCoreSection).
        var lying = m.Section.AxisOnLocalY == SectionAxis.Y;
        (double Y0, double Y1, double Z0, double Z1) Local((double X0, double X1, double Y0, double Y1) r) =>
            lying ? (cy - r.Y1, cy - r.Y0, r.X0 - cx, r.X1 - cx) : (r.X0 - cx, r.X1 - cx, r.Y0 - cy, r.Y1 - cy);
        CoreWall Wall((double X0, double X1, double Y0, double Y1) r, bool alongX, WallEdges edges, double free) =>
            Local(r) is var q ? new(q.Y0, q.Y1, q.Z0, q.Z1, alongX != lying, edges, free, alongX) : null!;
        // Borda ligada a outra lâmina: apoiada, a favor da segurança (o engastamento parcial não se conta).
        List<CoreWall> walls = [Wall(parts[0], false, u ? WallEdges.BothSupported : WallEdges.OneSupported, u ? h - hf : h - hf / 2),
            Wall((0, bf, h - hf, h), true, WallEdges.OneSupported, tee ? bf / 2 : bf - bw / 2)];
        if (u) walls.Add(Wall((0, bf, 0, hf), true, WallEdges.OneSupported, bf - bw / 2));
        var local = parts.Select(Local).ToList();
        double iy = 0, iz = 0, iyz = 0;
        foreach (var r in local)
        {
            var (b, d, y, z) = (r.Y1 - r.Y0, r.Z1 - r.Z0, (r.Y0 + r.Y1) / 2, (r.Z0 + r.Z1) / 2);
            iy += b * d * (d * d / 12 + z * z);
            iz += b * d * (b * b / 12 + y * y);
            iyz += b * d * y * z;
        }

        var shape = new CoreShape(p.Shape, walls, local, [.. wings.Select(Local)], area, iy, iz, iyz, 2 * (bf + h) + (u ? 2 * (bf - bw) : 0));
        return Math.Abs(shape.Width - (box.YMax - box.YMin)) < 0.01 && Math.Abs(shape.Height - (box.ZMax - box.ZMin)) < 0.01 ? shape : null;
    }

    private sealed record CoreCage(double Diameter, double Spacing, AdoptedStirrups Stirrups, IReadOnlyList<CoreBar> Bars)
    {
        public double One => Math.PI * Diameter * Diameter / 4;
        public double Area => Bars.Count * One;
    }

    // Da face ao eixo da barra vertical.
    private static double CoreInset(double cover, double diameter, AdoptedStirrups stirrups) => cover + stirrups.Diameter + diameter / 2;

    private sealed record CoreDemand(string Combination, double X, double Nd, double My, double Mz, SectionForces F);

    /// <summary>
    /// Pilar de seção L, T ou U (pilar-parede composto, NBR 6118:2023, 15.9): flexo-compressão oblíqua da seção inteira com as barras no
    /// lugar delas e os momentos com sinal; cada lâmina com a esbeltez de 15.9.2 e, de 35 a 90, a faixa mais comprimida de 15.9.3; cortante
    /// e torção repartidas pelas lâminas; cisalhamento na ligação entre elas; barras verticais em duas cortinas e horizontais de 18.5.
    /// </summary>
    private static MemberCheckResult CoreColumn(StructuralModel model, Member m, MemberDesign design, CoreShape core, ConcreteDesignParameters concrete,
        ConcreteCriteria criteria, IReadOnlyList<string> combinations, IDesignForces forces)
    {
        static string Pt(double v) => v.ToString("0.##", CultureInfo.GetCultureInfo("pt-BR"));
        var notes = new List<CriteriaIssue>();
        var ac = core.Area;
        double gammaN;
        try { gammaN = ColumnSecondOrder.GammaN(core.Thinnest); }
        catch (ArgumentOutOfRangeException) { return Refuse(m, "PILAR_FINO", "Pilar com lâmina de espessura abaixo de 14 cm, fora do que a norma permite (13.2.3)."); }
        if (gammaN > 1)
            notes.Add(new CriteriaIssue(CriteriaIssueKind.Note, "GAMA_N", $"Lâmina com menos de 19 cm: esforços majorados por γn = {gammaN.ToString("0.00", CultureInfo.GetCultureInfo("pt-BR"))} (13.2.3, Tabela 13.1)."));

        // 2ª ordem local do pilar inteiro. Sem eixo de simetria (L), a flambagem é em torno do eixo principal fraco: o raio de giração
        // mínimo nas duas direções, a favor da segurança.
        var axes = m.LocalAxes();
        var (reachY, _, freeY, _) = BracedLength(model, m, new Vector3(axes[2, 0], axes[2, 1], axes[2, 2]));
        var (reachZ, _, freeZ, _) = BracedLength(model, m, new Vector3(axes[1, 0], axes[1, 1], axes[1, 2]));
        var (bracedY, bracedZ) = (design.BucklingY is null ? reachY : m.Length, design.BucklingZ is null ? reachZ : m.Length);
        var (leY, leZ) = (Le(design.BucklingY, m, reachY, freeY), Le(design.BucklingZ, m, reachZ, freeZ));
        (freeY, freeZ) = (freeY && leY > reachY * (1 + 1e-9), freeZ && leZ > reachZ * (1 + 1e-9));
        notes.AddRange(new[] { ("y", leY, freeY), ("z", leZ, freeZ) }.Where(x => x.Item3).Select(x => FreeTopNote(x.Item1, x.Item2)));
        var weakest = Math.Sqrt(((core.Iy + core.Iz) / 2 - Math.Sqrt(Math.Pow((core.Iy - core.Iz) / 2, 2) + core.Iyz * core.Iyz)) / ac);
        var (ry, rz) = core.Skew ? (weakest, weakest) : (Math.Sqrt(core.Iy / ac), Math.Sqrt(core.Iz / ac));
        if (Math.Max(leY / ry, leZ / rz) > 90)
            return Refuse(m, "PILAR_ESBELTO", "Pilar em L, T ou U com λ > 90: a 2ª ordem com fluência (15.8.4) só é calculada na seção retangular ou circular. Aumente a seção ou trave o pilar.");

        // Lâminas (15.9.2, Figura 15.4).
        var storey = Math.Max(bracedY, bracedZ);
        var slender = core.Walls.Select(w => (Wall: w, Le: WallColumn.EquivalentLength(w.Edges, storey, w.Free), Lambda: WallColumn.Slenderness(w.Edges, storey, w.Free, w.Thickness)))
            .OrderByDescending(x => x.Lambda).ToList();
        if (slender[0].Lambda >= 90)
            return Refuse(m, "PILAR_PAREDE_ESBELTO", $"Lâmina de pilar-parede com λ = {Pt(slender[0].Lambda)} ≥ 90: o processo aproximado de 15.9.3 não vale; aumente a espessura ou trave a lâmina.");

        var demands = new List<CoreDemand>();
        var stations = new List<(string Combination, SectionForces F)>();
        var least = 0.004 * ac;
        foreach (var combination in combinations)
        {
            var s = forces.Stations(m.Id, combination).Select(f => f with { N = gammaN * f.N, Vy = gammaN * f.Vy, Vz = gammaN * f.Vz, T = gammaN * f.T, My = gammaN * f.My, Mz = gammaN * f.Mz }).ToList();
            if (s.Count == 0)
                continue;
            stations.AddRange(s.Select(f => (combination, f)));
            demands.AddRange(s.Select(f => new CoreDemand(combination, f.X, -f.N, f.My, f.Mz, f)));
            var at = s.MinBy(f => f.N)!;
            var nd = -at.N;
            if (nd > 0)
            {
                least = Math.Max(least, ColumnLimits.MinimumSteel(nd, ac));
                ColumnMoment About(double b, double h, double le, double r, Func<SectionForces, double> of, bool minimum, bool free = false) =>
                    minimum ? ColumnSecondOrder.Design(b, h, le, nd, 0, 0, concrete, area: ac, gyration: r)
                    : s.Max(f => Math.Abs(of(f))) is var most && (free || most > Math.Max(Math.Abs(of(s[0])), Math.Abs(of(s[^1]))) + 1e-9)
                        ? ColumnSecondOrder.Design(b, h, le, nd, most, most, concrete, alphaBIsOne: true, area: ac, gyration: r, minimumFloor: false)
                        : ColumnSecondOrder.Design(b, h, le, nd, of(s[^1]), of(s[0]), concrete, area: ac, gyration: r, minimumFloor: false);
                var (y, z) = (About(core.Width, core.Height, leY, ry, f => f.My, false, freeY), About(core.Height, core.Width, leZ, rz, f => f.Mz, false, freeZ));
                if (y.SecondOrderConsidered || z.SecondOrderConsidered)
                    demands.AddRange(from i in new[] { 1, -1 } from j in new[] { 1, -1 } select new CoreDemand(combination, at.X, nd, i * y.MdTotal, j * z.MdTotal, at));
                // Envoltória mínima (15.3.2 e 11.3.3.4.3) em toda a volta: a seção não é simétrica.
                var (minY, minZ) = (About(core.Width, core.Height, leY, ry, f => f.My, true).MdTotal, About(core.Height, core.Width, leZ, rz, f => f.Mz, true).MdTotal);
                demands.AddRange(Enumerable.Range(0, 16).Select(i => i * Math.PI / 8).Select(t => new CoreDemand(combination, at.X, nd, minY * Math.Cos(t), minZ * Math.Sin(t), at)));
            }
            else
                // Perto da tração máxima a envoltória pode não conter a origem: momento quase nulo nas quatro direções acusa.
                demands.AddRange(new[] { (1e-3, 0.0), (-1e-3, 0.0), (0.0, 1e-3), (0.0, -1e-3) }.Select(e => new CoreDemand(combination, at.X, nd, at.My + e.Item1, at.Mz + e.Item2, at)));
        }

        if (demands.Count == 0)
            return Refuse(m, "SEM_ESFORCOS", "O pilar não tem esforços nas combinações últimas.");

        var cover = criteria.NominalCover(ConcreteKind.Reinforced, CoverElement.BeamOrColumn);
        if (CoreShear(core, stations, concrete, cover, m.Length) is not { } shear)
            return Refuse(m, "TORCAO_PILAR_NAO_VERIFICADA", "O cobrimento não deixa parede para a torção na lâmina do pilar (17.5.1): aumente a espessura.");

        // Barras: φ e espaçamento iguais em todas as lâminas, do conjunto mais leve para o mais pesado, cada um testado no lugar.
        var room = Math.Min(ColumnLimits.MaxAxisSpacing(core.Thinnest), 0.40);
        var saved = model.Reinforcements.FirstOrDefault(r => r.Member == m.Id);
        double Face(double phi, double spacing, double inset) => core.Walls.Max(w => core.Lines(w, inset, spacing).Count * Math.PI * phi * phi / 4 / w.Length);
        CoreCage? Cage(double phi, double spacing)
        {
            var face = Face(phi, spacing, CoreInset(cover, phi, new AdoptedStirrups(criteria.StirrupDiameter, 1, 2)));
            // 18.5: a horizontal, por metro de face, é ao menos 25 % da vertical da maior face da lâmina.
            var hoops = saved?.Stirrups is { } t ? new AdoptedStirrups(t.Diameter, t.Spacing, 2)
                : ColumnDetailing.AutoStirrups(core.Thinnest, core.Thinnest, phi, criteria.StirrupDiameter, 0, criteria.StirrupSpacing, false, Math.Max(0.25 * face, shear.Leg), shear.MaxSpacing, concrete.Fck > 50);
            var inset = CoreInset(cover, phi, hoops);
            return core.Thinnest - 2 * inset - phi < ColumnLimits.MinClearSpacing(phi, criteria.Aggregate) - 1e-9 ? null : new(phi, spacing, hoops, core.Bars(inset, spacing));
        }

        // Gravadas: o maior espaçamento que dá ao menos a quantidade digitada, nas mesmas posições das automáticas.
        CoreCage? typed = null;
        if (saved?.Longitudinal is { } bars)
        {
            if (bars.Diameter >= 0.010 - 1e-9 && bars.Diameter <= core.Thinnest / 8 + 1e-9)
                foreach (var spacing in Enumerable.Range(0, 61).Select(i => Math.Round(0.40 - 0.005 * i, 3)).Where(s => s <= room + 1e-9))
                    if (Cage(bars.Diameter, spacing) is { } c && (typed = c).Bars.Count >= bars.Count)
                        break;
            if (typed is null)
                notes.Add(new CriteriaIssue(CriteriaIssueKind.Note, "BARRAS_GRAVADAS_SEM_USO",
                    $"As barras gravadas ({bars.Count} φ {Pt(bars.Diameter * 1000)}) não cabem neste pilar: a bitola vai de 10 mm a 1/8 da espessura da lâmina (18.4.2.1), com a folga entre as duas cortinas. A verificação, a lista de ferros e o desenho seguem com as automáticas."));
            else if (typed.Bars.Count != bars.Count)
                notes.Add(new CriteriaIssue(CriteriaIssueKind.Note, "BARRAS_GRAVADAS_DISTRIBUICAO",
                    $"Foram gravadas {bars.Count} barras e a conta usa {typed.Bars.Count}: há uma em cada canto e encontro de lâminas e, entre elas, espaços iguais nas duas cortinas, de 10 a {Pt(room * 100)} cm."));
        }

        List<CoreCage> cages = typed is null
            ? [.. (from phi in criteria.BarDiameters
                   where phi >= 0.010 - 1e-9 && phi <= core.Thinnest / 8 + 1e-9
                   from spacing in new[] { 0.40, 0.35, 0.30, 0.25, 0.20, 0.175, 0.15, 0.125, 0.10 }
                   where spacing <= room + 1e-9
                   select Cage(phi, spacing)).OfType<CoreCage>().Where(c => c.Area >= least - 1e-12 && c.Area <= 0.04 * ac * (1 + 1e-9)).OrderBy(c => c.Area).ThenBy(c => c.Bars.Count)]
            : [typed];
        if (cages.Count == 0)
            return Refuse(m, "PILAR_SEM_BARRAS", "Nenhum conjunto de barras do critério cabe nas lâminas do pilar entre a armadura mínima e 4 % de Ac: aumente a espessura ou reveja as bitolas e o cobrimento.");

        // share: parte do aço das barras que se conta (1 na verificação; menos na As pedida, para a ancoragem).
        RectangularColumnSection Section(CoreCage c, ConcreteDesignParameters? other = null, double share = 1) => RectangularColumnSection.Composite(core.Parts,
            [.. c.Bars.Select(b => new ReinforcingBar(b.Y, b.Z, Math.Max(share * c.Area - shear.Asl, 1e-9) / c.Bars.Count))], other ?? concrete);
        var thin = slender.Where(x => x.Lambda >= 35).Select(x => (x.Wall, x.Le, x.Lambda, Strip: WorstStrip(core, x.Wall, demands))).Where(x => x.Strip.Nd > 0).ToList();
        (double U, double Md) Strip((CoreWall Wall, double Le, double Lambda, (double Nd, double Width, CoreDemand At) Strip) x, CoreCage c, double share = 1)
        {
            var (t, a) = (x.Wall.Thickness, x.Strip.Width);
            var md = ColumnSecondOrder.Design(a, t, x.Le, x.Strip.Nd, 0, 0, concrete).MdTotal;
            var inset = CoreInset(cover, c.Diameter, c.Stirrups);
            var perFace = core.Lines(x.Wall, inset, c.Spacing).Count * c.One / x.Wall.Length * a;
            var section = new RectangularColumnSection(a, t, [.. from i in new[] { -1, 1 } from j in new[] { -1, 1 } select new ReinforcingBar(i * a / 4, j * (t / 2 - inset), share * perFace / 2)], concrete);
            return (section.Utilization(x.Strip.Nd, md, 0), md);
        }

        // Fissuração (17.3.3.2) na combinação frequente: a barra mais tracionada e a Acr dela, até 7,5φ do eixo dentro do contorno.
        // shortcut: sem a 2ª ordem local em serviço, como em Column; somar se um λ > 60 chegar perto do limite.
        var frequent = ServiceStations(model, m, forces);
        (string Combination, SectionForces At, double Stress, double Width)? Crack(CoreCage c)
        {
            var (section, reach) = (RectangularColumnSection.Composite(core.Parts, [.. c.Bars.Select(b => new ReinforcingBar(b.Y, b.Z, c.One))], concrete), 7.5 * c.Diameter);
            return frequent.Select(f =>
            {
                var (bar, stress) = section.CrackedStress(-f.F.N, f.F.My, f.F.Mz);
                double Side(double from, double to, double at) => Math.Max(0, Math.Min(to, at + reach) - Math.Max(from, at - reach));
                return (f.Combination, f.F, stress, stress > 0 ? BeamCracking.Width(c.Diameter, stress, c.One / core.Parts.Sum(p => Side(p.Y0, p.Y1, bar.X) * Side(p.Z0, p.Z1, bar.Y)), concrete).Wk : 0);
            }).Cast<(string, SectionForces, double Stress, double Width)?>().MaxBy(x => x!.Value.Width);
        }

        var first = 0;
        bool Resists(CoreCage c, double share = 1)
        {
            // share < 1 só mede a As pedida no ELU, para a ancoragem.
            if (share == 1 && Crack(c)?.Width > criteria.CrackWidthLimit)
                return false;
            if (thin.Any(x => Strip(x, c, share).U > 1))
                return false;
            var section = Section(c, share: share);
            for (var i = 0; i < demands.Count; i++)
            {
                // A que reprovou o conjunto anterior costuma reprovar o seguinte.
                var d = demands[(first + i) % demands.Count];
                if (section.Below(d.Nd, d.My, d.Mz, 1) || section.Utilization(d.Nd, d.My, d.Mz) <= 1)
                    continue;
                first = (first + i) % demands.Count;
                return false;
            }

            return true;
        }

        // Ancoragem nas pontas (fundação, viga em que nasce e vigas do topo): a As pedida é a menor parte das barras que ainda resiste.
        var lastStorey = Above(model, m) is null;
        List<DetailingCheck> Anchorages(CoreCage c, double required) => [.. ColumnAnchorage(model, m, false, core.LegRoom, core.LegRoom, cover, c.Stirrups.Diameter,
            new AdoptedBars(c.Bars.Count, c.Diameter), required, lastStorey, c.Bars)];
        var cage = cages.FirstOrDefault(c => Resists(c));
        var resists = cage is not null;
        cage ??= cages[^1];
        var steel = cage.Area;
        if (resists && Anchorages(cage, steel).Count > 0)
        {
            var (low, high) = (least / cage.Area, 1.0);
            for (var i = 0; i < 6 && high - low > 0.01; i++)
                if ((low + high) / 2 is var middle && Resists(cage, middle))
                    high = middle;
                else
                    low = middle;
            steel = Math.Max(least, high * cage.Area);
            // Não ancora: a mais leve que ancora, com barras mais finas ou menos tensionadas.
            if (Anchorages(cage, steel).Any(a => !a.Ok))
                cage = cages.FirstOrDefault(c => c.Area >= steel - 1e-12 && Anchorages(c, steel).All(a => a.Ok) && Resists(c)) ?? cage;
        }

        var final = Section(cage);
        var (worst, most) = (demands[0], double.NegativeInfinity);
        foreach (var d in demands)
            if (!(most > 0) || !final.Below(d.Nd, d.My, d.Mz, most))
                if (final.Utilization(d.Nd, d.My, d.Mz) is var v && v > most)
                    (worst, most) = (d, v);

        var stirrups = cage.Stirrups;
        List<MemberCheck> checks =
        [
            new MemberCheck("PILAR_COMPOSTO", "Flexo-compressão oblíqua da seção composta", Norm with { Item = "17.2.2, 15.8.3 e 17.3.5.3" }, worst.Combination, worst.X, most,
                Step("PILAR_COMPOSTO", "Seção inteira com as barras no lugar delas", "|Md| ≤ MRd na mesma direção, sob Nd", most,
                    Sym("Nd", worst.Nd, "kN", "compressão de cálculo"), Sym("My,d", worst.My, "kN·m", "momento em torno de y (com a 2ª ordem ou o mínimo, quando governam)"),
                    Sym("Mz,d", worst.Mz, "kN·m", "momento em torno de z"), Sym("λy", leY / ry, "", "esbeltez em torno de y"), Sym("λz", leZ / rz, "", "esbeltez em torno de z"),
                    Sym("Ac", ac, "m²", "área da seção"), Sym("n,adot", cage.Bars.Count, "", "barras verticais, em duas cortinas"), Sym("φ,adot", cage.Diameter * 1000, "mm", "bitola delas"),
                    Sym("s", cage.Spacing, "m", "espaçamento máximo entre elas em cada face"), Sym("As", cage.Area * 1e4, "cm²", "armadura vertical adotada"),
                    Sym("As,mín", least * 1e4, "cm²", "armadura mínima (17.3.5.3.1)"), Sym("As,máx", 0.04 * ac * 1e4, "cm²", "4 % de Ac"),
                    Sym("φt", stirrups.Diameter * 1000, "mm", "barra horizontal, uma em cada face da lâmina"), Sym("st", stirrups.Spacing, "m", "passo dela"))) { Forces = worst.F },
        ];

        var (wall, wallLe, lambda) = slender[0];
        if (thin.Count == 0)
            checks.Add(new MemberCheck("LAMINA_PILAR_PAREDE", "Lâmina mais esbelta do pilar-parede", Norm with { Item = "15.9.2" }, worst.Combination, 0, lambda / 35,
                Step("LAMINA_PILAR_PAREDE", "Dispensa do efeito localizado de 2ª ordem", "λi < 35", lambda / 35,
                    Sym("b", wall.Free, "m", "comprimento da lâmina"), Sym("t", wall.Thickness, "m", "espessura"), Sym("ℓe", wallLe, "m", "comprimento equivalente (Figura 15.4)"),
                    Sym("λi", lambda, "", "esbeltez da lâmina"))));
        else
        {
            var x = thin.MaxBy(q => Strip(q, cage).U);
            var (u, md) = Strip(x, cage);
            checks.Add(new MemberCheck("LAMINA_PILAR_PAREDE", "Lâmina esbelta: faixa mais comprimida", Norm with { Item = "15.9.3" }, x.Strip.At.Combination, x.Strip.At.X, u,
                Step("LAMINA_PILAR_PAREDE", "Efeito localizado de 2ª ordem (faixa isolada)", "(Nd,i, Md,tot,i) dentro da resistência da faixa", u,
                    Sym("b", x.Wall.Free, "m", "comprimento da lâmina"), Sym("t", x.Wall.Thickness, "m", "espessura"), Sym("ℓe", x.Le, "m", "comprimento equivalente (Figura 15.4)"),
                    Sym("λi", x.Lambda, "", "esbeltez da lâmina, entre 35 e 90"), Sym("a", x.Strip.Width, "m", "largura da faixa"), Sym("Nd,i", x.Strip.Nd, "kN", "compressão da faixa"),
                    Sym("Md,tot,i", md, "kN·m", "momento mínimo fora do plano com a 2ª ordem"))) { Forces = x.Strip.At.F });
        }

        checks.AddRange(shear.Checks);
        if (Crack(cage) is { Width: > 0 } open)
            checks.Add(ColumnCracking(open.Combination, open.At, open.Stress, open.Width, cage.Diameter, criteria));
        MemberCheck Saved(string id, string title, string item, string formula, double u, params Reacao.Codes.Trail.TrailSymbol[] symbols) =>
            new(id, title, Norm with { Item = item }, worst.Combination, worst.X, u, Step(id, title, formula, u, symbols)) { Forces = worst.F };
        if (typed is not null)
        {
            checks.Add(Saved("AS_MINIMA", "Armadura mínima com as barras gravadas", "17.3.5.3.1", "As ≥ As,mín", least / cage.Area,
                Sym("As", cage.Area * 1e4, "cm²", "barras gravadas"), Sym("As,mín", least * 1e4, "cm²", "máx(0,15·Nd/fyd; 0,4 % de Ac)")));
            checks.Add(Saved("AS_MAXIMA", "Armadura máxima com as barras gravadas", "17.3.5.3.2", "As ≤ 4 % de Ac", cage.Area / (0.04 * ac),
                Sym("As", cage.Area * 1e4, "cm²", "barras gravadas"), Sym("As,máx", 0.04 * ac * 1e4, "cm²", "4 % de Ac, metade do máximo na emenda")));
        }

        if (saved?.Stirrups is not null)
        {
            var (thick, widest) = (Math.Max(0.005, cage.Diameter / 4), Math.Min(Math.Min(0.200, core.Thinnest), Math.Min(12 * cage.Diameter, shear.MaxSpacing)));
            var (need, have) = (Math.Max(0.25 * Face(cage.Diameter, cage.Spacing, CoreInset(cover, cage.Diameter, stirrups)), shear.Leg), Math.PI * stirrups.Diameter * stirrups.Diameter / 4 / stirrups.Spacing);
            checks.Add(Saved("ESTRIBOS_GRAVADOS", "Barras horizontais gravadas", "18.4.3, 18.5 e 17.7.2.3", "φt ≥ φt,mín, s ≤ s,máx e Ash ≥ Ash,mín",
                new[] { thick / stirrups.Diameter, stirrups.Spacing / widest, need / have }.Max(),
                Sym("φt", stirrups.Diameter * 1000, "mm", "bitola gravada"), Sym("φt,mín", thick * 1000, "mm", "máx(5 mm; φ/4)"),
                Sym("s", stirrups.Spacing, "m", "passo gravado"), Sym("s,máx", widest, "m", "mín(20 cm; espessura; 12φ; o da cortante)"),
                Sym("Ash", have * 1e4, "cm²/m", "por face"), Sym("Ash,mín", need * 1e4, "cm²/m", "25 % da vertical da face ou a da cortante com a torção")));
        }

        if (criteria.MaxSteelRatio is { } ratio)
            checks.Add(ProjectSteelRatio(cage.Area, ac, ratio, worst.Combination, worst.X, worst.F));
        if (ColumnOnBeam(model, m, concrete, cover) is { } onBeam)
            notes.Add(onBeam);
        checks.AddRange(Anchorages(cage, steel).Where(a => a.Id != "DOBRA_NO_PORTICO").Select(a =>
        {
            var u = a.Provided > 0 ? a.Required / a.Provided : double.PositiveInfinity;
            return new MemberCheck(a.Id, a.Title, Norm with { Item = a.Item }, worst.Combination, worst.X, u,
                Step(a.Id, a.Title, "ℓb,nec ≤ ℓb,disp", u, Sym("limite", a.Required, a.Unit, "pedido pela norma"), Sym("adotado", a.Provided, a.Unit, "do detalhamento"))) { Forces = worst.F };
        }));
        var (end, weak) = EndConcreteCheck(model, m, core.Width, core.Height, true, gammaN, concrete, c => Section(cage, c), forces, combinations);
        if (end is not null)
            checks.Add(end);
        if (weak is not null)
            notes.Add(weak);
        if (shear.Eccentric > 1e-3)
            notes.Add(new CriteriaIssue(CriteriaIssueKind.Note, "EMPENAMENTO_NAO_VERIFICADO", core.Kind == ProfileShape.ConcreteU
                ? $"O centro de cisalhamento do U fica fora da seção: a cortante pelo centroide torce o núcleo com até {Pt(shear.Eccentric)} kN·m. Essa torção entrou na cortante das mesas, mas a flexão delas no próprio plano, que se soma de andar em andar (bimomento), não entra na conta. Confira à parte se o núcleo é o que resiste ao vento."
                : $"A cortante pelo centroide passa fora do centro de cisalhamento e torce a seção com até {Pt(shear.Eccentric)} kN·m, já somados à torção da análise."));
        notes.Add(new CriteriaIssue(CriteriaIssueKind.Note, "PILAR_COMPOSTO_PREMISSAS", "Pilar em L, T ou U: a seção mantém a forma pelas lajes de cada pavimento (15.9.1), e as lâminas não têm aberturas. Aberturas, lintéis, punção da laje e nó com as vigas ficam de fora."));
        if (criteria.FireMinutes is { } required)
            notes.Add(FirePending(required, "pilar em L, T ou U"));
        return new MemberCheckResult(m.Id, null, checks, notes);
    }

    // Lances de concreto logo acima e logo abaixo.
    private static IEnumerable<Member> Neighbours(StructuralModel model, Member m) => model.Members
        .Where(o => o.Id != m.Id && IsRole(model, o, MemberRole.Column) && (Above(model, o)?.Id == m.Id || Above(model, m)?.Id == o.Id));

    // Faixa mais comprimida da lâmina (15.9.3): largura até 3t ≤ 1 m, com a tensão elástica da seção inteira no meio dela.
    private static (double Nd, double Width, CoreDemand At) WorstStrip(CoreShape core, CoreWall w, List<CoreDemand> demands)
    {
        var count = (int)Math.Ceiling(w.Length / Math.Min(3 * w.Thickness, 1.0) - 1e-9);
        var a = w.Length / count;
        return demands.SelectMany(d => core.Slope(d.My, d.Mz) is var (sz, sy) ? Enumerable.Range(0, count).Select(i => w.At((i + 0.5) * a, w.Thickness / 2))
            .Select(p => (Nd: (d.Nd / core.Area + sz * p.Z + sy * p.Y) * a * w.Thickness, a, d)) : []).MaxBy(x => x.Nd);
    }

    private sealed record CoreShearResult(IReadOnlyList<MemberCheck> Checks, double Leg, double MaxSpacing, double Asl, double Eccentric);

    /// <summary>
    /// Cortante e torção nas lâminas. Cada uma resiste à cortante paralela a ela (as duas mesas do U, meia cada). A torção é a da análise,
    /// em torno do centroide, mais a que as cortantes das lâminas dão nele, em módulo: no U, com a alma longe do centroide, ela vira um binário de cortantes nas mesas;
    /// no L e no T, com as lâminas cruzando num ponto, reparte-se pela rigidez dos retângulos (17.5.1.4.2). A ligação entre as
    /// lâminas resiste ao fluxo de cisalhamento V·S/I. Null quando a lâmina não tem parede para a torção.
    /// </summary>
    // shortcut: cortante com tração em qualquer estação fica sem Vc, e a mínima vale sempre; aliviar como em Column se pesar em L pequeno.
    private static CoreShearResult? CoreShear(CoreShape core, List<(string Combination, SectionForces F)> stations, ConcreteDesignParameters concrete, double cover, double length)
    {
        var edge = cover + 0.015;
        var web = core.Walls[0];
        var flanges = core.Walls.Where(w => w.Flange).ToList();
        var pair = flanges.Count == 2 ? Math.Abs(flanges[0].AlongY ? flanges[0].Z0 - flanges[1].Z0 : flanges[0].Y0 - flanges[1].Y0) : 0;
        (string Combination, SectionForces F, CoreWall W, double V, double T, BeamShearResult R, BeamTorsionResult? Twist, double U)? worst = null;
        (string Combination, SectionForces F, double Flow, double Resistance, double U)? joint = null;
        // U: da alma ao centro de cisalhamento, por fora dela, na seção de parede fina: b²·h²·t/(4·I), com as cotas entre eixos.
        var beyond = pair > 0 ? Math.Pow(flanges[0].Free * pair, 2) * flanges[0].Thickness / (4 * (flanges[0].AlongY ? core.Iy : core.Iz)) : 0;
        double leg = 0, step = double.PositiveInfinity, asl = 0, eccentric = 0;
        var threshold = core.Walls.Sum(w => BeamTorsion.Threshold(w.Thickness, w.Length, concrete));
        foreach (var (name, f) in stations)
        {
            double Along(CoreWall w) => Math.Abs(w.AlongY ? f.Vy : f.Vz);
            var extra = pair > 0 ? Along(web) * web.Off : Along(web) * web.Off + Along(flanges[0]) * flanges[0].Off;
            var torque = Math.Abs(f.T) + extra;
            eccentric = Math.Max(eccentric, pair > 0 ? Along(web) * (web.Off + beyond) : extra);
            // Abaixo da torção que se despreza não há armadura própria; lance de até 2h não se adapta torcendo (17.5.1.2).
            var twisted = pair == 0 && torque > 1e-3 && (torque > threshold || length <= 2 * Math.Max(core.Width, core.Height));
            var shares = twisted ? BeamTorsion.Share(torque, [.. core.Walls.Select(w => (w.Thickness, w.Length))]) : [];
            var bars = 0.0;
            for (var i = 0; i < core.Walls.Count; i++)
            {
                var w = core.Walls[i];
                var v = pair > 0 && w.Flange ? Along(w) / 2 + torque / pair : Along(w);
                var d = w.Length - edge;
                var r = BeamShear.Design(w.Thickness, d, v, concrete, null, f.N > 0 ? v : 0);
                BeamTorsionResult? twist = null;
                if (twisted)
                {
                    try { twist = BeamTorsion.Design(w.Thickness, w.Length, cover + 0.0163, shares[i], concrete); }
                    catch (ArgumentException) { return null; }
                    bars += twist.Asl;
                }

                var u = BeamTorsion.StrutUtilization(v, r.VRd2, twist is null ? 0 : shares[i], twist?.TRd2 ?? 1);
                leg = Math.Max(leg, Math.Max(r.AswPerS / 2, r.Required / 2 + (twist?.A90PerS ?? 0)));
                if (v > r.Vc || twist is not null)
                    step = Math.Min(step, BeamDetailing.MaxSpacing(d, v, r.VRd2));
                if (worst is null || u > worst.Value.U)
                    worst = (name, f, w, v, twist is null ? 0 : shares[i], r, twist, u);
            }

            asl = Math.Max(asl, bars);
            foreach (var p in core.Wings)
            {
                var (area, y, z) = ((p.Y1 - p.Y0) * (p.Z1 - p.Z0), (p.Y0 + p.Y1) / 2, (p.Z0 + p.Z1) / 2);
                var flow = new[] { 1, -1 }.Max(s => core.Slope(Math.Abs(f.Vz), s * Math.Abs(f.Vy)) is var (a, b) ? area * Math.Abs(a * z + b * y) : 0);
                var resistance = BeamShear.ModelI(Math.Min(web.Thickness, flanges[0].Thickness), 1, 0, concrete).VRd2;
                if (joint is null || flow > joint.Value.Flow)
                    joint = (name, f, flow, resistance, flow / resistance);
            }
        }

        var (jointAt, w0) = (joint!.Value, worst!.Value);
        var stitch = jointAt.Flow / Nbr6118.Fyd(500_000) / 2;
        leg = Math.Max(leg, stitch);
        return new(
        [
            new MemberCheck("CORTANTE", w0.Twist is null ? "Força cortante na lâmina (modelo I)" : "Cortante com torção na lâmina (modelo I)",
                Norm with { Item = w0.Twist is null ? "17.4.2.2" : "17.4.2.2 e 17.7.2.2" }, w0.Combination, w0.F.X, w0.U,
                Step("CORTANTE", "Compressão das bielas na lâmina mais solicitada", w0.Twist is null ? "VSd ≤ VRd2" : "VSd/VRd2 + TSd/TRd2 ≤ 1", w0.U,
                    Sym("VSd", w0.V, "kN", "cortante da lâmina, com o binário da torção nas mesas do U"), Sym("bw", w0.W.Thickness, "m", "espessura"),
                    Sym("d", w0.W.Length - edge, "m", "altura útil, no comprimento da lâmina"), Sym("VRd2", w0.R.VRd2, "kN", "resistência das bielas"), Sym("Vc", w0.R.Vc, "kN", "parcela do concreto"),
                    Sym("TSd", w0.Twist is null ? double.NaN : w0.T, "kN·m", "parte da lâmina na torção"), Sym("TRd2", w0.Twist?.TRd2 ?? double.NaN, "kN·m", "resistência das bielas à torção"),
                    Sym("Ash/s", leg * 1e4, "cm²/m", "barra horizontal de cada face, na lâmina que mais pede, com a ligação entre elas"),
                    Sym("Asl", asl > 0 ? asl * 1e4 : double.NaN, "cm²", "longitudinal da torção, já tirada das barras na flexo-compressão"))) { Forces = w0.F },
            new MemberCheck("LIGACAO_LAMINAS", "Cisalhamento vertical na ligação das lâminas", Norm with { Item = "17.4.2.2 e 18.3.7" }, jointAt.Combination, jointAt.F.X, jointAt.U,
                Step("LIGACAO_LAMINAS", "Fluxo de cisalhamento entre as lâminas", "vSd ≤ vRd2", jointAt.U,
                    Sym("vSd", jointAt.Flow, "kN/m", "V·S/I na face da alma"), Sym("vRd2", jointAt.Resistance, "kN/m", "resistência das bielas, a 45°"),
                    Sym("Ash/s", stitch * 1e4, "cm²/m", "barra horizontal que atravessa a ligação, em cada face"))) { Forces = jointAt.F },
        ], leg, step, asl, eccentric);
    }

    /// <summary>
    /// Barras do pilar em L, T ou U como vão para a lista de ferros e o Revit: verticais (N1) do pé ao topo, com o traspasse para o
    /// lance de cima; um estribo fechado por lâmina (N2 na alma, N3 nas mesas), com o segundo apoiado no primeiro; e os
    /// grampos de 18.2.4 através da espessura (N4); e as esperas próprias do lance de cima de outra seção (N5). Null quando o pilar não passa na verificação das barras.
    /// </summary>
    private static MemberRebars? CoreRebars(StructuralModel model, Member m, CoreShape core, IDesignForces forces)
    {
        if (CoreCageOf(model, m, core, forces) is not var (cage, cover))
            return null;
        var (offStart, offEnd) = AxisOffsets(m);
        var (bottom, top) = m.StartPoint.Z <= m.EndPoint.Z ? (m.StartPoint + offStart, m.EndPoint + offEnd) : (m.EndPoint + offEnd, m.StartPoint + offStart);
        var axes = m.LocalAxes();
        var (ex, ey, ez) = ((top - bottom).Normalized(), new Vector3(axes[1, 0], axes[1, 1], axes[1, 2]), new Vector3(axes[2, 0], axes[2, 1], axes[2, 2]));
        Vector3 At(Vector3 origin, (double Y, double Z) p) => origin + ey * p.Y + ez * p.Z;
        var (phi, t, s) = (cage.Diameter, cage.Stirrups.Diameter, cage.Stirrups.Spacing);
        var up = Above(model, m);
        // Lance de cima de outra seção ou com outras barras: cada barra segue até a dele que emenda com ela, e as que faltam saem como espera (N5).
        var joint = JointBars(model, m, forces);
        var lap = joint is null && up is not null && up.Section.Name == m.Section.Name && CoreOf(up) is { } same ? CoreLap(model, up, same, forces, phi) : 0;
        var list = new List<RebarPlacement>();
        // Último lance sob vigas: a mesma conta de ANCORAGEM_TOPO_PILAR, com as barras cheias.
        var head = up is null && Fck(m.Material) is { } fckTop
            ? TopAnchor(model, m, core.LegRoom, core.LegRoom, cover, t, new AdoptedBars(cage.Bars.Count, phi), cage.Area, new ConcreteDesignParameters(fckTop), cage.Bars)?.Top : null;
        foreach (var (b, i) in cage.Bars.Select((b, i) => (b, i)))
        {
            var (from, to) = (At(bottom, (b.Y, b.Z)), At(top, (b.Y, b.Z)));
            // A emenda encosta na barra de cima dentro da cortina, com o desvio a 1:6.
            var shift = (ey * b.SideY + ez * b.SideZ) * phi;
            list.Add(new("N1", RebarKind.Longitudinal, phi, lap > 0 ? [from, to - ex * (6 * phi), to + shift, to + shift + ex * lap]
                : joint is { } next ? next.Bar(i, from, to, ex) : head is { } ta ? LastStoreyBar(ta, from, to, ey * b.SideY + ez * b.SideZ, ex, cover, phi) : [from, to], 0, 0, head?.Bend ?? BeamDetailing.MandrelDiameter(phi)));
        }

        list.AddRange((joint?.Starters ?? []).Select(x => new RebarPlacement("N5", RebarKind.Longitudinal, x.Phi, x.Points, 0, 0, BeamDetailing.MandrelDiameter(x.Phi))));

        var e = cover + t / 2;
        var count = ColumnDetailing.StirrupCount(m.Length, s);
        var first = bottom + ex * ((m.Length - (count - 1) * s) / 2);
        var (hook, pin) = (Math.Max(5 * t, 0.05), BeamDetailing.StirrupMandrel(t));
        var inset = CoreInset(cover, phi, cage.Stirrups);
        var foot = CoreFootLap(model, m, core, forces, phi);
        foreach (var w in core.Walls)
        {
            // As mesas ficam um φt acima da alma: os estribos se cruzam no canto.
            var origin = first + ex * (w.Flange ? t : 0);
            var hoop = new RebarPlacement(w.Flange ? "N3" : "N2", RebarKind.Stirrup, t,
                [At(origin, w.At(e, e)), At(origin, w.At(w.Length - e, e)), At(origin, w.At(w.Length - e, w.Thickness - e)), At(origin, w.At(e, w.Thickness - e))], 135, hook, pin, count, s, ex);
            list.Add(hoop);
            // 9.5.2.4: na emenda do pé, estribos entre os do lance até 4φ além dela, a 15 cm no máximo e com metade da força de uma barra por terço.
            if (foot > 0)
            {
                var need = (int)Math.Ceiling(LapHoops(phi, t) - 1e-6);
                var k = Enumerable.Range(1, 9).FirstOrDefault(k => s / (k + 1) <= 0.15 && Math.Floor(foot / 3 / (s / (k + 1))) >= need, 9);
                for (var j = 1; j <= k; j++)
                    list.Add(hoop with { Points = [.. hoop.Points.Select(p => p + ex * (j * s / (k + 1)))], Count = Math.Clamp((int)Math.Ceiling((foot + 4 * phi) / s), 1, count - 1) });
            }

            // Grampo que alcança a barra mais distante ainda sem proteção: cada um segura as que estão a até 20φt dele.
            var held = e;
            foreach (var (x, i) in core.Lines(w, inset, cage.Spacing) is var lines ? lines.Select((x, i) => (x, i)) : [])
            {
                if (x - held <= 20 * t || w.Length - e - x <= 20 * t)
                    continue;
                held = lines.Where(q => q <= x + 20 * t).Max();
                list.Add(new("N4", RebarKind.Tie, t, [At(origin, w.At(held, e)), At(origin, w.At(held, w.Thickness - e))], 135, hook, pin, count, s, ex));
            }
        }

        return new MemberRebars(m.Id, cover, list);
    }

    /// <summary>Barras e estribos do pilar em L, T ou U usados na verificação (os gravados ou os automáticos); nulo em outra seção ou sem barras que atendam.</summary>
    public static (AdoptedBars Bars, AdoptedStirrups Stirrups)? CompositeBars(StructuralModel model, int member, IDesignForces forces) =>
        CoreOf(model.GetMember(member)) is { } core && CoreCageOf(model, model.GetMember(member), core, forces) is var (cage, _)
            ? (new(cage.Bars.Count, cage.Diameter), cage.Stirrups) : null;

    // As barras que a verificação usou, da trilha dela, e o cobrimento; nulo quando as automáticas não passam.
    private static (CoreCage Cage, double Cover)? CoreCageOf(StructuralModel model, Member m, CoreShape core, IDesignForces forces)
    {
        if (CheckMember(model, m, forces, [.. forces.Combinations.Where(c => c.Ultimate).Select(c => c.Name)], joints: false).Checks.FirstOrDefault(c => c.Id == "PILAR_COMPOSTO") is not { } check
            || check.Utilization > 1 && model.Reinforcements.All(r => r.Member != m.Id || r.Longitudinal is null))
            return null;
        double Of(string name) => check.Trail.Symbols.First(x => x.Name == name).Value;
        var cover = ConcreteCriteria.For(model, m).NominalCover(ConcreteKind.Reinforced, CoverElement.BeamOrColumn);
        var (phi, spacing, hoops) = (Of("φ,adot") / 1000, Of("s"), new AdoptedStirrups(Of("φt") / 1000, Of("st"), 2));
        return (new(phi, spacing, hoops, core.Bars(CoreInset(cover, phi, hoops), spacing)), cover);
    }

    /// <summary>Traspasse no pé do lance <paramref name="up"/> (9.5.2.2 e 9.5.2.3), com as barras cheias na compressão e a tensão da combinação que mais as traciona.</summary>
    private static double CoreLap(StructuralModel model, Member up, CoreShape core, IDesignForces forces, double diameter)
    {
        if (CoreCageOf(model, up, core, forces) is not var (cage, _) || Fck(up.Material) is not { } fck)
            return 0;
        var (concrete, phi) = (new ConcreteDesignParameters(fck), Math.Max(diameter, cage.Diameter));
        var section = RectangularColumnSection.Composite(core.Parts, [.. cage.Bars.Select(b => new ReinforcingBar(b.Y, b.Z, cage.One))], concrete);
        var gammaN = ColumnSecondOrder.GammaN(core.Thinnest);
        var pulled = section.SteelTension(forces.Combinations.Where(c => c.Ultimate).Select(c => forces.Stations(up.Id, c.Name)).Where(s => s.Count > 0)
            .Select(s => up.Start.Z <= up.End.Z ? s[0] : s[^1]).Select(f => (-gammaN * f.N, gammaN * f.My, gammaN * f.Mz)));
        var least = Laps.Compression(phi, concrete, 1, 1);
        return pulled > 0 ? Math.Max(least, Laps.Tension(phi, concrete, 100, pulled, 1)) : least;
    }

    // Emenda no pé: as barras do lance de baixo de mesma seção ou as esperas da fundação; zero onde a barra não emenda.
    private static double CoreFootLap(StructuralModel model, Member m, CoreShape core, IDesignForces forces, double diameter)
    {
        var foot = m.Start.Z <= m.End.Z ? m.Start : m.End;
        var below = model.Members.FirstOrDefault(o => o.Id != m.Id && (o.Start.Id == foot.Id || o.End.Id == foot.Id) && IsConcrete(o.Material)
            && model.EffectiveDesign(o).Role == MemberRole.Column && Above(model, o)?.Id == m.Id);
        return below is not null ? below.Section.Name == m.Section.Name ? CoreLap(model, m, core, forces, diameter) : SplicesOf(model, below, m, forces)?.Lap ?? 0
            : model.Foundations.Any(f => f.Columns.Any(c => c.Node == foot.Id)) || model.Supports.Any(s => s.Node.Id == foot.Id) ? CoreLap(model, m, core, forces, diameter) : 0;
    }

    /// <summary>
    /// Concreto do pilar em L, T ou U no eixo da viga que chega ao nó, a partir do nó e no sentido da viga: da face de perto do vão (Near) à
    /// de trás (Far), só o trecho cheio mais perto do vão. (0, 0) quando o eixo da viga não cruza lâmina nenhuma. Nulo nas outras seções.
    /// </summary>
    private static (double Near, double Far)? CoreFaces(Member column, Member beam, Node node)
    {
        if (CoreOf(column) is not { } core)
            return null;
        var into = (node == beam.Start ? beam.EndPoint - beam.StartPoint : beam.StartPoint - beam.EndPoint).Normalized();
        var axes = column.LocalAxes();
        var ((cs, ce), (bs, be)) = (AxisOffsets(column), AxisOffsets(beam));
        var from = (node == beam.Start ? bs : be) - (column.Start == node ? cs : ce);
        (double Y, double Z) In(Vector3 v) => (axes[1, 0] * v.X + axes[1, 1] * v.Y + axes[1, 2] * v.Z, axes[2, 0] * v.X + axes[2, 1] * v.Y + axes[2, 2] * v.Z);
        var (p, d) = (In(from), In(into));
        var hits = new List<(double From, double To)>();
        foreach (var w in core.Walls)
        {
            var (lo, hi) = (double.NegativeInfinity, double.PositiveInfinity);
            foreach (var (at, dir, a, b) in new[] { (p.Y, d.Y, w.Y0, w.Y1), (p.Z, d.Z, w.Z0, w.Z1) })
                if (Math.Abs(dir) > 1e-9)
                    (lo, hi) = (Math.Max(lo, Math.Min((a - at) / dir, (b - at) / dir)), Math.Min(hi, Math.Max((a - at) / dir, (b - at) / dir)));
                else if (at <= a || at >= b)
                    hi = double.NegativeInfinity;
            if (hi > lo)
                hits.Add((lo, hi));
        }

        if (hits.Count == 0)
            return (0, 0);
        var (far, near) = hits.MaxBy(h => h.To);
        while (hits.Where(h => h.To >= far - 1e-6 && h.From < far - 1e-6).ToList() is { Count: > 0 } more)
            far = more.Min(h => h.From);
        return (near, far);
    }
}
