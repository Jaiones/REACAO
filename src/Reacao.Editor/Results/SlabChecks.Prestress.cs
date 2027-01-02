using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Beams;
using Reacao.Codes.Concrete.Slabs;
using Reacao.Core.Model;
using Reacao.Core.Preprocessing;

namespace Reacao.Editor.Results;

/// <summary>
/// Pior tensão de uma laje protendida numa situação (ato ou combinação de serviço), nas cascas da laje e nas duas
/// direções, kN/m² (tração positiva).
/// </summary>
public sealed record PrestressedSlabRow(int Plate, string Name, string Combination, SlabStressCheck Check, double X, double Y, char Direction)
{
    public bool Ok => Check.Ok;
}

/// <summary>
/// Seção de laje protendida no ELU numa faixa perpendicular aos cabos (direção 'x' ou 'y'), em <paramref name="Station"/>
/// (coordenada global ao longo dos cabos). Md e Miso em kN·m na largura <paramref name="Width"/> da faixa; Md já sem o
/// isostático (só o hiperestático do cabo, com o γp da combinação). As em m² por metro, na face tracionada.
/// <paramref name="Strip"/> é "pilar", "central" ou "laje" (largura toda, sem pilares), de <paramref name="From"/> a
/// <paramref name="To"/> na coordenada transversal.
/// </summary>
public sealed record PrestressedUltimateRow(int Plate, string Name, string Combination, char Direction, double Station, double Width,
    bool Top, double Md, double Miso, double Ap, PrestressedFlexure Result, string Strip = "laje", double From = 0, double To = 0)
{
    /// <summary>Cálculo atende e, com malha gravada (formato 34) na face e direção, ela cobre a passiva necessária.</summary>
    public bool Ok => Result.Ok && !(Result.As > (AdoptedAs ?? double.PositiveInfinity) + 1e-12);

    /// <summary>Passiva da malha gravada na faixa (m², a camada da face tracionada na direção); nula sem malha gravada.</summary>
    public double? AdoptedAs { get; init; }

    public double AsPerMeter => Result.As / Width;

    /// <summary>Vão entre as linhas de apoio da estação (m; ∞ em balanço), o ℓ de ℓ/dp do 17.2.2 c.</summary>
    public double Span { get; init; } = double.PositiveInfinity;

    /// <summary>Altura útil dos cabos do lado tracionado (m); sem cabo, a da passiva.</summary>
    public double Dp { get; init; }

    /// <summary>Direção sem nenhum cabo: a faixa trabalha como concreto armado, com a mínima da Tabela 19.1.</summary>
    public bool Reinforced { get; init; }

    /// <summary>γn da laje em balanço (Tabela 13.2), já no Md.</summary>
    public double GammaN { get; init; } = 1;
}

/// <summary>
/// Cortante sem estribos (19.4.1) de uma faixa da laje protendida, por metro (kN/m), na pior estação e combinação última. <paramref name="Vsd"/> é a líquida,
/// com o alívio do cabo inclinado; <paramref name="SigmaCp"/>, a compressão média da faixa (kN/m²).
/// </summary>
public sealed record PrestressedShearRow(int Plate, string Name, string Combination, char Direction, double Station, string Strip, double From, double To,
    double Vsd, double SigmaCp, double Vrd1)
{
    /// <summary>Espessura da laje e a mínima: 15 cm sobre vigas (13.2.4.1 f), 16 na lisa e 14 com capitel, m.</summary>
    public (double H, double Minimum) Thickness { get; init; }

    public double Utilization => Vrd1 > 0 ? Vsd / Vrd1 : double.PositiveInfinity;
    public bool ThicknessOk => Thickness.H >= Thickness.Minimum - 1e-9;
    public bool Ok => Utilization <= 1 + 1e-9 && ThicknessOk;
}

/// <summary>
/// Abertura de fissuras de laje com protensão parcial (ELS-W) numa faixa e estação, na combinação frequente: N e M somados
/// na largura (kN, kN·m), armadura passiva As (m², a do ELU ou a mínima da Tabela 19.1) e σs no estádio II com N, kN/m².
/// </summary>
public sealed record PrestressedCrackRow(int Plate, string Name, string Combination, char Direction, double Station, string Strip,
    double From, double To, bool Top, double N, double M, double As, double SteelStress, double Wk, double WkLimit)
{
    public bool Ok => Wk <= WkLimit + 1e-12;

    /// <summary>φ da passiva usado no wk (m): o da camada adotada ou 10 mm.</summary>
    public double Diameter { get; init; }

    /// <summary>Espaçamento da camada adotada (m); nulo = passiva do ELU (sem malha gravada).</summary>
    public double? Spacing { get; init; }
}

/// <summary>
/// Flecha de laje protendida na quase permanente (m): a elástica do cálculo com a protensão depois de todas as perdas,
/// vezes (1 + φ) da fluência (17.3.2.1.3), contra ℓ/250 (Tabela 13.3), com ℓ o maior vão entre linhas de pilares (sem
/// pilares, o menor lado da laje). <paramref name="Stiffness"/>: Ic/Ieq da faixa mais tracionada na combinação (1 sem
/// fissura), que multiplica a elástica junto com (1 + φ).
/// </summary>
public sealed record PrestressedDeflectionRow(int Plate, string Name, string Combination, double Span, double Elastic, double Creep,
    double Deflection, double Limit, double Stiffness = 1)
{
    public bool Uncracked => Stiffness <= 1 + 1e-9;
    public bool Ok => Deflection <= Limit + 1e-12;
}

