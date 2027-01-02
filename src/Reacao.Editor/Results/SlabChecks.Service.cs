using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Beams;
using Reacao.Codes.Concrete.Slabs;
using Reacao.Core.Model;
using Reacao.Core.Preprocessing;

namespace Reacao.Editor.Results;

/// <summary>
/// Estados-limites de serviço de uma laje maciça (19.3.1 e 19.3.2), por faixa de 1 m. Flecha em m: a elástica do cálculo
/// (maior deslocamento vertical dos nós da laje na quase permanente), corrigida pela rigidez de Branson e pela fluência.
/// Abertura de fissuras em m, na direção de maior momento positivo da frequente. Momentos em kN·m/m.
/// </summary>
public sealed record SlabServiceRow(int Plate, string Name, double Lx, double ElasticDeflection, double StiffnessFactor, double CreepFactor,
    double Deflection, double DeflectionLimit, double MaQuasiPermanent, double MaFrequent, double Diameter, double Wk, double WkLimit, string? Error)
{
    /// <summary>
    /// Nervurada: onde está a fissura que governa (vão ou apoio da nervura, ou região maciça), que diz a unidade de
    /// <see cref="MaFrequent"/> (por nervura ou por metro); nulo na maciça.
    /// </summary>
    public string? CrackAt { get; init; }

    /// <summary>Parcela da flecha depois da construção da parede (Tabela 13.3), m; nula sem o limite no critério.</summary>
    public double? WallDeflection { get; init; }

    /// <summary>Limite de <see cref="WallDeflection"/>, m.</summary>
    public double? WallLimit { get; init; }

    /// <summary>Contraflecha descontada da flecha total, m; 0 sem a opção no critério ou quando a flecha já cabe.</summary>
    public double Camber { get; init; }

    /// <summary>
    /// Flecha se a laje fissurar com 2/3 de Mr (retração impedida e cargas de obra; ACI 318-19, 24.2.3.5), com a rigidez da
    /// seção mais solicitada na laje inteira, m. Só quando a flecha da conta cabe no limite e esta não: é aviso, não reprova.
    /// </summary>
    public double? EarlyCracking { get; init; }

    /// <summary>
    /// Flecha total da laje em relação às vigas que a apoiam, m; nula quando ela não tem viga dos dois lados em algum ponto.
    /// Com ela, <see cref="Deflection"/> é a do conjunto (laje e vigas, até os pilares), com o limite pela diagonal.
    /// </summary>
    public double? SlabDeflection { get; init; }

    /// <summary>Limite de <see cref="SlabDeflection"/>, pelo vão da laje entre as vigas, m.</summary>
    public double? SlabLimit { get; init; }

    public bool DeflectionOk => Deflection - Camber <= DeflectionLimit + 1e-12 && !(SlabDeflection - Camber > SlabLimit + 1e-12);

    /// <summary>Maior aproveitamento das flechas (a da laje e a do conjunto).</summary>
    internal double DeflectionUse => Math.Max(Deflection / DeflectionLimit, SlabDeflection / SlabLimit ?? 0);

    public bool Ok => Error is null && DeflectionOk && Wk <= WkLimit + 1e-12 && !(WallDeflection > WallLimit + 1e-12);
}

public static partial class SlabChecks
{
    /// <summary>
    /// Flecha (17.3.2.1, limite ℓx/250 da Tabela 13.3 ou o do critério, aceitabilidade sensorial) e fissuração (17.3.3.2, limite da Tabela
    /// 13.4 pela agressividade) das lajes maciças, com as malhas adotadas (gravadas ou automáticas pela As das combinações
    /// últimas). Exige combinações quase permanente e frequente calculadas.
    /// A flecha é o deslocamento dos nós menos o dos pilares em volta (plano pelos topos dos pilares da laje), sem o
    /// encurtamento dos pilares abaixo; inclui a das vigas de apoio. Com vigas dos dois lados saem duas verificações, porque a
    /// Tabela 13.3 supõe apoios que não descem: a da laje em relação às vigas, com o vão dela, e a do conjunto em relação aos
    /// pilares, com a diagonal entre o vão da laje e o da viga que mais desce. Laje com uma borda só apoiada é balanço: ℓ = 2
    /// vezes o comprimento (Tabela 13.3).
    /// A fissuração entra trecho a trecho (<see cref="SlabCracking"/>), nas duas direções e nas duas faces; o critério pode
    /// pedir a da seção mais fissurada na laje inteira.
    /// </summary>
    public static IReadOnlyList<SlabServiceRow> Serviceability(StructuralModel document, ResultSet set)
    {
        var ultimate = Flexure(document, set).ToDictionary(r => r.Plate);
        var beams = BeamCorrections(document, set);
        return Reinforced(document).Select(p => ServiceOf(document, set, p, ultimate.GetValueOrDefault(p.Id), beams)).ToList();
    }

    private static SlabServiceRow ServiceOf(StructuralModel document, ResultSet set, Plate plate, SlabFlexureRow? flexure, Func<int, double?> beams)
    {
        var name = NameOf(document, plate);
        SlabServiceRow Fail(string error) => new(plate.Id, name, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, error);
        if (flexure is not { Ok: true } || Fck(plate.Material) is not { } fck)
            return Fail(flexure?.Error ?? "Sem resultados.");
        // Todas as quase permanentes e frequentes calculadas: governa a de maior flecha e a de maior fissura, não a primeira.
        var (quasi, frequent) = (ServiceStates(document, set, CombinationKind.ServiceQuasiPermanent), ServiceStates(document, set, CombinationKind.ServiceFrequent));
        if (quasi.Count == 0 || frequent.Count == 0)
            return Fail(MissingService + ConcreteMemberDesigner.UserCombinationsHint(document));
        var (bx, by, tx, ty) = ConcreteMemberDesigner.SlabLayers(document, plate.Id, (flexure.AsBottomX, flexure.AsBottomY, flexure.AsTopX, flexure.AsTopY));
        if (bx is null || by is null || tx is null || ty is null)
            return Fail(bx is null || by is null ? "Laje sem malha inferior adotada." : "Laje sem armadura superior adotada.");

        var first = (long)plate.Id * AnalysisModel.PlateShellBlock;
        var shells = set.Plumb!.Shells.Where(s => s.Id > first && s.Id <= first + AnalysisModel.PlateShellBlock).ToList();
        var nodes = shells.SelectMany(s => s.Nodes).Distinct().ToList();
        // Nas direções das barras. Laje sem nenhum lado paralelo a elas: a torção entra como em Wood e Armer, porque o maior
        // momento cai entre as duas direções.
        var (axisX, axisY, _) = plate.DesignAxes();
        var skew = !plate.Outline.Where((p, i) => (plate.Outline[(i + 1) % plate.Outline.Count] - p) is var side
            && Math.Min(Math.Abs(Vector3.Dot(side, axisX)), Math.Abs(Vector3.Dot(side, axisY))) <= 0.01 * side.Length).Any();
        var criteria = Criteria(document, plate);
        var cover = criteria.NominalCover(ConcreteKind.Reinforced, CoverElement.Slab);
        var h = plate.Thickness;
        var concrete = new ConcreteDesignParameters(fck);
        var ecs = plate.Material.ElasticModulus;
        // Direção x por fora (d maior), y por dentro, nas duas faces; a pré-laje tem as dela.
        var depths = ConcreteMemberDesigner.SlabDepths(plate, cover, bx.Diameter, by.Diameter, tx.Diameter, ty.Diameter);
        (Reacao.Codes.Concrete.Detailing.SlabLayer Layer, double D) Face(double moment, bool x) => (moment >= 0, x) switch
        {
            (true, true) => (bx, depths.BottomX),
            (true, false) => (by, depths.BottomY),
            (false, true) => (tx, depths.TopX),
            _ => (ty, depths.TopY),
        };
        Func<double, bool, double> Stiffness(double fraction) => (moment, x) =>
        {
            var (layer, d) = Face(moment, x);
            var st = BeamDeflection.Stiffness(1, h, d, layer.AreaPerMeter, moment, concrete, ecs, cracking: fraction);
            return st.EI / (ecs * st.Ic);
        };
        // A tração no plano soma N/h à tensão da borda, como um momento N·h/6 a mais: a laje puxada fissura antes.
        Func<double, bool, double> Cracked(double fraction, Reacao.Solver.ShellForces f) => (moment, x) =>
            Stiffness(fraction)(moment + Math.Sign(moment) * Pull(x ? f.Nx : f.Ny, f.Nxy) * h / 6, x);

        var (critical, governing) = CriticalSection(document, plate, criteria);
        var worst = DeflectionOf(document, set, plate, quasi, nodes, MinimumSpan(plate), beams, (_, state) =>
        {
            var forces = shells.Select(s => (s.Area, F: Along(state.Shell(s.Id), s, axisX))).ToList();
            IEnumerable<SlabPatch> Patches(double fraction) => forces.Select(f =>
                new SlabPatch(f.Area, f.F.Mx, f.F.My, f.F.Mxy / Math.Sqrt(plate.TwistFactor)) { Stiffness = Cracked(fraction, f.F) });
            return (SlabCracking.Factor(Patches(criteria.SlabCrackingMoment), Stiffness(criteria.SlabCrackingMoment), shells[0].PoissonRatio, critical),
                SlabCracking.Factor(Patches(EarlyFraction(criteria)), Stiffness(EarlyFraction(criteria)), shells[0].PoissonRatio, governing),
                forces.Max(f => Math.Max(Math.Abs(f.F.Mx), Math.Abs(f.F.My)) + (skew ? Math.Abs(f.F.Mxy) : 0)));
        });

        // (A flexibilidade à torção cresce com 1/fator de torção da laje: entra no Mxy da energia.)

        // Fissuras nas duas faces e direções, com o momento frequente também na face dos apoios (o negativo do centro da casca
        // é menor); Acr até 7,5φ do eixo, sem passar da metade da altura (Figura 17.4). Governa a maior abertura.
        var toFace = ToSupportFace(document, set.Plumb, plate, shells);
        var columns = ColumnsOn(document, plate);
        var rows = FaceRows(plate, shells, columns, ColumnsOn(document, plate, framed: true), depths.BottomX);
        var corners = CornerStrips(plate, shells, columns, toFace);
        var byId = shells.ToDictionary(s => s.Id);
        var crack = (Wk: 0.0, Moment: 0.0, bx.Diameter);
        foreach (var x in new[] { true, false })
            foreach (var sign in new[] { 1, -1 })
            {
                var (layer, d) = Face(sign, x);
                var arm = PullArm(d, h, layer.AreaPerMeter);
                double Value(Reacao.Solver.ShellForces f) => sign * (x ? f.Mx : f.My) + (skew ? Math.Abs(f.Mxy) : 0) + Pull(x ? f.Nx : f.Ny, f.Nxy) * arm;
                // Junto ao pilar, com ou sem viga, a média da faixa dele, como na flexão; o pico no nó cresce com a malha.
                var moment = frequent.SelectMany(f => shells.SelectMany(s => rows.TryGetValue(s.Id, out var near)
                    ? [RowAverage(x ? near.X : near.Y, id => Value(Along(f.State.Shell(id), byId[id], axisX)), Value(Along(f.State.Shell(s.Id), s, axisX)))]
                    // No canto reentrante sem apoio, o negativo médio da faixa de projeto, como na flexão.
                    : sign < 0 && corners.GetValueOrDefault(s.Id) is var c && (x ? c.X : c.Y) is { Count: > 0 } strips
                        ? strips.Select(p => p.Average((id, step) => Value(AtCorner(p, f.State.Shell(id), byId[id], step, axisX))))
                            .Concat(AtFaces(f.State.Shell(s.Id), s, [.. StepsBeside(strips, s.Id, toFace.GetValueOrDefault(s.Id) ?? [], x ? axisX : plate.DesignAxes().Y)], axisX).Skip(1).Select(Value))
                        : AtFaces(f.State.Shell(s.Id), s, toFace.GetValueOrDefault(s.Id), axisX).Select(Value))).DefaultIfEmpty(0).Max();
                if (moment <= 0)
                    continue;
                // Atravessando as juntas da pré-laje, só a capa envolve a barra.
                var depth = plate.PlanksAlongX is { } planks && planks != x ? h - plate.PlankThickness : h;
                var acr = Math.Min(depth - d + 7.5 * layer.Diameter, depth / 2);
                var wk = BeamCracking.Width(layer.Diameter, BeamCracking.SteelStress(1, d, layer.AreaPerMeter, moment), layer.AreaPerMeter / acr, concrete).Wk;
                if (wk > crack.Wk)
                    crack = (wk, moment, layer.Diameter);
            }

        return worst with { MaFrequent = crack.Moment, Diameter = crack.Diameter, Wk = crack.Wk, WkLimit = criteria.CrackWidthLimit };
    }

