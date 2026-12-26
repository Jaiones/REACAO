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
    /// shortcut: o ato soma os casos com peso próprio inteiros; perdas progressivas e nível pelo pior cabo do caso; casca
    /// entra inteira na faixa do seu centro.
    /// </summary>
    public static IReadOnlyList<PrestressedSlabRow> Prestressed(StructuralModel document, ResultSet set)
    {
        var rows = new List<PrestressedSlabRow>();
        if (set.Model is null)
            return rows;
        Reacao.Solver.IResultState? StateOf(string name, ResultKind kind) => set.States.FirstOrDefault(s => s.Name == name && s.Kind == kind)?.State;

        foreach (var plate in document.Plates.Where(p => p.Kind == PlateKind.Slab && p.Tendons is { Count: > 0 } && Reacao.Codes.Concrete.ConcreteMemberDesigner.IsConcrete(p.Material)))
        {
            if (Fck(plate.Material) is not { } fck)
                continue;
            var tendons = plate.Tendons!;
            var cases = tendons.GroupBy(t => t.LoadCase).ToDictionary(g => g.Key, g => (Losses: g.Max(t => t.LongTermLosses), Level: g.Min(t => t.Prestressing), Age: g.Min(t => t.TransferAge ?? 28)));
            var level = cases.Values.Min(v => v.Level); // Complete < Limited < Partial: o mais exigente
            var first = (long)plate.Id * AnalysisModel.PlateShellBlock;
            var shells = set.Model.Shells.Where(s => s.Id > first && s.Id <= first + AnalysisModel.PlateShellBlock).ToList();
            if (shells.Count == 0)
                continue; // laje fora do resultado: sem linha, e o memorial avisa
            var flat = !document.Members.Any(m => document.EffectiveDesign(m).Role == MemberRole.Beam && OnPlane(plate, m.Start) && OnPlane(plate, m.End));

            // Faixas de pilar e centrais em cada direção, como no ELU: as tensões saem de N e M médios na faixa, não do pico
            // da casca sobre o pilar, que cresce sem limite ao refinar a malha.
            var columns = document.Nodes.Where(n => OnPlane(plate, n) && document.Members.Any(m => (m.Start == n || m.End == n) && IsColumn(document, m))).ToList();
            // Meia largura de cada pilar (o menor lado da seção, a favor da segurança).
            var faces = columns.Select(n => (n.X, n.Y, Half: document.Members.Where(m => (m.Start == n || m.End == n) && IsColumn(document, m))
                .Select(m => m.Section.Bounds is { } b ? Math.Min(b.YMax - b.YMin, b.ZMax - b.ZMin) / 2 : 0).DefaultIfEmpty(0).Max())).ToList();
            var layouts = new[] { 'x', 'y' }.Select(direction =>
            {
                double Along(ShellElement e) => Math.Round(e.Nodes.Average(n => direction == 'x' ? n.X : n.Y), 6);
                double Across(ShellElement e) => e.Nodes.Average(n => direction == 'x' ? n.Y : n.X);
                double Width(ShellElement e) => e.Nodes.Max(n => direction == 'x' ? n.Y : n.X) - e.Nodes.Min(n => direction == 'x' ? n.Y : n.X);
                var across = shells.SelectMany(e => e.Nodes).Select(n => direction == 'x' ? n.Y : n.X).ToList();
                var bands = Strips(columns.Select(n => direction == 'x' ? n.Y : n.X), across.Min(), across.Max());
                var groups = shells.GroupBy(e =>
                {
                    var c = Across(e);
                    var band = bands.FindIndex(b => c >= b.From - 1e-9 && c < b.To - 1e-9);
                    return (Station: Along(e), Band: band < 0 ? bands.Count - 1 : band);
                }).Select(g => (g.Key.Station, Band: bands[g.Key.Band], Shells: g.Select(e => (e.Id, W: Width(e))).ToList()))
                    // Fila de cascas dentro de um pilar da faixa fica de fora: a tensão vale da face do pilar para fora.
                    .Where(g => !faces.Any(c => Math.Abs((direction == 'x' ? c.X : c.Y) - g.Station) < c.Half - 1e-9
                        && (direction == 'x' ? c.Y : c.X) is var a && a >= g.Band.From - 1e-9 && a <= g.Band.To + 1e-9)).ToList();
                return (Direction: direction, Groups: groups);
            }).ToList();

            // N e M médios (por metro) de uma soma de estados (estado, fator) em cada faixa e estação.
            IEnumerable<(char Direction, double Station, double Across, double N, double M)> Sum(IReadOnlyList<(Reacao.Solver.IResultState State, double Factor)> terms) =>
                layouts.SelectMany(l => l.Groups.Select(g =>
                {
                    double n = 0, m = 0, width = 0;
                    foreach (var (id, w) in g.Shells)
                    {
                        foreach (var (state, k) in terms)
                        {
                            var f = state.Shell(id);
                            (n, m) = (n + k * (l.Direction == 'x' ? f.Nx : f.Ny) * w, m + k * (l.Direction == 'x' ? f.Mx : f.My) * w);
                        }

                        width += w;
                    }

                    return (l.Direction, g.Station, (g.Band.From + g.Band.To) / 2, n / width, m / width);
                }));

            void Worst(string combination, IEnumerable<(char Direction, double Station, double Across, double N, double M)> forces,
                Func<double, double, IEnumerable<SlabStressCheck>> check)
            {
                var worst = forces.SelectMany(f => check(f.N, f.M).Select(c => (f, Check: c)))
                    .GroupBy(x => x.Check.Situation)
                    .Select(g => g.MaxBy(x => x.Check.Utilization));
                foreach (var (f, c) in worst)
                    rows.Add(new PrestressedSlabRow(plate.Id, (string.IsNullOrEmpty(plate.Name) ? $"L{plate.Id}" : plate.Name), combination, c,
                        f.Direction == 'x' ? f.Station : f.Across, f.Direction == 'x' ? f.Across : f.Station, f.Direction));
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
    /// shortcut: casca entra inteira na faixa do seu centro; ℓ/dp pelo vão entre apoios da estação (∞ em balanço); cascas alinhadas aos
    /// eixos globais; cabos sem área ou com traçado oblíquo ficam de fora.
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

    public static IReadOnlyList<PrestressedUltimateRow> PrestressedUltimate(StructuralModel document, ResultSet set)
    {
        var rows = new List<PrestressedUltimateRow>();
        if (set.Model is null)
            return rows;
        var ultimate = new ResultDesignForces(set).Combinations.Where(c => c.Ultimate).Select(c => c.Name).ToList();
        var cover = Criteria(document).NominalCover(ConcreteKind.Reinforced, CoverElement.Slab);
        foreach (var plate in document.Plates.Where(p => p.Kind == PlateKind.Slab && p.Tendons is { Count: > 0 } && Reacao.Codes.Concrete.ConcreteMemberDesigner.IsConcrete(p.Material)))
        {
            if (Fck(plate.Material) is not { } fck)
                continue;
            var concrete = new ConcreteDesignParameters(fck);
            var saved = Reacao.Codes.Concrete.ConcreteMemberDesigner.SlabLayers(document, plate.Id); // só as gravadas
            var h = plate.Thickness;
            var first = (long)plate.Id * AnalysisModel.PlateShellBlock;
            var shells = set.Model.Shells.Where(s => s.Id > first && s.Id <= first + AnalysisModel.PlateShellBlock).ToList();
            if (shells.Count == 0)
                continue; // laje fora do resultado: sem linha, e o memorial avisa
            foreach (var direction in new[] { 'x', 'y' })
            {
                double Along(Vector3 v) => direction == 'x' ? v.X : v.Y;
                double Across(Vector3 v) => direction == 'x' ? v.Y : v.X;
                var tendons = plate.Tendons!.Where(t => t.Area is > 0 && t.Path.Count >= 2 && t.Eccentricities.Count == t.Path.Count
                    && Math.Abs(Along(t.Path[^1] - t.Path[0])) > Math.Abs(Across(t.Path[^1] - t.Path[0]))).ToList();
                if (tendons.Count == 0)
                    continue;
                var forces = tendons.ToDictionary(t => t, t => SegmentForces(plate, t));
                var stations = shells.Select(s => Math.Round(s.Nodes.Average(n => direction == 'x' ? n.X : n.Y), 6)).Distinct().Order().ToList();
                var lines = document.Nodes.Where(n => OnPlane(plate, n) && document.Members.Any(m => (m.Start == n || m.End == n) && IsColumn(document, m)))
                    .Select(n => direction == 'x' ? n.Y : n.X).ToList();
                var across = shells.SelectMany(s => s.Nodes).Select(n => direction == 'x' ? n.Y : n.X).ToList();
                var bands = Strips(lines, across.Min(), across.Max());
                // Linhas de pilares na direção do vão: ℓ de cada estação é a distância entre as linhas que a cercam (17.2.2 c).
                var supports = document.Nodes.Where(n => OnPlane(plate, n) && document.Members.Any(m => (m.Start == n || m.End == n) && IsColumn(document, m)))
                    .Select(n => Math.Round(direction == 'x' ? n.X : n.Y, 6)).Distinct().Order().ToList();
                // Fila de cascas dentro de um pilar da faixa fica de fora, como nas tensões (Prestressed): o momento negativo
                // vale da face do pilar para fora (malha refinada junto ao pilar põe filas a poucos cm do eixo).
                var faces = document.Nodes.Where(n => OnPlane(plate, n) && document.Members.Any(m => (m.Start == n || m.End == n) && IsColumn(document, m)))
                    .Select(n => (Along: direction == 'x' ? n.X : n.Y, Across: direction == 'x' ? n.Y : n.X,
                        Half: document.Members.Where(m => (m.Start == n || m.End == n) && IsColumn(document, m))
                            .Select(m => m.Section.Bounds is { } b ? Math.Min(b.YMax - b.YMin, b.ZMax - b.ZMin) / 2 : 0).DefaultIfEmpty(0).Max())).ToList();
                foreach (var combination in ultimate)
                {
                    if (set.States.FirstOrDefault(s => s.Name == combination && s.Kind == ResultKind.Combination)?.State is not { } state)
                        continue;
                    // Casos dos cabos na combinação, com o γp de cada um.
                    var tendonTerms = (document.Combinations.FirstOrDefault(c => c.Name == combination)?.Terms ?? [])
                        .Where(t => tendons.Any(k => k.LoadCase == t.Case.Name))
                        .Select(t => (State: set.States.FirstOrDefault(s => s.Name == t.Case.Name && s.Kind == ResultKind.Case)?.State, t.Factor, t.Case.Name))
                        .Where(t => t.State is not null).ToList();
                    foreach (var station in stations)
                    foreach (var (bandIndex, band) in bands.Index())
                    {
                        bool InBand(double v) => v >= band.From - 1e-9 && (v < band.To - 1e-9 || bandIndex == bands.Count - 1);
                        if (faces.Any(c => Math.Abs(c.Along - station) < c.Half - 1e-9 && c.Across >= band.From - 1e-9 && c.Across <= band.To + 1e-9))
                            continue;
                        // Cabo na divisa de duas faixas: metade para cada uma (inteiro numa só, faixas simétricas saíam diferentes).
                        double Share(double v) => v < band.From - 1e-6 || v > band.To + 1e-6 ? 0
                            : (bandIndex > 0 && v < band.From + 1e-6) || (bandIndex < bands.Count - 1 && v > band.To - 1e-6) ? 0.5 : 1;
                        double total = 0, width = 0, caseTotal = 0;
                        foreach (var shell in shells)
                        {
                            var a = shell.Nodes.Select(n => direction == 'x' ? n.X : n.Y).ToArray();
                            if (station < a.Min() - 1e-9 || station > a.Max() + 1e-9 || Math.Abs(Math.Round(a.Average(), 6) - station) > 1e-6)
                                continue;
                            var c = shell.Nodes.Select(n => direction == 'x' ? n.Y : n.X).ToArray();
                            if (!InBand(c.Average()))
                                continue;
                            var f = state.Shell(shell.Id);
                            total += (direction == 'x' ? f.Mx : f.My) * (c.Max() - c.Min());
                            foreach (var (caseState, factor, _) in tendonTerms)
                            {
                                var g = caseState!.Shell(shell.Id);
                                caseTotal += factor * (direction == 'x' ? g.Mx : g.My) * (c.Max() - c.Min());
                            }

                            width += c.Max() - c.Min();
                        }

                        if (width <= 0)
                            continue;
                        // Cabos que cortam a estação: força e excentricidade interpoladas no trecho.
                        var cut = new List<(double P, double E, SlabTendon T, double Ap, double Factor)>();
                        foreach (var t in tendons)
                        {
                            for (var i = 0; i + 1 < t.Path.Count; i++)
                            {
                                var (s0, s1) = (Along(t.Path[i]), Along(t.Path[i + 1]));
                                if ((station - s0) * (station - s1) > 0 || s0 == s1)
                                    continue;
                                var k = (station - s0) / (s1 - s0);
                                var share = Share(Across(t.Path[i]) + k * (Across(t.Path[i + 1]) - Across(t.Path[i])));
                                if (share == 0)
                                    break;
                                var factor = tendonTerms.Where(x => x.Name == t.LoadCase).Sum(x => x.Factor);
                                cut.Add((share * forces[t][i], t.Eccentricities[i] + k * (t.Eccentricities[i + 1] - t.Eccentricities[i]), t, share * t.Area!.Value, factor));
                                break;
                            }
                        }

                        // O caso dos cabos vem com as perdas imediatas: hiperestático = caso − isostático imediato, reduzido pelas
                        // progressivas (também na faixa por onde nenhum cabo passa); o isostático sai do momento e vai para o lado resistente com P∞.
                        var hyperstatic = caseTotal - cut.Sum(c => c.Factor * c.P * c.E);
                        var md = total - caseTotal + hyperstatic * (1 - plate.Tendons!.Max(t => t.LongTermLosses));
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
                            var d = h - cover - Bar / 2;
                            var dp = ap > 0 ? active.Sum(c => c.Ap * (h / 2 + Math.Abs(c.E))) / ap : d;
                            var span = SpanAt(supports, station);
                            double sigmaPd = 0;
                            if (ap > 0)
                            {
                                var t0 = active[0].T;
                                var fpyk = t0.Fpyk ?? 0.9 * (t0.Fptk ?? 1_900_000); // CP-190 RB quando não informado
                                var sigmaPInf = active.Sum(c => c.P) / ap;
                                sigmaPd = PrestressedSlabFlexure.SigmaPd(t0.Bonded, sigmaPInf,
                                    PrestressedSlabFlexure.UnbondedIncrease(fck, ap, width, dp, span / dp), fpyk);
                            }

                            var r = PrestressedSlabFlexure.Design(m, width, d, dp, ap, sigmaPd, concrete);
                            var row = new PrestressedUltimateRow(plate.Id, (string.IsNullOrEmpty(plate.Name) ? $"L{plate.Id}" : plate.Name), combination, direction, station, width, top, m, miso, ap, r,
                                band.Kind, band.From, band.To)
                            {
                                Span = span,
                                Dp = dp,
                                AdoptedAs = (direction, top) switch
                                {
                                    ('x', false) => saved.BottomX, ('y', false) => saved.BottomY, ('x', true) => saved.TopX, _ => saved.TopY,
                                } is { } layer ? layer.AreaPerMeter * width : null,
                            };
                            var same = rows.FindIndex(x => x.Plate == plate.Id && x.Direction == direction && x.Top == top && x.Combination == combination
                                && x.From == band.From && x.To == band.To);
                            if (same < 0)
                                rows.Add(row);
                            else if (!r.Ok || (rows[same].Ok && r.As > rows[same].Result.As))
                                rows[same] = row;
                        }
                    }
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
        if (set.Model is null)
            return rows;
        var stresses = Prestressed(document, set);
        var criteria = Criteria(document);
        Reacao.Solver.IResultState? StateOf(string name, ResultKind kind) => set.States.FirstOrDefault(s => s.Name == name && s.Kind == kind)?.State;
        foreach (var plate in document.Plates.Where(p => p.Kind == PlateKind.Slab && p.Tendons is { Count: > 0 } && Reacao.Codes.Concrete.ConcreteMemberDesigner.IsConcrete(p.Material)))
        {
            if (Fck(plate.Material) is not { } fck)
                continue;
            var losses = plate.Tendons!.GroupBy(t => t.LoadCase).ToDictionary(g => g.Key, g => g.Max(t => t.LongTermLosses));
            var first = (long)plate.Id * AnalysisModel.PlateShellBlock;
            var nodes = set.Model.Shells.Where(s => s.Id > first && s.Id <= first + AnalysisModel.PlateShellBlock).SelectMany(s => s.Nodes).Select(n => n.Id).Distinct().ToList();
            if (nodes.Count == 0)
                continue; // fora do resultado: sem isto a flecha saía 0 e atendia
            var columns = document.Nodes.Where(n => OnPlane(plate, n) && document.Members.Any(m => (m.Start == n || m.End == n) && IsColumn(document, m))).ToList();
            double Largest(IEnumerable<double> v)
            {
                var c = v.Select(x => Math.Round(x, 3)).Distinct().Order().ToList();
                return c.Zip(c.Skip(1), (a, b) => b - a).DefaultIfEmpty(0).Max();
            }

            var span = Math.Max(Largest(columns.Select(n => n.X)), Largest(columns.Select(n => n.Y)));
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
                rows.Add(new PrestressedDeflectionRow(plate.Id, string.IsNullOrEmpty(plate.Name) ? $"L{plate.Id}" : plate.Name, combination.Name,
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
        if (set.Model is null)
            return rows;
        var ultimate = PrestressedUltimate(document, set);
        var cover = Criteria(document).NominalCover(ConcreteKind.Reinforced, CoverElement.Slab);
        Reacao.Solver.IResultState? StateOf(string name, ResultKind kind) => set.States.FirstOrDefault(s => s.Name == name && s.Kind == kind)?.State;
        foreach (var plate in document.Plates.Where(p => p.Kind == PlateKind.Slab && p.Tendons is { Count: > 0 } && Reacao.Codes.Concrete.ConcreteMemberDesigner.IsConcrete(p.Material)))
        {
            if (Fck(plate.Material) is not { } fck || plate.Tendons!.Min(t => t.Prestressing) != PrestressLevel.Partial)
                continue;
            if (!document.Members.Any(m => document.EffectiveDesign(m).Role == MemberRole.Beam && OnPlane(plate, m.Start) && OnPlane(plate, m.End)))
                continue; // laje lisa: só ELS-F (Nota 2 da Tabela 13.4)
            var concrete = new ConcreteDesignParameters(fck);
            var h = plate.Thickness;
            var adopted = Reacao.Codes.Concrete.ConcreteMemberDesigner.SlabLayers(document, plate.Id);
            var losses = plate.Tendons!.GroupBy(t => t.LoadCase).ToDictionary(g => g.Key, g => g.Max(t => t.LongTermLosses));
            var bonded = plate.Tendons!.All(t => t.Bonded) ? SlabPrestress.Bonded : SlabPrestress.Unbonded;
            var first = (long)plate.Id * AnalysisModel.PlateShellBlock;
            var shells = set.Model.Shells.Where(s => s.Id > first && s.Id <= first + AnalysisModel.PlateShellBlock).ToList();
            if (shells.Count == 0)
                continue; // laje fora do resultado: sem linha, e o memorial avisa
            foreach (var direction in new[] { 'x', 'y' })
            {
                var designed = ultimate.Where(r => r.Plate == plate.Id && r.Direction == direction).ToList();
                if (designed.Count == 0)
                    continue;
                double Along(ShellElement s) => s.Nodes.Average(n => direction == 'x' ? n.X : n.Y);
                double Across(ShellElement s) => s.Nodes.Average(n => direction == 'x' ? n.Y : n.X);
                var stations = shells.Select(s => Math.Round(Along(s), 6)).Distinct().Order().ToList();
                var bands = designed.Select(r => (r.From, r.To, r.Strip)).Distinct().OrderBy(b => b.From).ToList();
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

                    foreach (var station in stations)
                    foreach (var (bandIndex, band) in bands.Index())
                    {
                        double n = 0, m = 0, width = 0;
                        foreach (var shell in shells.Where(s => Math.Abs(Math.Round(Along(s), 6) - station) < 1e-6))
                        {
                            var c = Across(shell);
                            if (c < band.From - 1e-9 || (c >= band.To - 1e-9 && bandIndex < bands.Count - 1))
                                continue;
                            var w = shell.Nodes.Max(v => direction == 'x' ? v.Y : v.X) - shell.Nodes.Min(v => direction == 'x' ? v.Y : v.X);
                            foreach (var (st, k) in terms)
                            {
                                var f = st.Shell(shell.Id);
                                (n, m) = (n + k * (direction == 'x' ? f.Nx : f.Ny) * w, m + k * (direction == 'x' ? f.Mx : f.My) * w);
                            }

                            width += w;
                        }

                        if (width <= 0)
                            continue;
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
                                prestress: bonded, activeSteel: ap / width) * width;
                            var steel = layer is not null ? layer.AreaPerMeter * width
                                : Math.Max(same.Select(r => r.Result.As).Where(double.IsFinite).DefaultIfEmpty(0).Max(), min);
                            var sigma = steel > 0 ? PrestressedSlabCracking.SteelStress(width, h, d, steel, n, face) : double.PositiveInfinity;
                            var acr = Math.Min(h - d + 7.5 * phi, h / 2) * width;
                            var wk = sigma <= 0 ? 0 : double.IsFinite(sigma) ? BeamCracking.Width(phi, sigma, steel / acr, concrete).Wk : double.PositiveInfinity;
                            var row = new PrestressedCrackRow(plate.Id, (string.IsNullOrEmpty(plate.Name) ? $"L{plate.Id}" : plate.Name), combination.Name, direction, station, band.Strip, band.From, band.To,
                                top, n, face, steel, sigma, wk, PrestressedSlabCracking.PartialLimit) { Diameter = phi, Spacing = layer?.Spacing };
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