public static partial class SlabChecks
{
    /// <summary>
    /// Tensões das lajes de concreto com cabos (formato 35) pelo <see cref="PrestressedSlabStresses"/>: o ato com 1,1 vez o
    /// caso dos cabos mais os casos com peso próprio, e cada combinação de serviço calculada com a protensão depois de
    /// todas as perdas (o caso dos cabos já vem com as imediatas; tira-se LongTermLosses da parcela dele). Os esforços
    /// das cascas trazem o isostático e o hiperestático juntos. Laje sem viga no plano conta como lisa (Nota 2 da Tabela
    /// 13.4). N e M são os médios de cada faixa de pilar e central (<see cref="Strips"/>) em cada fila de cascas, como no
    /// ELU e no ELS-W: o pico da casca sobre o pilar depende da malha. As filas de cascas dentro de um pilar da faixa ficam
    /// de fora (a tensão vale da face para fora). Uma linha por laje e situação, com a estação (X, Y no centro da faixa) e a
    /// direção que governam.
    /// shortcut: o ato soma os casos com peso próprio inteiros; perdas progressivas e nível pelo pior cabo do caso.
    /// </summary>
    public static IReadOnlyList<PrestressedSlabRow> Prestressed(StructuralModel document, ResultSet set)
    {
        var rows = new List<PrestressedSlabRow>();
        if (set.Plumb is null)
            return rows;
        Reacao.Solver.IResultState? StateOf(string name, ResultKind kind) => set.States.FirstOrDefault(s => s.Name == name && s.Kind == kind)?.State;

        foreach (var plate in document.Plates.Where(p => p.Kind == PlateKind.Slab && p.Tendons is { Count: > 0 } && Reacao.Codes.Concrete.ConcreteMemberDesigner.IsConcrete(p.Material)))
        {
            if (Fck(plate.Material) is not { } fck)
                continue;
            var tendons = plate.Tendons!;
            var cases = tendons.GroupBy(t => t.LoadCase).ToDictionary(g => g.Key, g => (Losses: g.Max(t => t.LongTermLosses), Level: g.Min(t => t.Prestressing), Age: g.Min(t => t.TransferAge ?? 28)));
            var level = cases.Values.Min(v => v.Level); // Complete < Limited < Partial: o mais exigente
            var shells = ShellsOf(set.Plumb, plate);
            if (shells.Count == 0)
                continue; // laje fora do resultado: sem linha, e o memorial avisa
            var flat = !document.Members.Any(m => document.EffectiveDesign(m).Role == MemberRole.Beam && OnPlane(plate, m.Start) && OnPlane(plate, m.End));

            // Faixas de pilar e centrais em cada direção, como no ELU: as tensões saem de N e M médios na faixa, não do pico
            // da casca sobre o pilar, que cresce sem limite ao refinar a malha.
            var layouts = new[] { 'x', 'y' }.Select(direction => (Direction: direction, Strips: new StripCuts(document, plate, shells, direction))).ToList();

            // N e M médios (por metro) de uma soma de estados (estado, fator) em cada faixa e estação.
            IEnumerable<(char Direction, Vector3 At, double N, double M)> Sum(IReadOnlyList<(Reacao.Solver.IResultState State, double Factor)> terms) =>
                layouts.SelectMany(l => l.Strips.Cuts.Select(c =>
                {
                    var (n, m) = (0.0, 0.0);
                    foreach (var (state, k) in terms)
                    {
                        var f = l.Strips.Sum(c, state);
                        (n, m) = (n + k * f.N, m + k * f.M);
                    }

                    return (l.Direction, l.Strips.Axis * c.Station + l.Strips.Cross * ((c.Band.From + c.Band.To) / 2), n / c.Width, m / c.Width);
                }));

            void Worst(string combination, IEnumerable<(char Direction, Vector3 At, double N, double M)> forces,
                Func<double, double, IEnumerable<SlabStressCheck>> check)
            {
                var worst = forces.SelectMany(f => check(f.N, f.M).Select(c => (f, Check: c)))
                    .GroupBy(x => x.Check.Situation)
                    .Select(g => g.MaxBy(x => x.Check.Utilization));
                foreach (var (f, c) in worst)
                    rows.Add(new PrestressedSlabRow(plate.Id, (string.IsNullOrEmpty(plate.Name) ? $"L{plate.Id}" : NameOf(document, plate)), combination, c,
                        f.At.X, f.At.Y, f.Direction));
            }

            // Ato: 1,1·cabos + casos com peso próprio.
            var transfer = cases.Keys.Select(c => (State: StateOf(c, ResultKind.Case), Factor: 1.1))
                .Concat(document.LoadCases.Where(c => c.IncludeSelfWeight && !cases.ContainsKey(c.Name)).Select(c => (State: StateOf(c.Name, ResultKind.Case), Factor: 1.0)))
                .ToList();
            if (transfer.All(t => t.State is not null))
            {
                var age = cases.Values.Min(v => v.Age);
                Worst("ato", Sum([.. transfer.Select(t => (t.State!, t.Factor))]), (n, m) => [PrestressedSlabStresses.Transfer(n, m, plate.Thickness, fck, age)]);
            }

            foreach (var combination in document.Combinations.Where(c => c.Kind is CombinationKind.ServiceQuasiPermanent or CombinationKind.ServiceFrequent or CombinationKind.ServiceRare))
            {
                if (StateOf(combination.Name, ResultKind.Combination) is not { } state)
                    continue;
                var terms = new List<(Reacao.Solver.IResultState, double)> { (state, 1.0) };
                foreach (var (loadCase, factor) in combination.Terms.Where(t => cases.ContainsKey(t.Case.Name)))
                {
                    if (StateOf(loadCase.Name, ResultKind.Case) is { } tendon)
                        terms.Add((tendon, -factor * cases[loadCase.Name].Losses));
                }

                Worst(combination.Name, Sum(terms), (n, m) => PrestressedSlabStresses.Service(n, m, plate.Thickness, fck, level, combination.Kind, flat));
            }
        }

        return rows;
    }