    // Braço da tração no plano para a barra de uma face, em serviço: σs = [M + N·(z − e)]/(z·As), com z do estádio II e
    // e = d − h/2. A As do ELU já tem a parte da tração (Pulled); sem ela aqui, a fissura saía menor.
    private static double PullArm(double d, double h, double steel) => Math.Max(1 / (BeamCracking.SteelStress(1, d, steel, 1) * steel) - (d - h / 2), 0);

    private const string MissingService = "Faltam as combinações quase permanente e frequente calculadas: gere as combinações de serviço e calcule de novo.";

    private static IReadOnlyList<(LoadCombination Combination, Reacao.Solver.IResultState State)> ServiceStates(StructuralModel document, ResultSet set, CombinationKind kind) =>
        [.. document.Combinations.Where(c => c.Kind == kind)
            .Select(c => (c, State: set.States.FirstOrDefault(s => s.Name == c.Name && s.Kind == ResultKind.Combination)?.State)).Where(x => x.State is not null).Select(x => (x.c, x.State!))];

    // Seção que dá a rigidez da laje inteira: a do critério (0 = trecho a trecho) e a que governa, para o aviso de EarlyCracking.
    private static (int Critical, int Governing) CriticalSection(StructuralModel document, Plate plate, ConcreteCriteria criteria) =>
        (CantileverLength(document, plate) is null ? 1 : -1) is var governing && criteria.SlabCriticalSection ? (governing, governing) : (0, governing);

    private static double EarlyFraction(ConcreteCriteria criteria) => Math.Min(criteria.SlabCrackingMoment, 2 / 3.0);

    private static double MinimumSpan(Plate plate) =>
        Math.Min(plate.Outline.Max(p => p.X) - plate.Outline.Min(p => p.X), plate.Outline.Max(p => p.Y) - plate.Outline.Min(p => p.Y));

    /// <summary>
    /// Flecha da laje (maciça ou nervurada) na quase permanente que governa: a elástica dos nós, a fissuração que
    /// <paramref name="cracking"/> dá (fator, o fator com a fissuração antecipada do aviso e o maior momento) e a fluência; e, com o limite no critério, a parcela depois da
    /// parede (Tabela 13.3), que desconta da total só a imediata do caso que tem apenas o peso próprio, sem fissuração (o
    /// menor desconto), no nó de maior flecha.
    /// </summary>
    private static SlabServiceRow DeflectionOf(StructuralModel document, ResultSet set, Plate plate,
        IReadOnlyList<(LoadCombination Combination, Reacao.Solver.IResultState State)> quasi, IReadOnlyList<Node> nodes, double span, Func<int, double?> beams,
        Func<string, Reacao.Solver.IResultState, (double Factor, double Early, double Moment)> cracking, Vector3? along = null)
    {
        var criteria = Criteria(document, plate);
        var creep = criteria.Creep;
        var root = CantileverRoot(document, plate);
        var cantilever = root?.Length;
        // No balanço, cada nó contra o da viga de apoio mais perto dele: a descida do balanço, com o giro da viga e sem a descida dela.
        var feet = new Lazy<List<(Node At, Node Foot)>>(() => root is not var (rp, rq, _) || nodes.Where(n => OffLine(rp, rq, new(n.X, n.Y, n.Z)) < 0.025).ToList() is not { Count: > 0 } held ? []
            : [.. nodes.Select(n => (n, held.MinBy(f => Math.Pow(f.X - n.X, 2) + Math.Pow(f.Y - n.Y, 2))!))]);
        var most = cantilever is { } overhang ? 2 * overhang : span;
        var chords = cantilever is null ? BeamChords(document, plate, nodes, most, along) : null;
        // Uma placa pode ter muitos vãos: o limite é o do vão onde está cada nó, e não o do lado da placa inteira.
        var spans = cantilever is not null ? null
            : chords is not null ? nodes.ToDictionary(n => n.Id, n => chords.MinBy(c => Math.Pow(c.At.X - n.X, 2) + Math.Pow(c.At.Y - n.Y, 2))?.Span ?? most)
            : PanelSpans(document, plate, nodes, most);
        var forces = new Lazy<ResultDesignForces>(() => new ResultDesignForces(set));
        var slabFactor = Math.Min(plate.StiffnessFactor, 1);
        (double Total, double Slab) early = (0, 0);
        SlabServiceRow? worst = null;
        foreach (var (combination, state) in quasi)
        {
            Func<Node, double> Relative(Reacao.Solver.IResultState s) => SupportPlane(document, plate, s, nodes) is var support ? n => s.Displacement(n.Id).Uz - support(n.X, n.Y) : _ => 0;
            var w = Relative(state);
            // Sem vigas dos dois lados, o nó que mais usa o limite do vão dele; com elas, o que mais desce (o vão dele entra na diagonal).
            var peak = nodes.MaxBy(n => Math.Abs(w(n)) / (chords is null ? spans?[n.Id] ?? 1 : 1))!;
            var lx = spans?[peak.Id] ?? most;
            var parts = Integral(document, plate, nodes, n => Math.Min(Math.Abs(w(n)), Math.Abs(w(peak))));
            var (factor, earlyFactor, moment) = cracking(combination.Name, state);
            var total = Total(parts, factor, creep, beams);
            // Da laje contra as vigas: o ponto que mais usa o limite do próprio vão.
            var chord = chords?.MaxBy(c => Math.Abs(c.Sag(w)) / c.Span);
            double? slab = chord is null ? null : Math.Abs(chord.Sag(w)) * slabFactor * factor * (1 + creep);
            var slabLimit = chord?.Span / criteria.SlabDeflection;
            var beamSpan = slab is not null && parts.BeamId is { } beam && forces.Value.DeflectionSpan(beam) is { } run
                ? run.Sum(r => r.Length) * forces.Value.DeflectionSpanFactor(beam) : 0;
            // Viga em balanço: a descida é a da ponta dela, e a diagonal não vale; só o dobro do balanço.
            var setSpan = slab is not null && forces.Value.DeflectionSpanFactor(parts.BeamId ?? 0) > 1 ? Math.Max(lx, beamSpan) : Math.Sqrt(lx * lx + beamSpan * beamSpan);
            // Sem viga dos dois lados e levada por viga em balanço: a flecha é quase toda a da ponta da viga, que tem por vão o
            // dobro do balanço (Tabela 13.3). A parcela só da laje segue no limite do vão dela.
            if (slab is null && total > lx / criteria.SlabDeflection && parts.Slab * factor * (1 + creep) <= lx / criteria.SlabDeflection && parts.BeamId is { } id
                && forces.Value.DeflectionSpanFactor(id) > 1 && 2 * (forces.Value.DeflectionSpan(id)?.Sum(r => r.Length) ?? document.GetMember(id).Length) is var twice && twice > lx)
                setSpan = twice;
            // Balanço numa viga entre apoios: se ele atende sozinho, a descida da viga tem o vão dela, como na laje entre vigas.
            if (cantilever is not null && setSpan == lx && total > lx / criteria.SlabDeflection && parts.BeamId is { } under && feet.Value.Count > 0
                && forces.Value.DeflectionSpanFactor(under) <= 1 && forces.Value.DeflectionSpan(under) is { } between
                && feet.Value.Max(f => Math.Abs(w(f.At) - w(f.Foot))) * Math.Max(slabFactor * factor * (1 + creep), (beams(under) ?? 0) * BendingFactor(document.GetMember(under))) <= lx / criteria.SlabDeflection)
                setSpan = Math.Sqrt(lx * lx + Math.Pow(between.Sum(r => r.Length), 2));
            var limit = setSpan / criteria.SlabDeflection;
            early = (Math.Max(early.Total, Total(parts, earlyFactor, creep, beams)), Math.Max(early.Slab, slab / factor * earlyFactor ?? 0));
            (double Late, double Limit)? wall = null;
            if (criteria.SlabWallDeflection is { } n)
            {
                var weights = combination.Terms.Where(t => t.Case is { IncludeSelfWeight: true, HasAppliedLoads: false } && t.Factor > 0)
                    .Select(t => (t.Factor, State: set.States.FirstOrDefault(s => s.Name == t.Case.Name && s.Kind == ResultKind.Case)?.State)).Where(t => t.State is not null).ToList();
                // Só com a relativa no critério, vale também a absoluta da tabela: 10 mm sob alvenaria, 25 mm sob divisória leve (ℓ/250).
                // A rigidez integral (sem os fatores de 15.7.3) e o mesmo sentido da flecha total.
                (double Late, double Limit) Wall(double span, double value, double elastic, double measured, Func<Func<Node, double>, double> read) =>
                    (value - Math.Clamp(weights.Sum(t => t.Factor * read(Relative(t.State!))) * Math.Sign(measured) * elastic / Math.Max(Math.Abs(measured), 1e-12), 0, value),
                        Math.Min(span / n, n > 250 ? 0.010 : 0.025));
                wall = Wall(setSpan, total, parts.Slab + parts.Beam, w(peak), f => f(peak));
                if (chord is not null && Wall(chord.Span, slab!.Value, Math.Abs(chord.Sag(w)) * slabFactor, chord.Sag(w), chord.Sag) is var alone
                    && alone.Late / alone.Limit > wall.Value.Late / wall.Value.Limit)
                    wall = alone;
            }

            var row = new SlabServiceRow(plate.Id, NameOf(document, plate), lx, parts.Slab + parts.Beam, factor, creep, total, limit, moment, 0, 0, 0, 0, null)
            {
                SlabDeflection = slab, SlabLimit = slabLimit, WallDeflection = wall?.Late, WallLimit = wall?.Limit,
                Camber = !criteria.SlabCamber ? 0 : Math.Max(BeamDeflection.Camber(total, limit, setSpan), chord is not null ? BeamDeflection.Camber(slab!.Value, slabLimit!.Value, chord.Span) : 0),
            };
            if (worst is null || row.DeflectionUse > worst.DeflectionUse)
                worst = row;
        }

        return !worst!.DeflectionOk ? worst
            : early.Slab - worst.Camber > worst.SlabLimit ? worst with { EarlyCracking = early.Slab }
            : early.Total - worst.Camber > worst.DeflectionLimit ? worst with { EarlyCracking = early.Total } : worst;
    }

