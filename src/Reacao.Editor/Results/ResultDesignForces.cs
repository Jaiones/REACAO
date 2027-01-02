using Reacao.Codes.Concrete;
using Reacao.Codes.Design;
using Reacao.Codes.Nbr;
using Reacao.Core.Model;
using Reacao.Editor.Scene;

namespace Reacao.Editor.Results;

/// <summary>
/// Esforços das combinações calculadas para o dimensionamento (roteiro 4.1b): a ponte entre o resultado do motor e a
/// fachada de normas (<see cref="IMemberDesigner"/>). As barras são as do modelo de análise (<see cref="ResultSet.Model"/>);
/// as seções são as dos diagramas, L/20 e as de mudança do carregamento (antes e logo depois). Os números e as posições
/// são os da barra do documento: a barra que o cálculo dividiu (divisões, malha da laje, nó sobre o eixo) é lida pelos
/// trechos (<see cref="ResultState.Locate"/>).
/// </summary>
public sealed class ResultDesignForces : IDesignForces
{
    private readonly StructuralModel _model;
    private readonly Dictionary<string, (ResultState Result, int Index)> _states;
    private readonly Dictionary<string, ResultState> _cases;
    private readonly Dictionary<int, Member> _members;
    private readonly IReadOnlyDictionary<int, IReadOnlyList<PieceSpan>> _pieces;
    // As seções só dependem do resultado e a mesma barra é lida mais de uma vez na mesma conta (o memorial verifica e
    // depois refaz a verificação ao detalhar as armaduras); com o vento repartido pelos panos são centenas de seções por
    // combinação. Ficam com esta instância: guardar com o resultado custava ~300 MB no prédio de 8 pavimentos.
    // Por barra, na ordem das combinações: um dicionário só para todas parava as threads a cada vez que crescia.
    private System.Collections.Concurrent.ConcurrentDictionary<int, SectionForces[]?[]> _stations = new();

    // Ordem em que as barras entraram na lembrança: no teto, saem as mais antigas (ver Stations).
    private System.Collections.Concurrent.ConcurrentQueue<int> _order = new();

    // Redução da NBR 6120 (6.12): por trecho de pilar do cálculo, quanto sai da força normal de cada caso variável de uso.
    private readonly Dictionary<int, (string Case, double Cut)[]> _reduction;

    /// <summary>
    /// Redução da NBR 6120 aplicada (vazia sem <c>Analysis.LoadReduction</c>): por trecho de pilar do cálculo, a parcela tirada
    /// da força normal de cada caso redutível (kN, no sinal da força normal: negativa = compressão a menos).
    /// </summary>
    public IReadOnlyDictionary<int, (string Case, double Cut)[]> Reduction => _reduction;
    private readonly Dictionary<string, Dictionary<string, double>> _factors;

    // Barras que chegam a cada nó e nós presos por outra coisa, para achar a ponta livre do balanço.
    private readonly Lazy<ILookup<int, int>> _touching;
    private readonly Lazy<HashSet<int>> _held;
    private readonly Lazy<HashSet<int>> _fixed;
    private readonly Lazy<Dictionary<int, Member>> _modelMembers;

    /// <summary>Resultado de onde vêm os esforços.</summary>
    public ResultSet Set { get; }

    /// <inheritdoc/>
    public object Analysis => _levers is null ? Set : this;

    // Pórtico das vigas alavanca experimentado no lugar do calculado.
    private LeverFrames? _levers;

    /// <inheritdoc/>
    public IDesignForces? WithLeverHeight(int foundation, double height)
    {
        if (LeverFrames.Of(Set).WithHeight(Set, foundation, height) is not { } levers)
            return null;
        var copy = (ResultDesignForces)MemberwiseClone();
        (copy._levers, copy._stations, copy._order, copy._stored) = (levers, new(), new(), 0);
        return copy;
    }

    public IReadOnlyList<Codes.Concrete.Foundations.FoundationLoad> FoundationLoads(StructuralModel model, Foundation foundation) =>
        FoundationChecks.Loads(model, foundation, Set, this)(foundation.Columns[0].Node);

    /// <inheritdoc/>
    public bool? SecondOrder => Set.SecondOrder;

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ResultSet, System.Runtime.CompilerServices.StrongBox<(double, Reacao.Codes.Stability.SwayClass)?>> SwayCache = new();