    /// <summary>
    /// ELU das lajes com cabos (formato 35) por faixas: em cada estação (centro de cada fila de cascas) o momento das cascas
    /// é somado em cada faixa de pilar e central (<see cref="Strips"/>, Figura 14.9 da NBR 6118:2023) com os cabos que
    /// passam nela; do caso dos cabos (calculado pelo Motor com as perdas imediatas) fica só o
    /// hiperestático, caso − γp·Σ P·e, reduzido pelas perdas progressivas, e o isostático passa para o lado resistente e a seção é dimensionada pelo <see cref="PrestressedSlabFlexure"/> com os cabos do
    /// lado tracionado. Os momentos das cascas já trazem a concentração junto aos pilares, então não se usam as
    /// porcentagens do 14.7.8 (que são do pórtico múltiplo). Pior estação por laje, direção, faixa, face e combinação última.
    /// shortcut: ℓ/dp pelo vão entre apoios da estação (∞ em balanço); o cabo sem área só entra como carga, sem resistência.
    /// </summary>
    /// <summary>Vão entre as linhas de apoio que cercam a estação; ∞ fora delas (balanço ou sem pilares), o que dá o
    /// acréscimo menor de 17.2.2 c, a favor da segurança.</summary>
    internal static double SpanAt(IReadOnlyList<double> supports, double station)
    {
        for (var i = 0; i + 1 < supports.Count; i++)
            if (station >= supports[i] - 1e-9 && station <= supports[i + 1] + 1e-9)
                return supports[i + 1] - supports[i];
        return double.PositiveInfinity;
    }

    // A estação que governa: a que não fecha, depois a de maior armadura e, com a mesma (nenhuma ou a mínima), a de maior momento.
    private static (bool Fails, double As, double Md) Severity(PrestressedFlexure r, double md) => (!r.Ok, r.Ok ? Math.Round(r.As, 9) : 0, md);

