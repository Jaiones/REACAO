namespace Reacao.Interop.Ifc;

/// <summary>Pilar proposto pela planta de arquitetura (m): posição em planta, base no piso do pavimento e topo no de cima.</summary>
public sealed record IfcProposedColumn(string Storey, double X, double Y, double Bottom, double Top);

/// <summary>
/// Viga proposta sobre o eixo de uma parede (m), na cota do topo dos pilares do pavimento; <see cref="WallThickness"/> é a
/// espessura da parede embaixo, para a largura da viga caber nela.
/// </summary>
public sealed record IfcProposedBeam(string Storey, double X1, double Y1, double X2, double Y2, double Z, double WallThickness)
{
    public double Length => double.Hypot(X2 - X1, Y2 - Y1);

    /// <summary>Folga livre (m) entre o topo da porta ou janela mais alta embaixo e o topo da parede; infinito sem abertura.</summary>
    public double Clearance { get; init; } = double.PositiveInfinity;
}

/// <summary>Laje proposta num pano fechado por vigas (m): contorno em planta na cota das vigas, menor e maior vão.</summary>
public sealed record IfcProposedSlab(string Storey, IReadOnlyList<(double X, double Y)> Outline, double Z, double ShortSpan, double LongSpan);

/// <summary>
/// Lançamento inicial de pilares, vigas e lajes pelos eixos das paredes do IFC de arquitetura: pilar nas pontas, encontros e
/// cruzamentos dos eixos (e no meio, quando o vão passa de maxSpan), viga sobre cada eixo entre dois pilares, laje em cada
/// pano fechado por vigas. Pilares de um pavimento vão para a prumada dos de baixo quando estão perto; o que não tem pilar
/// embaixo vira aviso. É só geometria para uma proposta que o usuário aprova item a item: seção, material e apoio vêm de
/// quem chama, e nada é dimensionado aqui.
/// </summary>
public sealed record IfcStructureLayout(IReadOnlyList<IfcProposedColumn> Columns, IReadOnlyList<IfcProposedBeam> Beams,
    IReadOnlyList<IfcProposedSlab> Slabs, IReadOnlyList<string> Warnings)
{
    /// <summary>Paredes deixadas fora da estrutura (vedação): não levam pilar nem viga e ficam como carga.</summary>
    public IReadOnlyList<IfcPlanWall> Skipped { get; init; } = [];

    /// <summary>
    /// Pilares que ficaram em porta ou janela sem saída (canto, ponta de parede, vãos seguidos sem parede para o pilar), por
    /// pavimento: a proposta não decide por eles, e quem mostra a proposta os lista para o usuário mover, tirar ou aceitar.
    /// </summary>
    public IReadOnlyList<(string Storey, double X, double Y)> InOpenings { get; init; } = [];

    /// <summary>
    /// <see cref="InOpenings"/> em uma linha, por prumada (o mesmo ponto em pavimentos seguidos conta uma vez); nulo sem nenhum.
    /// </summary>
    public string? InOpeningsText()
    {
        if (InOpenings.Count == 0)
            return null;
        var order = InOpenings.Select(p => p.Storey).Distinct().ToList();
        var stacks = InOpenings.GroupBy(p => (X: Math.Round(p.X, 2), Y: Math.Round(p.Y, 2))).Select(g =>
        {
            var floors = g.Select(p => p.Storey).Distinct().OrderBy(order.IndexOf).ToList();
            var where = floors.Count == 1 ? $"no {floors[0]}" : $"do {floors[0]} ao {floors[^1]}";
            return $"({F(g.Key.X)}; {F(g.Key.Y)}) {where}";
        }).ToList();
        return $"{InOpenings.Count} pilar(es) em {stacks.Count} prumada(s) ficaram dentro ou rente a porta ou janela, sem lugar fora do vão na proposta "
            + $"(canto, ponta de parede ou vãos seguidos sem parede entre eles). Decida em cada um se move o pilar, tira ou aceita o vão menor: {string.Join("; ", stacks)}.";
    }

    /// <summary>Espessura (m) a partir da qual uma parede sem outra informação conta como estrutural; abaixo é vedação.</summary>
    public const double MinStructuralThickness = 0.14;

    /// <summary>
    /// Regra padrão de parede estrutural: a marcada LoadBearing entra; a externa entra a partir de
    /// <see cref="MinStructuralThickness"/> (a folha fina de fachada fica fora); a interna entra pela espessura, a menos que o
    /// arquivo marque LoadBearing em alguma parede interna; aí só entram as marcadas e as que não dizem nada e têm espessura.
    /// </summary>
    public static Func<IfcPlanWall, bool> Structural(IfcPlan plan)
    {
        var declared = plan.Walls.Any(w => w.IsExternal != true && w.LoadBearing == true);
        // parede de vidro (pelo tipo) não leva viga nem pilar, mesmo grossa
        return w => w.LoadBearing == true
            || (w.Thickness >= MinStructuralThickness - 1e-9 && (w.IsExternal == true || !declared || w.LoadBearing is null) && !IsGlass(w));
    }

    /// <summary>Distância (m) abaixo da qual dois pontos de pilar viram um só.</summary>
    private const double Merge = 0.05;

    /// <summary>
    /// Distância (m) do eixo do pilar ao batente da porta ou janela: meia largura do pilar maior que o pré-dimensionamento dá
    /// nas casas e prédios baixos de teste (35 cm no Duplex), com folga. Pilar a menos que isso do vão conta como dentro dele. Quem pré-dimensiona passa a meia largura real
    /// (parâmetro jambHalf de <see cref="Propose"/>).
    /// </summary>
    public const double DefaultJambHalf = 0.2;

    /// <summary>Comprimento (m) abaixo do qual uma viga some e as duas pontas viram uma.</summary>
    private const double MinBeam = 0.3;

    /// <summary>Nome de tipo de parede que é vidro (pano de vidro, vitrine, fachada-cortina), em português ou inglês.</summary>
    private static bool IsGlass(IfcPlanWall w) => w.TypeName is { } t && GlassType.IsMatch(t);

    private static readonly System.Text.RegularExpressions.Regex GlassType =
        new(@"vidro|glass|glaz|curtain|storefront|cortina|vitrine", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>Distância (m) abaixo da qual dois pilares do mesmo pavimento viram um só, mesmo sem viga entre eles.</summary>
    private const double ColumnGap = 1.5;

    /// <summary>Altura (m) abaixo da qual as paredes do último pavimento são mureta, não andar.</summary>
    private const double Parapet = 1.5;

    /// <summary>Comprimento (m) abaixo do qual um trecho de parede solto numa ponta não leva viga nem pilar.</summary>
    private const double MinStub = 1.0;

    /// <summary>Viga mais curta que isto entre dois pilares (m): os dois viram um só (o trecho sairia viga-parede, ℓ/h &lt; 2).</summary>
    private const double ShortSpan = 0.55;

    /// <summary>Menor vão (m) de um pano para virar laje; abaixo é fresta entre paredes.</summary>
    private const double MinSlabSpan = 0.6;

    /// <param name="plan">Planta lida por <see cref="IfcPlanCut.Read"/>.</param>
    /// <param name="maxSpan">Maior vão entre pilares sobre o mesmo eixo (m).</param>
    /// <param name="topHeight">Pé-direito do último pavimento quando as paredes dele não dizem a altura (m).</param>
    /// <param name="storeys">Pavimentos a lançar (nome); nulo = todos com paredes.</param>
    /// <param name="align">Distância (m) até a qual o pilar vai para a prumada do pilar de baixo.</param>
    /// <param name="maxSlabSpan">Menor vão de laje acima do qual a proposta avisa (m).</param>
    /// <param name="minColumnSpacing">
    /// Menor distância (m) entre dois pilares ligados por viga; abaixo, fica um só. Com ele positivo, o encontro em T também
    /// perde o pilar quando o vão permite (viga apoiada em viga); zero desliga esse desbaste.
    /// </param>
    /// <param name="spanFor">
    /// Maior vão de viga para a folga livre (m) entre o topo da porta ou janela mais alta embaixo e o topo da parede
    /// (infinito sem abertura); nulo = só <paramref name="maxSpan"/>. Com ele, a viga cabe sobre as aberturas (embutida)
    /// e o pilar a mais vai para o meio da parede, fora dos vãos.
    /// </param>
    /// <param name="structural">Quais paredes levam estrutura; nulo = <see cref="Structural"/>. As outras vão para <see cref="Skipped"/>.</param>
    /// <param name="jambHalf">
    /// Distância do eixo do pilar ao batente de porta ou janela (m) pelo pavimento e pelo lugar do pilar: a meia largura dele
    /// ao longo da parede; pilar mais perto do vão sai dele. Nulo = <see cref="DefaultJambHalf"/> em todos.
    /// </param>
    public static IfcStructureLayout Propose(IfcPlan plan, double maxSpan = 5.0, double topHeight = 3.0, IReadOnlyCollection<string>? storeys = null,
        double align = 0.3, double maxSlabSpan = 6.0, Func<double, double>? spanFor = null, double minColumnSpacing = 2.5,
        Func<IfcPlanWall, bool>? structural = null, Func<string, double, double, double>? jambHalf = null)
    {
        // fora da faixa (valor de pilar que não existe ou erro de quem chama) fica a de partida
        Func<string, double, double, double> half = jambHalf is null ? (_, _, _) => DefaultJambHalf
            : (st, x, y) => jambHalf(st, x, y) is var h && h is > 0.05 and <= 0.5 ? h : DefaultJambHalf;
        if (!(maxSpan > 0) || !(topHeight > 0) || !(align >= 0) || !(maxSlabSpan > 0))
            throw new ArgumentOutOfRangeException(nameof(maxSpan), "Vão máximo, pé-direito, alinhamento e vão de laje precisam ser positivos.");
        var keep = structural ?? Structural(plan);
        var used = plan.Walls.Where(keep).ToHashSet(ReferenceEqualityComparer.Instance);
        // Pano grande demais entre paredes estruturais: a parede de vedação mais comprida dentro dele volta a levar viga,
        // uma por pano a cada rodada, até os panos caberem (ou não haver mais parede dentro).
        for (var round = 0; ; round++)
        {
            var layout = Layout(plan, used, maxSpan, topHeight, storeys, align, maxSlabSpan, spanFor, minColumnSpacing, half);
            var added = round >= 30 ? [] : layout.Slabs.Where(f => f.ShortSpan > maxSlabSpan)
                .Select(f => plan.Walls.Where(w => !used.Contains(w) && !IsGlass(w) && w.Storey == f.Storey && Inside(((w.X1 + w.X2) / 2, (w.Y1 + w.Y2) / 2), f.Outline))
                    .MaxBy(w => w.Length))
                .OfType<IfcPlanWall>().Distinct().ToList();
            if (added.Count == 0)
                return Grid(plan, used, layout, maxSpan, topHeight, storeys, align, maxSlabSpan, spanFor, minColumnSpacing, half);
            used.UnionWith(added);
        }
    }

    /// <summary>
    /// Pano aberto (a estrutura não está nas paredes: divisória leve, pano de vidro) ou largo demais mesmo com as vedações:
    /// grade de vigas e pilares no pavimento, nas linhas dos pilares que já existem (em todos os pavimentos, para a prumada) e,
    /// onde elas ficam a mais de <paramref name="maxSpan"/>, em linhas igualmente espaçadas, só dentro da área dos cômodos
    /// (panos fechados por todas as paredes) que nenhuma laje proposta cobre.
    /// </summary>
    private static IfcStructureLayout Grid(IfcPlan plan, HashSet<object?> used, IfcStructureLayout layout, double maxSpan, double topHeight,
        IReadOnlyCollection<string>? storeys, double align, double maxSlabSpan, Func<double, double>? spanFor, double minColumnSpacing, Func<string, double, double, double> jambHalf)
    {
        var all = plan.Walls.Cast<object?>().ToHashSet(ReferenceEqualityComparer.Instance);
        var rooms = all.SetEquals(used) ? layout.Slabs : Layout(plan, all, maxSpan, topHeight, storeys, align, maxSlabSpan, spanFor, minColumnSpacing, jambHalf).Slabs;
        static double Area(IReadOnlyList<(double X, double Y)> o) =>
            Math.Abs(Enumerable.Range(0, o.Count).Sum(i => o[i].X * o[(i + 1) % o.Count].Y - o[(i + 1) % o.Count].X * o[i].Y)) / 2;
        var good = layout.Slabs.Where(f => f.ShortSpan <= maxSlabSpan).ToList();
        // só pavimento com pano aberto grande (100 m² e metade da área dos cômodos): cômodo solto fica como está
        var open = rooms.GroupBy(r => r.Storey).SelectMany(g =>
        {
            var lone = g.Where(r => !good.Any(f => f.Storey == r.Storey && Inside(Centroid(r.Outline), f.Outline))).ToList();
            var area = lone.Sum(r => Area(r.Outline));
            return area >= 100 && area >= 0.5 * g.Sum(r => Area(r.Outline)) ? lone : [];
        }).ToList();
        if (open.Count == 0)
            return layout;
        var boxes = open.Select(r => (r, X0: r.Outline.Min(q => q.X), X1: r.Outline.Max(q => q.X), Y0: r.Outline.Min(q => q.Y), Y1: r.Outline.Max(q => q.Y))).ToList();
        bool Open(string storey, (double X, double Y) p) =>
            boxes.Any(b => b.r.Storey == storey && p.X >= b.X0 && p.X <= b.X1 && p.Y >= b.Y0 && p.Y <= b.Y1 && Inside(p, b.r.Outline));

        // direção da grade: a das paredes (comprimento somado por ângulo, módulo 90°)
        var angle = plan.Walls.GroupBy(w => Math.Round(((Math.Atan2(w.Y2 - w.Y1, w.X2 - w.X1) % (Math.PI / 2)) + Math.PI / 2) % (Math.PI / 2), 2))
            .MaxBy(g => g.Sum(w => w.Length))!.Key;
        var (cu, su) = (Math.Cos(angle), Math.Sin(angle));
        (double U, double V) ToGrid((double X, double Y) p) => (p.X * cu + p.Y * su, -p.X * su + p.Y * cu);
        (double X, double Y) ToPlan(double u, double v) => (u * cu - v * su, u * su + v * cu);
        var pts = open.SelectMany(r => r.Outline).Select(ToGrid).ToList();
        var (u0, u1, v0, v1) = (pts.Min(p => p.U), pts.Max(p => p.U), pts.Min(p => p.V), pts.Max(p => p.V));
        // linhas igualmente espaçadas até maxSpan, cada uma puxada para a linha de pilares existente mais perto (até 1/4 do vão)
        List<double> Lines(List<double> existing, double lo, double hi)
        {
            var n = Math.Max(1, (int)Math.Ceiling((hi - lo) / maxSpan - 1e-9));
            return Enumerable.Range(1, n - 1).Select(j => lo + (hi - lo) * j / n)
                .Select(x => existing.Where(e => Math.Abs(e - x) <= maxSpan / 4).OrderBy(e => Math.Abs(e - x)).Select(e => (double?)e).FirstOrDefault() ?? x)
                .Distinct().ToList();
        }

        var cols = layout.Columns.Select(c => ToGrid((c.X, c.Y))).ToList();
        var us = Lines(cols.Select(c => c.U).ToList(), u0, u1);
        var vs = Lines(cols.Select(c => c.V).ToList(), v0, v1);

        // Pilar da grade fora de porta e janela: a linha anda (até 1/4 do vão) até nenhum cruzamento dela, com as outras
        // linhas ou com as paredes, cair num vão de abertura (batentes com 10 cm de folga).
        var holes = plan.Walls.Where(w => w.Openings.Count > 0 && w.Length > Merge).ToList();
        // vidro: fachada-cortina (IfcCurtainWall) e parede cujo tipo diz vidro; pilar não cai nele, como na porta
        var glass = plan.Lines.Where(l => l.Layer.EndsWith(" · IfcCurtainWall", StringComparison.Ordinal))
            .Select(l => ((l.X1, l.Y1), (l.X2, l.Y2)))
            .Concat(plan.Walls.Where(IsGlass).Select(w => ((w.X1, w.Y1), (w.X2, w.Y2))))
            .ToList();
        bool Bad((double X, double Y) p) => InOpening(p) || glass.Any(g => Distance(p, g.Item1, g.Item2) < 0.15);
        bool InOpening((double X, double Y) p) => holes.Any(w =>
        {
            var (ux, uy) = ((w.X2 - w.X1) / w.Length, (w.Y2 - w.Y1) / w.Length);
            var (s, d) = ((p.X - w.X1) * ux + (p.Y - w.Y1) * uy, Math.Abs(-(p.X - w.X1) * uy + (p.Y - w.Y1) * ux));
            return d <= w.Thickness / 2 + 0.1 && w.Openings.Any(o => s > o.From - 0.1 && s < o.To + 0.1);
        });
        IEnumerable<(double X, double Y)> WallCrossings(bool alongU, double c) => used.OfType<IfcPlanWall>().Select(w =>
        {
            var (a, b) = (ToGrid((w.X1, w.Y1)), ToGrid((w.X2, w.Y2)));
            var (pa, pb) = alongU ? (a.V, b.V) : (a.U, b.U);
            if ((pa - c) * (pb - c) > 0 || Math.Abs(pb - pa) < 1e-9)
                return ((double X, double Y)?)null;
            var t = (c - pa) / (pb - pa);
            var o = alongU ? a.U + t * (b.U - a.U) : a.V + t * (b.V - a.V);
            return alongU ? ToPlan(o, c) : ToPlan(c, o);
        }).OfType<(double X, double Y)>();
        double Clear(double c, bool alongU, List<double> others)
        {
            foreach (var shift in new[] { 0.0, 0.25, -0.25, 0.5, -0.5, 0.75, -0.75, 1.0, -1.0, 1.25, -1.25 }.Where(x => Math.Abs(x) <= maxSpan / 4))
            {
                var x = c + shift;
                var crossings = others.Select(o => alongU ? ToPlan(o, x) : ToPlan(x, o)).Concat(WallCrossings(alongU, x));
                if (!crossings.Any(Bad))
                    return x;
            }

            return c;
        }

        var doubtful = new List<(double X, double Y)>();
        if (holes.Count > 0 || glass.Count > 0)
        {
            us = us.Select(u => Clear(u, false, vs)).ToList();
            vs = vs.Select(v => Clear(v, true, us)).ToList();
            // o que nem assim saiu do vão vira aviso, em vez de pilar calado na porta ou no vidro
            doubtful = us.SelectMany(u => vs.Select(v => ToPlan(u, v)))
                .Concat(us.SelectMany(u => WallCrossings(false, u))).Concat(vs.SelectMany(v => WallCrossings(true, v)))
                .Where(p => Bad(p) && boxes.Any(b => p.X >= b.X0 - 0.5 && p.X <= b.X1 + 0.5 && p.Y >= b.Y0 - 0.5 && p.Y <= b.Y1 + 0.5)).Distinct().ToList();
        }
        const double step = 0.25, overshoot = 0.3;
        var extra = new List<IfcPlanWall>();
        foreach (var storey in open.Select(r => r.Storey).Distinct())
        {
            var height = plan.Walls.Where(w => w.Storey == storey).Select(w => w.Height).DefaultIfEmpty(0).Max();
            void Along(bool alongU, double c, double lo, double hi)
            {
                double? start = null;
                for (var t = lo; t <= hi + step / 2; t += step)
                {
                    var p = alongU ? ToPlan(t, c) : ToPlan(c, t);
                    var inside = t <= hi && Open(storey, p);
                    if (inside && start is null)
                        start = t;
                    else if (!inside && start is { } s0)
                    {
                        var (a, b) = (s0 - overshoot, t - step + overshoot);
                        var (pa, pb) = alongU ? (ToPlan(a, c), ToPlan(b, c)) : (ToPlan(c, a), ToPlan(c, b));
                        if (b - a > MinStub)
                            extra.Add(new IfcPlanWall(storey, null, pa.X, pa.Y, pb.X, pb.Y, 0.2) { Height = height });
                        start = null;
                    }
                }
            }

            foreach (var v in vs)
                Along(true, v, u0, u1);
            foreach (var u in us)
                Along(false, u, v0, v1);
        }

        if (extra.Count == 0)
            return layout;
        var grid = Layout(plan, used, maxSpan, topHeight, storeys, align, maxSlabSpan, spanFor, minColumnSpacing, jambHalf, extra);
        // só pilar novo da grade (o que já estava nas paredes não muda)
        var notes = doubtful.Where(p => grid.Columns.Any(c => Near(c.X, c.Y, p.X, p.Y)) && !layout.Columns.Any(c => Near(c.X, c.Y, p.X, p.Y)))
            .DistinctBy(p => (Math.Round(p.X, 2), Math.Round(p.Y, 2)))
            .Select(p => $"Pilar da grade em ({F(p.X)}; {F(p.Y)}) cai em porta, janela ou vidro mesmo depois de mover a linha: confira a posição.");
        return grid with
        {
            Warnings = [.. grid.Warnings, $"{extra.Count} trecho(s) de viga em grade nos panos sem parede estrutural (linhas a até {F(maxSpan)} m, alinhadas aos pilares dos outros pavimentos).", .. notes],
        };
    }

    private static (double X, double Y) Centroid(IReadOnlyList<(double X, double Y)> p) => (p.Average(q => q.X), p.Average(q => q.Y));

    private static IfcStructureLayout Layout(IfcPlan plan, HashSet<object?> keep, double maxSpan, double topHeight, IReadOnlyCollection<string>? storeys,
        double align, double maxSlabSpan, Func<double, double>? spanFor, double minColumnSpacing, Func<string, double, double, double> jambHalf, IReadOnlyList<IfcPlanWall>? extra = null)
    {
        var columns = new List<IfcProposedColumn>();
        var beams = new List<IfcProposedBeam>();
        var slabs = new List<IfcProposedSlab>();
        var warnings = new List<string>();
        var inOpenings = new List<(string Storey, double X, double Y)>();
        var levels = plan.Storeys.ToList();
        List<(double X, double Y)> below = [];
        List<IfcProposedBeam> beamsBelow = [];
        var done = new List<(string Name, double Bottom, double Top, List<IfcProposedBeam> Beams)>();
        // Coordenadas das pontas a menos de 1 cm viram uma só (paredes que o arquiteto alinhou a olho): senão saem nós,
        // vigas e faixas de malha de fração de milímetro, que travam o cálculo.
        var used = plan.Walls.Where(keep.Contains).Select(Straight).ToList();
        var skipped = plan.Walls.Where(w => !keep.Contains(w)).ToList();
        used.AddRange(Bridges(used, maxSpan));
        used.AddRange(extra ?? []);
        if (skipped.Count > 0)
            warnings.Add($"{skipped.Count} parede(s) de vedação fora da estrutura (sem pilar nem viga; ficam como carga): "
                + string.Join(", ", skipped.GroupBy(w => w.TypeName ?? $"{F(w.Thickness * 100)} cm").OrderByDescending(g => g.Count()).Take(5).Select(g => $"{g.Key} ×{g.Count()}"))
                + (skipped.Select(w => w.TypeName).Distinct().Count() > 5 ? "…" : "") + ".");
        var (xs, ys) = (Cluster(used.SelectMany(w => new[] { w.X1, w.X2 })), Cluster(used.SelectMany(w => new[] { w.Y1, w.Y2 })));
        var snapped = used.Select(w => w with { X1 = xs[w.X1], X2 = xs[w.X2], Y1 = ys[w.Y1], Y2 = ys[w.Y2] }).ToList();
        foreach (var group in snapped.GroupBy(w => w.Storey).OrderBy(g => levels.FindIndex(s => s.Name == g.Key)))
        {
            if (storeys is not null && !storeys.Contains(group.Key))
                continue;
            var i = levels.FindIndex(s => s.Name == group.Key);
            var bottom = i < 0 ? 0 : levels[i].Elevation;
            var height = group.Max(w => w.Height);
            var last = !(i >= 0 && i + 1 < levels.Count && levels[i + 1].Elevation > bottom + 0.5);
            // Último pavimento só com mureta (platibanda sobre a cobertura) ou primeiro só com paredes baixas (baldrame,
            // fundação corrida): não leva pilar.
            if (height is > 0 and < Parapet && (last || done.Count == 0))
            {
                warnings.Add(last
                    ? $"Paredes do {group.Key} com até {F(height)} m de altura (platibanda): sem pilares nem vigas."
                    : $"Paredes do {group.Key} com até {F(height)} m de altura (baldrame ou fundação): sem pilares nem vigas; os pilares começam no pavimento de cima.");
                continue;
            }

            var top = !last ? levels[i + 1].Elevation : bottom + (height > 0 ? height : topHeight);

            var walls = group.ToList();
            var axes = walls.Select(w => (A: (X: w.X1, Y: w.Y1), B: (X: w.X2, Y: w.Y2), w.Thickness)).ToList();
            // Ponta que encosta noutra parede (encontro em T ou L) vai até o eixo dela, senão o pilar fica na face.
            for (var k = 0; k < axes.Count; k++)
                axes[k] = (Snap(axes[k].A, axes[k].Thickness, axes, k), Snap(axes[k].B, axes[k].Thickness, axes, k), axes[k].Thickness);

            var points = new List<(double X, double Y)>();
            void Add((double X, double Y) p)
            {
                if (!points.Any(q => double.Hypot(q.X - p.X, q.Y - p.Y) < Merge))
                    points.Add(p);
            }

            foreach (var (a, b, _) in axes)
            {
                Add(a);
                Add(b);
            }

            for (var k = 0; k < axes.Count; k++)
                for (var m = k + 1; m < axes.Count; m++)
                    if (Cross(axes[k].A, axes[k].B, axes[m].A, axes[m].B) is { } x)
                        Add(x);

            // Prumada: pilar de baixo perto de um eixo deste pavimento vira ponto do eixo (projetado nele).
            foreach (var p in below)
                foreach (var (a, b, _) in axes)
                    if (Project(p, a, b) is { } q && double.Hypot(q.X - p.X, q.Y - p.Y) <= align)
                        Add(q);

            var storeyBeams = new List<IfcProposedBeam>();
            var splits = new List<(double X, double Y)>(); // pilares postos no meio do vão: não saem no desbaste
            for (var w = 0; w < axes.Count; w++)
            {
                var (a, b, t) = axes[w];
                var len = double.Hypot(b.X - a.X, b.Y - a.Y);
                if (len < Merge)
                    continue;
                var (ux, uy) = ((b.X - a.X) / len, (b.Y - a.Y) / len);
                // aberturas no eixo desta parede (a ponta pode ter ido ao eixo da outra parede)
                var shift = (walls[w].X1 - a.X) * ux + (walls[w].Y1 - a.Y) * uy;
                var holes = walls[w].Openings.Select(o => (From: o.From + shift, To: o.To + shift, Free: walls[w].Height - o.Top)).ToList();
                double Clearance(double s0, double s1) =>
                    holes.Where(o => o.To > s0 + Merge && o.From < s1 - Merge).Select(o => o.Free).DefaultIfEmpty(double.PositiveInfinity).Min();
                var along = points.Select(p => (S: (p.X - a.X) * ux + (p.Y - a.Y) * uy, D: Math.Abs(-(p.X - a.X) * uy + (p.Y - a.Y) * ux)))
                    .Where(x => x.D < Merge && x.S > -Merge && x.S < len + Merge).Select(x => x.S).Order().ToList();
                var stations = new List<double>();
                for (var j = 0; j < along.Count; j++)
                {
                    if (j > 0)
                    {
                        var limit = Math.Min(maxSpan, spanFor?.Invoke(Clearance(along[j - 1], along[j])) ?? maxSpan);
                        var parts = (int)Math.Ceiling((along[j] - along[j - 1]) / limit - 1e-9);
                        for (var n = 1; n < parts; n++)
                        {
                            var st = OutOfOpenings(along[j - 1] + (along[j] - along[j - 1]) * n / parts, holes, along[j - 1], along[j], jambHalf(group.Key, a.X + ux * (along[j - 1] + along[j]) / 2, a.Y + uy * (along[j - 1] + along[j]) / 2));
                            stations.Add(st);
                            splits.Add((a.X + ux * st, a.Y + uy * st));
                        }
                    }

                    stations.Add(along[j]);
                }

                // a ponta da viga é o próprio ponto do pilar, não a projeção dele no eixo (a fração de milímetro entre os dois
                // virava dois nós no modelo, com o pilar solto)
                var at = stations.Select(s => (X: a.X + ux * s, Y: a.Y + uy * s))
                    .Select(q => points.Where(p => double.Hypot(p.X - q.X, p.Y - q.Y) < Merge).OrderBy(p => double.Hypot(p.X - q.X, p.Y - q.Y))
                        .Select(p => ((double X, double Y)?)p).FirstOrDefault() ?? q).ToList();
                at.ForEach(Add);
                for (var j = 1; j < at.Count; j++)
                    if (double.Hypot(at[j].X - at[j - 1].X, at[j].Y - at[j - 1].Y) >= Merge)
                        storeyBeams.Add(new IfcProposedBeam(group.Key, at[j - 1].X, at[j - 1].Y, at[j].X, at[j].Y, top, t)
                        {
                            Clearance = Clearance(stations[j - 1], stations[j]),
                        });
            }

            // O que sobra fora de prumada, perto de um pilar de baixo, vai para ele (a viga acompanha); o resto vira aviso.
            (double X, double Y) Plumb((double X, double Y) p) =>
                below.Where(q => double.Hypot(q.X - p.X, q.Y - p.Y) <= align).OrderBy(q => double.Hypot(q.X - p.X, q.Y - p.Y))
                    .Select(q => ((double X, double Y)?)q).FirstOrDefault()
                // sem pilar embaixo: o nó ou o eixo da viga de baixo que está a centímetros, para o pilar nascer nela
                ?? beamsBelow.SelectMany(b => new (double X, double Y)[] { (b.X1, b.Y1), (b.X2, b.Y2) }).Where(q => Near(q.X, q.Y, p.X, p.Y))
                    .OrderBy(q => double.Hypot(q.X - p.X, q.Y - p.Y)).Select(q => ((double X, double Y)?)q).FirstOrDefault()
                ?? beamsBelow.Where(b => OnSegment(p, (b.X1, b.Y1), (b.X2, b.Y2))).Select(b => Project(p, (b.X1, b.Y1), (b.X2, b.Y2))).FirstOrDefault()
                ?? p;
            points = points.Select(Plumb).Distinct().ToList();
            storeyBeams = storeyBeams.Select(x => (A: Plumb((x.X1, x.Y1)), B: Plumb((x.X2, x.Y2)), Beam: x))
                .Where(x => double.Hypot(x.B.X - x.A.X, x.B.Y - x.A.Y) >= Merge)
                .Select(x => x.Beam with { X1 = x.A.X, Y1 = x.A.Y, X2 = x.B.X, Y2 = x.B.Y }).ToList();
            // Pontas a menos de Merge uma da outra (paredes desencontradas, linha da grade que para rente à parede) viram a
            // mesma; sem isso a viga ficava solta, em balanço, a milímetros da outra. Valem primeiro os pilares de baixo.
            var reps = new List<(double X, double Y)>(below);
            (double X, double Y) Merged((double X, double Y) p)
            {
                foreach (var q in reps)
                    if (Near(q.X, q.Y, p.X, p.Y))
                        return q;
                reps.Add(p);
                return p;
            }

            // Coordenada a menos de 2 mm de outra vira a mesma (prefere a do pilar de baixo): o encontro de eixos quase
            // paralelos deixava a viga torta décimos de milímetro, e a malha da laje não caía sobre ela.
            var ends = storeyBeams.SelectMany(b => new[] { (X: b.X1, Y: b.Y1), (X: b.X2, Y: b.Y2) }).Concat(points).ToList();
            Func<double, double> Straight(IEnumerable<double> anchors, IEnumerable<double> values)
            {
                var keys = anchors.Distinct().ToList();
                foreach (var v in values.Distinct().Order())
                    if (!keys.Any(k => Math.Abs(k - v) < 0.002))
                        keys.Add(v);
                return v => keys.Where(k => Math.Abs(k - v) < 0.002).DefaultIfEmpty(v).MinBy(k => Math.Abs(k - v));
            }

            var (sx, sy) = (Straight(below.Select(q => q.X), ends.Select(q => q.X)), Straight(below.Select(q => q.Y), ends.Select(q => q.Y)));
            (double X, double Y) Rep((double X, double Y) p) => Merged((sx(p.X), sy(p.Y)));
            points = points.Select(Rep).Distinct().ToList();
            splits = splits.Select(Rep).Distinct().ToList();
            storeyBeams = storeyBeams.Select(x => (A: Rep((x.X1, x.Y1)), B: Rep((x.X2, x.Y2)), Beam: x))
                .Where(x => double.Hypot(x.B.X - x.A.X, x.B.Y - x.A.Y) >= Merge)
                .Select(x => x.Beam with { X1 = x.A.X, Y1 = x.A.Y, X2 = x.B.X, Y2 = x.B.Y }).ToList();
            storeyBeams = Unique(storeyBeams, points);
            // Viga de poucos centímetros entre pontos de paredes diferentes (espessuras desencontradas): as duas pontas viram
            // uma, a que tem pilar embaixo ou recebe mais vigas.
            int Count((double X, double Y) p) => storeyBeams.Count(b => Near(b.X1, b.Y1, p.X, p.Y) || Near(b.X2, b.Y2, p.X, p.Y));
            for (var tiny = storeyBeams.Where(b => b.Length < MinBeam).MinBy(b => b.Length); tiny is not null;
                tiny = storeyBeams.Where(b => b.Length < MinBeam).MinBy(b => b.Length))
            {
                (double X, double Y) p = (tiny.X1, tiny.Y1), q = (tiny.X2, tiny.Y2);
                bool Under((double X, double Y) x) => below.Any(c => Near(c.X, c.Y, x.X, x.Y));
                var (to, from) = Under(q) && !Under(p) || (Under(q) == Under(p) && Count(q) > Count(p)) ? (q, p) : (p, q);
                (double X, double Y) Move((double X, double Y) x) => Near(x.X, x.Y, from.X, from.Y) ? to : x;
                storeyBeams = storeyBeams.Select(b => (A: Move((b.X1, b.Y1)), B: Move((b.X2, b.Y2)), b))
                    .Where(x => double.Hypot(x.B.X - x.A.X, x.B.Y - x.A.Y) >= Merge)
                    .Select(x => x.b with { X1 = x.A.X, Y1 = x.A.Y, X2 = x.B.X, Y2 = x.B.Y }).ToList();
                points = points.Where(x => !Near(x.X, x.Y, from.X, from.Y)).ToList();
                splits = splits.Select(Move).ToList();
                storeyBeams = Unique(storeyBeams, points);
            }

            // Trecho de parede curto e solto numa ponta (retorno, boneca, ombreira): sem viga nem pilar, a parede fica como carga.
            var stubs = storeyBeams.Where(b => b.Length < MinStub
                && (storeyBeams.Count(o => Near(o.X1, o.Y1, b.X1, b.Y1) || Near(o.X2, o.Y2, b.X1, b.Y1)) == 1
                    || storeyBeams.Count(o => Near(o.X1, o.Y1, b.X2, b.Y2) || Near(o.X2, o.Y2, b.X2, b.Y2)) == 1)).ToList();
            storeyBeams = storeyBeams.Except(stubs).ToList();
            points = points.Where(p => storeyBeams.Any(b => Near(b.X1, b.Y1, p.X, p.Y) || Near(b.X2, b.Y2, p.X, p.Y))).ToList();
            // Pilares a menos de minColumnSpacing um do outro sobre a mesma viga: sai o que fica no meio de uma viga que segue
            // reta (encontro em T ou cruzamento), que vira só nó dela (viga apoiada em viga), desde que o vão entre os pilares
            // que ficam não passe de maxSpan. Pontas, cantos, pilar com pilar embaixo e pilar do meio do vão ficam.
            var thinned = new List<(double X, double Y)>();
            bool Thinned((double X, double Y) p) => thinned.Any(t => Near(t.X, t.Y, p.X, p.Y));
            List<IfcProposedBeam> At((double X, double Y) p) => storeyBeams.Where(b => Near(b.X1, b.Y1, p.X, p.Y) || Near(b.X2, b.Y2, p.X, p.Y)).ToList();
            (double X, double Y) Other(IfcProposedBeam b, (double X, double Y) p) => Near(b.X1, b.Y1, p.X, p.Y) ? (b.X2, b.Y2) : (b.X1, b.Y1);
            (double X, double Y) Dir(IfcProposedBeam b, (double X, double Y) p)
            {
                var o = Other(b, p);
                return ((o.X - p.X) / b.Length, (o.Y - p.Y) / b.Length);
            }

            // comprimento até o primeiro pilar que fica, seguindo reto pela viga que sai de p, e a menor folga sobre aberturas
            (double Length, double Clearance) Run((double X, double Y) p, IfcProposedBeam first)
            {
                var (d, length, clear, beam, at) = (Dir(first, p), 0.0, double.PositiveInfinity, first, p);
                for (var guard = 0; guard < 1000; guard++)
                {
                    length += beam.Length;
                    clear = Math.Min(clear, beam.Clearance);
                    at = Other(beam, at);
                    if (!Thinned(at))
                        return (length, clear);
                    var here = at;
                    var next = At(here).FirstOrDefault(n => n != beam && Dir(n, here) is var e && e.X * d.X + e.Y * d.Y > 0.999);
                    if (next is null)
                        return (double.PositiveInfinity, clear);
                    beam = next;
                }

                return (double.PositiveInfinity, clear);
            }

            bool Droppable((double X, double Y) p, bool overBelow = false)
            {
                if ((!overBelow && below.Any(q => Near(q.X, q.Y, p.X, p.Y))) || splits.Any(q => Near(q.X, q.Y, p.X, p.Y)))
                    return false;
                var at = At(p);
                return at.SelectMany(b1 => at.Where(b2 => b2 != b1).Select(b2 => (b1, b2)))
                    .Any(x => Dir(x.b1, p) is var d1 && Dir(x.b2, p) is var d2 && d1.X * d2.X + d1.Y * d2.Y < -0.999
                        && Run(p, x.b1) is var r1 && Run(p, x.b2) is var r2
                        && r1.Length + r2.Length <= Math.Min(maxSpan, spanFor?.Invoke(Math.Min(r1.Clearance, r2.Clearance)) ?? maxSpan) + 1e-9);
            }

            // Candidatos: ponta de viga curta (pilares apertados) e todo encontro em T ou cruzamento (a viga que chega apoia na
            // que passa reta), dos mais apertados aos mais folgados.
            double Gap((double X, double Y) p) => At(p).Select(b => b.Length).DefaultIfEmpty(double.PositiveInfinity).Min();
            foreach (var p in points.Where(p => minColumnSpacing > 0 && (Gap(p) < minColumnSpacing || At(p).Count >= 3)).OrderBy(Gap).ToList())
                if (!Thinned(p) && Droppable(p))
                    thinned.Add(p);

            // Pavimento inteiro: pilares que sobram a menos de ColumnGap um do outro (núcleo de escada, paredes quase juntas)
            // viram um só. Ficam primeiro o que tem pilar embaixo, o do meio do vão e o que recebe mais vigas; o que sai vira nó
            // das vigas, que seguem apoiadas nos pilares em volta.
            // sem o pilar, o ponto precisa seguir apoiado: viga que passa reta por ele, ou só balanços curtos
            bool Carried((double X, double Y) p)
            {
                var at = At(p);
                return at.All(b => b.Length <= MinStub)
                    || at.Any(b1 => at.Any(b2 => b2 != b1 && Dir(b1, p) is var d1 && Dir(b2, p) is var d2 && d1.X * d2.X + d1.Y * d2.Y < -0.999));
            }

            var kept = new List<(double X, double Y)>(below); // pilar de baixo conta, para o de cima não descer ao lado dele
            foreach (var p in points.Where(p => !Thinned(p))
                .OrderByDescending(p => below.Any(q => Near(q.X, q.Y, p.X, p.Y)))
                .ThenByDescending(p => splits.Any(q => Near(q.X, q.Y, p.X, p.Y)))
                .ThenByDescending(p => At(p).Count).ThenBy(p => p.X).ThenBy(p => p.Y).ToList())
            {
                if (kept.Any(q => double.Hypot(q.X - p.X, q.Y - p.Y) < ColumnGap) && !below.Any(q => Near(q.X, q.Y, p.X, p.Y))
                    && !splits.Any(q => Near(q.X, q.Y, p.X, p.Y)) && Carried(p))
                    thinned.Add(p);
                else
                    kept.Add(p);
            }

            // Pilar em porta ou janela (encontro de paredes no batente, como no Duplex, em que o pilar do encontro ocupava
            // 10 cm da porta): sai, e a viga que passa reta por ele ganha um pilar em cada batente, fora do vão; a viga que
            // chegava apoia nela. Só quando os vãos que ficam cabem (Droppable); senão o pilar fica e a interferência avisa.
            var (moved, stuck) = (0, new List<(double X, double Y)>());
            var openings = plan.Walls.Where(w => w.Storey == group.Key && w.Openings.Count > 0 && w.Length > Merge).ToList();
            List<(double X, double Y)> Jambs((double X, double Y) p)
            {
                var found = new List<(double X, double Y)>();
                foreach (var w in openings)
                {
                    var (ux, uy) = ((w.X2 - w.X1) / w.Length, (w.Y2 - w.Y1) / w.Length);
                    var (s, d) = ((p.X - w.X1) * ux + (p.Y - w.Y1) * uy, Math.Abs(-(p.X - w.X1) * uy + (p.Y - w.Y1) * ux));
                    if (d > w.Thickness / 2 + Merge)
                        continue;
                    var hw = jambHalf(group.Key, p.X, p.Y);
                    foreach (var o in Blocks(w.Openings.Select(o => (o.From, o.To)), hw).Where(o => s > o.From - hw + 1e-6 && s < o.To + hw - 1e-6))
                        foreach (var j in new[] { o.From - hw, o.To + hw })
                            if (j > -Merge && j < w.Length + Merge) // o batente precisa ter parede
                                found.Add((w.X1 + ux * j, w.Y1 + uy * j));
                }

                return found;
            }

            foreach (var p in points.Where(p => !Thinned(p) && Jambs(p).Count > 0).ToList())
            {
                // batentes sobre uma viga que passa reta por p
                var line = At(p).SelectMany(b1 => At(p).Where(b2 => b2 != b1 && Dir(b1, p) is var d1 && Dir(b2, p) is var d2 && d1.X * d2.X + d1.Y * d2.Y < -0.999)).ToList();
                var jambs = Jambs(p).Where(j => line.Any(b => OnSegment(j, (b.X1, b.Y1), (b.X2, b.Y2)) || Near(Other(b, p).X, Other(b, p).Y, j.X, j.Y))).ToList();
                if (splits.Any(q => Near(q.X, q.Y, p.X, p.Y)))
                {
                    // pilar do meio do vão: vai inteiro para o batente mais perto, o vão dos dois lados muda pouco
                    if (jambs.Count > 0)
                    {
                        var to = jambs.MinBy(j => double.Hypot(j.X - p.X, j.Y - p.Y));
                        if (!points.Any(q => Near(q.X, q.Y, to.X, to.Y)))
                            points.Add(to);
                        splits.Add(to);
                        thinned.RemoveAll(t => Near(t.X, t.Y, to.X, to.Y));
                        storeyBeams = Unique(storeyBeams, points);
                        thinned.Add(p);
                        moved++;
                    }
                    else
                        stuck.Add(p);
                    continue;
                }

                // Primeiro só o batente mais perto: com pilar nos dois, a viga sobre a janela estreita (janelas a cada 90 cm no
                // Esplanades) ficava com 0,9 m entre pilares, viga-parede (22.4.1). Se o vão do outro lado não cabe, os dois.
                var added = new List<(double X, double Y)>();
                var placed = false;
                foreach (var set in jambs.Count > 1 ? [[jambs.MinBy(j => double.Hypot(j.X - p.X, j.Y - p.Y))], jambs] : new[] { jambs })
                {
                    var fresh = set.Where(j => !points.Any(q => Near(q.X, q.Y, j.X, j.Y))).ToList();
                    added.AddRange(fresh);
                    points.AddRange(fresh);
                    storeyBeams = Unique(storeyBeams, points);
                    // Sobre pilar de baixo (janela de cima sobre o pilar de baixo): o de baixo para na viga, e os dos batentes
                    // nascem nela a poucos centímetros dele.
                    if (set.Count > 0 && Droppable(p, overBelow: true))
                    {
                        thinned.Add(p);
                        thinned.AddRange(added.Where(j => !set.Any(q => Near(q.X, q.Y, j.X, j.Y))));
                        moved++;
                        placed = true;
                        break;
                    }
                }

                if (!placed)
                {
                    thinned.AddRange(added); // viram nó e voltam a ser uma viga só mais abaixo (nó solto entre duas alinhadas)
                    stuck.Add(p);
                }
            }

            if (moved > 0)
                warnings.Add($"{moved} pilar(es) do {group.Key} saíram de porta ou janela: foram para os batentes, e a viga que chegava apoia na que passa.");
            inOpenings.AddRange(stuck.Select(p => (group.Key, p.X, p.Y)));

            // Trecho de vigas que ficou sem nenhum pilar (parte solta): volta o pilar do ponto que recebe mais vigas.
            foreach (var part in Parts(storeyBeams))
                if (part.All(p => Thinned(p)) && !part.Any(p => below.Any(q => Near(q.X, q.Y, p.X, p.Y))))
                {
                    var back = part.MaxBy(p => At(p).Count);
                    thinned.RemoveAll(t => Near(t.X, t.Y, back.X, back.Y));
                }

            // Dois pilares a menos de ShortSpan (encontro de parede grossa com parede fina, batente rente ao
            // pilar): o trecho entre eles sai viga-parede (22.4.1) e reprova. Viram um só, no que tem pilar embaixo ou recebe
            // mais vigas; as vigas do outro passam a chegar nele.
            var joined = 0;
            for (var pair = ShortPair(); pair is { } x; pair = ShortPair())
            {
                var (stay, drop) = x;
                storeyBeams = storeyBeams.Where(b => !(Near(Other(b, drop).X, Other(b, drop).Y, stay.X, stay.Y) && At(drop).Contains(b)))
                    .Select(b => Near(b.X1, b.Y1, drop.X, drop.Y) ? b with { X1 = stay.X, Y1 = stay.Y }
                        : Near(b.X2, b.Y2, drop.X, drop.Y) ? b with { X2 = stay.X, Y2 = stay.Y } : b)
                    .Where(b => b.Length >= Merge)
                    .DistinctBy(b => (Math.Round(Math.Min(b.X1, b.X2), 3), Math.Round(Math.Max(b.X1, b.X2), 3), Math.Round(Math.Min(b.Y1, b.Y2), 3), Math.Round(Math.Max(b.Y1, b.Y2), 3))).ToList();
                points.RemoveAll(q => Near(q.X, q.Y, drop.X, drop.Y));
                joined++;
            }

            ((double X, double Y) Keep, (double X, double Y) Drop)? ShortPair()
            {
                bool Fixed((double X, double Y) q) => below.Any(o => Near(o.X, o.Y, q.X, q.Y));
                // também sem viga entre eles: no pavimento de baixo as duas paredes não se encontram, e no de cima o trecho aparece
                // com os dois já presos pelos de baixo (Esplanades)
                var live = points.Where(q => !Thinned(q)).ToList();
                foreach (var (p1, p2) in live.SelectMany((q1, i) => live.Skip(i + 1).Select(q2 => (q1, q2)))
                    .Where(x => double.Hypot(x.q1.X - x.q2.X, x.q1.Y - x.q2.Y) < ShortSpan).OrderBy(x => double.Hypot(x.q1.X - x.q2.X, x.q1.Y - x.q2.Y)))
                {
                    if (Fixed(p1) && Fixed(p2))
                        continue;
                    var firstStays = Fixed(p1) || (!Fixed(p2) && At(p1).Count >= At(p2).Count);
                    return firstStays ? (p1, p2) : (p2, p1);
                }

                return null;
            }

            if (joined > 0)
                warnings.Add($"{joined} pilar(es) do {group.Key} a menos de {ShortSpan * 100:0} cm de outro viraram um só com ele: o trecho de viga entre os dois sairia viga-parede.");

            // Pilar, vigas e canto da laje no mesmo ponto, ao décimo de milímetro como os nós do modelo: o corte da viga e a
            // projeção no eixo deixavam milésimos entre eles, e a laje ficava solta da viga.
            // Duas vigas paralelas partidas no meio também não ficam a 0,1 mm uma da outra pelo arredondamento.
            var (px, py) = (Cluster(points.Select(p => Math.Round(p.X, 4)), 2e-4), Cluster(points.Select(p => Math.Round(p.Y, 4)), 2e-4));
            points = points.Select(p => (px[Math.Round(p.X, 4)], py[Math.Round(p.Y, 4)])).Distinct().ToList();
            (double X, double Y) Joint(double x, double y)
            {
                if (points.Where(p => Near(p.X, p.Y, x, y)).OrderBy(p => double.Hypot(p.X - x, p.Y - y)).Select(p => ((double X, double Y)?)p).FirstOrDefault() is { } p)
                    return p;
                points.Add((Math.Round(x, 4), Math.Round(y, 4)));
                return points[^1];
            }

            storeyBeams = storeyBeams.Select(b => (A: Joint(b.X1, b.Y1), B: Joint(b.X2, b.Y2), Beam: b)).Where(x => x.A != x.B)
                .Select(x => x.Beam with { X1 = x.A.X, Y1 = x.A.Y, X2 = x.B.X, Y2 = x.B.Y }).ToList();

            // O pilar que nasce na viga de baixo parte a viga; a borda da laje de lá passa pelo mesmo ponto.
            void Corner((double X, double Y) p, string storey)
            {
                for (var k = 0; k < slabs.Count; k++)
                {
                    var o = slabs[k].Outline;
                    if (slabs[k].Storey == storey && !o.Any(q => Near(q.X, q.Y, p.X, p.Y))
                        && Enumerable.Range(0, o.Count).FirstOrDefault(n => OnSegment(p, o[n], o[(n + 1) % o.Count]), -1) is var side and >= 0)
                        slabs[k] = slabs[k] with { Outline = [.. o.Take(side + 1), p, .. o.Skip(side + 1)] };
                }
            }

            var cols = points.Where(p => !Thinned(p)).ToList();
            // Nó sem pilar entre só duas vigas alinhadas (paredes emendadas na mesma linha): as duas viram uma; o nó solto
            // no meio não tem o que o segure de lado e fica fora do contorno da laje.
            for (var joint = points.FirstOrDefault(p => Thinned(p) && Collinear(p)); points.Any(p => Thinned(p) && Collinear(p)); joint = points.FirstOrDefault(p => Thinned(p) && Collinear(p)))
            {
                var pair = At(joint);
                var (o1, o2) = (Other(pair[0], joint), Other(pair[1], joint));
                storeyBeams.Remove(pair[0]);
                storeyBeams.Remove(pair[1]);
                storeyBeams.Add(pair[0] with
                {
                    X1 = o1.X, Y1 = o1.Y, X2 = o2.X, Y2 = o2.Y, WallThickness = Math.Max(pair[0].WallThickness, pair[1].WallThickness),
                    Clearance = Math.Min(pair[0].Clearance, pair[1].Clearance),
                });
                points.Remove(joint);
            }

            // Nó sem pilar em que uma linha de vigas segue quase reta (paredes a menos de 3°, como no Esplanades, 0,1° a 0,7°): o nó
            // vai para a reta entre as pontas de fora, e a linha sai reta. Com o desvio, o detalhamento não trata a viga como
            // contínua e as barras das duas param no nó sem apoio (ANCORAGEM_APOIO_PENDENTE).
            for (var pi = 0; pi < points.Count; pi++)
            {
                var p = points[pi];
                if (!Thinned(p) || below.Any(q => Near(q.X, q.Y, p.X, p.Y)))
                    continue;
                var at = At(p);
                var pair = at.SelectMany(b1 => at.Where(b2 => b2 != b1 && Dir(b1, p) is var d1 && Dir(b2, p) is var d2 && d1.X * d2.X + d1.Y * d2.Y < -Math.Cos(3 * Math.PI / 180)
                    && d1.X * d2.X + d1.Y * d2.Y > -1 + 1e-12).Select(b2 => (b1, b2))).FirstOrDefault();
                if (pair.b1 is null || Project(p, Other(pair.b1, p), Other(pair.b2, p)) is not { } exact
                    || ((double X, double Y))(Math.Round(exact.X, 4), Math.Round(exact.Y, 4)) is var on && double.Hypot(on.X - p.X, on.Y - p.Y) < 1e-9)
                    continue;
                storeyBeams = storeyBeams.Select(b => Near(b.X1, b.Y1, p.X, p.Y) ? b with { X1 = on.X, Y1 = on.Y } : Near(b.X2, b.Y2, p.X, p.Y) ? b with { X2 = on.X, Y2 = on.Y } : b).ToList();
                thinned = thinned.Select(t => Near(t.X, t.Y, p.X, p.Y) ? on : t).ToList();
                points[pi] = on;
            }

            // Nó sobre pilar de baixo conta também: o de baixo para no piso deste pavimento, e o pilar daqui foi para os batentes
            // da janela de cima (Esplanades: sobrava um trecho de 10 a 25 cm entre o batente e o nó, viga-parede sem verificar).
            bool Collinear((double X, double Y) p) => At(p) is { Count: 2 } two
                && Dir(two[0], p) is var d1 && Dir(two[1], p) is var d2 && d1.X * d2.X + d1.Y * d2.Y < -0.99999;

            // Ponta de viga sem nada (nem outra viga, nem pilar) e longe demais para balanço: ganha pilar.
            foreach (var b in storeyBeams.Where(b => b.Length > MinStub).ToList())
                foreach (var e in new[] { (X: b.X1, Y: b.Y1), (X: b.X2, Y: b.Y2) })
                    if (At(e).Count == 1 && !cols.Any(c => Near(c.X, c.Y, e.X, e.Y)))
                        cols.Add(e);
            if (below.Count > 0)
                foreach (var p in cols.Where(p => !below.Any(q => double.Hypot(q.X - p.X, q.Y - p.Y) < Merge)))
                {
                    if (beamsBelow.Any(b => OnSegment(p, (b.X1, b.Y1), (b.X2, b.Y2))))
                    {
                        Corner(p, done[^1].Name);
                        warnings.Add($"Pilar em ({F(p.X)}; {F(p.Y)}) do {group.Key} nasce sobre viga do pavimento de baixo (sem pilar na prumada).");
                        continue;
                    }

                    // Sem nada embaixo o pilar ficaria solto: desce pelos pavimentos de baixo até achar viga ou a base.
                    var reached = done[0].Name;
                    for (var j = done.Count - 1; j >= 0; j--)
                    {
                        columns.Add(new IfcProposedColumn(done[j].Name, p.X, p.Y, done[j].Bottom, done[j].Top));
                        if (j > 0 && done[j - 1].Beams.Any(b => OnSegment(p, (b.X1, b.Y1), (b.X2, b.Y2))))
                        {
                            Corner(p, done[j - 1].Name);
                            reached = done[j].Name;
                            break;
                        }
                    }

                    warnings.Add($"Pilar em ({F(p.X)}; {F(p.Y)}) do {group.Key} não tem pilar nem viga embaixo: a proposta desce o pilar até o {reached}.");
                }

            columns.AddRange(cols.Select(p => new IfcProposedColumn(group.Key, p.X, p.Y, bottom, top)));
            beams.AddRange(storeyBeams);
            var nodes = storeyBeams.SelectMany(b => new[] { (X: b.X1, Y: b.Y1), (X: b.X2, Y: b.Y2) }).Distinct().ToList();
            foreach (var face in Faces(storeyBeams).Select(f => WithNodes(f, nodes)))
            {
                var (shortSpan, longSpan) = Spans(face);
                // Fresta entre paredes paralelas (shaft, parede dupla) não é laje.
                if (shortSpan < MinSlabSpan)
                    continue;
                slabs.Add(new IfcProposedSlab(group.Key, face, top, shortSpan, longSpan));
                if (shortSpan > maxSlabSpan)
                    warnings.Add($"Laje do {group.Key} com menor vão de {F(shortSpan)} m (acima de {F(maxSlabSpan)} m): falta viga ou pilar no meio do pano.");
            }

            below = cols;
            beamsBelow = storeyBeams;
            done.Add((group.Key, bottom, top, storeyBeams));
        }

        // Pilar que atravessa um nível sem viga chegando nele é uma barra só (o nó solto no meio não tem o que o segure).
        var merged = new List<IfcProposedColumn>();
        foreach (var c in columns.OrderBy(c => c.Bottom))
        {
            var k = merged.FindIndex(m => Near(m.X, m.Y, c.X, c.Y) && Math.Abs(m.Top - c.Bottom) < 1e-3
                && !beams.Any(b => Math.Abs(b.Z - c.Bottom) < 1e-3 && OnSegment((c.X, c.Y), (b.X1, b.Y1), (b.X2, b.Y2))));
            if (k >= 0)
                merged[k] = merged[k] with { Top = c.Top };
            else
                merged.Add(c);
        }

        // o ponto vai ao pilar que ficou com ele (a linha quase reta e a junção dos próximos movem alguns centímetros); sem
        // pilar por perto, um passo seguinte já o tirou do vão
        inOpenings = [.. inOpenings.Select(p => (p.Storey, At: merged.Where(c => double.Hypot(c.X - p.X, c.Y - p.Y) < ShortSpan)
                .MinBy(c => double.Hypot(c.X - p.X, c.Y - p.Y))))
            .Where(x => x.At is not null).Select(x => (x.Storey, x.At!.X, x.At.Y)).Distinct()];
        var layout = new IfcStructureLayout(merged, beams, slabs, warnings) { Skipped = skipped, InOpenings = inOpenings };
        return layout.InOpeningsText() is { } text ? layout with { Warnings = [.. warnings, text] } : layout;
    }

    /// <summary>Valores a menos de <paramref name="gap"/> do primeiro do grupo (em ordem) ficam com ele.</summary>
    private static Dictionary<double, double> Cluster(IEnumerable<double> values, double gap = Align)
    {
        var map = new Dictionary<double, double>();
        var first = double.NaN;
        foreach (var v in values.Distinct().Order())
        {
            if (double.IsNaN(first) || v - first >= gap)
                first = v;
            map[v] = first;
        }

        return map;
    }

    /// <summary>
    /// Parede desenhada a olho, até 2 cm fora de X ou de Y no comprimento dela, fica reta: os encontros caíam um milímetro
    /// fora da linha, e a malha das lajes não fechava com as vigas.
    /// </summary>
    private static IfcPlanWall Straight(IfcPlanWall w)
    {
        var (dx, dy) = (Math.Abs(w.X2 - w.X1), Math.Abs(w.Y2 - w.Y1));
        return dx < 0.02 && dy > 10 * dx ? w with { X1 = (w.X1 + w.X2) / 2, X2 = (w.X1 + w.X2) / 2 }
            : dy < 0.02 && dx > 10 * dy ? w with { Y1 = (w.Y1 + w.Y2) / 2, Y2 = (w.Y1 + w.Y2) / 2 }
            : w;
    }

    /// <summary>Distância (m) abaixo da qual duas coordenadas de pontas de parede viram uma só.</summary>
    private const double Align = 0.01;

    /// <summary>Pilar intermediário que cairia numa porta ou janela vai para o batente mais perto (dentro do trecho).</summary>
    private static double OutOfOpenings(double s, List<(double From, double To, double Free)> holes, double s0, double s1, double half)
    {
        foreach (var o in Blocks(holes.Select(o => (o.From, o.To)), half).Where(o => s > o.From - half && s < o.To + half))
        {
            double[] sides = [o.From - half, o.To + half];
            var ok = sides.Where(x => x > s0 + Merge && x < s1 - Merge).OrderBy(x => Math.Abs(x - s)).ToList();
            if (ok.Count > 0)
                return ok[0];
        }

        return s;
    }

    /// <summary>
    /// Vãos da parede juntados quando o pedaço de parede entre eles não cabe um pilar (porta ao lado de janela com montante
    /// de 10 cm, no Duplex): o pilar tirado de um não pode cair no outro.
    /// </summary>
    private static List<(double From, double To)> Blocks(IEnumerable<(double From, double To)> holes, double half)
    {
        var blocks = new List<(double From, double To)>();
        foreach (var h in holes.OrderBy(h => h.From))
            if (blocks.Count > 0 && h.From < blocks[^1].To + 2 * half)
                blocks[^1] = (blocks[^1].From, Math.Max(blocks[^1].To, h.To));
            else
                blocks.Add(h);
        return blocks;
    }

    /// <summary>
    /// Vigas sem repetição: cada uma é cortada nos pilares que ficam no meio dela (paredes no mesmo alinhamento que se
    /// sobrepõem dariam vigas uma por cima da outra) e os trechos iguais viram um só, com a parede mais grossa.
    /// </summary>
    private static List<IfcProposedBeam> Unique(List<IfcProposedBeam> beams, List<(double X, double Y)> points)
    {
        var pieces = new List<IfcProposedBeam>();
        foreach (var b in beams)
        {
            var (ux, uy) = ((b.X2 - b.X1) / b.Length, (b.Y2 - b.Y1) / b.Length);
            // o corte vai no próprio ponto, não na projeção dele no eixo: a uns centímetros do ponto sobrava uma ponta solta
            var cuts = points.Where(p => OnSegment(p, (b.X1, b.Y1), (b.X2, b.Y2)))
                .Select(p => (T: (p.X - b.X1) * ux + (p.Y - b.Y1) * uy, P: p)).Where(c => c.T > Merge && c.T < b.Length - Merge)
                .Append((T: 0.0, P: (X: b.X1, Y: b.Y1))).Append((T: b.Length, P: (X: b.X2, Y: b.Y2))).OrderBy(c => c.T).ToList();
            for (var k = 1; k < cuts.Count; k++)
                pieces.Add(b with { X1 = cuts[k - 1].P.X, Y1 = cuts[k - 1].P.Y, X2 = cuts[k].P.X, Y2 = cuts[k].P.Y });
        }

        bool Same(IfcProposedBeam a, IfcProposedBeam b) =>
            (Near(a.X1, a.Y1, b.X1, b.Y1) && Near(a.X2, a.Y2, b.X2, b.Y2)) || (Near(a.X1, a.Y1, b.X2, b.Y2) && Near(a.X2, a.Y2, b.X1, b.Y1));
        var unique = new List<IfcProposedBeam>();
        foreach (var b in pieces.Where(x => x.Length >= Merge).OrderByDescending(x => x.WallThickness))
            if (unique.FindIndex(u => Same(u, b)) is var k and >= 0)
                unique[k] = unique[k] with { Clearance = Math.Min(unique[k].Clearance, b.Clearance) };
            else
                unique.Add(b);
        return unique;
    }

    private static bool Near(double x1, double y1, double x2, double y2) => double.Hypot(x2 - x1, y2 - y1) < Merge;

    private static string F(double v) => v.ToString("0.##", System.Globalization.CultureInfo.GetCultureInfo("pt-BR"));

    /// <summary>Pé da perpendicular no trecho, ou nulo se cai fora dele.</summary>
    private static (double X, double Y)? Project((double X, double Y) p, (double X, double Y) a, (double X, double Y) b)
    {
        var len = double.Hypot(b.X - a.X, b.Y - a.Y);
        if (len < Merge)
            return null;
        var (ux, uy) = ((b.X - a.X) / len, (b.Y - a.Y) / len);
        var s = (p.X - a.X) * ux + (p.Y - a.Y) * uy;
        return s < 0 || s > len ? null : (a.X + ux * s, a.Y + uy * s);
    }

    private static bool OnSegment((double X, double Y) p, (double X, double Y) a, (double X, double Y) b) =>
        Project(p, a, b) is { } q && double.Hypot(q.X - p.X, q.Y - p.Y) < Merge;

    /// <summary>
    /// Panos fechados pelas vigas: faces do grafo plano, sem a face de fora (área negativa). Em cada nó a volta segue pela
    /// vizinha logo antes, no sentido anti-horário, da que chegou. shortcut: vigas que se cruzam sem nó não fecham pano; os
    /// pontos de pilar já caem nos cruzamentos dos eixos.
    /// </summary>
    /// <summary>
    /// Vãos entre duas paredes estruturais na mesma linha (pano de vidro, caixilho, parede de vedação no meio da fachada):
    /// pontas soltas, de frente uma para a outra, até <paramref name="maxSpan"/>, viram um trecho de viga sem parede embaixo,
    /// para o contorno do pavimento fechar e as lajes saírem.
    /// </summary>
    private static List<IfcPlanWall> Bridges(List<IfcPlanWall> walls, double maxSpan)
    {
        var bridges = new List<IfcPlanWall>();
        foreach (var storey in walls.GroupBy(w => w.Storey))
        {
            var list = storey.ToList();
            var ends = new List<((double X, double Y) P, (double X, double Y) U, IfcPlanWall W)>();
            foreach (var w in list.Where(w => w.Length > Merge))
            {
                var (ux, uy) = ((w.X2 - w.X1) / w.Length, (w.Y2 - w.Y1) / w.Length);
                ends.Add(((w.X2, w.Y2), (ux, uy), w));
                ends.Add(((w.X1, w.Y1), (-ux, -uy), w));
            }

            // ponta que segue reta noutra parede (no meio dela ou colada) não é vão
            bool Free(((double X, double Y) P, (double X, double Y) U, IfcPlanWall W) e) =>
                !list.Any(o => o != e.W && Distance((e.P.X + e.U.X * 2 * Merge, e.P.Y + e.U.Y * 2 * Merge), (o.X1, o.Y1), (o.X2, o.Y2)) <= Math.Min(o.Thickness, e.W.Thickness) / 2);
            var free = ends.Where(Free).ToList();
            foreach (var e in free)
            {
                var best = free.Where(f => f.W != e.W && f.U.X * e.U.X + f.U.Y * e.U.Y < -0.999)
                    .Select(f => (f, S: (f.P.X - e.P.X) * e.U.X + (f.P.Y - e.P.Y) * e.U.Y, D: Math.Abs(-(f.P.X - e.P.X) * e.U.Y + (f.P.Y - e.P.Y) * e.U.X)))
                    .Where(x => x.S > Merge && x.S <= maxSpan && x.D < Math.Min(e.W.Thickness, x.f.W.Thickness) / 2)
                    .OrderBy(x => x.S).Select(x => x.f).FirstOrDefault();
                // um trecho por par (o outro lado acha o mesmo par e pula), e só se nada estrutural cruza o vão
                // parede paralela que já passa pelo vão (sobreposta na mesma linha) também dispensa o trecho
                bool Covers(IfcPlanWall o) => o != e.W && o != best.W && o.Length > Merge
                    && Math.Abs(-(o.X2 - o.X1) / o.Length * e.U.Y + (o.Y2 - o.Y1) / o.Length * e.U.X) < 0.02
                    && (Distance(((e.P.X + best.P.X) / 2, (e.P.Y + best.P.Y) / 2), (o.X1, o.Y1), (o.X2, o.Y2)) < Math.Max(o.Thickness, e.W.Thickness) / 2
                        || Distance((o.X1, o.Y1), e.P, best.P) < Math.Max(o.Thickness, e.W.Thickness) / 2
                        || Distance((o.X2, o.Y2), e.P, best.P) < Math.Max(o.Thickness, e.W.Thickness) / 2);
                if (best.W is null || bridges.Any(b => Near(b.X1, b.Y1, best.P.X, best.P.Y) && Near(b.X2, b.Y2, e.P.X, e.P.Y)) || list.Any(Covers)
                    || list.Any(o => Cross(e.P, best.P, (o.X1, o.Y1), (o.X2, o.Y2)) is { } x && !Near(x.X, x.Y, e.P.X, e.P.Y) && !Near(x.X, x.Y, best.P.X, best.P.Y)))
                    continue;
                bridges.Add(new IfcPlanWall(storey.Key, null, e.P.X, e.P.Y, best.P.X, best.P.Y, Math.Min(e.W.Thickness, best.W.Thickness))
                {
                    Height = Math.Min(e.W.Height, best.W.Height),
                });
            }
        }

        return bridges;
    }

    /// <summary>Pontos de cada trecho de vigas ligadas entre si.</summary>
    private static List<List<(double X, double Y)>> Parts(List<IfcProposedBeam> beams)
    {
        var parts = new List<List<(double X, double Y)>>();
        var seen = new HashSet<IfcProposedBeam>(ReferenceEqualityComparer.Instance);
        foreach (var start in beams)
        {
            if (!seen.Add(start))
                continue;
            var pts = new List<(double X, double Y)>();
            var queue = new Queue<IfcProposedBeam>([start]);
            while (queue.TryDequeue(out var b))
                foreach (var p in new[] { (b.X1, b.Y1), (b.X2, b.Y2) })
                {
                    if (pts.Any(q => Near(q.Item1, q.Item2, p.Item1, p.Item2)))
                        continue;
                    pts.Add(p);
                    foreach (var n in beams.Where(n => (Near(n.X1, n.Y1, p.Item1, p.Item2) || Near(n.X2, n.Y2, p.Item1, p.Item2)) && seen.Add(n)))
                        queue.Enqueue(n);
                }

            parts.Add(pts);
        }

        return parts;
    }

    /// <summary>Distância (m) do ponto ao segmento, com as pontas.</summary>
    /// <summary>
    /// Contorno com todo nó de viga que cai sobre um lado dele (a menos de <see cref="Merge"/>) como vértice: a volta pelos
    /// panos tira o vértice quase alinhado, e a malha da laje ficava a décimos de milímetro do nó da viga, sem ligação.
    /// </summary>
    private static List<(double X, double Y)> WithNodes(List<(double X, double Y)> outline, List<(double X, double Y)> nodes)
    {
        var result = new List<(double X, double Y)>();
        for (var i = 0; i < outline.Count; i++)
        {
            var (a, b) = (outline[i], outline[(i + 1) % outline.Count]);
            var len = double.Hypot(b.X - a.X, b.Y - a.Y);
            result.Add(a);
            if (len < Merge)
                continue;
            result.AddRange(nodes
                .Select(p => (P: p, T: ((p.X - a.X) * (b.X - a.X) + (p.Y - a.Y) * (b.Y - a.Y)) / len))
                .Where(x => x.T > Merge && x.T < len - Merge && Distance(x.P, a, b) < Merge)
                .OrderBy(x => x.T).Select(x => x.P));
        }

        return result;
    }

    private static double Distance((double X, double Y) p, (double X, double Y) a, (double X, double Y) b)
    {
        var (dx, dy) = (b.X - a.X, b.Y - a.Y);
        var t = dx * dx + dy * dy < 1e-18 ? 0 : Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / (dx * dx + dy * dy), 0, 1);
        return double.Hypot(a.X + t * dx - p.X, a.Y + t * dy - p.Y);
    }

    /// <summary>Ponto dentro do polígono (raio horizontal).</summary>
    private static bool Inside((double X, double Y) p, IReadOnlyList<(double X, double Y)> poly)
    {
        var inside = false;
        for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
            if ((poly[i].Y > p.Y) != (poly[j].Y > p.Y)
                && p.X < (poly[j].X - poly[i].X) * (p.Y - poly[i].Y) / (poly[j].Y - poly[i].Y) + poly[i].X)
                inside = !inside;
        return inside;
    }

    internal static List<List<(double X, double Y)>> Faces(IReadOnlyList<IfcProposedBeam> beams)
    {
        var nodes = new List<(double X, double Y)>();
        int Node(double x, double y)
        {
            var k = nodes.FindIndex(q => double.Hypot(q.X - x, q.Y - y) < Merge);
            if (k >= 0)
                return k;
            nodes.Add((x, y));
            return nodes.Count - 1;
        }

        var edges = beams.Select(b => (Node(b.X1, b.Y1), Node(b.X2, b.Y2))).Where(e => e.Item1 != e.Item2)
            .Select(e => e.Item1 < e.Item2 ? e : (e.Item2, e.Item1)).Distinct().ToList();
        // Viga com ponta solta não fecha pano: sai antes, senão a volta passa por ela e repete cantos.
        for (var pruned = true; pruned;)
        {
            var degree = edges.SelectMany(e => new[] { e.Item1, e.Item2 }).CountBy(n => n).ToDictionary();
            pruned = edges.RemoveAll(e => degree[e.Item1] < 2 || degree[e.Item2] < 2) > 0;
        }

        var around = nodes.Select((_, k) => edges.SelectMany(e => e.Item1 == k ? [e.Item2] : e.Item2 == k ? new[] { e.Item1 } : [])
            .OrderBy(o => Math.Atan2(nodes[o].Y - nodes[k].Y, nodes[o].X - nodes[k].X)).ToList()).ToList();
        var used = new HashSet<(int, int)>();
        var faces = new List<List<(double X, double Y)>>();
        foreach (var start in edges.SelectMany(e => new[] { e, (e.Item2, e.Item1) }))
        {
            if (used.Contains(start))
                continue;
            var loop = new List<int>();
            var (u, v) = start;
            while (used.Add((u, v)))
            {
                loop.Add(u);
                var ring = around[v];
                var w = ring[(ring.IndexOf(u) - 1 + ring.Count) % ring.Count];
                (u, v) = (v, w);
            }

            if ((u, v) != start || loop.Count < 3)
                continue;
            // Cantos no meio de um lado reto (pilar intermediário) saem do contorno da laje; um fio fora da reta, ficam: a borda
            // da laje passa pelos mesmos nós das vigas.
            var poly = loop.Select(n => nodes[n]).ToList();
            poly = poly.Where((p, k) => Project(p, poly[(k - 1 + poly.Count) % poly.Count], poly[(k + 1) % poly.Count]) is not { } q
                || double.Hypot(q.X - p.X, q.Y - p.Y) > 1e-6).ToList();
            if (poly.Count >= 3 && poly.Distinct().Count() == poly.Count && Area(poly) > 1e-3)
                faces.Add(poly);
        }

        return faces;
    }

    private static double Area(List<(double X, double Y)> p) =>
        p.Select((a, k) => a.X * p[(k + 1) % p.Count].Y - p[(k + 1) % p.Count].X * a.Y).Sum() / 2;

    /// <summary>Menor e maior vão do pano: lados do retângulo envolvente alinhado ao lado mais comprido.</summary>
    private static (double Short, double Long) Spans(List<(double X, double Y)> p)
    {
        var (a, b) = Enumerable.Range(0, p.Count).Select(k => (p[k], p[(k + 1) % p.Count]))
            .MaxBy(e => double.Hypot(e.Item2.X - e.Item1.X, e.Item2.Y - e.Item1.Y));
        var len = double.Hypot(b.X - a.X, b.Y - a.Y);
        var (ux, uy) = ((b.X - a.X) / len, (b.Y - a.Y) / len);
        var s = p.Select(q => (q.X - a.X) * ux + (q.Y - a.Y) * uy).ToList();
        var t = p.Select(q => -(q.X - a.X) * uy + (q.Y - a.Y) * ux).ToList();
        var (l1, l2) = (s.Max() - s.Min(), t.Max() - t.Min());
        return (Math.Min(l1, l2), Math.Max(l1, l2));
    }

    /// <summary>Leva a ponta ao eixo da parede mais perto que ela encosta de lado (dentro da meia espessura das duas mais a folga).</summary>
    private static (double X, double Y) Snap((double X, double Y) p, double thickness,
        List<((double X, double Y) A, (double X, double Y) B, double Thickness)> axes, int self)
    {
        var best = p;
        var bestD = double.MaxValue;
        for (var k = 0; k < axes.Count; k++)
        {
            if (k == self)
                continue;
            var (a, b, t) = axes[k];
            var len = double.Hypot(b.X - a.X, b.Y - a.Y);
            if (len < Merge)
                continue;
            var (ux, uy) = ((b.X - a.X) / len, (b.Y - a.Y) / len);
            // Só ponta ao lado da outra parede (encontro); ponta além da ponta dela é canto e já fica onde está.
            var s = (p.X - a.X) * ux + (p.Y - a.Y) * uy;
            if (s < -Merge || s > len + Merge)
                continue;
            s = Math.Clamp(s, 0, len);
            var q = (X: a.X + ux * s, Y: a.Y + uy * s);
            var d = double.Hypot(p.X - q.X, p.Y - q.Y);
            if (d <= (thickness + t) / 2 + Merge && d < bestD)
                (best, bestD) = (q, d);
        }

        return best;
    }

    /// <summary>Cruzamento de dois trechos (com a folga nas pontas); nulo se paralelos ou fora.</summary>
    private static (double X, double Y)? Cross((double X, double Y) a, (double X, double Y) b, (double X, double Y) c, (double X, double Y) d)
    {
        var (rx, ry, sx, sy) = (b.X - a.X, b.Y - a.Y, d.X - c.X, d.Y - c.Y);
        var den = rx * sy - ry * sx;
        var (lr, ls) = (double.Hypot(rx, ry), double.Hypot(sx, sy));
        if (Math.Abs(den) < 1e-9 * lr * ls)
            return null;
        var t = ((c.X - a.X) * sy - (c.Y - a.Y) * sx) / den;
        var u = ((c.X - a.X) * ry - (c.Y - a.Y) * rx) / den;
        var (et, eu) = (Merge / lr, Merge / ls);
        return t < -et || t > 1 + et || u < -eu || u > 1 + eu ? null : (a.X + t * rx, a.Y + t * ry);
    }
}
