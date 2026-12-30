using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Beams;
using Reacao.Codes.Concrete.Columns;
using Reacao.Codes.Concrete.Detailing;
using Reacao.Codes.Concrete.Slabs;
using Reacao.Codes.Concrete.Tanks;
using Reacao.Core.Model;
using Reacao.Core.Preprocessing;

namespace Reacao.Editor.Results;

/// <summary>
/// Parede de concreto do modelo (NBR 6118:2023): armadura vertical e horizontal de cada face (m²/m), com flexão, tração no plano e
/// fissura, mais a compressão com 2ª ordem, a cortante sem estribos e a biela da cortante no plano. A face "frente" é a do lado da
/// normal da parede; os nomes dela e do verso (+X, −Y…) dizem para que lado do projeto cada uma olha.
/// </summary>
public sealed record WallRow(int Plate, string Name, double Thickness, string Front, string Back, string? Error)
{
    public double VerticalFront { get; init; }
    public double VerticalBack { get; init; }
    public double HorizontalFront { get; init; }
    public double HorizontalBack { get; init; }

    /// <summary>Barras que cobrem cada área, na ordem das áreas; nula a que nenhuma bitola até h/8 cobre.</summary>
    public IReadOnlyList<SlabLayer?> Layers { get; init; } = [];

    /// <summary>Cobrimento nominal usado (m), na barra de fora.</summary>
    public double Cover { get; init; }

    /// <summary>Maior momento de cálculo (kN·m/m) que traciona cada face, na vertical e na horizontal.</summary>
    public (double VerticalFront, double VerticalBack, double HorizontalFront, double HorizontalBack) Md { get; init; }

    /// <summary>Maior compressão e maior tração verticais de cálculo, kN/m.</summary>
    public double Compression { get; init; }
    public double Tension { get; init; }

    /// <summary>Maior esbeltez entre os trechos de altura (15.8.2), com ℓe entre os níveis travados ou 2ℓ no topo livre.</summary>
    public double Lambda { get; init; }

    /// <summary>γn da parede comprimida com menos de 19 cm (13.2.3), só na verificação da compressão; 1 nas outras.</summary>
    public double GammaN { get; init; } = 1;

    public double Wk { get; init; }
    public double WkLimit { get; init; }

    /// <summary>Flecha total para fora do plano na quase permanente (17.3.2.1) e o limite no mesmo ponto (Tabela 13.3), m: o ponto que mais usa o limite.</summary>
    public double Deflection { get; init; }
    public double DeflectionLimit { get; init; }

    /// <summary>VSd/VRd1 (19.4.1) da cortante fora do plano.</summary>
    public double ShearUtilization { get; init; }
    public string ShearCombination { get; init; } = "";

    /// <summary>Compressão na biela a 45° da cortante no plano sobre 0,6·αv2·fcd (17.4.2.2).</summary>
    public double StrutUtilization { get; init; }

    /// <summary>O que não atende ou não foi verificado; nulo quando a parede atende.</summary>
    public string? Issue => Error ?? (ShearUtilization > 1 + 1e-9 ? $"Não atende: cortante sem estribos VSd/VRd1 = {Pt(ShearUtilization)} em {ShearCombination} (19.4.1); aumente a espessura."
        : StrutUtilization > 1 + 1e-9 ? $"Não atende: biela da cortante no plano em {Pt(StrutUtilization)} do limite (17.4.2.2); aumente a espessura."
        : Deflection > DeflectionLimit + 1e-9 ? $"Não atende: flecha de {(Deflection * 1000).ToString("0.0", PtBr)} mm, com fissuração e fluência, passa de {(DeflectionLimit * 1000).ToString("0.0", PtBr)} mm (Tabela 13.3); aumente a espessura."
        : Layers.Any(l => l is null) ? "Não atende: nenhuma bitola até h/8 cobre a armadura; aumente a espessura." : null);

    public bool Ok => Issue is null;