    public static IReadOnlyList<PrestressedUltimateRow> PrestressedUltimate(StructuralModel document, ResultSet set)
    {
        var rows = new List<PrestressedUltimateRow>();
        if (set.Plumb is null)
            return rows;
        var ultimate = new ResultDesignForces(set).Combinations.Where(c => c.Ultimate).Select(c => c.Name).ToList();
        foreach (var plate in document.Plates.Where(p => p.Kind == PlateKind.Slab && p.Tendons is { Count: > 0 } && Reacao.Codes.Concrete.ConcreteMemberDesigner.IsConcrete(p.Material)))
        {
            var cover = Criteria(document, plate).NominalCover(ConcreteKind.Reinforced, CoverElement.Slab);
            if (Fck(plate.Material) is not { } fck)
                continue;
            var concrete = new ConcreteDesignParameters(fck);
            var saved = Reacao.Codes.Concrete.ConcreteMemberDesigner.SlabLayers(document, plate.Id); // só as gravadas
            var h = plate.Thickness;
            var shells = ShellsOf(set.Plumb, plate);
            if (shells.Count == 0)
                continue; // laje fora do resultado: sem linha, e o memorial avisa
            var gammaN = OverhangFactor(document, plate, shells);
            foreach (var direction in new[] { 'x', 'y' })
            {
                var strips = new StripCuts(document, plate, shells, direction);
                // Cabo oblíquo entra nas duas direções com a componente de cada uma. Sem cabo na direção, a faixa é de concreto armado.
                var tendons = plate.Tendons!.Where(t => t.Area is > 0 && t.Path.Count >= 2 && t.Eccentricities.Count == t.Path.Count).ToList();
                var forces = tendons.ToDictionary(t => t, t => SegmentForces(plate, t));
                var reinforced = !tendons.Any(t => Math.Abs(strips.Along(t.Path[^1] - t.Path[0])) > 0.02 * (t.Path[^1] - t.Path[0]).Length);
                foreach (var combination in ultimate)
                {
                    if (set.States.FirstOrDefault(s => s.Name == combination && s.Kind == ResultKind.Combination)?.State is not { } state)
                        continue;
                    // Casos dos cabos na combinação, com o γp de cada um.
                    var tendonTerms = (document.Combinations.FirstOrDefault(c => c.Name == combination)?.Terms ?? [])
                        .Where(t => plate.Tendons!.Any(k => k.LoadCase == t.Case.Name))
                        .Select(t => (State: set.States.FirstOrDefault(s => s.Name == t.Case.Name && s.Kind == ResultKind.Case)?.State, t.Factor, t.Case.Name))
                        .Where(t => t.State is not null).ToList();
                    foreach (var cutAt in strips.Cuts)
                    {
                        var (station, bandIndex, band, _, width, _) = cutAt;
                        // Cabo na divisa de duas faixas: metade para cada uma (inteiro numa só, faixas simétricas saíam diferentes).
                        double Share(double v) => v < band.From - 1e-6 || v > band.To + 1e-6 ? 0
                            : (bandIndex > 0 && v < band.From + 1e-6) || (bandIndex < strips.LastBand && v > band.To - 1e-6) ? 0.5 : 1;
                        var total = strips.Sum(cutAt, state).M;
                        var caseTotal = tendonTerms.Sum(t => t.Factor * strips.Sum(cutAt, t.State!).M);
                        // Cabos que cortam a estação: força e excentricidade interpoladas no trecho.
                        List<(double P, double E, SlabTendon T, double Ap, double Factor)> At(double at)
                        {
                            var cut = new List<(double P, double E, SlabTendon T, double Ap, double Factor)>();
                            foreach (var t in tendons)
                            {
                                for (var i = 0; i + 1 < t.Path.Count; i++)
                                {
                                    var (s0, s1) = (strips.Along(t.Path[i]), strips.Along(t.Path[i + 1]));
                                    if ((at - s0) * (at - s1) > 0 || s0 == s1)
                                        continue;
                                    var k = (at - s0) / (s1 - s0);
                                    var share = Share(strips.Across(t.Path[i]) + k * (strips.Across(t.Path[i + 1]) - strips.Across(t.Path[i])))
                                        * Math.Abs(s1 - s0) / (t.Path[i + 1] - t.Path[i]).Length;
                                    if (share == 0)
                                        break;
                                    var factor = tendonTerms.Where(x => x.Name == t.LoadCase).Sum(x => x.Factor);
                                    cut.Add((share * forces[t][i], t.Eccentricities[i] + k * (t.Eccentricities[i + 1] - t.Eccentricities[i]), t, share * t.Area!.Value, factor));
                                    break;
                                }
                            }

                            return cut;
                        }

                        var cut = At(station);
                        // O caso dos cabos vem com as perdas imediatas: hiperestático = caso − isostático imediato, reduzido pelas
                        // progressivas (também na faixa por onde nenhum cabo passa); o isostático sai do momento e vai para o lado resistente com P∞.
                        // Na face do apoio as duas parcelas seguem a mesma reta: a diferença delas não vê a curva do cabo.
                        var hyperstatic = caseTotal - cutAt.Line.Sum(l => l.Weight * At(l.Station).Sum(c => c.Factor * c.P * c.E));
                        var factor1 = gammaN(cutAt);
                        var md = factor1 * (total - caseTotal + hyperstatic * (1 - plate.Tendons!.Max(t => t.LongTermLosses)));
                        foreach (var i in Enumerable.Range(0, cut.Count))
                            cut[i] = cut[i] with { P = cut[i].P * (1 - cut[i].T.LongTermLosses) };
                        var miso = cut.Sum(c => c.P * c.E);
                        foreach (var top in new[] { false, true })
                        {
                            var m = top ? -md : md;
                            if (m <= 0)
                                continue;
                            // Cabos do lado tracionado: dp = h/2 + |e|.
                            var active = cut.Where(c => top ? c.E > 0 : c.E < 0).ToList();
                            var ap = active.Sum(c => c.Ap);
                            var d = h - cover - Bar / 2 - (direction == 'y' ? Bar : 0); // x por fora, y por dentro
                            var dp = ap > 0 ? active.Sum(c => c.Ap * (h / 2 + Math.Abs(c.E))) / ap : d;
                            var span = SpanAt(strips.Supports, station);
                            double sigmaPd = 0;
                            if (ap > 0)
                            {
                                // Cada cabo com o seu aço e a sua aderência; o acréscimo do não aderente é pela área toda da faixa.
                                var increase = PrestressedSlabFlexure.UnbondedIncrease(fck, ap, width, dp, span / dp);
                                sigmaPd = active.Sum(c => c.Ap * PrestressedSlabFlexure.SigmaPd(c.T.Bonded, c.P / c.Ap, increase,
                                    c.T.Fpyk ?? 0.9 * (c.T.Fptk ?? 1_900_000))) / ap; // CP-190 RB quando não informado
                            }

                            var r = PrestressedSlabFlexure.Design(m, width, d, dp, ap, sigmaPd, concrete);
                            if (reinforced && r.Ok)
                                r = r with { As = Math.Max(r.As, width * SlabMinimumSteel.PerMeter(top ? SlabSteelPosition.Negative : SlabSteelPosition.PositiveTwoWay, h, d, concrete)) };
                            var row = new PrestressedUltimateRow(plate.Id, (string.IsNullOrEmpty(plate.Name) ? $"L{plate.Id}" : NameOf(document, plate)), combination, direction, station, width, top, m, miso, ap, r,
                                band.Kind, band.From, band.To)
                            {
                                Span = span,
                                Dp = dp,
                                Reinforced = reinforced,
                                GammaN = factor1,
                                AdoptedAs = (direction, top) switch
                                {
                                    ('x', false) => saved.BottomX, ('y', false) => saved.BottomY, ('x', true) => saved.TopX, _ => saved.TopY,
                                } is { } layer ? layer.AreaPerMeter * width : null,
                            };
                            var same = rows.FindIndex(x => x.Plate == plate.Id && x.Direction == direction && x.Top == top && x.Combination == combination
                                && x.From == band.From && x.To == band.To);
                            if (same < 0)
                                rows.Add(row);
                            else if (Severity(r, m).CompareTo(Severity(rows[same].Result, rows[same].Md)) > 0)
                                rows[same] = row;
                        }
                    }
                }
            }
        }

        return rows;
    }

    // γn da laje em balanço (Tabela 13.2) em cada corte: a média das cascas dele, com o fator nas que estão no trecho em balanço.
    private static Func<StripCut, double> OverhangFactor(StructuralModel document, Plate plate, IReadOnlyList<ShellElement> shells)
    {
        var gammaN = SlabGeometry.CantileverGammaN(Math.Max(plate.Thickness, 0.10));
        var overhangs = gammaN > 1 ? Overhangs(document, plate) : [];
        if (overhangs.Count == 0)
            return _ => 1;
        var normal = PlaneGeometry.Normal(plate.Outline);
        var beyond = shells.Where(s => overhangs.Any(o => Inside(o, s.LocalAxes().Item4, normal))).Select(s => s.Id).ToHashSet();
        return cut => 1 + (gammaN - 1) * cut.Shells.Where(x => beyond.Contains(x.Shell.Id)).Sum(x => x.Width) / cut.Width;
    }