    // Distância, numa direção, até a qual dois pilares são da mesma fila, m.
    private const double SameRow = 0.5;

    /// <summary>
    /// Vão da laje em cada nó sem vigas dos dois lados, m: o menor dos dois entre as linhas de apoio em volta dele (o apoio mais
    /// perto em cada quadrante das direções das barras; no apoio em linha, a reta nelas): pilares que chegam por baixo, nós apoiados e paredes. Fora
    /// das linhas de apoio nas duas direções, o dobro da distância ao apoio (balanço, Tabela 13.3). Nunca acima de <paramref name="most"/>.
    /// </summary>
    private static Dictionary<int, double> PanelSpans(StructuralModel document, Plate plate, IReadOnlyList<Node> nodes, double most)
    {
        var (ax, ay, normal) = plate.DesignAxes();
        var o = plate.Outline[0];
        bool Level(Vector3 p) => Math.Abs(Vector3.Dot(p - o, normal)) < 0.01;
        static Vector3 P(Node n) => new(n.X, n.Y, n.Z);
        (double X, double Y) Flat(Vector3 p) => (Vector3.Dot(p - o, ax), Vector3.Dot(p - o, ay));
        var held = document.Members.Where(m => Math.Abs(m.End.Z - m.Start.Z) > 0.9 * m.Length).Select(m => P(ColumnEnd(plate, m)))
            .Concat(document.Supports.Where(x => x.Fixes[2]).Select(x => P(x.Node))).Where(Level).Select(Flat).Distinct().ToList();
        // Apoio em linha: parede, ou apoios a até 1 m um do outro. Os demais são pontos.
        var close = held.SelectMany((a, i) => held.Skip(i + 1).Where(b => Math.Abs(a.X - b.X) + Math.Abs(a.Y - b.Y) < 1).Select(b => (A: a, B: b))).ToList();
        var lines = close.Concat(document.Plates.Where(p => p.Kind == PlateKind.Wall).SelectMany(p => p.Outline.Select((a, i) => (A: a, B: p.Outline[(i + 1) % p.Outline.Count])))
            .Where(e => Level(e.A) && Level(e.B)).Select(e => (A: Flat(e.A), B: Flat(e.B)))).ToList();
        var exact = held.Except(close.SelectMany(e => new[] { e.A, e.B })).ToList();
        // Pilares a até meio metro um do outro numa direção são da mesma fila: os centímetros entre eles não são vão da laje.
        static Func<double, double> Rows(IEnumerable<double> values)
        {
            var rows = new List<List<double>>();
            foreach (var v in values.Distinct().Order())
                if (rows.Count > 0 && v - rows[^1][0] <= SameRow)
                    rows[^1].Add(v);
                else
                    rows.Add([v]);
            return v => rows.FirstOrDefault(r => v > r[0] - Tolerance && v < r[^1] + Tolerance)?.Average() ?? v;
        }

        var (rowX, rowY) = (Rows(exact.Select(p => p.X)), Rows(exact.Select(p => p.Y)));
        var points = exact.Select(p => (X: rowX(p.X), Y: rowY(p.Y))).ToList();
        return nodes.ToDictionary(n => n.Id, n =>
        {
            var at = Flat(P(n));
            var row = (X: rowX(at.X), Y: rowY(at.Y)); // o nó na linha de um pilar está na fila dele
            var near = points.Select(p => (X: p.X - row.X, Y: p.Y - row.Y)).OrderBy(r => r.X * r.X + r.Y * r.Y).ToList();
            (double X, double Y)? Quadrant(int sx, int sy) => near.Where(r => sx * r.X > -Tolerance && sy * r.Y > -Tolerance).Select(r => ((double, double)?)r).FirstOrDefault();
            var (ne, nw, se, sw) = (Quadrant(1, 1), Quadrant(-1, 1), Quadrant(1, -1), Quadrant(-1, -1));
            // Do nó ao apoio em linha que a reta na direção pedida cruza primeiro.
            double? Ray(bool x, int sign) => lines.Select(e =>
            {
                var (a, b) = x ? ((U: e.A.X - at.X, V: e.A.Y - at.Y), (U: e.B.X - at.X, V: e.B.Y - at.Y)) : ((U: e.A.Y - at.Y, V: e.A.X - at.X), (U: e.B.Y - at.Y, V: e.B.X - at.X));
                if (Math.Abs(a.V - b.V) < Tolerance || Math.Min(a.V, b.V) > Tolerance || Math.Max(a.V, b.V) < -Tolerance)
                    return null;
                var u = sign * (a.U - a.V * (b.U - a.U) / (b.V - a.V));
                return u > -Tolerance ? (double?)Math.Max(u, 0) : null;
            }).Min();
            // Sem apoio de um lado além do que está na própria linha do nó, não há vão nessa direção: pilar na borda sem par do outro lado
            // da placa dava meio vão.
            static double? Side(double? one, double? other) => Math.Max(one ?? 0, other ?? 0) > Tolerance ? new[] { one, other }.Average() : null;
            var gaps = new[]
            {
                (Ray(true, 1) ?? Side(ne?.X, se?.X)) + (Ray(true, -1) ?? Side(-nw?.X, -sw?.X)),
                (Ray(false, 1) ?? Side(ne?.Y, nw?.Y)) + (Ray(false, -1) ?? Side(-se?.Y, -sw?.Y)),
            }.Where(g => g > SameRow).ToList();
            // Sobre o apoio, ou a menos de meio metro dele, não há balanço a limitar.
            var reach = new[] { Ray(true, 1), Ray(true, -1), Ray(false, 1), Ray(false, -1) }.Append(near.Count > 0 ? Math.Sqrt(near[0].X * near[0].X + near[0].Y * near[0].Y) : null).Min();
            var overhang = 2 * (reach ?? 0);
            return Math.Min(most, gaps.Min() ?? (overhang < 1 ? most : overhang));
        });
    }

    /// <summary>Ponto da laje entre duas vigas: a flecha dele contra a reta entre as duas, e o vão que dá o limite (m).</summary>
    private sealed record BeamChord(Node At, double Span, IReadOnlyList<(Node Node, double Weight)> Beams)
    {
        public double Sag(Func<Node, double> w) => w(At) - Beams.Sum(b => b.Weight * w(b.Node));
    }