    /// <summary>As barras em texto: "vertical −Y φ 8 c/ 15; …", igual na tela, no memorial e no assistente.</summary>
    public string BarText => Layers.Count < 4 ? "" : string.Join("; ", new[] { $"vertical {Front}", $"vertical {Back}", $"horizontal {Front}", $"horizontal {Back}" }
        .Zip(Layers, (n, l) => l is null ? $"{n} —" : $"{n} φ {(l.Diameter * 1000).ToString("0.#", PtBr)} c/ {(l.Spacing * 100).ToString("0.#", PtBr)}"));

    private static readonly System.Globalization.CultureInfo PtBr = System.Globalization.CultureInfo.GetCultureInfo("pt-BR");
    private static string Pt(double v) => double.IsFinite(v) ? v.ToString("0.00", PtBr) : "∞";
}

public static partial class SlabChecks
{
    /// <summary>
    /// Paredes de concreto do modelo com cascas no cálculo. As barras vão para a lista de ferros
    /// (<see cref="ConcreteMemberDesigner.WallSchedule"/>), não para as folhas.
    /// </summary>
    public static IReadOnlyList<WallRow> Walls(StructuralModel document, ResultSet set) =>
        [.. document.Plates.Where(IsConcreteWall).OrderBy(p => p.Id).Select(p => WallOf(document, set, p))];

    /// <summary>Barras e cobrimento das paredes, para o quantitativo.</summary>
    public static IReadOnlyDictionary<int, (IReadOnlyList<SlabLayer?> Layers, double Cover)> WallLayers(IEnumerable<WallRow> walls) =>
        walls.Where(w => w.Error is null).ToDictionary(w => w.Plate, w => (w.Layers, w.Cover));

    public static bool IsConcreteWall(Plate plate) => plate.Kind == PlateKind.Wall && ConcreteMemberDesigner.IsConcrete(plate.Material);

    // Lado do projeto para onde a normal olha: +X, −Y ou, na parede em diagonal, os dois.
    private static string Side(Vector3 n) =>
        (Math.Abs(n.X) > 0.3 ? n.X > 0 ? "+X" : "−X" : "") + (Math.Abs(n.Y) > 0.3 ? n.Y > 0 ? "+Y" : "−Y" : "");

    private static WallRow WallOf(StructuralModel document, ResultSet set, Plate plate)
    {
        var normal = PlaneGeometry.Normal(plate.Outline);
        var row = new WallRow(plate.Id, plate.Name ?? "", plate.Thickness, Side(normal), Side(normal * -1), null);
        if (Fck(plate.Material) is not { } fck || fck < 20 || fck > 90)
            return row with { Error = $"O nome do concreto \"{plate.Material.Name}\" não diz a classe (C20 a C90)." };
        if (set.Plumb is null)
            return row with { Error = "Sem resultados." };
        var first = (long)plate.Id * AnalysisModel.PlateShellBlock;
        var shells = set.Plumb.Shells.Where(s => s.Id > first && s.Id <= first + AnalysisModel.PlateShellBlock).ToList();
        if (shells.Count == 0)
            return row with { Error = "A parede não tem cascas no cálculo (malha renumerada)." };
        var designed = new ResultDesignForces(set);
        var ultimate = set.States.Where(s => s.State is not null && designed.Combinations.Any(c => c.Ultimate && c.Name == s.Name)).Select(s => (s.Name, State: s.State!)).ToList();
        if (ultimate.Count == 0)
            return row with { Error = "Não há combinações últimas nos resultados." };
        var frequent = ServiceStates(document, set, CombinationKind.ServiceFrequent);
        var quasi = ServiceStates(document, set, CombinationKind.ServiceQuasiPermanent);
        if (frequent.Count == 0 || quasi.Count == 0)
            return row with { Error = MissingService };

        var criteria = ConcreteCriteria.ForWalls(document);
        var soil = document.LoadCases.SelectMany(c => c.PlatePressures).Any(p => p.Plate == plate.Id && p.Gradient is not null);
        var cover = criteria.NominalCover(ConcreteKind.Reinforced, soil ? CoverElement.SoilContact : CoverElement.BeamOrColumn);
        var concrete = new ConcreteDesignParameters(fck);
        try
        {
            // A altura útil depende da bitola que a área pede: repete com a escolhida enquanto ela passar da suposta.
            var bar = Bar;
            while (true)
            {
                var r = Design(bar);
                var chosen = r.Layers.Select(l => l?.Diameter ?? 0).DefaultIfEmpty(0).Max();
                if (chosen <= bar + 1e-9)
                    return r;
                bar = chosen;
            }
        }
        catch (ArgumentException)
        {
            return row with { Error = "Não atende: a espessura não comporta a flexão, a compressão ou o limite de fissura nem com mais aço. Aumente a espessura." };
        }
        catch (Exception e) when (e is KeyNotFoundException or NotSupportedException)
        {
            return row with { Error = "Sem os esforços das cascas em alguma combinação: parede não verificada." };
        }

        WallRow Design(double bar)
        {
            var h = plate.Thickness;
            // Barras horizontais por fora das verticais, como em pilar-parede: a vertical fica com a menor altura útil.
            var (dh, dv) = (h - cover - bar / 2, h - cover - 1.5 * bar);
            if (dv <= h / 2)
                return row with { Error = "Parede fina demais para o cobrimento e duas camadas de barras em cada face." };
            var up = new Vector3(0, 0, 1);
            var x = Vector3.Cross(up, normal).Normalized();
            var inside = new Dictionary<int, Vector3?>();
            var toFace = ToSupportFace(document, set.Plumb!, plate, shells, inside);
            var levels = HeldLevels(set.Plumb!, plate, shells, normal);
            var (z0, z1) = (plate.Outline.Min(p => p.Z), plate.Outline.Max(p => p.Z));
            var minimum = SlabMinimumSteel.PerMeter(SlabSteelPosition.Negative, h, dv, concrete);
            var limit = criteria.CrackWidthLimit;

            // Áreas e momentos na ordem vertical frente, vertical verso, horizontal frente, horizontal verso.
            var (steel, md, wk) = (Enumerable.Repeat(minimum, 4).ToArray(), new double[4], 0.0);
            var own = new Dictionary<int, double[]>();
            var cases = new List<(double N, double M)>(); // compressão e momento total; M > 0 traciona o verso
            var (compression, tension, lambda, strut) = (0.0, 0.0, 0.0, 0.0);
            var all = ultimate.SelectMany(st => shells.Select(sh => (Key: (Combination: st.Name, Shell: sh.Id), F: st.State.Shell(sh.Id)))).ToDictionary(t => t.Key, t => t.F);
            foreach (var sh in shells)
            {
                var steps = toFace.GetValueOrDefault(sh.Id);
                var (le, shape) = Buckling(levels, z0, z1, sh.LocalAxes().Center.Z);
                lambda = Math.Max(lambda, le * Math.Sqrt(12) / h);
                // Envoltória da casca: momento que traciona cada face e tração no plano com a parcela da cortante (N + |Nxy|).
                (double[] M, double[] N) Envelope(IEnumerable<Reacao.Solver.ShellForces> forces, Action<Reacao.Solver.ShellForces, SlabDesignMoments>? each)
                {
                    var (m, n) = (new double[4], new double[2]);
                    foreach (var f in forces)
                        foreach (var g in AtFaces(f, sh, steps, x))
                        {
                            var w = WoodArmer.Moments(g.Mx, g.My, g.Mxy);
                            (m[0], m[1]) = (Math.Max(m[0], -w.TopY), Math.Max(m[1], w.BottomY));
                            (m[2], m[3]) = (Math.Max(m[2], -w.TopX), Math.Max(m[3], w.BottomX));
                            (n[0], n[1]) = (Math.Max(n[0], g.Ny + Math.Abs(g.Nxy)), Math.Max(n[1], g.Nx + Math.Abs(g.Nxy)));
                            each?.Invoke(g, w);
                        }

                    return (m, n);
                }

                var u = Envelope(ultimate.Select(st => all[(st.Name, sh.Id)]), (g, w) =>
                {
                    strut = Math.Max(strut, 2 * Math.Abs(g.Nxy) / h / (0.6 * (1 - fck / 250.0) * concrete.Fcd));
                    tension = Math.Max(tension, g.Ny);
                    var nd = -g.Ny;
                    if (nd <= 1e-3)
                        return;
                    compression = Math.Max(compression, nd);
                    // Pilar-padrão com curvatura aproximada (15.8.3.3.2), com o momento mínimo (11.3.3.4.3); a parcela de 2ª ordem
                    // segue a deformada (meia onda entre travamentos, um quarto com o topo livre).
                    var nu = nd / (h * concrete.Fcd);
                    var second = le * Math.Sqrt(12) / h > 35 ? nd * le * le / 10 * Math.Min(0.005 / (h * (nu + 0.5)), 0.005 / h) * shape
                        * ColumnSecondOrder.GammaN1(le * Math.Sqrt(12) / h) : 0;
                    var least = nd * (0.015 + 0.03 * h);
                    cases.Add((nd, Math.Max(w.BottomY, least) + second));
                    cases.Add((nd, -Math.Max(-w.TopY, least) - second));
                });
                var s = Envelope(frequent.Select(f => f.State.Shell(sh.Id)), null);
                own[sh.Id] = new double[4];
                for (var i = 0; i < 4; i++)
                {
                    var d = i < 2 ? dv : dh;
                    var (area, width) = WaterTankWall.Face(s.M[i], s.N[i / 2], u.M[i], u.N[i / 2], h, d, bar, concrete, limit);
                    (own[sh.Id][i], md[i], wk) = (Math.Max(area, minimum), Math.Max(md[i], u.M[i]), Math.Max(wk, width));
                    steel[i] = Math.Max(steel[i], own[sh.Id][i]);
                }
            }

            var loaded = compression > 0.10 * h * concrete.Fcd;
            // Os processos aproximados valem até λ = 90 (15.8.3.3). Abaixo de 0,10·fcd·Ac, onde 15.8.1 nem limita a esbeltez, a parede segue
            // com a curvatura-limite, que é a maior que a seção dá, e com o γn1 de λ > 140.
            if (loaded && lambda > 90)
                return row with { Error = $"Não verificada: λ = {lambda:0} passa de 90 com compressão acima de 0,10·fcd·Ac (15.8.3.3). Aumente a espessura ou trave a parede num nível intermediário." };
            if (loaded)
            {
                // Parede comprimida: mínimas de pilar na vertical (17.3.5.3.1) e 25 % dela na horizontal (18.5), por face.
                var least = Math.Max(0.004 * h, 0.15 * compression / Nbr6118.Fyd(500_000)) / 2;
                (steel[0], steel[1]) = (Math.Max(steel[0], least), Math.Max(steel[1], least));
            }

            // Pilar-parede com menos de 19 cm (13.2.3): γn nos esforços até 14 cm, e abaixo disso não pode.
            if (loaded && h < 0.14 - 1e-9)
                return row with { Error = "Não atende: parede com compressão acima de 0,10·fcd·Ac pede ao menos 14 cm (13.2.3). Aumente a espessura." };
            var gammaN = loaded ? ColumnSecondOrder.GammaN(h) : 1;
            var worst = Hull([.. cases.Select(c => (gammaN * c.N, gammaN * c.M))]);
            for (var i = 0; !Resists(worst); i++)
            {
                if (i == 100 || steel[0] + steel[1] > 0.04 * h)
                    throw new ArgumentException("A compressão pede mais de 4 % de armadura.");
                (steel[0], steel[1]) = (steel[0] * 1.05, steel[1] * 1.05);
            }

            if (loaded)
                (steel[2], steel[3]) = (Math.Max(steel[2], 0.25 * steel[0]), Math.Max(steel[3], 0.25 * steel[1]));

            // Cortante fora do plano (19.4.1) pelo equilíbrio dos momentos, como na laje; a tração da parede reduz VRd1.
            var (shearU, shearCombination) = (0.0, "");
            var q = EquilibriumShear(shells, [.. ultimate.Select(st => st.Name)], all);
            foreach (var sh in shells.Where(sh => !inside.ContainsKey(sh.Id)))
            {
                var a = own[sh.Id];
                foreach (var (name, _) in ultimate)
                {
                    var (qx, qy) = q[(name, sh.Id)];
                    var g = Along(all[(name, sh.Id)] with { Qx = qx, Qy = qy }, sh, x);
                    double Use(double v, double n, double d, double area) =>
                        SlabShear.VRd1(1, d, area, concrete, -n / h) is var r && r > 0 ? Math.Abs(v) / r : double.PositiveInfinity;
                    var use = Math.Max(Use(g.Qx, g.Nx, dh, Math.Max(a[2], a[3])), Use(g.Qy, g.Ny, dv, Math.Max(a[0], a[1])));
                    if (use > shearU)
                        (shearU, shearCombination) = (use, name);
                }
            }

            var (vf, vb, hf, hb) = ConcreteMemberDesigner.SlabLayers(document, plate.Id, (steel[0], steel[1], steel[2], steel[3]));
            var (deflection, allowed) = vf is null || vb is null || hf is null || hb is null ? (0, 0) : WallDeflection(vf, vb, hf, hb);
            return row with
            {
                Deflection = deflection, DeflectionLimit = allowed,
                VerticalFront = steel[0], VerticalBack = steel[1], HorizontalFront = steel[2], HorizontalBack = steel[3],
                Layers = [vf, vb, hf, hb], Cover = cover, Md = (md[0], md[1], md[2], md[3]), Compression = compression, Tension = tension, Lambda = lambda, GammaN = gammaN,
                Wk = wk, WkLimit = limit, ShearUtilization = shearU, ShearCombination = shearCombination, StrutUtilization = strut,
            };

            // Flecha elástica dos nós contra os níveis travados (o prédio que anda leva a parede junto), vezes a fissuração trecho a
            // trecho e a fluência, como na laje. A normal da parede não entra na rigidez.
            (double Deflection, double Limit) WallDeflection(SlabLayer vf, SlabLayer vb, SlabLayer hf, SlabLayer hb)
            {
                var ecs = plate.Material.ElasticModulus;
                double Stiffness(double moment, bool horizontal)
                {
                    var (layer, outer) = (horizontal ? moment > 0 ? hb : hf : moment > 0 ? vb : vf, moment > 0 ? hb : hf);
                    var st = BeamDeflection.Stiffness(1, h, h - cover - layer.Diameter / 2 - (horizontal ? 0 : outer.Diameter), layer.AreaPerMeter, moment, concrete, ecs, cracking: criteria.SlabCrackingMoment);
                    return st.EI / (ecs * st.Ic);
                }

                var nodes = shells.SelectMany(sh => sh.Nodes).DistinctBy(n => n.Id).ToList();
                double Along0(Node n) => n.X * x.X + n.Y * x.Y;
                var lines = HeldLines(set.Plumb!, shells, normal, Along0);
                var (x0, x1) = (nodes.Min(Along0), nodes.Max(Along0));
                // O nó de cada nível travado mais perto da vertical de cada nó.
                var held = levels.ToDictionary(l => l, l => nodes.Where(n => Math.Abs(n.Z - l) < 2e-3).ToList());
                var points = nodes.Select(n =>
                {
                    double? below = levels.Where(l => l <= n.Z + 2e-3).Select(l => (double?)l).LastOrDefault(), above = levels.Where(l => l > n.Z + 2e-3).Select(l => (double?)l).FirstOrDefault();
                    Node? At(double? level) => level is { } l ? held[l].MinBy(k => Math.Abs(Along0(k) - Along0(n))) : null;
                    var up = Buckling(levels, z0, z1, n.Z).Length;
                    var span = lines.Count == 0 ? up : Math.Min(up, Buckling(lines, x0, x1, Along0(n)).Length);
                    return (Node: n, Below: At(below), Above: At(above), Share: below is { } a && above is { } b ? (n.Z - a) / (b - a) : above is null ? 0 : 1, Limit: span / criteria.SlabDeflection);
                }).Where(p => p.Limit > 1e-6).ToList(); // os nós travados não têm vão
                var worst = (Deflection: 0.0, Limit: points.Select(p => p.Limit).DefaultIfEmpty(h).Min());
                foreach (var (_, state) in quasi)
                {
                    var patches = shells.Select(sh => (sh, F: Along(state.Shell(sh.Id), sh, x))).Select(f => new SlabPatch(f.sh.Area, f.F.Mx, f.F.My, f.F.Mxy / Math.Sqrt(plate.TwistFactor)));
                    var factor = Math.Min(plate.StiffnessFactor, 1) * SlabCracking.Factor(patches, Stiffness, shells[0].PoissonRatio) * (1 + criteria.Creep);
                    double Out(Node? n) => n is null ? 0 : state.Displacement(n.Id) is var u ? u.Ux * normal.X + u.Uy * normal.Y : 0;
                    foreach (var p in points)
                    {
                        var w = Math.Abs(Out(p.Node) - (1 - p.Share) * Out(p.Below) - p.Share * Out(p.Above)) * factor;
                        if (w / p.Limit > worst.Deflection / worst.Limit)
                            worst = (w, p.Limit);
                    }
                }

                return worst;
            }

            bool Resists(IReadOnlyList<(double N, double M)> points)
            {
                if (points.Count == 0)
                    return true;
                var section = new RectangularColumnSection(1, h, [new(0, dv - h / 2, steel[0]), new(0, h / 2 - dv, steel[1])], concrete);
                return points.All(p => section.Below(p.N, p.M, 0, 1) || section.Utilization(p.N, p.M, 0) <= 1);
            }
        }
    }

    // Dos pontos (N, M), os que podem governar: em cada faixa de N, a menor e a maior compressão com o maior momento de cada sinal.
    private static List<(double N, double M)> Hull(IReadOnlyList<(double N, double M)> points)
    {
        if (points.Count == 0)
            return [];
        var step = Math.Max(points.Max(p => p.N) / 20, 1e-9);
        return [.. points.GroupBy(p => (Math.Floor(p.N / step), p.M > 0)).SelectMany(g =>
        {
            var m = g.MaxBy(p => Math.Abs(p.M)).M;
            return new[] { (g.Min(p => p.N), m), (g.Max(p => p.N), m) };
        })];
    }

    // Cotas em que a parede não anda para o lado: metade ou mais dos nós dela na cota está numa laje ou num apoio que trava a normal.
    private static List<double> HeldLevels(StructuralModel analysis, Plate plate, List<ShellElement> shells, Vector3 normal)
    {
        var mine = shells.Select(s => s.Id).ToHashSet();
        var floors = analysis.Shells.Where(s => !mine.Contains(s.Id) && Math.Abs(s.LocalAxes().Z.Z) > 0.5).SelectMany(s => s.Nodes).Select(n => n.Id).ToHashSet();
        var fixedNodes = analysis.Supports.Where(s => (Math.Abs(normal.X) < 0.1 || s.Fixes[0]) && (Math.Abs(normal.Y) < 0.1 || s.Fixes[1])).Select(s => s.Node.Id).ToHashSet();
        return [.. shells.SelectMany(s => s.Nodes).DistinctBy(n => n.Id).GroupBy(n => Math.Round(n.Z, 3))
            .Where(g => 2 * g.Count(n => floors.Contains(n.Id) || fixedNodes.Contains(n.Id)) >= g.Count()).Select(g => g.Key).Order()];
    }

    // Verticais em que outra parede, em ângulo com esta, segura metade ou mais dos nós: dão o vão horizontal da flecha.
    private static List<double> HeldLines(StructuralModel analysis, List<ShellElement> shells, Vector3 normal, Func<Node, double> along)
    {
        var mine = shells.Select(s => s.Id).ToHashSet();
        var others = analysis.Shells.Where(s => !mine.Contains(s.Id) && s.LocalAxes().Z is var z && Math.Abs(z.Z) < 0.5 && Math.Abs(Vector3.Dot(z, normal)) < 0.7).SelectMany(s => s.Nodes).Select(n => n.Id).ToHashSet();
        return [.. shells.SelectMany(s => s.Nodes).DistinctBy(n => n.Id).GroupBy(n => Math.Round(along(n), 3))
            .Where(g => g.Count() > 1 && 2 * g.Count(n => others.Contains(n.Id)) >= g.Count()).Select(g => g.Key).Order()];
    }

    // Comprimento de flambagem na cota z e quanto da 2ª ordem vale nela. shortcut: sem o alívio das paredes que travam as bordas
    // verticais (15.9.2), a favor da segurança; usar o βs da Tabela 15 se parede curta reprovar pela esbeltez.
    private static (double Length, double Shape) Buckling(List<double> levels, double z0, double z1, double z)
    {
        double? below = levels.Where(l => l <= z).Select(l => (double?)l).LastOrDefault(), above = levels.Where(l => l > z).Select(l => (double?)l).FirstOrDefault();
        if (below is { } a && above is { } b)
            return (b - a, Math.Sin(Math.PI * (z - a) / (b - a)));
        if ((below ?? above) is not { } held)
            return (2 * (z1 - z0), 1);
        var free = below is null ? held - z0 : z1 - held;
        return (2 * free, Math.Cos(Math.PI / 2 * Math.Abs(z - held) / free));
    }
}