    /// <summary>
    /// Força cortante sem armadura transversal (19.4.1) das lajes com cabos, na mesma divisão em faixas do ELU de flexão: a pior seção de cada faixa, a partir de d da
    /// face do apoio, entre as combinações últimas. VSd vem do equilíbrio da faixa (<see cref="StripCuts.Shear"/>) com a protensão depois de todas as perdas, que já
    /// traz o alívio do cabo inclinado; em VRd1 entram o σcp médio da faixa e nenhuma armadura (ρ1 = 0, a favor da segurança). A punção (19.5) é à parte.
    /// shortcut: cabo ancorado no meio da laje com excentricidade dá um degrau de momento que entra como cortante; tratar se aparecer.
    /// </summary>
    public static IReadOnlyList<PrestressedShearRow> PrestressedShear(StructuralModel document, ResultSet set)
    {
        var rows = new List<PrestressedShearRow>();
        if (set.Plumb is null)
            return rows;
        var ultimate = new ResultDesignForces(set).Combinations.Where(c => c.Ultimate).Select(c => c.Name).ToList();
        foreach (var plate in document.Plates.Where(p => p.Kind == PlateKind.Slab && p.Tendons is { Count: > 0 } && ConcreteMemberDesigner.IsConcrete(p.Material)))
        {
            var shells = ShellsOf(set.Plumb, plate);
            if (Fck(plate.Material) is not { } fck || shells.Count == 0)
                continue;
            var (concrete, h, cover) = (new ConcreteDesignParameters(fck), plate.Thickness, Criteria(document, plate).NominalCover(ConcreteKind.Reinforced, CoverElement.Slab));
            var gammaN = OverhangFactor(document, plate, shells);
            var use = FlatUse(document, plate, ColumnsOn(document, plate));
            var thickness = (h, use == SolidSlabUse.Roof ? 0.15 : SlabGeometry.MinimumThickness(use));
            foreach (var direction in new[] { 'x', 'y' })
            {
                var strips = new StripCuts(document, plate, shells, direction);
                var d = h - cover - Bar / 2 - (direction == 'y' ? Bar : 0);
                for (var band = 0; band <= strips.LastBand; band++)
                {
                    PrestressedShearRow? worst = null;
                    var panels = strips.ShearPanels(band, d).ToList();
                    foreach (var combination in ultimate)
                    {
                        if (set.States.FirstOrDefault(s => s.Name == combination && s.Kind == ResultKind.Combination)?.State is not { } state)
                            continue;
                        List<(Reacao.Solver.IResultState State, double Factor)> terms = [(state, 1), .. (document.Combinations.FirstOrDefault(c => c.Name == combination)?.Terms ?? [])
                            .Where(t => plate.Tendons!.Any(k => k.LoadCase == t.Case.Name))
                            .Select(t => (set.States.FirstOrDefault(s => s.Name == t.Case.Name && s.Kind == ResultKind.Case)?.State,
                                -t.Factor * plate.Tendons!.Where(k => k.LoadCase == t.Case.Name).Max(k => k.LongTermLosses))).Where(t => t.State is not null).Select(t => (t.State!, t.Item2))];
                        double V(StripCut a, StripCut b) => terms.Sum(t => t.Factor * strips.Shear(a, b, t.State));
                        foreach (var (a, b, at, next) in panels)
                        {
                            var v = V(a, b);
                            if (next is var (a2, b2))
                                v += (V(a2, b2) - v) * (2 * at - a.Station - b.Station) / (a2.Station + b2.Station - a.Station - b.Station);
                            var sigma = -terms.Sum(t => t.Factor * (strips.Sum(a, t.State).N / a.Width + strips.Sum(b, t.State).N / b.Width)) / 2 / h;
                            var row = new PrestressedShearRow(plate.Id, string.IsNullOrEmpty(plate.Name) ? $"L{plate.Id}" : NameOf(document, plate), combination, direction, at,
                                strips.Cuts.First(c => c.BandIndex == band).Band is var strip ? strip.Kind : "", strip.From, strip.To,
                                Math.Max(gammaN(a), gammaN(b)) * Math.Abs(v) / a.Width, sigma, Math.Max(0, SlabShear.VRd1(1, d, 0, concrete, sigma))) { Thickness = thickness };
                            if (worst is null || row.Utilization > worst.Utilization)
                                worst = row;
                        }
                    }

                    if (worst is not null)
                        rows.Add(worst);
                }
            }
        }

        return rows;
    }