    /// <summary>
    /// Para cada nó da laje fora das vigas, a viga mais próxima de cada lado, primeiro na direção do vão (<paramref name="along"/>, ou a
    /// do menor lado) e, sem viga ali, na outra. O vão é a distância entre elas, sem passar do da laje. Balanço além da última viga de
    /// uma laje que segue sobre outra: a flecha contra a viga e, por vão, o dobro do balanço (Tabela 13.3). Nulo quando algum nó
    /// não tem nenhum dos dois (borda livre, laje sobre pilar ou parede): vale só a flecha até os pilares.
    /// </summary>
    private static List<BeamChord>? BeamChords(StructuralModel document, Plate plate, IReadOnlyList<Node> nodes, double lx, Vector3? along)
    {
        static Vector3 Plan(Node n) => new(n.X, n.Y, 0);
        static double Cross(Vector3 a, Vector3 b) => a.X * b.Y - a.Y * b.X;
        // Nós da laje em cada viga, pela posição nela: a flecha da viga é lida neles, e o que ela tem fora da laje não conta.
        var beams = LevelBeams(document, plate).Select(m =>
        {
            var (a, ab) = PlanAxis(m);
            return (A: a, Ab: ab, Nodes: nodes.Where(n => OnBeam(m, n)).Select(n => (Node: n, T: Vector3.Dot(Plan(n) - a, ab) / Vector3.Dot(ab, ab))).OrderBy(x => x.T).ToList());
        }).Where(b => b.Nodes.Count > 1).ToList();
        var on = beams.SelectMany(b => b.Nodes).Select(x => x.Node.Id).ToHashSet();
        var x = plate.Outline.Max(p => p.X) - plate.Outline.Min(p => p.X) <= plate.Outline.Max(p => p.Y) - plate.Outline.Min(p => p.Y);
        var first = along is { } d ? new Vector3(d.X, d.Y, 0).Normalized() : x ? new Vector3(1, 0, 0) : new Vector3(0, 1, 0);
        var second = new Vector3(-first.Y, first.X, 0);
        var list = new List<BeamChord>();
        foreach (var n in nodes.Where(n => !on.Contains(n.Id)))
        {
            if ((Chord(n, first) ?? Chord(n, second) ?? Chord(n, first, true) ?? Chord(n, second, true)) is not { } chord)
                return null;
            list.Add(chord);
        }

        return list;

        BeamChord? Chord(Node n, Vector3 dir, bool overhang = false)
        {
            var (before, after) = (0, 0);
            (double Distance, (Node Node, double Weight)[] At)? left = null, right = null;
            foreach (var (a, ab, points) in beams)
            {
                var cross = Cross(dir, ab);
                if (Math.Abs(cross) < 1e-6 * ab.Length)
                    continue;
                var (t, s) = (Cross(a - Plan(n), ab) / cross, Cross(a - Plan(n), dir) / cross);
                var tol = 1e-3 / ab.Length;
                if (s < points[0].T - tol || s > points[^1].T + tol)
                    continue;
                _ = t < 0 ? before++ : after++;
                if (Math.Abs(t) >= (t < 0 ? left : right)?.Distance)
                    continue;
                var next = Math.Clamp(points.FindIndex(p => p.T >= s), 1, points.Count - 1);
                var (p, q) = (points[next - 1], points[next]);
                var f = Math.Clamp((s - p.T) / Math.Max(q.T - p.T, 1e-12), 0, 1);
                (double, (Node, double)[]) hit = (Math.Abs(t), [(p.Node, 1 - f), (q.Node, f)]);
                if (t < 0)
                    left = hit;
                else
                    right = hit;
            }

            if (overhang && Math.Max(before, after) > 1 && (left is null ? right : right is null ? left : null) is { } last)
            {
                var at = Vector3.Dot(Plan(n), dir);
                var edge = plate.Outline.Select(p => Vector3.Dot(p, dir)).ToList();
                var tip = left is null ? at - edge.Min() : edge.Max() - at;
                return new BeamChord(n, Math.Min(2 * (last.Distance + tip), lx), [.. last.At.Select(b => (b.Node, b.Weight))]);
            }

            if (left is not { } l || right is not { } r)
                return null;
            var length = l.Distance + r.Distance;
            return new BeamChord(n, Math.Min(length, lx),
                [.. l.At.Select(b => (b.Node, b.Weight * r.Distance / length)), .. r.At.Select(b => (b.Node, b.Weight * l.Distance / length))]);
        }
    }

    // Vigas no nível da laje.
    private static List<Member> LevelBeams(StructuralModel document, Plate plate)
    {
        var z = plate.Outline.Average(p => p.Z);
        return document.Members.Where(m => Math.Abs(m.Start.Z - z) < 0.5 && Math.Abs(m.End.Z - z) < 0.5
            && Math.Abs(m.Start.X - m.End.X) + Math.Abs(m.Start.Y - m.End.Y) > 1e-6).ToList();
    }

    // Eixo da viga em planta, de nó a nó: a linha é a da viga (com o trecho rígido), onde a laje se liga a ela.
    private static (Vector3 A, Vector3 Ab) PlanAxis(Member m)
    {
        var (a, b) = (new Vector3(m.StartPoint.X, m.StartPoint.Y, 0), new Vector3(m.EndPoint.X, m.EndPoint.Y, 0));
        var dir = (b - a).Normalized();
        Vector3 Foot(Node n) => a + dir * Vector3.Dot(new Vector3(n.X, n.Y, 0) - a, dir);
        return (Foot(m.Start), Foot(m.End) - Foot(m.Start));
    }

    private static bool OnBeam(Member m, Node n)
    {
        var (a, ab) = PlanAxis(m);
        var an = new Vector3(n.X, n.Y, 0) - a;
        var t = Math.Clamp(Vector3.Dot(an, ab) / Vector3.Dot(ab, ab), 0, 1);
        return (an - ab * t).Length < 0.025; // a viga um pouco torta em planta entra na malha por trecho rígido
    }