    /// <inheritdoc/>
    /// <remarks>
    /// Os mesmos pavimentos e B_2 da aba Estabilidade global e do memorial, em X e Y de cada combinação última; uma vez por
    /// resultado. Só na análise linear do Reação: com P-Delta os deslocamentos já são de 2ª ordem. Combinação em que o B_2
    /// é recusado (instável em 1ª ordem) dá B_2 infinito e grande deslocabilidade.
    /// </remarks>
    public (double B2, Reacao.Codes.Stability.SwayClass Class)? Displaceability => Set.SecondOrder == false
        ? SwayCache.GetValue(Set, s => new(Sway(s, _model, Combinations))).Value
        : null;

    private static (double, Reacao.Codes.Stability.SwayClass)? Sway(ResultSet set, StructuralModel model, IReadOnlyList<DesignCombination> combinations)
    {
        var states = set.States.Where(s => s.Kind == ResultKind.Combination && s.State is not null).ToDictionary(s => s.Name, s => s.State!);
        var storeys = new[] { StoreyBuilder.For(model, 0), StoreyBuilder.For(model, 1) };
        var all = combinations.Where(c => c.Ultimate && states.ContainsKey(c.Name)).SelectMany(c => new[] { 0, 1 }.Select(axis => (c, axis)))
            .AsParallel().Select(p => storeys[p.axis](states[p.c.Name])).Where(i => i is not null)
            .Select(i =>
            {
                try
                {
                    var r = Reacao.Codes.Stability.GlobalStability.Sway(i!.Drifts, set.Sway is not null);
                    return ((double, Reacao.Codes.Stability.SwayClass)?)(r.B2.Max(), r.Class);
                }
                catch (ArgumentException)
                {
                    // Com força horizontal no andar (o Build já tirou o resto), a recusa é instabilidade de 1ª ordem ou
                    // deslocamento contra a força: largar a combinação deixava o pior B_2 das outras dizer "pequena".
                    return ((double, Reacao.Codes.Stability.SwayClass)?)(double.PositiveInfinity, Reacao.Codes.Stability.SwayClass.Large);
                }
            }).Where(r => r is not null).ToList();
        return all.Count == 0 ? null : all.MaxBy(r => r!.Value.Item1);
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ResultSet, IReadOnlyList<Reacao.Connections.Design.ConnectionCheckResult>> ConnectionChecksCache = new();

    /// <summary>
    /// Verificação das ligações deste resultado, feita uma vez: a leitura das ligações e o memorial do mesmo cálculo
    /// repetiam os elementos finitos dos nós (no galpão do teste, 70 s cada).
    /// </summary>
    public IReadOnlyList<Reacao.Connections.Design.ConnectionCheckResult> ConnectionChecks() =>
        ConnectionChecksCache.GetValue(Set, _ =>
        {
            // Perfis do usuário do arquivo: sem eles o nó soldado de U do galpão IBLab derrubava a aba inteira, e a lista
            // guardada aqui seguia para o memorial.
            using var profiles = Catalog.ProfileScope.For(_model);
            return Reacao.Connections.Design.ConnectionChecks.Run(AnalysisRunner.WholeOf(_model) ?? _model, this);
        });

    public ResultDesignForces(ResultSet set)
    {
        Set = set;
        _model = set.Model ?? throw new ArgumentException("Resultado sem modelo de análise.", nameof(set));
        // Comprimentos do documento: com desaprumo a barra calculada é um pouco mais longa, e a seção da ponta cairia fora
        // do trecho destravado (a norma ficava com C_b = 1 justo no maior momento).
        _members = set.Plumb!.Members.ToDictionary(m => m.Id);
        _pieces = AnalysisRunner.PiecesOf(_model) ?? new Dictionary<int, IReadOnlyList<PieceSpan>>();
        var combinations = set.States.Where(s => s.Kind == ResultKind.Combination && s.State is not null).ToList();
        _states = combinations.Select((s, i) => (s, i)).ToDictionary(p => p.s.Name, p => p);
        _cases = set.States.Where(s => s.Kind == ResultKind.Case && s.State is not null).GroupBy(s => s.Name).ToDictionary(g => g.Key, g => g.First());
        _touching = new(() => _model.Members.SelectMany(m => new[] { (Node: m.Start.Id, m.Id), (Node: m.End.Id, m.Id) }).ToLookup(t => t.Node, t => t.Id));
        // Apoio, sólido e vínculo seguram a ponta de qualquer jeito; casca e diafragma podem só carregá-la (LoadedTip).
        _fixed = new(() => _model.Supports.Select(s => s.Node.Id).Concat(_model.Solids.SelectMany(s => s.Nodes).Select(n => n.Id))
            .Concat(_model.EqualConstraints.SelectMany(c => c.Nodes).Select(n => n.Id)).Concat(_model.RigidBodies.SelectMany(c => c.Nodes).Select(n => n.Id)).ToHashSet());
        _held = new(() => _model.Shells.SelectMany(s => s.Nodes).Concat(_model.Diaphragms.SelectMany(d => d.Nodes)).Select(n => n.Id).Concat(_fixed.Value).ToHashSet());
        _wholeAt = new(() => (AnalysisRunner.WholeOf(_model) ?? _model).Members.SelectMany(m => new[] { (Node: m.Start.Id, Member: m), (Node: m.End.Id, Member: m) }).ToLookup(t => t.Node, t => t.Member));
        _modelMembers = new(() => _model.Members.ToDictionary(m => m.Id));
        _reference = new(() => _model.Combinations.Where(c => _states.ContainsKey(c.Name) && !IsUltimate(c.Name))
            .OrderBy(c => c.Kind == CombinationKind.ServiceQuasiPermanent ? 0 : 1).FirstOrDefault()?.Name);
        Combinations = combinations.Select(s => new DesignCombination(s.Name, IsUltimate(s.Name))).ToList();
        var plumb = set.Plumb ?? _model;
        _reduction = plumb.Analysis.LoadReduction ? LoadReduction(_model, plumb.LoadReductionFloors, _cases) : [];
        _factors = _reduction.Count == 0 ? [] : _model.Combinations.GroupBy(c => c.Name)
            .ToDictionary(g => g.Key, g => g.First().Terms.GroupBy(t => t.Case.Name).ToDictionary(t => t.Key, t => t.Sum(x => x.Factor)));
    }

    /// <summary>Caso que a NBR 6120 (6.12) deixa reduzir: variável de uso normal, fora vento, temperatura e ponte rolante.</summary>
    internal static bool Reducible(LoadCase c) =>
        c.Nature == LoadNature.Variable && c.Occurrence == LoadOccurrence.Normal && c.Imperfection is null && c.PsiClass != Nbr8681.CraneRunwayPsi;

    /// <summary>
    /// Parcela tirada da força normal de cada trecho de pilar, por caso redutível: N do caso no topo do trecho menos Σ αₙ·ΔNₙ
    /// dos pisos acima (<see cref="Nbr6120Reduction"/>). Só são pisos as cotas gravadas; os nós entre elas (divisões, trechos)
    /// ficam com o α do piso de cima. Piso sem uso gravado não é redutível.
    /// </summary>
    internal static Dictionary<int, (string Case, double Cut)[]> LoadReduction(StructuralModel model, IReadOnlyList<LoadReductionFloor> floors, IReadOnlyDictionary<string, ResultState> cases)
    {
        var reducible = model.LoadCases.Where(Reducible).Select(c => c.Name).Where(cases.ContainsKey).ToList();
        var cut = new Dictionary<int, List<(string, double)>>();
        if (reducible.Count == 0 || floors.Count == 0)
            return [];
        var rules = Nbr6120.Edition2019.Rules;
        foreach (var stack in Nbr6120Reduction.ColumnStacks(model))
        {
            var floorOf = stack.FloorElevationsTopDown.Select(z => floors.FirstOrDefault(f => Math.Abs(f.Elevation - z) < 1e-6)).ToList();
            var listed = floorOf.Where(f => f is not null).Select(f => new FloorUse(f!.Use, f.Reducible)).ToList();
            var alphas = rules.ReductionMultipliers(listed);
            foreach (var name in reducible)
            {
                var state = cases[name].State!;
                double above = 0, reduced = 0, alpha = 1;
                var k = 0;
                for (var i = 0; i < stack.SegmentsTopDown.Count; i++)
                {
                    var m = stack.SegmentsTopDown[i];
                    if (floorOf[i] is not null)
                        alpha = alphas[k++];
                    var n = state.InternalForcesAt(m.Id, m.Start.Z >= m.End.Z ? 0 : m.Length).N;
                    reduced += alpha * (n - above);
                    above = n;
                    if (n != reduced)
                        (cut.TryGetValue(m.Id, out var list) ? list : cut[m.Id] = []).Add((name, n - reduced));
                }
            }
        }

        return cut.ToDictionary(kv => kv.Key, kv => kv.Value.ToArray());
    }

    public IReadOnlyList<DesignCombination> Combinations { get; }

    /// <summary>
    /// Último ou de serviço pelo tipo da combinação gerada; a escrita pelo usuário é de serviço só se o nome começar
    /// por "ELS", como na barra de resultados.
    /// </summary>
    private bool IsUltimate(string name) => _model.Combinations.FirstOrDefault(c => c.Name == name) is { } c && c.Kind != CombinationKind.User
        ? c.Kind is CombinationKind.UltimateNormal or CombinationKind.UltimateSpecial or CombinationKind.UltimateExceptional
        : !name.StartsWith("ELS", StringComparison.OrdinalIgnoreCase);

    /// <summary>Nós das pontas e comprimento da barra do documento (juntando os trechos da barra dividida no cálculo).</summary>
    private (Node Start, Node End, double Length)? Span(int memberId)
    {
        if (_pieces.TryGetValue(memberId, out var spans) && _members.TryGetValue(spans[0].Member, out var first) && _members.TryGetValue(spans[^1].Member, out var last))
            return (first.Start, last.End, spans[^1].To);
        return _members.TryGetValue(memberId, out var m) ? (m.Start, m.End, m.Length) : null;
    }

    private SectionForces At(ResultState result, int memberId, double x, string? combination = null)
    {
        var (piece, at) = result.Locate(memberId, x);
        var f = result.State!.InternalForcesAt(piece, at);
        if (combination is not null)
            f = CollectorForces.Of(Set).Add((_levers ?? LeverFrames.Of(Set)).Add(f, combination, piece, at), combination, piece, at);
        var n = f.N;
        // Redução linear por cima da combinação: em P-Delta a parcela tirada é a de 1ª ordem do caso.
        if (combination is not null && _reduction.TryGetValue(piece, out var cuts) && _factors.TryGetValue(combination, out var factors))
            foreach (var (name, cut) in cuts)
                n -= factors.GetValueOrDefault(name) * cut;
        return new SectionForces(x, Clean(n), Clean(f.Vy), Clean(f.Vz), Clean(f.T), Clean(f.My), Clean(f.Mz));
    }

    // Resíduo de arredondamento do motor (milésimo de newton) não é esforço: um N de −10⁻¹⁷ kN fazia da barra só fletida
    // ou tracionada uma barra comprimida, com o limite de esbeltez de 200 no lugar de 300.
    private static double Clean(double v) => Math.Abs(v) < 1e-6 ? 0 : v;

    public IReadOnlyList<SectionForces> Stations(int memberId, string combination)
    {
        if (!_states.TryGetValue(combination, out var state))
            return [];
        if (!_stations.TryGetValue(memberId, out var known))
        {
            var fresh = new SectionForces[]?[_states.Count];
            known = _stations.GetOrAdd(memberId, fresh);
            if (ReferenceEquals(known, fresh))
                _order.Enqueue(memberId);
        }

        if (known[state.Index] is { } stations)
            return stations;
        // Com milhares de combinações (galpão com ponte rolante: ~0,9 MB por combinação) a lembrança crescia sem fim: no teto,
        // saem as barras que entraram primeiro até sobrar 3/4. Esquecer tudo, como antes, refazia as seções da própria barra e
        // das vizinhas no meio da verificação: a casa de 178 barras e 1.484 combinações levava 80 s (passeio, 02/01).
        // shortcut: fila por ordem de entrada, não de uso; trocar por LRU se uma barra antiga voltar a ser muito pedida.
        if (Interlocked.Increment(ref _stored) > Capacity)
            Evict(memberId);

        return known[state.Index] = Sample(memberId, combination, state.Result);
    }

    private void Evict(int keep)
    {
        lock (_order)
        {
            for (var tries = _order.Count; tries > 0 && Volatile.Read(ref _stored) > Capacity * 3 / 4 && _order.TryDequeue(out var old); tries--)
            {
                if (old == keep)
                    _order.Enqueue(old);
                else if (_stations.TryRemove(old, out var gone))
                    Interlocked.Add(ref _stored, -gone.Count(x => x is not null));
            }
        }
    }

    // Barra × combinação guardadas (~1,6 kB cada no galpão com ponte): 1/16 da memória do computador, como as matrizes do cálculo
    // (FactorCache), e ~400 MB no mínimo. Uma casa de 178 barras e 1.484 combinações passava por pouco dos 250 mil e relia esforços.
    internal static readonly int MaxStored = (int)Math.Clamp(GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / 16 / 1600, 250_000, 2_000_000);
    private int _stored;

    /// <summary>Teto da lembrança (testes usam um pequeno).</summary>
    internal int Capacity { get; init; } = MaxStored;

    internal int Stored => Volatile.Read(ref _stored);

    private SectionForces[] Sample(int memberId, string combination, ResultState result)
    {
        if (Span(memberId) is not { } span)
            return [];
        var length = span.Length;
        var xs = new List<double>(ResultSampler.Divisions + 1);
        for (var i = 0; i <= ResultSampler.Divisions; i++)
            xs.Add(length * i / ResultSampler.Divisions);
        foreach (var b in result.LoadBreakpoints(memberId))
        {
            if (b > 0 && b < length)
            {
                xs.Add(b);
                xs.Add(Math.Min(length, b + 1e-9 * length));
            }
        }

        if (xs.Count > ResultSampler.Divisions + 1)
            xs = xs.Distinct().Order().ToList();
        var stations = new SectionForces[xs.Count];
        for (var i = 0; i < stations.Length; i++)
            stations[i] = At(result, memberId, xs[i], combination);
        return stations;
    }

    /// <summary>Esforços numa posição qualquer da barra, para os pontos do Cb (NBR 8800, 5.4.2.3).</summary>
    public SectionForces? ForcesAt(int memberId, string combination, double x)
    {
        if (!_states.TryGetValue(combination, out var state) || Span(memberId) is null)
            return null;
        return At(state.Result, memberId, x, combination);
    }

    public SectionForces? CaseForcesAt(int memberId, string loadCase, double x) =>
        _cases.TryGetValue(loadCase, out var result) && Span(memberId) is not null ? At(result, memberId, x) : null;

    /// <summary>Barras da peça da barra (ADR 00197) quando ela ainda é uma cadeia alinhada; senão nulo (barra sozinha).</summary>
    private IReadOnlyList<int>? PieceChain(int memberId)
    {
        // Nas barras do documento: as que a malha da laje dividiu já não se encadeiam no modelo calculado, e a peça era ignorada.
        var whole = AnalysisRunner.WholeOf(_model) ?? _model;
        return whole.PieceOf(memberId) is { } piece ? MemberPieces.Chain(whole, piece.Members).Members : null;
    }

    /// <summary>
    /// Maior flecha (m) em relação à reta entre as pontas da barra ou, quando ela está num grupo de flecha em cadeia,
    /// entre as pontas do grupo (ou da peça, ADR 00197): deslocamento menos o da corda no mesmo ponto, sem a parcela ao longo da corda.
    /// Amostra a linha elástica em L/20 de cada barra.
    /// </summary>
    public CrackedDeflection? CrackedDeflection(StructuralModel document, int memberId, string combination) =>
        CrackedGrid.Deflection(document, Set, memberId, combination);

    public double? Deflection(int memberId, string combination) => Measure(memberId, _states.GetValueOrDefault(combination).Result)?.Total;

    /// <summary>A flecha de <see cref="Deflection"/> projetada nos eixos locais z e y da barra (maior de cada um).</summary>
    public (double Z, double Y)? DeflectionLocal(int memberId, string combination) => Measure(memberId, _states.GetValueOrDefault(combination).Result)?.Local;

    /// <summary>A flecha de <see cref="DeflectionLocal"/> num caso de carga.</summary>
    public (double Z, double Y)? CaseDeflectionLocal(int memberId, string loadCase) => Measure(memberId, _cases.GetValueOrDefault(loadCase))?.Local;

    private (double Total, (double Z, double Y)? Local)? Measure(int memberId, ResultState? result)
    {
        if (result is null || Span(memberId) is null)
            return null;
        // Balanço: a flecha é contra a ponta presa, e não contra a corda, que esconderia o deslocamento da ponta livre.
        var (members, ends, free) = Chain(memberId)!.Value;

        var a = new Vec3(ends[0].X, ends[0].Y, ends[0].Z);
        var b = new Vec3(ends[1].X, ends[1].Y, ends[1].Z);
        var ua = NodeDisplacement(result, ends[0].Id);
        var ub = NodeDisplacement(result, ends[1].Id);
        if (ua is null || ub is null)
            return null;
        if (free == 0)
            ua = ub;
        else if (free == 1)
            ub = ua;
        var axis = b - a;
        var span2 = Vec3.Dot(axis, axis);
        var max = 0.0;
        var (maxZ, maxY) = (0.0, 0.0);
        // Eixos da própria barra (do primeiro trecho, na barra dividida no cálculo).
        var local = (_pieces.TryGetValue(memberId, out var parts) ? _members.GetValueOrDefault(parts[0].Member) : _members.GetValueOrDefault(memberId))?.LocalAxes();
        foreach (var (id, m) in members)
        {
            var start = new Vec3(m.Start.X, m.Start.Y, m.Start.Z);
            var dir = new Vec3(m.End.X, m.End.Y, m.End.Z) - start;
            if (ResultSampler.ElasticLine(result, id, m.Length) is not { } line)
                return null;
            for (var i = 0; i < line.Length; i++)
            {
                var t = (double)i / (line.Length - 1);
                var u = line[i];
                var along = Vec3.Dot(start + dir * t - a, axis) / span2;
                var d = u - (ua.Value * (1 - along) + ub.Value * along);
                d -= axis * (Vec3.Dot(d, axis) / span2);
                max = Math.Max(max, d.Length);
                if (local is not null)
                {
                    maxY = Math.Max(maxY, Math.Abs(d.X * local[1, 0] + d.Y * local[1, 1] + d.Z * local[1, 2]));
                    maxZ = Math.Max(maxZ, Math.Abs(d.X * local[2, 0] + d.Y * local[2, 1] + d.Z * local[2, 2]));
                }
            }
        }

        return (max, local is null ? null : (maxZ, maxY));
    }

    public double CompositeStiffness(int memberId) => AnalysisRunner.CompositeOf(Set.Plumb!)?.GetValueOrDefault(memberId, 1) ?? 1;

    public double DeflectionSpanFactor(int memberId) =>
        Chain(memberId) is { FreeEnd: not null } ? 2 : 1;

    private readonly System.Collections.Concurrent.ConcurrentDictionary<int, (List<(int Id, (Node Start, Node End, double Length) Span)> Members, List<Node> Ends, int? FreeEnd)?> _chains = new();

    /// <summary>
    /// Barras em que a flecha é medida (a barra, o grupo de flecha ou a peça), os dois nós das pontas e a ponta livre; só
    /// depende do modelo e é pedida em cada combinação.
    /// </summary>
    private (List<(int Id, (Node Start, Node End, double Length) Span)> Members, List<Node> Ends, int? FreeEnd)? Chain(int memberId) =>
        _chains.GetOrAdd(memberId, FindChain);

    private (List<(int Id, (Node Start, Node End, double Length) Span)> Members, List<Node> Ends, int? FreeEnd)? FindChain(int memberId)
    {
        if (Span(memberId) is not { } member)
            return null;
        var chain = (_model.DeflectionGroupOf(memberId)?.Members ?? ConcreteRun(memberId) ?? PieceChain(memberId))?.Select(id => (Id: id, Span: Span(id))).ToList();
        var members = chain is not null && chain.All(m => m.Span is not null)
            ? chain.Select(m => (m.Id, Span: m.Span!.Value)).ToList()
            : [(Id: memberId, Span: member)];
        var ends = members.SelectMany(m => new[] { m.Span.Start, m.Span.End }).GroupBy(n => n.Id).Where(g => g.Count() == 1).Select(g => g.First()).ToList();
        if (ends.Count != 2)
        {
            members = [(memberId, member)]; // grupo que não forma cadeia: mede só a barra
            ends = [member.Start, member.End];
        }
        return (members, ends, FreeEnd(ends, members.Select(m => m.Id).ToList()));
    }

    /// <inheritdoc/>
    public IReadOnlyList<(int Member, double Length, bool Along)>? DeflectionSpan(int memberId)
    {
        if (Chain(memberId) is not var (members, ends, _))
            return null;
        static Vec3 At(Node n) => new(n.X, n.Y, n.Z);
        var axis = At(ends[1]) - At(ends[0]);
        return [.. members.OrderBy(m => Vec3.Dot(At(m.Span.Start) + At(m.Span.End), axis))
            .Select(m => (m.Id, m.Span.Length, Vec3.Dot(At(m.Span.End) - At(m.Span.Start), axis) > 0))];
    }

    // Barras do documento (inteiras) por nó, para andar pela viga de concreto.
    private readonly Lazy<ILookup<int, Member>> _wholeAt;

    /// <summary>
    /// Vão da viga de concreto entre apoios: as barras alinhadas e rígidas entre si, passando pelos nós que não a seguram, como o
    /// do pilar que nasce nela ou o da viga que se apoia nela. Seguram: apoio, solo, sólido ou vínculo, pilar ou parede que desce do nó e a
    /// viga transversal que a empurra para cima na combinação de referência (essa não corta a peça unida à mão, ADR 00197).
    /// Nulo na barra que não é viga de concreto; a peça que passa por cima de um pilar é medida vão a vão.
    /// </summary>
    private IReadOnlyList<int>? ConcreteRun(int memberId)
    {
        var whole = AnalysisRunner.WholeOf(_model) ?? _model;
        if (_reference.Value is not { } reference || whole.FindMember(memberId) is not { } m || !IsBeam(m))
            return null;
        var piece = whole.PieceOf(memberId)?.Members;
        List<int> run = [memberId];
        foreach (var from in new[] { m.Start, m.End })
            for (var (at, n) = (m, from); Next(at, n) is { } next && !run.Contains(next.Id); (at, n) = (next, next.Start.Id == n.Id ? next.End : next.Start))
                run.Add(next.Id);
        return run;

        bool IsBeam(Member o) => ConcreteMemberDesigner.IsConcrete(o.Material) && o.Behavior == MemberBehavior.Frame
            && whole.EffectiveDesign(o).Role != MemberRole.Column && Math.Abs(o.EndPoint.Z - o.StartPoint.Z) < 0.7 * o.Length;

        Member? Next(Member at, Node n)
        {
            static bool Rigid(Member o, Node n) => (o.Start.Id == n.Id ? o.ConnectionAtStart : o.ConnectionAtEnd) == EndConnection.Rigid;
            var here = _wholeAt.Value[n.Id].Where(o => o.Id != at.Id).ToList();
            var dir = (at.EndPoint - at.StartPoint).Normalized();
            var next = here.FirstOrDefault(o => IsBeam(o) && Rigid(o, n) && Math.Abs(Vector3.Dot((o.EndPoint - o.StartPoint).Normalized(), dir)) > MemberPieces.AlignedCosine);
            if (next is null || !Rigid(at, n) || _fixed.Value.Contains(n.Id) || ConcreteMemberDesigner.WallBelow(whole, n)
                || ConcreteMemberDesigner.OnSoil(_model, n)
                || here.Any(o => !IsBeam(o) && Math.Abs(o.End.Z - o.Start.Z) > 0.7 * o.Length && Math.Min(o.Start.Z, o.End.Z) < n.Z - 1e-3))
                return null;
            return piece is not null && piece.Contains(at.Id) && piece.Contains(next.Id) || Lift(at, next, n) <= 1e-3 ? next : null;
        }

        // Força vertical (kN, para cima positiva) que as outras barras fazem no nó da viga.
        double Lift(Member at, Member next, Node n)
        {
            var state = _states[reference].Result.State!;
            int[] line = [at.Id, next.Id];
            var own = line.SelectMany(id => _pieces.TryGetValue(id, out var spans) ? spans.Select(s => s.Member) : [id]).ToHashSet();
            var lift = 0.0;
            foreach (var o in _touching.Value[n.Id].Where(id => !own.Contains(id)).Select(id => _modelMembers.Value[id]))
            {
                var start = o.Start.Id == n.Id;
                var (f, axes) = (state.InternalForcesAt(o.Id, start ? 0 : o.Length), o.LocalAxes());
                lift += (start ? 1 : -1) * (f.N * axes[0, 2] - f.Vy * axes[1, 2] - f.Vz * axes[2, 2]);
            }

            return lift;
        }
    }

    /// <summary>
    /// Índice da ponta livre quando só uma das duas é: nada mais chega ao nó, nem barra, apoio, casca, sólido ou vínculo, ou o
    /// que chega só carrega a ponta (<see cref="LoadedTip"/>).
    /// </summary>
    private int? FreeEnd(IReadOnlyList<Node> ends, IReadOnlyList<int> members)
    {
        var own = members.SelectMany(id => _pieces.TryGetValue(id, out var spans) ? spans.Select(s => s.Member) : [id]).ToHashSet();
        bool Free(Node n) => !_held.Value.Contains(n.Id) && _touching.Value[n.Id].All(own.Contains);
        return (Free(ends[0]), Free(ends[1])) switch
        {
            (true, false) => 0,
            (false, true) => 1,
            (true, true) => null,
            _ => (LoadedTip(ends[0], ends[1], members, own), LoadedTip(ends[1], ends[0], members, own)) switch { (true, false) => 0, (false, true) => 1, _ => null },
        };
    }

    // Combinação que decide se a ponta apoia ou é carregada: a quase permanente e, sem ela, a primeira de serviço.
    private readonly Lazy<string?> _reference;

    /// <summary>
    /// Ponta de balanço com outra viga ou laje chegando nela: o que chega empurra a ponta para baixo, e ela desce em relação à
    /// outra, ou o momento é negativo em toda a barra. Sem isso, a viga de borda na ponta escondia o balanço e a flecha saía contra a corda, perto de zero. Barra que
    /// segue na mesma linha ou que chega por baixo (pilar, escora) não deixa a ponta livre.
    /// shortcut: o sentido vem de uma combinação só; rever se aparecer ponta que troca de papel entre combinações.
    /// </summary>
    private bool LoadedTip(Node tip, Node root, IReadOnlyList<int> members, HashSet<int> own)
    {
        static Vec3 At(Node n) => new(n.X, n.Y, n.Z);
        if (_reference.Value is not { } combination || _fixed.Value.Contains(tip.Id))
            return false;
        var along = At(tip) - At(root);
        if (Math.Abs(along.Z) > 0.5 * along.Length)
            return false;
        foreach (var id in _touching.Value[tip.Id].Where(id => !own.Contains(id)))
        {
            var o = _modelMembers.Value[id];
            var away = (o.Start.Id == tip.Id ? At(o.End) : At(o.Start)) - At(tip);
            if (away.Z < -0.5 * away.Length || Math.Abs(Vec3.Dot(away, along)) > 0.5 * away.Length * along.Length)
                return false;
        }

        var last = members.First(id => Span(id) is { } s && (s.Start.Id == tip.Id || s.End.Id == tip.Id));
        var span = Span(last)!.Value;
        var atStart = span.Start.Id == tip.Id;
        if (ForcesAt(last, combination, atStart ? 0 : span.Length) is not { } f || _members.GetValueOrDefault(last)?.LocalAxes() is not { } axes
            || NodeDisplacement(tip.Id, combination) is not { } ut || NodeDisplacement(root.Id, combination) is not { } ur)
            return false;
        if (ut.Z >= ur.Z - 1e-9)
            return false;
        // Força vertical do resto da estrutura na ponta da barra: a cortante no início, e o oposto dela no fim.
        var push = (atStart ? 1 : -1) * (f.Vz * axes[2, 2] + f.Vy * axes[1, 2]);
        if (push < -1e-6)
            return true;
        // Dois balanços que se encontram na ponta: um segura o outro um pouco, e os dois descem. O que segue de balanço é o
        // momento negativo em toda a barra; a viga apoiada na ponta tem positivo no vão (9/16 do negativo, com carga uniforme).
        var moments = members.SelectMany(id => Stations(id, combination)).Select(x => x.My * Math.Sign(axes[2, 2])).ToList();
        return moments.Max() <= -0.1 * moments.Min();
    }

    /// <summary>Deslocamento do nó (m) na combinação; nulo quando a combinação ou o nó não existem.</summary>
    public Vec3? NodeDisplacement(int nodeId, string combination) =>
        _states.TryGetValue(combination, out var state) ? NodeDisplacement(state.Result, nodeId) : null;

    (double X, double Y, double Z)? IDesignForces.NodeDisplacement(int nodeId, string combination) =>
        NodeDisplacement(nodeId, combination) is { } u ? (u.X, u.Y, u.Z) : null;

    (double X, double Y, double Z)? IDesignForces.CaseNodeDisplacement(int nodeId, string loadCase) =>
        _cases.TryGetValue(loadCase, out var state) && NodeDisplacement(state, nodeId) is { } u ? (u.X, u.Y, u.Z) : null;

    private static Vec3? NodeDisplacement(ResultState result, int nodeId)
    {
        try
        {
            var u = result.State!.Displacement(nodeId);
            return new Vec3(u.Ux, u.Uy, u.Uz);
        }
        catch (KeyNotFoundException)
        {
            return null;
        }
    }
}