    /// <summary>
    /// Flecha das lajes com cabos (<see cref="PrestressedDeflectionRow"/>): maior deslocamento vertical dos nós da laje
    /// na combinação quase permanente, tirada a parcela das perdas progressivas do caso dos cabos (como nas tensões),
    /// vezes (1 + φ) com φ da Tabela 8.1 (espessura fictícia h, idade e umidade do critério) e vezes Ic/Ieq da faixa mais
    /// tracionada da combinação (<see cref="PrestressedSlabStresses.CrackedFactor"/>, passiva adotada ou, sem ela, metade
    /// da mínima da Tabela 19.1, piso da laje protendida).
    /// shortcut: um fator para a laje inteira, o da pior faixa; refinar por região se as lajes grandes saírem conservadoras.
    /// shortcut: deslocamento total dos nós (inclui o encurtamento dos pilares); fissurada não recalcula pela rigidez de Branson.
    /// </summary>
    public static IReadOnlyList<PrestressedDeflectionRow> PrestressedDeflection(StructuralModel document, ResultSet set)
    {
        var rows = new List<PrestressedDeflectionRow>();
        if (set.Plumb is null)
            return rows;
        var stresses = Prestressed(document, set);
        Reacao.Solver.IResultState? StateOf(string name, ResultKind kind) => set.States.FirstOrDefault(s => s.Name == name && s.Kind == kind)?.State;
        foreach (var plate in document.Plates.Where(p => p.Kind == PlateKind.Slab && p.Tendons is { Count: > 0 } && Reacao.Codes.Concrete.ConcreteMemberDesigner.IsConcrete(p.Material)))
        {
            var criteria = Criteria(document, plate);
            if (Fck(plate.Material) is not { } fck)
                continue;
            var losses = plate.Tendons!.GroupBy(t => t.LoadCase).ToDictionary(g => g.Key, g => g.Max(t => t.LongTermLosses));
            var first = (long)plate.Id * AnalysisModel.PlateShellBlock;
            var nodes = set.Plumb.Shells.Where(s => s.Id > first && s.Id <= first + AnalysisModel.PlateShellBlock).SelectMany(s => s.Nodes).Select(n => n.Id).Distinct().ToList();
            if (nodes.Count == 0)
                continue; // fora do resultado: sem isto a flecha saía 0 e atendia
            var columns = document.Nodes.Where(n => OnPlane(plate, n) && document.Members.Any(m => (m.Start == n || m.End == n) && IsColumn(document, m))).ToList();
            double Largest(IEnumerable<double> v)
            {
                var c = v.Select(x => Math.Round(x, 3)).Distinct().Order().ToList();
                return c.Zip(c.Skip(1), (a, b) => b - a).DefaultIfEmpty(0).Max();
            }

            var (axisX, axisY, _) = plate.DesignAxes();
            var span = Math.Max(Largest(columns.Select(n => Vector3.Dot(new Vector3(n.X, n.Y, n.Z), axisX))), Largest(columns.Select(n => Vector3.Dot(new Vector3(n.X, n.Y, n.Z), axisY))));
            if (span <= 0)
                span = Math.Min(plate.Outline.Max(p => p.X) - plate.Outline.Min(p => p.X), plate.Outline.Max(p => p.Y) - plate.Outline.Min(p => p.Y));
            var creep = Reacao.Codes.Concrete.ConcreteCreep.Coefficient(Math.Clamp(fck, 20, 90), criteria.Humidity, 100 * plate.Thickness, criteria.LoadingAge);
            var concrete = new ConcreteDesignParameters(fck);
            var cover = criteria.NominalCover(ConcreteKind.Reinforced, CoverElement.Slab);
            var h = plate.Thickness;
            var dMin = h - cover - 0.005;
            var min = 0.5 * Reacao.Codes.Concrete.Beams.RectangularBeamFlexure.MinimumSteel(1, h, dMin, concrete, 500_000 / 1.15);
            var (bx, _, tx, _) = Reacao.Codes.Concrete.ConcreteMemberDesigner.SlabLayers(document, plate.Id, (min, min, min, min));
            double Factor(PrestressedSlabRow r)
            {
                var layer = r.Check.Top > r.Check.Bottom ? tx : bx;
                var (area, d) = layer is null ? (min, dMin) : (layer.AreaPerMeter, h - cover - layer.Diameter / 2);
                return PrestressedSlabStresses.CrackedFactor(r.Check.Top, r.Check.Bottom, h, d, area, concrete, plate.Material.ElasticModulus);
            }
            foreach (var combination in document.Combinations.Where(c => c.Kind == CombinationKind.ServiceQuasiPermanent))
            {
                if (StateOf(combination.Name, ResultKind.Combination) is not { } state)
                    continue;
                var terms = new List<(Reacao.Solver.IResultState State, double Factor)> { (state, 1.0) };
                foreach (var (loadCase, factor) in combination.Terms.Where(t => losses.ContainsKey(t.Case.Name)))
                {
                    if (StateOf(loadCase.Name, ResultKind.Case) is { } tendon)
                        terms.Add((tendon, -factor * losses[loadCase.Name]));
                }

                var elastic = nodes.Select(id => Math.Abs(terms.Sum(t => t.Factor * t.State.Displacement(id).Uz))).DefaultIfEmpty(0).Max();
                var stiffness = stresses.Where(r => r.Plate == plate.Id && r.Combination == combination.Name).Select(Factor).DefaultIfEmpty(1).Max();
                rows.Add(new PrestressedDeflectionRow(plate.Id, string.IsNullOrEmpty(plate.Name) ? $"L{plate.Id}" : NameOf(document, plate), combination.Name,
                    span, elastic, creep, elastic * stiffness * (1 + creep), span / 250, stiffness));
            }
        }

        return rows;
    }