    /// <summary>Texto curto da flecha e da fissura, com os limites (tela e memorial).</summary>
    public static string ServiceText(SlabServiceRow r) => string.Create(System.Globalization.CultureInfo.GetCultureInfo("pt-BR"),
        $"Flecha {(r.SlabDeflection is { } own ? $"da laje entre as vigas {own * 1000:0.0} mm (limite {r.SlabLimit * 1000:0.0}); com a das vigas, " : "")}{r.Deflection * 1000:0.0} mm (limite {r.DeflectionLimit * 1000:0.0}, 17.3.2.1){(r.Camber > 0 ? $", com contraflecha de {r.Camber * 1000:0.#} mm" : "")}{(r.EarlyCracking is { } early ? $"; se a laje fissurar com 2/3 de Mr, por retração ou carga de obra, até {early * 1000:0.0} mm (aviso)" : "")}{(r.WallDeflection is { } p ? $"; depois da parede {p * 1000:0.0} mm (limite {r.WallLimit * 1000:0.0}, Tabela 13.3)" : "")}; fissura {r.Wk * 1000:0.00} mm (limite {r.WkLimit * 1000:0.0}, 17.3.3.2).");

    /// <summary>
    /// Flecha (17.3.2.1, ℓx/250) e fissuras (17.3.3.2) das lajes nervuradas, treliçadas e de vigota, pela nervura mais
    /// solicitada como viga T (mesa = entre-eixo × capa): rigidez de Branson trecho a trecho com o momento da quase permanente e
    /// α = 1,2 (<see cref="BeamDeflection.TeeStiffness"/> e <see cref="SlabCracking"/>), fluência e a As positiva da nervura; fissura com a frequente. A flecha
    /// elástica é a dos nós da laje (casca equivalente ou grelha) menos o plano dos topos dos pilares, como na maciça, de
    /// todas as quase permanentes e frequentes. Vai em RibbedSlabRow.Service.
    /// shortcut: todas as nervuras com a armadura da mais solicitada; As = a necessária no ELU (sem armadura adotada da nervura).
    /// </summary>
    private static SlabServiceRow RibbedServiceOf(StructuralModel document, ResultSet set, Plate plate, RibbedSlabRow row, IReadOnlyList<int>? ribIds,
        StructuralModel? ribModel, double topping, Func<int, double?> beams)
    {
        var name = NameOf(document, plate);
        SlabServiceRow Fail(string error) => new(plate.Id, name, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, error);
        if (Fck(plate.Material) is not { } fck || plate.System is not { RibSpacing: { } s, RibWidth: { } bw, TotalHeight: { } h, Topping: { } hf })
            return Fail("Laje sem os dados da nervura.");
        var (qps, frs) = (ServiceStates(document, set, CombinationKind.ServiceQuasiPermanent), ServiceStates(document, set, CombinationKind.ServiceFrequent));
        if (qps.Count == 0 || frs.Count == 0)
            return Fail(MissingService + ConcreteMemberDesigner.UserCombinationsHint(document));

        var first = (long)plate.Id * AnalysisModel.PlateShellBlock;
        var shells = set.Plumb!.Shells.Where(x => x.Id > first && x.Id <= first + AnalysisModel.PlateShellBlock).ToList();
        var ribs = (plate with { LocalAxisX = plate.System.Direction ?? plate.LocalAxisX ?? plate.Outline[1] - plate.Outline[0] }).DesignAxes().X;
        var forces = new ResultDesignForces(set);
        var gridNodes = ribIds is { Count: > 0 } && ribModel is not null
            ? ribIds.SelectMany(id => new[] { ribModel.GetMember(id).Start.Id, ribModel.GetMember(id).End.Id }).Distinct().ToList() : [];
        // As regiões maciças têm outra seção: ficam fora da nervura e são verificadas como laje de altura total.
        var solid = gridNodes.Count > 0 ? [] : AnalysisRunner.SolidShellsOf(set.Plumb)?.GetValueOrDefault(plate.Id)?.ToHashSet() ?? [];
        // Cada nervura leva a média do entre-eixo dela, como no dimensionamento (RibbedOf), e não o pico de uma casca.
        var byShell = shells.ToDictionary(x => x.Id);
        var strips = gridNodes.Count > 0 ? [] : RibStrips([.. shells.Where(x => !solid.Contains(x.Id))], ribs, (plate with { LocalAxisX = ribs }).DesignAxes().Y, s);
        double Strongest(bool alongX, Func<ShellElement, double> value)
        {
            var own = strips.Keys.ToDictionary(id => id, id => value(byShell[id]));
            return s * strips.Values.Select(r => (alongX ? r.X : r.Y).Sum(p => p.Width * own[p.Shell])).DefaultIfEmpty(0).Max();
        }
        var shared = gridNodes.Count > 0 ? ToppingForces(set, plate, ribIds!, [.. frs.Select(x => x.Combination.Name)], s) : [];
        double Tension(string combination, int rib, double x) => At(shared.GetValueOrDefault((combination, rib)), x).N;
        // Maior momento positivo de uma nervura: grelha pelas estações das nervuras; casca equivalente por metro × entre-eixo.
        // Numa direção dada (fissura), com a tração no plano como no dimensionamento (Pulled).
        double MaxPositive(string combination, Reacao.Solver.IResultState state, bool? alongX = null) => gridNodes.Count > 0
            ? ribIds!.SelectMany(id => forces.Stations(id, combination).Select(f => alongX is null ? topping * f.My : PulledRib(topping * f.My, Tension(combination, id, f.X) + Math.Max(f.N, 0), RibCenter(plate.System)))).DefaultIfEmpty(0).Max()
            : new[] { true, false }.Where(x => alongX is null || alongX == x).Max(way => Math.Max(0, Strongest(way, x => { var f = Along(state.Shell(x.Id), x, ribs); return (way ? f.Mx : f.My) + (alongX is null ? 0 : Pull(way ? f.Nx : f.Ny, f.Nxy) * h / 2); })));
        // Maior negativo de uma nervura, em valor absoluto: na casca equivalente, na face dos apoios e fora das regiões maciças.
        var inside = new Dictionary<int, Vector3?>();
        var toFace = gridNodes.Count > 0 ? [] : ToSupportFace(document, set.Plumb, plate, shells, inside, solid);
        double MaxNegative(string combination, Reacao.Solver.IResultState state, bool alongX) => gridNodes.Count > 0
            ? alongX ? ribIds!.SelectMany(id => forces.Stations(id, combination).Select(f => PulledRib(-topping * f.My, Tension(combination, id, f.X) + Math.Max(f.N, 0), row.D))).DefaultIfEmpty(0).Max() : 0
            : Math.Max(0, Strongest(alongX, x => AtFaces(state.Shell(x.Id), x, toFace.GetValueOrDefault(x.Id), ribs).Max(f => -(alongX ? f.Mx : f.My) + 1.5 * Pull(alongX ? f.Nx : f.Ny, f.Nxy) * h / 2)));
        try
        {
            var concrete = new ConcreteDesignParameters(fck);
            var ecs = plate.Material.ElasticModulus;
            var criteria = Criteria(document, plate);
            // Cada direção com a armadura e a altura útil dela (na grelha, a mesma nervura nas duas).
            var one = new RibSteel(row.D, row.MdPositive, row.AsPositive, row.MdNegative, row.AsNegative, row.Vd);
            var (wayX, wayY) = row.Ways ?? (one, one);
            // Nervuras numa direção (grelha): o vão é o comprimento ao longo delas, não o menor lado.
            var span = gridNodes.Count > 0 ? plate.Outline.Max(p => Vector3.Dot(p, ribs)) - plate.Outline.Min(p => Vector3.Dot(p, ribs)) : MinimumSpan(plate);
            // Nós da casca (a capa, na grelha; a casca equivalente, na bidirecional) e as pontas das nervuras.
            // Na vigota biapoiada, sem os nós da capa entre as vigotas, que só 1/1000 da flexão segura.
            var nodes = shells.SelectMany(x => x.Nodes).Select(n => n.Id).Concat(gridNodes).Except(LooseToppingNodes.Of(set.Plumb)).Select(id => set.Plumb.GetNode(id)).ToList();
            // Inércia por metro da nervura sobre a da região maciça.
            var lighter = BeamDeflection.TeeStiffness(s, hf, bw, h, wayX.D, 1e-6, 0, concrete, ecs, flangeCompressed: true).Ic / (s * h * h * h / 12);
            // Trechos da nervura: entre estações na grelha (comprimento, momento médio); na casca equivalente, cada casca nas
            // duas direções. No negativo a mesa é a tracionada, com a armadura sobre o apoio.
            IEnumerable<SlabPatch> Patches(string combination, Reacao.Solver.IResultState state, double fraction) => gridNodes.Count > 0
                ? ribIds!.Select(id => forces.Stations(id, combination)).SelectMany(st => st.Zip(st.Skip(1), (a, b) => new SlabPatch(b.X - a.X, topping * (a.My + b.My) / 2)))
                : shells.Select(x => (Shell: x, F: Along(state.Shell(x.Id), x, ribs))).Select(x => solid.Contains(x.Shell.Id)
                    ? new SlabPatch(x.Shell.Area * lighter, x.F.Mx * s, x.F.My * s) { Stiffness = SolidStiffness(fraction, x.F) } : new SlabPatch(x.Shell.Area, x.F.Mx * s, x.F.My * s) { Stiffness = Stiffness(fraction, x.F) });
            // Região maciça: seção de 1 m com a altura total, as barras dela em cima e, embaixo, as dela ou as das nervuras, que passam por ela.
            double SolidSteel(bool below, RibSteel way) => below ? Math.Max(row.SolidAsBottom, way.AsPositive / s) : row.SolidAs;
            Func<double, bool, double> SolidStiffness(double fraction, Reacao.Solver.ShellForces f) => (moment, alongX) =>
            {
                var st = BeamDeflection.Stiffness(1, h, row.D, Math.Max(SolidSteel(moment > 0, alongX ? wayX : wayY), 1e-6), Math.Abs(moment) / s + Pull(alongX ? f.Nx : f.Ny, f.Nxy) * h / 6, concrete, ecs, cracking: fraction);
                return st.EI / (ecs * st.Ic);
            };
            // Com a tração no plano, o momento que dá a mesma tensão na borda: M + N·W/A, com W = Mr/(1,2·fct).
            Func<double, bool, double> Stiffness(double fraction, Reacao.Solver.ShellForces? f = null) => (moment, alongX) =>
            {
                var way = alongX ? wayX : wayY;
                EquivalentStiffness At(double m) => BeamDeflection.TeeStiffness(s, hf, bw, h, way.D, Math.Max(moment > 0 ? way.AsPositive : way.AsNegative, 1e-6), m, concrete, ecs, flangeCompressed: moment > 0, fraction);
                var st = At(moment);
                if (f is { } g && Pull(alongX ? g.Nx : g.Ny, g.Nxy) is > 0 and var n)
                    st = At(Math.Abs(moment) + n * s * st.Mr / (fraction * 1.2 * concrete.Fctm) / (s * hf + bw * (h - hf)));
                return st.EI / (ecs * st.Ic);
            };

            var (critical, governing) = CriticalSection(document, plate, criteria);
            // Na grelha, nervura a nervura com a carga virtual no meio do vão; o balanço e o critério da seção crítica seguem como na casca.
            double Cracking(string combination, Reacao.Solver.IResultState state, double fraction, int section) =>
                gridNodes.Count > 0 && section == 0 && governing > 0
                    ? SlabCracking.RibFactor(ribIds!.Select(id => forces.Stations(id, combination).Select(f => (f.X, topping * f.My)).ToList()), m => Stiffness(fraction)(m, true))
                    : SlabCracking.Factor(Patches(combination, state, fraction), Stiffness(fraction), 0, section);
            var worstDeflection = DeflectionOf(document, set, plate, qps, nodes, span, beams, (combination, state) =>
                (Cracking(combination, state, criteria.SlabCrackingMoment, critical), Cracking(combination, state, EarlyFraction(criteria), governing), MaxPositive(combination, state)),
                gridNodes.Count > 0 ? ribs : null);

            // Fissura na nervura: σs no estádio II com a mesa comprimida; Acr = bw × (h − d + 7,5φ), sem passar da metade da altura.
            var (mf, wk, bar) = (0.0, 0.0, ConcreteMemberDesigner.RibBars(document, plate, row.AsPositive).Phi);
            string? at = null;
            foreach (var (combination, fr) in frs)
            {
                foreach (var (m, way) in new[] { (MaxPositive(combination.Name, fr, true), wayX), (MaxPositive(combination.Name, fr, false), wayY) })
                {
                    if (m <= 0)
                        continue;
                    var area = Math.Max(way.AsPositive, 1e-6);
                    // Com a bitola que a nervura recebe, e não a de referência.
                    var phi = ConcreteMemberDesigner.RibBars(document, plate, way.AsPositive).Phi;
                    var acr = bw * Math.Min(h - way.D + 7.5 * phi, h / 2);
                    var w = BeamCracking.Width(phi, BeamCracking.SteelStress(s, way.D, area, m), area / acr, concrete).Wk;
                    if (w > wk)
                        (mf, wk, bar, at) = (m, w, phi, "vão da nervura");
                }

                // Sobre os apoios a mesa é a tracionada: a armadura de cima do entre-eixo, com a área de envolvimento na mesa e no
                // que sobra na nervura.
                foreach (var (m, way) in new[] { (MaxNegative(combination.Name, fr, true), wayX), (MaxNegative(combination.Name, fr, false), wayY) })
                {
                    if (m <= 0 || way.AsNegative <= 0 || ConcreteMemberDesigner.SlabLayers(document, plate.Id, (0, 0, way.AsNegative / s, way.AsNegative / s)).TopX is not { } layer)
                        continue;
                    var area = Math.Max(way.AsNegative, layer.AreaPerMeter * s);
                    var deep = Math.Min(h - way.D + 7.5 * layer.Diameter, h / 2);
                    var acr = s * Math.Min(deep, hf) + bw * Math.Max(deep - hf, 0);
                    var w = BeamCracking.Width(layer.Diameter, BeamCracking.SteelStress(SlabTypeDesign.MinimumWidth(plate.System)!.Value, way.D, area, m), area / acr, concrete).Wk;
                    if (w > wk)
                        (mf, wk, bar, at) = (-m, w, layer.Diameter, "apoio da nervura");
                }
            }

            // Região maciça, nas duas faces e direções, como a laje maciça: junto ao pilar, a média da faixa dele.
            if (solid.Count > 0)
            {
                var massive = plate with { Thickness = h, LocalAxisX = ribs };
                var byId = shells.Where(x => solid.Contains(x.Id)).ToDictionary(x => x.Id);
                var near = RowsAt(massive, [.. byId.Values], ColumnsOn(document, massive));
                foreach (var (x, way) in new[] { (true, wayX), (false, wayY) })
                    foreach (var sign in new[] { 1, -1 })
                    {
                        var ownBars = sign < 0 || row.SolidAsBottom * s >= way.AsPositive;
                        var layer = ConcreteMemberDesigner.SolidLayer(sign < 0 ? row.SolidAs : row.SolidAsBottom, h);
                        var (phi, area) = ownBars ? (layer.Diameter, layer.AreaPerMeter) : (ConcreteMemberDesigner.RibBars(document, plate, way.AsPositive).Phi, way.AsPositive / s);
                        var arm = area > 0 ? PullArm(row.D, h, area) : 0;
                        double Value(Reacao.Solver.ShellForces f) => sign * (x ? f.Mx : f.My) + Pull(x ? f.Nx : f.Ny, f.Nxy) * arm;
                        var m = frs.SelectMany(f => byId.Values.SelectMany(sh => near.TryGetValue(sh.Id, out var lines)
                            ? [RowAverage(x ? lines.X : lines.Y, id => Value(Along(f.State.Shell(id), byId[id], ribs)), Value(Along(f.State.Shell(sh.Id), sh, ribs)))]
                            : (inside.GetValueOrDefault(sh.Id) is { } step ? [FromInside(f.State.Shell(sh.Id), sh, step, ribs)]
                                : AtFaces(f.State.Shell(sh.Id), sh, toFace.GetValueOrDefault(sh.Id), ribs)).Select(Value))).DefaultIfEmpty(0).Max();
                        if (m <= 0)
                            continue;
                        var w = BeamCracking.Width(phi, BeamCracking.SteelStress(1, row.D, area, m), area / Math.Min(h - row.D + 7.5 * phi, h / 2), concrete).Wk;
                        if (w > wk)
                            (mf, wk, bar, at) = (sign * m, w, phi, sign > 0 ? "região maciça, face de baixo, por m" : "região maciça, face de cima, por m");
                    }
            }

            return worstDeflection with { MaFrequent = mf, Diameter = bar, Wk = wk, WkLimit = criteria.CrackWidthLimit, CrackAt = at };
        }
        catch (Exception e) when (e is ArgumentException or KeyNotFoundException or NotSupportedException)
        {
            return Fail("Flecha e fissuras da nervura não calculadas: " + e.Message);
        }
    }

    // Deslocamento vertical dos apoios sob a laje: plano de mínimos quadrados pelos topos dos pilares (barras verticais que
    // chegam ao nível da laje, até 0,5 m fora do contorno); média com um ou dois pilares; zero sem pilar.
    /// <summary>
    /// Flecha elástica na rigidez integral (antes de Branson, senão a fissuração conta duas vezes), em duas parcelas: a das
    /// vigas de apoio, que é a maior flecha nos nós sobre uma viga do nível (com o fator de 15.7.3 da própria viga desfeito),
    /// e a da laje, o resto (com o fator da laje desfeito). Tirar da laje a borda mais funda leva parcela à viga: a favor
    /// da segurança quando a viga fissura mais que a laje.
    /// </summary>
    private static (double Slab, double Beam, int? BeamId) Integral(StructuralModel document, Plate plate, IReadOnlyList<Node> nodes, Func<Node, double> w)
    {
        var peak = nodes.Select(w).DefaultIfEmpty(0).Max();
        var beams = LevelBeams(document, plate);
        Member? BeamOf(Node n) => beams.FirstOrDefault(m => OnBeam(m, n));
        var (edge, beam) = nodes.Select(n => (W: w(n), Beam: BeamOf(n))).Where(x => x.Beam is not null).DefaultIfEmpty((W: 0.0, Beam: (Member?)null)).MaxBy(x => x.W);
        edge = Math.Min(edge, peak);
        var slabFactor = Math.Min(plate.StiffnessFactor, 1);
        return ((peak - edge) * slabFactor, edge * (beam is null ? 1 : BendingFactor(beam)), beam?.Id);
    }

    // Fator de 15.7.3 da viga, que a flecha desfaz antes de Branson.
    private static double BendingFactor(Member beam) => beam.Modifiers?.BendingY is > 0 and < 1 ? beam.Modifiers.BendingY : 1;

    /// <summary>
    /// Flecha total (17.3.2.1): a parcela da laje com a fissuração (Branson) e a fluência da laje; a das vigas com a correção
    /// da própria viga (Branson e fluência dela, lidas da verificação de flecha da viga). Antes as duas levavam a fissuração
    /// da laje, que na vigota chega a 3 vezes e não é a da viga. Sem a verificação da viga, fica a da laje.
    /// </summary>
    private static double Total((double Slab, double Beam, int? BeamId) parts, double factor, double creep, Func<int, double?> beams) =>
        parts.Slab * factor * (1 + creep) + parts.Beam * (parts.BeamId is { } id && beams(id) is { } own ? own : factor * (1 + creep));

    /// <summary>
    /// δ/δel da verificação de flecha da viga de concreto (17.3.2.1: Branson ponderado e fluência dela), por barra, calculada
    /// uma vez; nulo quando a viga não tem essa verificação. Com <paramref name="immediate"/>, sem a fluência (só a fissuração).
    /// </summary>
    internal static Func<int, double?> BeamCorrections(StructuralModel document, ResultSet set, bool immediate = false)
    {
        // No primeiro pedido, todas as barras de concreto em paralelo: uma viga por vez, com milhares de combinações, um núcleo só
        // trabalhava. São as mesmas da verificação das barras, que aproveita os pilares e o detalhamento guardados aqui; as maciças, as
        // nervuradas e a vibração leem a mesma conta.
        var beams = new Lazy<Dictionary<int, (double Long, double Immediate)?>>(() => Keep(document, set, "vigas", () =>
        {
            var forces = new ResultDesignForces(set);
            var ids = document.Members.Where(m => ConcreteMemberDesigner.IsConcrete(m.Material)).Select(m => m.Id).ToList();
            try { return Ratios(forces, ids); }
            // Uma barra que a verificação não aceita não tira a correção das outras.
            catch (Exception e) when (Refused(e)) { return ids.SelectMany(id => { try { return Ratios(forces, [id]); } catch (Exception x) when (Refused(x)) { return []; } }).ToDictionary(); }
        }));
        return id => beams.Value.GetValueOrDefault(id) is { } own ? immediate ? own.Immediate : own.Long : null;

        static bool Refused(Exception e) => e is ArgumentException or KeyNotFoundException or InvalidOperationException
            || e is AggregateException all && all.InnerExceptions.All(Refused);

        Dictionary<int, (double Long, double Immediate)?> Ratios(ResultDesignForces forces, IReadOnlyList<int> ids) => new ConcreteMemberDesigner().Check(document, forces, ids).ToDictionary(r => r.MemberId, r =>
        {
            var trail = r.Checks.FirstOrDefault(c => c.Id == "FLECHA")?.Trail;
            var symbols = trail is null ? [] : Flatten(trail).SelectMany(t => t.Symbols).ToList();
            return symbols.FirstOrDefault(x => x.Name == "δel")?.Value is > 0 and var el && symbols.FirstOrDefault(x => x.Name == "δ")?.Value is { } total
                ? (total / el, total / el / (1 + (symbols.FirstOrDefault(x => x.Name == "αf")?.Value ?? 0))) : ((double, double)?)null;
        });

        static IEnumerable<Reacao.Codes.Trail.CalcStep> Flatten(Reacao.Codes.Trail.CalcStep step) => step.Steps.SelectMany(Flatten).Prepend(step);
    }

    // Ponta do pilar na laje: o topo de quem a apoia ou, no radier, o pé de quem nasce nele.
    private static Node ColumnEnd(Plate plate, Member m) => m.Start.Z > m.End.Z == plate.FoundationModulus is null ? m.Start : m.End;

    private static Func<double, double, double> SupportPlane(StructuralModel document, Plate plate, Reacao.Solver.IResultState state, IReadOnlyList<Node> nodes)
    {
        var o = plate.Outline;
        var z = o.Average(p => p.Z);
        var (x0, x1, y0, y1) = (o.Min(p => p.X) - 0.5, o.Max(p => p.X) + 0.5, o.Min(p => p.Y) - 0.5, o.Max(p => p.Y) + 0.5);
        var tops = document.Members.Where(m => Math.Abs(m.End.Z - m.Start.Z) > 0.9 * m.Length)
            .Select(m => ColumnEnd(plate, m))
            .Where(n => Math.Abs(n.Z - z) < 0.01 && n.X >= x0 && n.X <= x1 && n.Y >= y0 && n.Y <= y1)
            .DistinctBy(n => n.Id).Select(n => (n.X, n.Y, W: state.Displacement(n.Id).Uz)).ToList();
        // Radier sem pilar (só paredes): a flecha é contra o plano médio dele, sem o recalque e o giro de corpo rígido.
        if (tops.Count == 0 && plate.FoundationModulus is not null)
            tops = nodes.Select(n => (n.X, n.Y, W: state.Displacement(n.Id).Uz)).ToList();
        if (tops.Count == 0)
            return (_, _) => 0;
        var mean = tops.Average(t => t.W);
        if (tops.Count < 3)
            return (_, _) => mean;
        // w = a + b·(x − x̄) + c·(y − ȳ)
        var (xm, ym) = (tops.Average(t => t.X), tops.Average(t => t.Y));
        double sxx = 0, sxy = 0, syy = 0, sxw = 0, syw = 0;
        foreach (var t in tops)
        {
            var (dx, dy, dw) = (t.X - xm, t.Y - ym, t.W - mean);
            (sxx, sxy, syy, sxw, syw) = (sxx + dx * dx, sxy + dx * dy, syy + dy * dy, sxw + dx * dw, syw + dy * dw);
        }

        var det = sxx * syy - sxy * sxy;
        if (Math.Abs(det) < 1e-9 * Math.Max(1, sxx * syy))
            return (_, _) => mean;  // pilares alinhados
        var (b, c) = ((sxw * syy - syw * sxy) / det, (syw * sxx - sxw * sxy) / det);
        return (x, y) => mean + b * (x - xm) + c * (y - ym);
    }

    // Balanço: só uma linha do contorno tem viga (barra horizontal sobre ela) sem ponta livre (viga em balanço não apoia), ou as outras
    // bordas com viga saem dela e a faixa é estreita: com ela até metade da distância entre as pontas, a laje trabalha para a borda longa.
    // Devolve a linha e a maior distância do contorno a ela; nulo nos outros casos.
    private static (Vector3 P, Vector3 Q, double Length)? CantileverRoot(StructuralModel document, Plate plate)
    {
        var edges = SupportedEdges(document, plate);
        if (edges is [var (a, e)])
            return (a, e, plate.Outline.Max(v => OffLine(a, e, v)));
        foreach (var (p, q) in edges.OrderByDescending(x => Distance2(x.P, x.Q)))
        {
            bool On(Vector3 v) => OffLine(p, q, v) < 0.01;
            var overhang = plate.Outline.Max(v => OffLine(p, q, v));
            if (edges.All(x => On(x.P) || On(x.Q)) && 2 * overhang <= edges.Where(x => On(x.P) && On(x.Q)).Sum(x => Distance2(x.P, x.Q)))
                return (p, q, overhang);
        }

        return null;
    }

    private static double? CantileverLength(StructuralModel document, Plate plate) => CantileverRoot(document, plate)?.Length;

    // Bordas do contorno com viga em cima, sem ponta livre.
    internal static List<(Vector3 P, Vector3 Q)> SupportedEdges(StructuralModel document, Plate plate)
    {
        var o = plate.Outline;
        var beams = document.Members.Where(m => Math.Abs(m.End.Z - m.Start.Z) < 0.01 && Math.Abs(m.Start.Z - o[0].Z) < 0.01).ToList();
        var supports = document.Supports.Select(x => x.Node.Id).ToHashSet();
        var free = document.Members.SelectMany(m => new[] { m.Start, m.End }).GroupBy(n => n.Id).Where(g => g.Count() == 1 && !supports.Contains(g.Key))
            .Select(g => g.First()).Where(n => Math.Abs(n.Z - o[0].Z) < 0.01).ToList();
        bool Free(Vector3 v) => free.Any(n => Math.Abs(n.X - v.X) < 0.01 && Math.Abs(n.Y - v.Y) < 0.01);
        var supported = new List<(Vector3 P, Vector3 Q)>();
        for (var i = 0; i < o.Count; i++)
        {
            var (p, q) = (o[i], o[(i + 1) % o.Count]);
            var length = Distance2(p, q);
            if (length < 1e-6 || Free(p) || Free(q))
                continue;
            double Off(double x, double y) => Math.Abs((q.X - p.X) * (y - p.Y) - (q.Y - p.Y) * (x - p.X)) / length;
            double Along(double x, double y) => ((x - p.X) * (q.X - p.X) + (y - p.Y) * (q.Y - p.Y)) / length;
            // Viga sobre a borda: as duas pontas a menos de 1 cm da reta e trecho em comum maior que metade da borda.
            if (beams.Any(m => Off(m.Start.X, m.Start.Y) < 0.01 && Off(m.End.X, m.End.Y) < 0.01
                    && Math.Min(length, Math.Max(Along(m.Start.X, m.Start.Y), Along(m.End.X, m.End.Y)))
                     - Math.Max(0, Math.Min(Along(m.Start.X, m.Start.Y), Along(m.End.X, m.End.Y))) > 0.01))
                supported.Add((p, q));
        }

        return supported;
    }

    private static double OffLine(Vector3 a, Vector3 b, Vector3 v) => Math.Abs((b.X - a.X) * (v.Y - a.Y) - (b.Y - a.Y) * (v.X - a.X)) / Distance2(a, b);

    /// <summary>
    /// Laje em balanço para o γn da Tabela 13.2: uma borda só com viga, ou a faixa estreita que também tem viga nas pontas curtas
    /// (<see cref="CantileverRoot"/>, como na flecha), e nenhum outro apoio fora da linha dessas vigas, seja um nó
    /// apoiado, um pilar ou tirante, uma viga que sai da borda de apoio (mesmo em balanço) ou uma laje vizinha, encostada noutra
    /// borda, que se apoia noutro lugar. Sem viga em borda nenhuma, a raiz é a borda em comum com a laje ou a parede que a segura.
    /// </summary>
    internal static bool IsOverhang(StructuralModel document, Plate plate)
    {
        var supported = SupportedEdges(document, plate);
        if ((supported.Count == 0 ? SlabRoot(document, plate) : CantileverRoot(document, plate) is var (p0, q0, _) ? (p0, q0) : null) is not var (a, b))
            return false;
        // As vigas das pontas curtas não seguram a faixa: ela trabalha para a borda longa.
        List<(Vector3 P, Vector3 Q)> lines = [(a, b), .. supported];
        bool OnRoot(Vector3 v) => lines.Any(l => OffLine(l.P, l.Q, v) < 0.01);
        bool Along(Vector3 p, Vector3 q) => lines.Any(l => OffLine(l.P, l.Q, p) < 0.01 && OffLine(l.P, l.Q, q) < 0.01);
        bool Away(Node n) => !OnRoot(new(n.X, n.Y, n.Z)) && OnPlane(plate, n);
        if (document.Supports.Any(s => Away(s.Node)) || WallsUnder(document, plate).Any(w => SharesEdge(plate.Outline, w.Outline, Along)
                || w.Outline.Any(v => Away(new Node(0, v.X, v.Y, v.Z)))))
            return false;
        // Barra fora da linha de apoio que toca ou cruza a laje e chega ao chão pelas outras barras. O pilarete que só sobe da
        // laje e a viga de ponta solta não apoiam.
        var normal = PlaneGeometry.Normal(plate.Outline);
        bool Crosses(Member m) => Math.Abs(m.Start.Z - plate.Outline[0].Z) < 0.01 && Math.Abs(m.End.Z - plate.Outline[0].Z) < 0.01
            && (new Vector3(m.Start.X, m.Start.Y, m.Start.Z) + new Vector3(m.End.X, m.End.Y, m.End.Z)) * 0.5 is var middle && !OnRoot(middle) && Inside(plate.Outline, middle, normal);
        var touching = document.Members.Where(m => Crosses(m) || new[] { (At: m.Start, Far: m.End), (At: m.End, Far: m.Start) }
            .Any(x => Away(x.At) && !(IsColumn(document, m) && x.Far.Z > x.At.Z))).ToList();
        if (touching.Count > 0)
        {
            var at = document.Members.SelectMany(m => new[] { (Node: m.Start.Id, Far: m.End.Id), (Node: m.End.Id, Far: m.Start.Id) }).ToLookup(x => x.Node, x => x.Far);
            var reached = touching.SelectMany(m => new[] { m.Start.Id, m.End.Id }).ToHashSet();
            var queue = new Queue<int>(reached);
            while (queue.TryDequeue(out var node))
                foreach (var far in at[node].Where(reached.Add))
                    queue.Enqueue(far);
            if (document.Supports.Any(s => reached.Contains(s.Node.Id)))
                return false;
        }

        foreach (var other in document.Plates.Where(p => p.Id != plate.Id && p.Kind == PlateKind.Slab))
        {
            if (!SharesEdge(plate.Outline, other.Outline, Along))
                continue;
            // Sacada ao lado de sacada, na mesma viga ou em volta do canto, e o pedaço de canto sem viga seguem em balanço.
            var edges = SupportedEdges(document, other);
            if (edges.Count > 1 || edges.Count == 0 && Held(document, other, OnRoot) || edges is [var (c, d)] && !OnRoot(c) && Math.Abs((b.X - a.X) * (d.Y - c.Y) - (b.Y - a.Y) * (d.X - c.X)) < 1e-3 * Distance2(a, b) * Distance2(c, d))
                return false;
        }

        return true;
    }

    // Paredes que chegam por baixo ao plano da laje; a que só sobe dela (guarda-corpo) não apoia.
    private static IEnumerable<Plate> WallsUnder(StructuralModel document, Plate plate) =>
        document.Plates.Where(w => w.Kind == PlateKind.Wall && w.Outline.Min(v => v.Z) < plate.Outline[0].Z - 0.01);

    // Laje com pilar, nó apoiado ou parede embaixo, fora a reta pulada.
    private static bool Held(StructuralModel document, Plate plate, Func<Vector3, bool> skip) =>
        document.Supports.Select(s => s.Node).Concat(ColumnsOn(document, plate).Where(c => c.Members.Any(m => Other(m, c.Node).Z < c.Node.Z)).Select(c => c.Node))
            .Any(n => OnPlane(plate, n) && !skip(new(n.X, n.Y, n.Z)))
        || WallsUnder(document, plate).Any(w => SharesEdge(plate.Outline, w.Outline, (p, q) => skip(p) && skip(q)));

    /// <summary>Balanço preso só na laje vizinha ou numa parede, sem viga na borda em comum.</summary>
    internal static bool HangsFromSlab(StructuralModel document, Plate plate) => SupportedEdges(document, plate).Count == 0 && IsOverhang(document, plate);

    // Borda, numa reta só, em que a laje sem vigas encosta nas vizinhas apoiadas (em viga, pilar, parede ou apoio) ou numa parede embaixo; nula com mais de uma reta.
    // shortcut: a sacada presa noutra sacada também sem viga não acha a raiz; seguir a cadeia de lajes se isso aparecer.
    private static (Vector3 P, Vector3 Q)? SlabRoot(StructuralModel document, Plate plate)
    {
        var o = plate.Outline;
        var held = document.Plates.Where(p => p.Id != plate.Id && p.Kind == PlateKind.Slab && SharesEdge(o, p.Outline, (_, _) => false)
            && (SupportedEdges(document, p).Count > 0 || Held(document, p, _ => false))).Concat(WallsUnder(document, plate)).ToList();
        var edges = Enumerable.Range(0, o.Count).Select(i => (P: o[i], Q: o[(i + 1) % o.Count]))
            .Where(e => Distance2(e.P, e.Q) > 0.01 && held.Any(p => SharesEdge([e.P, e.Q], p.Outline, (_, _) => false))).ToList();
        return edges.Count > 0 && edges.All(e => OffLine(edges[0].P, edges[0].Q, e.P) < 0.01 && OffLine(edges[0].P, edges[0].Q, e.Q) < 0.01) ? edges[0] : null;
    }

    /// <summary>
    /// Contornos em balanço da laje: ela inteira ou, na placa única que passa além de uma viga, o pedaço do outro lado, com
    /// ponta além da face da viga, e na laje lisa, o que passa da linha dos últimos pilares (<see cref="PastColumns"/>). Vazio quando não há.
    /// shortcut: em contorno com reentrância que a linha da viga corta mais de uma vez, o pedaço pode não ser reconhecido.
    /// </summary>
    internal static IReadOnlyList<IReadOnlyList<Vector3>> Overhangs(StructuralModel document, Plate plate)
    {
        if (IsOverhang(document, plate))
            return [plate.Outline];
        var o = plate.Outline;
        var normal = PlaneGeometry.Normal(o);
        var parts = new List<IReadOnlyList<Vector3>>();
        foreach (var m in document.Members.Where(m => Math.Abs(m.Start.Z - m.End.Z) < 0.01 && Math.Abs(m.Start.Z - o[0].Z) < 0.01 && m.Length > 0.05
            && Inside(o, (new Vector3(m.Start.X, m.Start.Y, m.Start.Z) + new Vector3(m.End.X, m.End.Y, m.End.Z)) * 0.5, normal)))
        {
            Vector3 a = new(m.Start.X, m.Start.Y, m.Start.Z), b = new(m.End.X, m.End.Y, m.End.Z);
            var half = m.Section.Bounds is { } r ? (r.YMax - r.YMin) / 2 : 0;
            foreach (var sign in new[] { 1, -1 })
                if (Beyond(o, a, b, sign, half) is { } piece && IsOverhang(document, plate with { Outline = piece }))
                    parts.Add(piece);
        }

        return parts.Count > 0 ? parts : PastColumns(document, plate);
    }

    /// <summary>
    /// Na laje lisa, os pedaços do contorno além de uma linha entre dois apoios que deixa todos os outros do mesmo lado, com
    /// ponta além da face dos pilares dela. Um pedaço que encosta noutra laje fora dessa linha não conta.
    /// </summary>
    internal static IReadOnlyList<IReadOnlyList<Vector3>> PastColumns(StructuralModel document, Plate plate)
    {
        var columns = ColumnsOn(document, plate).Where(c => c.Members.Any(m => Other(m, c.Node).Z < c.Node.Z)).ToList();
        if (columns.Count == 0)
            return [];
        var (ax, ay, _) = plate.DesignAxes();
        // Os pilares e tudo mais que segura a laje: nós apoiados, vigas (também em balanço) e paredes no plano dela.
        var points = columns.Select(c => new Vector3(c.Node.X, c.Node.Y, c.Node.Z))
            .Concat(document.Supports.Select(s => s.Node).Concat(document.Members.Where(m => Math.Abs(m.Start.Z - m.End.Z) < 0.01).SelectMany(m => new[] { m.Start, m.End }))
                .Where(n => OnPlane(plate, n)).Select(n => new Vector3(n.X, n.Y, n.Z)))
            .Concat(document.Plates.Where(p => p.Kind == PlateKind.Wall).SelectMany(p => p.Outline).Where(v => Math.Abs(v.Z - plate.Outline[0].Z) < 0.01))
            .DistinctBy(v => (Math.Round(v.X, 2), Math.Round(v.Y, 2))).ToList();
        var parts = new List<IReadOnlyList<Vector3>>();
        for (var i = 0; i < points.Count; i++)
            for (var j = i + 1; j < points.Count; j++)
            {
                var (a, b) = (points[i], points[j]);
                var line = Distance2(a, b);
                double Side(Vector3 v) => ((b.X - a.X) * (v.Y - a.Y) - (b.Y - a.Y) * (v.X - a.X)) / line;
                var on = points.Where(v => Math.Abs(Side(v)) < 0.01).ToList();
                if (on.Any(v => Distance2(a, v) > line + 0.01 || Distance2(b, v) > line + 0.01))
                    continue; // a mesma linha sai do par mais afastado dela
                var normal = new Vector3(-(b.Y - a.Y) / line, (b.X - a.X) / line, 0);
                foreach (var sign in new[] { 1, -1 })
                {
                    if (points.Any(v => sign * Side(v) > 0.01))
                        continue;
                    var face = columns.Where(c => OffLine(a, b, new(c.Node.X, c.Node.Y, c.Node.Z)) < 0.01).Select(c => sign * Side(c.Center)
                        + Math.Abs(Vector3.Dot(normal, ax)) * c.Hx + Math.Abs(Vector3.Dot(normal, ay)) * c.Hy).DefaultIfEmpty(0).Max();
                    if (Beyond(plate.Outline, a, b, sign, face) is { } piece && !document.Plates.Any(p => p.Id != plate.Id && p.Kind == PlateKind.Slab
                        && SharesEdge(piece, p.Outline, (u, v) => OffLine(a, b, u) < 0.01 && OffLine(a, b, v) < 0.01)))
                        parts.Add(piece);
                }
            }

        return parts;
    }

    // Pedaço do contorno de um lado da reta ab, se passa mais de 1 cm da face dela; nulo quando não passa.
    private static List<Vector3>? Beyond(IReadOnlyList<Vector3> o, Vector3 a, Vector3 b, int sign, double face)
    {
        double Side(Vector3 v) => sign * ((b.X - a.X) * (v.Y - a.Y) - (b.Y - a.Y) * (v.X - a.X)) / Distance2(a, b);
        var piece = new List<Vector3>();
        for (var i = 0; i < o.Count; i++)
        {
            var (p, q) = (o[i], o[(i + 1) % o.Count]);
            var (dp, dq) = (Side(p), Side(q));
            if (dp >= -1e-6)
                piece.Add(p);
            if (dp > 1e-6 && dq < -1e-6 || dp < -1e-6 && dq > 1e-6)
                piece.Add(p + (q - p) * (dp / (dp - dq)));
        }

        return piece.Count >= 3 && piece.Max(Side) > face + 0.01 ? piece : null;
    }

    // Trecho em comum, com mais de 1 cm e na mesma cota, entre uma borda de cada contorno, fora as bordas puladas do primeiro.
    private static bool SharesEdge(IReadOnlyList<Vector3> one, IReadOnlyList<Vector3> other, Func<Vector3, Vector3, bool> skip)
    {
        for (var i = 0; i < one.Count; i++)
        {
            var (p, q) = (one[i], one[(i + 1) % one.Count]);
            if (Distance2(p, q) is not (> 0.01 and var length) || skip(p, q))
                continue;
            double Along(Vector3 v) => ((v.X - p.X) * (q.X - p.X) + (v.Y - p.Y) * (q.Y - p.Y)) / length;
            for (var j = 0; j < other.Count; j++)
            {
                var (r, s) = (other[j], other[(j + 1) % other.Count]);
                if (Math.Abs(r.Z - p.Z) < 0.01 && Math.Abs(s.Z - p.Z) < 0.01 && OffLine(p, q, r) < 0.01 && OffLine(p, q, s) < 0.01
                    && Math.Min(length, Math.Max(Along(r), Along(s))) - Math.Max(0, Math.Min(Along(r), Along(s))) > 0.01)
                    return true;
            }
        }

        return false;
    }

    private static double Distance2(Vector3 a, Vector3 b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
}