    /// <summary>
    /// ELS-W das lajes com protensão parcial apoiadas em vigas (Tabela 13.4: wk ≤ 0,2 mm na frequente; a laje lisa fica só
    /// com o ELS-F, Nota 2): nas mesmas faixas e estações do ELU, N e M da combinação frequente com a protensão depois de
    /// todas as perdas, a passiva da faixa e σs pelo <see cref="PrestressedSlabCracking"/>; wk pelo 17.3.3.2 com Acr até
    /// 7,5φ, sem passar de h/2. A passiva é a malha adotada (formato 34, φ e espaçamento da camada, x por fora e y por
    /// dentro) e, sem ela, a do ELU com piso na mínima da Tabela 19.1 com a ativa e φ de 10 mm.
    /// Pior estação por faixa, face e combinação.
    /// shortcut: malha adotada uniforme na laje (sem reforço de faixa); cabo aderente também tratado como força externa.
    /// </summary>
    public static IReadOnlyList<PrestressedCrackRow> PrestressedCracking(StructuralModel document, ResultSet set)
    {
        var rows = new List<PrestressedCrackRow>();
        if (set.Plumb is null)
            return rows;
        var ultimate = PrestressedUltimate(document, set);
        Reacao.Solver.IResultState? StateOf(string name, ResultKind kind) => set.States.FirstOrDefault(s => s.Name == name && s.Kind == kind)?.State;
        foreach (var plate in document.Plates.Where(p => p.Kind == PlateKind.Slab && p.Tendons is { Count: > 0 } && Reacao.Codes.Concrete.ConcreteMemberDesigner.IsConcrete(p.Material)))
        {
            var cover = Criteria(document, plate).NominalCover(ConcreteKind.Reinforced, CoverElement.Slab);
            if (Fck(plate.Material) is not { } fck || plate.Tendons!.Min(t => t.Prestressing) != PrestressLevel.Partial)
                continue;
            if (!document.Members.Any(m => document.EffectiveDesign(m).Role == MemberRole.Beam && OnPlane(plate, m.Start) && OnPlane(plate, m.End)))
                continue; // laje lisa: só ELS-F (Nota 2 da Tabela 13.4)
            var concrete = new ConcreteDesignParameters(fck);
            var h = plate.Thickness;
            var adopted = Reacao.Codes.Concrete.ConcreteMemberDesigner.SlabLayers(document, plate.Id);
            var losses = plate.Tendons!.GroupBy(t => t.LoadCase).ToDictionary(g => g.Key, g => g.Max(t => t.LongTermLosses));
            var bonded = plate.Tendons!.All(t => t.Bonded) ? SlabPrestress.Bonded : SlabPrestress.Unbonded;
            var shells = ShellsOf(set.Plumb, plate);
            if (shells.Count == 0)
                continue; // laje fora do resultado: sem linha, e o memorial avisa
            foreach (var direction in new[] { 'x', 'y' })
            {
                var designed = ultimate.Where(r => r.Plate == plate.Id && r.Direction == direction).ToList();
                if (designed.Count == 0)
                    continue;
                var strips = new StripCuts(document, plate, shells, direction);
                // Direção sem cabos: concreto armado, com o limite de wk pela agressividade.
                var reinforced = designed[0].Reinforced;
                var limit = reinforced ? Criteria(document, plate).CrackWidthLimit : PrestressedSlabCracking.PartialLimit;
                foreach (var combination in document.Combinations.Where(c => c.Kind == CombinationKind.ServiceFrequent))
                {
                    if (StateOf(combination.Name, ResultKind.Combination) is not { } state)
                        continue;
                    var terms = new List<(Reacao.Solver.IResultState State, double Factor)> { (state, 1.0) };
                    foreach (var (loadCase, factor) in combination.Terms.Where(t => losses.ContainsKey(t.Case.Name)))
                    {
                        if (StateOf(loadCase.Name, ResultKind.Case) is { } tendon)
                            terms.Add((tendon, -factor * losses[loadCase.Name]));
                    }

                    foreach (var cut in strips.Cuts)
                    {
                        var (station, _, band, _, width, _) = cut;
                        double n = 0, m = 0;
                        foreach (var (st, k) in terms)
                        {
                            var f = strips.Sum(cut, st);
                            (n, m) = (n + k * f.N, m + k * f.M);
                        }

                        foreach (var top in new[] { false, true })
                        {
                            var face = top ? -m : m;
                            if (face <= 0)
                                continue;
                            // Camada adotada da face e direção: x por fora, y por dentro da x.
                            (Reacao.Codes.Concrete.Detailing.SlabLayer? layer, Reacao.Codes.Concrete.Detailing.SlabLayer? outer) = (direction, top) switch
                            {
                                ('x', false) => (adopted.BottomX, null),
                                ('y', false) => (adopted.BottomY, adopted.BottomX),
                                ('x', true) => (adopted.TopX, null),
                                _ => (adopted.TopY, adopted.TopX),
                            };
                            var phi = layer?.Diameter ?? Bar;
                            var d = h - cover - (outer?.Diameter ?? (layer is null && direction == 'y' ? Bar : 0)) - phi / 2;
                            var same = designed.Where(r => r.From == band.From && r.To == band.To && r.Top == top).ToList();
                            var ap = designed.Where(r => r.From == band.From && r.To == band.To).Select(r => r.Ap).DefaultIfEmpty(0).Max();
                            var min = SlabMinimumSteel.PerMeter(top ? SlabSteelPosition.Negative : SlabSteelPosition.PositiveTwoWay, h, d, concrete,
                                prestress: reinforced ? SlabPrestress.None : bonded, activeSteel: reinforced ? 0 : ap / width) * width;
                            var steel = layer is not null ? layer.AreaPerMeter * width
                                : Math.Max(same.Select(r => r.Result.As).Where(double.IsFinite).DefaultIfEmpty(0).Max(), min);
                            var sigma = steel > 0 ? PrestressedSlabCracking.SteelStress(width, h, d, steel, n, face) : double.PositiveInfinity;
                            var acr = Math.Min(h - d + 7.5 * phi, h / 2) * width;
                            var wk = sigma <= 0 ? 0 : double.IsFinite(sigma) ? BeamCracking.Width(phi, sigma, steel / acr, concrete).Wk : double.PositiveInfinity;
                            var row = new PrestressedCrackRow(plate.Id, (string.IsNullOrEmpty(plate.Name) ? $"L{plate.Id}" : NameOf(document, plate)), combination.Name, direction, station, band.Kind, band.From, band.To,
                                top, n, face, steel, sigma, wk, limit) { Diameter = phi, Spacing = layer?.Spacing };
                            var index = rows.FindIndex(x => x.Plate == plate.Id && x.Direction == direction && x.From == band.From && x.To == band.To
                                && x.Top == top && x.Combination == combination.Name);
                            if (index < 0)
                                rows.Add(row);
                            else if (wk > rows[index].Wk)
                                rows[index] = row;
                        }
                    }
                }
            }
        }

        return rows;
    }

    /// <summary>
    /// Faixas de pilar e centrais na coordenada transversal (Figura 14.9 da NBR 6118:2023): cada fila de pilares leva uma
    /// faixa de ℓ/4 para cada lado, com ℓ a distância à fila vizinha; do lado da borda, até a borda, mas não mais que
    /// ℓ/4 do vão do outro lado. O que sobra entre as faixas de pilar é faixa central. Sem pilares, a laje inteira.
    /// </summary>
    internal static List<(double From, double To, string Kind)> Strips(IEnumerable<double> columnLines, double min, double max)
    {
        var c = columnLines.Select(v => Math.Round(v, 2)).Where(v => v >= min - 1e-6 && v <= max + 1e-6).Distinct().Order().ToList();
        if (c.Count == 0)
            return [(min, max, "laje")];
        var bands = new List<(double From, double To, string Kind)>();
        var cursor = min;
        for (var i = 0; i < c.Count; i++)
        {
            var below = i > 0 ? (c[i] - c[i - 1]) / 4 : Math.Min(c[i] - min, (i + 1 < c.Count ? c[i + 1] - c[i] : max - c[i]) / 4);
            var above = i + 1 < c.Count ? (c[i + 1] - c[i]) / 4 : Math.Min(max - c[i], (i > 0 ? c[i] - c[i - 1] : c[i] - min) / 4);
            var (from, to) = (Math.Max(min, c[i] - below), Math.Min(max, c[i] + above));
            if (from > cursor + 1e-6)
                bands.Add((cursor, from, "central"));
            bands.Add((from, to, "pilar"));
            cursor = to;
        }

        if (max > cursor + 1e-6)
            bands.Add((cursor, max, "central"));
        return bands;
    }

    /// <summary>
    /// Força vertical dos cabos da laje que passam a menos de d/2 da face do pilar interno e atravessam o contorno C'
    /// (2d da face, tomado como retângulo), Σ Pk,inf·sen α pelo <see cref="Punching.TendonLift"/> (19.5.5). A força em cada
    /// trecho é a do caso do cabo (perdas imediatas, como o Motor) menos as progressivas.
    /// shortcut: sem os cantos arredondados do contorno; em planta nos eixos do pilar, como as aberturas.
    /// </summary>
    internal static double TendonLift(Plate plate, Func<Vector3, (double X, double Y)> plan, double c1, double c2, double d)
    {
        var crossings = new List<(double, double)>();
        foreach (var t in plate.Tendons ?? [])
        {
            if (t.Path.Count < 2 || t.Eccentricities.Count != t.Path.Count)
                continue;
            var points = t.Path.Select((p, i) => plan(p) is var q ? new Vector3(q.X, q.Y, t.Eccentricities[i]) : default).ToArray();
            if (!Enumerable.Range(0, points.Length - 1).Any(i => Clip(points[i], points[i + 1], c1 / 2 + d / 2, c2 / 2 + d / 2) is not null))
                continue;
            var forces = SegmentForces(plate, t).Select(f => f * (1 - t.LongTermLosses)).ToArray();
            for (var i = 0; i + 1 < points.Length; i++)
            {
                if (Clip(points[i], points[i + 1], c1 / 2 + 2 * d, c2 / 2 + 2 * d) is not { } c)
                    continue;
                var (a, b) = (points[i], points[i + 1]);
                var run = Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y));
                var alpha = Math.Atan2(b.Z - a.Z, run);
                var losses = 1 - forces[i] / t.JackingForce;
                var force = Punching.CharacteristicInferior(forces[i], losses);
                // Entra no contorno dentro do trecho, sai dentro do trecho: uma travessia cada.
                if (c.T0 > 0)
                    crossings.Add((force, alpha));
                if (c.T1 < 1)
                    crossings.Add((force, alpha));
            }
        }

        return Punching.TendonLift(crossings);
    }

    // Trecho do segmento a–b (em planta) dentro do retângulo |x| ≤ hx, |y| ≤ hy (Liang–Barsky); nulo se não toca.
    private static (double T0, double T1)? Clip(Vector3 a, Vector3 b, double hx, double hy)
    {
        double t0 = 0, t1 = 1;
        var (dx, dy) = (b.X - a.X, b.Y - a.Y);
        foreach (var (p, q) in new[] { (-dx, a.X + hx), (dx, hx - a.X), (-dy, a.Y + hy), (dy, hy - a.Y) })
        {
            if (p == 0)
            {
                if (q < 0)
                    return null;
                continue;
            }

            var r = q / p;
            if (p < 0)
                t0 = Math.Max(t0, r);
            else
                t1 = Math.Min(t1, r);
            if (t0 > t1)
                return null;
        }

        return (t0, t1);
    }

    // Força em cada trecho depois das perdas imediatas, a mesma que o Motor lança no caso do cabo (atrito, cravação com
    // Area, encurtamento elástico, BothEnds): ShellTendonLoads.AddTo num caso descartável. As progressivas ficam com quem chama.
    /// <summary>Força de cada trecho do cabo depois das perdas imediatas (atrito, cravação e encurtamento), kN.</summary>
    internal static double[] SegmentForces(Plate plate, SlabTendon t) =>
        [.. Reacao.Core.Loading.ShellTendonLoads.AddTo(new LoadCase("_"), new Reacao.Core.Loading.ShellTendon(
            [.. t.Path.Select((p, i) => new Node(-1 - i, p.X, p.Y, p.Z))], PlaneGeometry.Normal(plate.Outline), t.Eccentricities, t.JackingForce)
        {
            CurvatureFriction = t.Friction,
            Wobble = t.Wobble,
            OtherLosses = t.ElasticShortening,
            AnchorSlip = t.Area is > 0 ? t.AnchorSlip : 0,
            AxialRigidity = (t.Area ?? 0) * t.Ep,
            BothEnds = t.BothEnds,
        })];
}
