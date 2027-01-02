using Reacao.Core.Model;
using Reacao.Core.Validation;
using Reacao.Solver.Linear;

namespace Reacao.Solver;

/// <summary>
/// Análise estática linear de estruturas de barras pelo método da rigidez direta: pórtico espacial, treliça
/// espacial e, como casos particulares, pórtico e treliça planos. Seis graus de liberdade por nó:
/// Ux, Uy, Uz, Rx, Ry, Rz.
/// <para>
/// Fontes: elemento e transformação — Logan, A First Course in the Finite Element Method, 4ª ed., seções 3.7,
/// 4.1, 4.6, 5.3 e 5.5; montagem, engastamento perfeito, articulações e recalques — Martha, Métodos Básicos da
/// Análise de Estruturas, caps. 4, 6 e 7. Ver <c>docs/adr/0004-modelo-unico-3d.md</c>.
/// </para>
/// </summary>
public static class LinearStaticAnalysis
{
    internal const int DofPerNode = 6;
    private static readonly string[] DofNames = { "Ux", "Uy", "Uz", "Rx", "Ry", "Rz" };

    /// <summary>Pivô abaixo desta fração da diagonal (dez algarismos perdidos dos ~16 do double) gera o aviso MAL_CONDICIONADO.</summary>
    internal const double IllConditioned = 1e-10;

    // Graus de liberdade impedidos em todos os nós de um modelo plano XZ: Uy, Rx, Rz.
    private static readonly int[] OutOfPlaneDofs = { 1, 3, 5 };

    /// <summary>Número máximo de tentativas na análise com barras só de tração ou só de compressão.</summary>
    private const int MaxAxialLimitIterations = 50;

    /// <summary>
    /// Fração da rigidez que a barra de um só sentido frouxa guarda quando, sem ela, a estrutura tem uma direção
    /// sem rigidez.
    /// </summary>
    internal const double SlackStiffnessRatio = 1e-9;

    /// <summary>
    /// Deformação da barra frouxa acima da qual a carga está passando por ela (mecanismo de verdade): com a rigidez
    /// residual, um esforço de 10⁻¹⁰·E·A na barra já passa disso, e o afrouxamento normal fica abaixo de 10⁻².
    /// </summary>
    private const double SlackStrainLimit = 0.1;

    /// <summary>
    /// Análise linear com a escolha do solver de equações. O iterativo não detecta mecanismos pelo pivô (acusa só a
    /// falta de convergência) e não se aplica a casos com barras de um só sentido ou base que descola.
    /// </summary>
    public static AnalysisResult Run(StructuralModel model, LoadCase loadCase, EquationSolver solver) =>
        solver == EquationSolver.Direct
            ? Run(model, loadCase)
            : RunOnce(model, loadCase, new SolveOptions { Iterative = true }, out _);

    public static AnalysisResult Run(StructuralModel model, LoadCase loadCase) => Run(model, loadCase, factors: null);

    /// <param name="factors">
    /// Fatorações das outras análises do mesmo modelo (outros casos e combinações), reaproveitadas quando a matriz
    /// reduzida se repete, como com o mesmo conjunto de barras desligadas; nulo = começa um conjunto novo.
    /// </param>
    public static AnalysisResult Run(StructuralModel model, LoadCase loadCase, FactorCache? factors) => Run(model, loadCase, factors, out _);

    /// <summary>A mesma análise, com a última fatoração usada, de onde a 2ª ordem parte.</summary>
    /// <param name="model">Modelo.</param>
    /// <param name="loadCase">Caso, ou a combinação com as ações já majoradas.</param>
    /// <param name="factors">Fatorações compartilhadas.</param>
    /// <param name="nearby">A última fatoração usada.</param>
    /// <param name="terms">Os casos e fatores de que <paramref name="loadCase"/> é a soma, quando ele é uma combinação.</param>
    internal static AnalysisResult Run(StructuralModel model, LoadCase loadCase, FactorCache? factors, out Cholesky? nearby,
        IReadOnlyList<(LoadCase Case, double Factor)>? terms = null)
    {
        CaseData Data(FactorCache? cache) => Check(model, loadCase, cache) with { Terms = cache is null ? null : terms?.Select(t => (cache.CaseEnds(model, t.Case), t.Factor)).ToList() };
        var limited = model.Members.Where(m => m.AxialLimit != AxialLimit.None).ToList();
        var oneSided = model.Members.Any(m => m.Foundation is { IsActive: true } f && f.Contact != FoundationContact.Both)
            || model.Shells.Any(sh => sh.FoundationModulus > 0 && sh.FoundationContact != FoundationContact.Both);
        if (limited.Count == 0 && !oneSided)
        {
            // Outra carga ou outro conjunto de contatos na mesma malha: a ordem de eliminação da anterior serve.
            var once = new SolveOptions { Factors = factors, Ordering = factors?.Latest, Case = Data(factors), OnlyResult = true };
            var single = RunOnce(model, loadCase, once, out _);
            nearby = once.Nearby;
            single.Factor = nearby is null ? null : new WeakReference<Cholesky>(nearby);
            return single;
        }

        // Barras só de tração ou só de compressão e base elástica que descola: análise não linear por tentativas.
        // Resolve, desliga o que ficou com o esforço ou o contato proibido, religa o que voltaria a trabalhar e repete
        // até o conjunto ativo não mudar.
        var inactive = new HashSet<int>();
        IReadOnlyDictionary<int, bool[]>? contact = null;
        IReadOnlySet<int> liftedShells = new HashSet<int>();
        var solves = 0;
        // As outras tentativas só tiram ou religam barras: a ordem de eliminação da primeira serve a todas.
        Cholesky? ordering = null;
        // Fatoração reaproveitada quando a matriz reduzida se repete (a mesma de outra tentativa ou da combinação
        // anterior): conferida termo a termo, então só vale quando é a mesma.
        factors ??= new FactorCache();
        var data = Data(factors);
        var turns = new OneSidedTurns();
        // Tentativa que não fica: bastam os alongamentos, e os esforços das barras e das cascas não são calculados.
        HashSet<int> wanted = [];
        bool Discard(IReadOnlyDictionary<int, double> elongation)
        {
            wanted = Forbidden(limited, elongation);
            wanted.ExceptWith(turns.Neutral);
            return !wanted.SetEquals(inactive);
        }

        for (var iteration = 0; iteration < MaxAxialLimitIterations + 2 * limited.Count; iteration++)
        {
            solves++;
            SolveOptions Options(bool slack) =>
                new() { Inactive = inactive, HalvePairs = true, FoundationContact = contact, LiftedShells = liftedShells, SlackStiffness = slack, Factors = factors, Case = data, Ordering = ordering,
                    OnlyResult = true, Discard = oneSided ? null : Discard };
            AnalysisResult? result;
            Snapshot snapshot;
            MechanismException? mechanism = null;
            SolveOptions used;
            try
            {
                result = RunOnce(model, loadCase, used = Options(false), out snapshot);
            }
            catch (MechanismException e) when (limited.Any(m => inactive.Contains(m.Id)))
            {
                // Sem as barras frouxas há uma direção sem rigidez. Se ela não recebe carga (X de tirantes sob carga
                // vertical), a resposta é deslocamento nulo nela: resolve de novo com as barras frouxas guardando uma
                // rigidez residual. Se a carga passar por elas, é mecanismo de verdade (conferido na convergência).
                mechanism = e;
                result = RunOnce(model, loadCase, used = Options(true), out snapshot);
                solves++;
            }

            ordering ??= used.Nearby;
            if (result is null)
            {
                inactive = turns.Next(inactive, wanted);
                continue;
            }

            var next = Forbidden(limited, snapshot.Elongation);
            next.ExceptWith(turns.Neutral);
            var nextContact = snapshot.FoundationContact;
            var sameContact = contact is null
                ? nextContact.Values.All(state => state.All(c => c))
                : nextContact.All(kv => kv.Value.SequenceEqual(contact[kv.Key]));
            if (next.SetEquals(inactive) && sameContact && snapshot.LiftedShells.SetEquals(liftedShells))
            {
                if (mechanism is not null && limited.Any(m => inactive.Contains(m.Id) && Math.Abs(snapshot.Elongation[m.Id]) > SlackStrainLimit * m.Length))
                {
                    throw mechanism;
                }

                var notes = result.Diagnostics.ToList();
                notes.Add(new Diagnostic("ANALISE_NAO_LINEAR", "Análise não linear (barras de um só sentido ou base elástica que descola): os resultados deste caso não podem ser somados aos de outros casos."));
                AddSlackNotes(model, inactive, notes);
                turns.AddNotes(limited, snapshot, notes);

                var lifted = nextContact.Where(kv => kv.Value.Any(c => !c)).Select(kv => kv.Key).OrderBy(i => i).ToList();
                if (lifted.Count > 0)
                {
                    notes.Add(Diagnostic.Create(
                        "BARRAS_DESCOLADAS",
                        $"Barras com trechos descolados da base elástica: {string.Join(", ", lifted)}.",
                        Diagnostic.List(EntityKind.Member, "barras", lifted)));
                }

                if (liftedShells.Count > 0)
                {
                    notes.Add(Diagnostic.Create(
                        "CASCAS_DESCOLADAS",
                        $"Cascas descoladas da base elástica: {liftedShells.Count} de {model.Shells.Count(sh => sh.FoundationModulus > 0)} elementos com base.",
                        Diagnostic.List(EntityKind.Shell, "cascas", liftedShells.OrderBy(i => i))
                            .Append(("total", model.Shells.Count(sh => sh.FoundationModulus > 0))).ToArray()));
                }

                nearby = used.Nearby;
                return result.WithNotes(notes, new ActiveState(inactive, contact, liftedShells, solves) { Factors = factors });
            }

            inactive = turns.Next(inactive, next);
            contact = nextContact;
            liftedShells = snapshot.LiftedShells;
        }

        throw Oscillating();
    }

    /// <summary>Observações do estado das barras de um só sentido: as desligadas e os pares com meia rigidez.</summary>
    internal static void AddSlackNotes(StructuralModel model, IReadOnlySet<int> forbidden, List<Diagnostic> notes)
    {
        var halved = HalvedPairs(model, forbidden);
        var slack = forbidden.Where(id => !halved.Contains(id)).OrderBy(i => i).ToList();
        if (slack.Count > 0)
        {
            notes.Add(Diagnostic.Create(
                "BARRAS_DESLIGADAS",
                $"Barras desligadas por não resistirem ao esforço: {string.Join(", ", slack)}.",
                Diagnostic.List(EntityKind.Member, "barras", slack)));
        }

        if (halved.Count > 0)
        {
            var list = halved.OrderBy(i => i).ToList();
            notes.Add(Diagnostic.Create(
                "PARES_COM_MEIA_RIGIDEZ",
                $"Pares de contraventamento com as duas barras no sentido que não resistem: ficam ativas com metade da rigidez axial ({string.Join(", ", list)}).",
                Diagnostic.List(EntityKind.Member, "barras", list)));
        }
    }

    /// <summary>
    /// Barras dos pares de contraventamento em que as duas estão no conjunto das que ficariam com o esforço
    /// proibido: em vez de saírem, trabalham com metade da rigidez axial (o X mantém a rigidez lateral de uma
    /// diagonal inteira).
    /// </summary>
    internal static HashSet<int> HalvedPairs(StructuralModel model, IReadOnlySet<int> forbidden) => model.BracingPairs
        .Where(p => forbidden.Contains(p.MemberA) && forbidden.Contains(p.MemberB)
            && model.Members.Any(m => m.Id == p.MemberA) && model.Members.Any(m => m.Id == p.MemberB))
        .SelectMany(p => new[] { p.MemberA, p.MemberB }).ToHashSet();

    /// <summary>
    /// Barras de um só sentido que ficariam com o esforço proibido, pelo alongamento entre as extremidades menos o
    /// alongamento imposto (esticador, retração, temperatura).
    /// </summary>
    internal static HashSet<int> Forbidden(IEnumerable<Member> limited, IReadOnlyDictionary<int, double> elongation)
    {
        var result = new HashSet<int>();
        foreach (var m in limited)
        {
            var stretch = elongation[m.Id];
            var tolerance = 1e-12 * m.Length;
            if (m.AxialLimit == AxialLimit.TensionOnly ? stretch < -tolerance : stretch > tolerance)
            {
                result.Add(m.Id);
            }
        }

        return result;
    }

    private static Exception Oscillating() => new InvalidOperationException(
        "A análise com barras de um só sentido ou base que descola não convergiu: o conjunto ativo ficou oscilando.").With("CONJUNTO_ATIVO_OSCILANDO");

    /// <summary>
    /// Próximo conjunto de barras desligadas. Trocar todas de uma vez é rápido, mas pode voltar a um conjunto já tentado e
    /// oscilar para sempre; daí em diante troca só a de menor número, regra que chega à solução em número finito de passos
    /// (Murty, "Note on a Bard-type scheme for solving the complementarity problem", Opsearch 11, 1974).
    /// </summary>
    internal sealed class OneSidedTurns
    {
        /// <summary>Deformação contrária aceita na barra que fica entre os dois estados: 5·10⁻⁵ dá cerca de 3% do escoamento do aço.</summary>
        private const double NeutralStrain = 5e-5;

        private readonly HashSet<string> _tried = [];
        private bool _oneByOne;

        /// <summary>
        /// Barras sem estado coerente: ligadas ficam pouco contra o sentido, desligadas voltam a trabalhar (a torção da barra
        /// sai junto com o esforço normal e muda a resposta). Ficam ligadas.
        /// </summary>
        public HashSet<int> Neutral { get; } = [];

        public HashSet<int> Next(HashSet<int> current, HashSet<int> wanted)
        {
            if (wanted.SetEquals(current))
            {
                return wanted;
            }

            var repeated = !_tried.Add(string.Join(",", current.Order()));
            if (!repeated && !_oneByOne)
            {
                return wanted;
            }

            var id = current.Except(wanted).Concat(wanted.Except(current)).Min();
            var next = current.ToHashSet();
            if (repeated && _oneByOne)
            {
                Neutral.Add(id);
                next.Remove(id);
                return next;
            }

            if (!_oneByOne)
            {
                _oneByOne = true;
                _tried.Clear();
                _tried.Add(string.Join(",", current.Order()));
            }

            if (!next.Remove(id))
            {
                next.Add(id);
            }

            return next;
        }

        /// <summary>Avisa das barras que ficaram ligadas sem estado coerente; acusa a oscilação quando a deformação contrária não é pequena.</summary>
        public void AddNotes(IEnumerable<Member> limited, Snapshot snapshot, List<Diagnostic> notes)
        {
            if (Neutral.Count == 0)
            {
                return;
            }

            if (limited.Any(m => Neutral.Contains(m.Id) && Math.Abs(snapshot.Elongation[m.Id]) > NeutralStrain * m.Length))
            {
                throw Oscillating();
            }

            var ids = Neutral.Order().ToList();
            notes.Add(Diagnostic.Create(
                "BARRAS_UM_SENTIDO_NEUTRAS",
                $"Barras de um só sentido praticamente sem esforço, que ficaram ligadas com um esforço contrário muito pequeno porque o estado delas oscilava: {string.Join(", ", ids)}.",
                Diagnostic.List(EntityKind.Member, "barras", ids)));
        }
    }

    /// <summary>
    /// Fatorações das últimas matrizes reduzidas (uma por conjunto de barras desligadas, até <see cref="Capacity"/>),
    /// para reaproveitar quando a matriz se repete; a matriz é conferida termo a termo.
    /// </summary>
    public sealed class FactorCache
    {
        private const int Capacity = 32;

        /// <summary>
        /// Coeficientes guardados ao todo: 1/16 da memória do computador, e 400 MB no mínimo. Num prédio de aço com laje, 400 MB
        /// dão para 7 das 35 matrizes diferentes dos contraventos, e cada combinação fatorava de novo as que já tinham saído.
        /// </summary>
        private static readonly long MaxStored = Math.Max(50_000_000, GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / 16 / sizeof(double));

        private readonly LinkedList<(SparseMatrix Matrix, long Print, Cholesky Factor, long Stored)> _entries = new();
        private long _stored;

        /// <summary>Quantas vezes uma fatoração foi reaproveitada.</summary>
        internal int Hits { get; private set; }

        /// <summary>Procura pela impressão da matriz (uma passada) e confere termo a termo só a que bate.</summary>
        internal Cholesky? Find(SparseMatrix matrix)
        {
            var print = matrix.Fingerprint();
            (SparseMatrix Matrix, long Print, Cholesky Factor, long Stored)[] candidates;
            lock (_entries)
            {
                candidates = _entries.Where(e => e.Print == print).ToArray();
            }

            foreach (var entry in candidates)
            {
                if (entry.Matrix.SameAs(matrix))
                {
                    lock (_entries)
                    {
                        if (_entries.Remove(entry))
                        {
                            _entries.AddFirst(entry);
                        }

                        Hits++;
                    }

                    return entry.Factor;
                }
            }

            return null;
        }

        private readonly System.Collections.Concurrent.ConcurrentDictionary<long, object> _gates = new();

        /// <summary>
        /// A fatoração da matriz: a guardada, ou a de <paramref name="factor"/>, que é guardada. Quem pede a mesma matriz ao mesmo
        /// tempo espera a primeira em vez de fatorar também.
        /// </summary>
        internal Cholesky? GetOrFactor(SparseMatrix matrix, Func<Cholesky?> factor)
        {
            lock (_gates.GetOrAdd(matrix.Fingerprint(), _ => new object()))
            {
                if (Find(matrix) is { } kept)
                {
                    return kept;
                }

                var made = factor();
                if (made is not null)
                {
                    Keep(matrix, made);
                }

                return made;
            }
        }

        /// <summary>A fatoração usada por último, que empresta a ordem de eliminação à próxima.</summary>
        internal Cholesky? Latest
        {
            get
            {
                lock (_entries)
                {
                    return _entries.First?.Value.Factor;
                }
            }
        }

        /// <summary>Memória (bytes) da fatoração usada por último; zero sem nenhuma.</summary>
        public long LatestBytes => (Latest?.Stored ?? 0) * sizeof(double);

        /// <summary>Quantas fatorações foram feitas e guardadas.</summary>
        internal int Factored { get; private set; }

        private void Keep(SparseMatrix matrix, Cholesky factor)
        {
            var print = matrix.Fingerprint();
            var stored = factor.Stored;
            lock (_entries)
            {
                Factored++;
                _entries.AddFirst((matrix, print, factor, stored));
                _stored += stored;
                while (_entries.Count > 1 && (_entries.Count > Capacity || _stored > MaxStored))
                {
                    var gone = _entries.Last!.Value;
                    _stored -= gone.Stored;
                    _entries.RemoveLast();
                    foreach (var key in _assembled.Where(a => ReferenceEquals(a.Value.Factor, gone.Factor)).Select(a => a.Key).ToList())
                        _assembled.Remove(key);
                }

            }
        }

        // Fatorações pelo conjunto de barras desligadas, que já diz a matriz: a repetida não é montada nem conferida de novo.
        // Saem junto com a fatoração.
        private readonly Dictionary<string, Assembled> _assembled = [];

        /// <summary>O sistema já montado e fatorado com este conjunto de barras desligadas; nulo sem ele ou se o modelo mudou.</summary>
        internal Assembled? Ready(StructuralModel model, string key)
        {
            lock (_entries)
            {
                if (!_assembled.TryGetValue(key, out var ready) || !ready.Of(model))
                {
                    return null;
                }

                for (var e = _entries.First; e is not null; e = e.Next)
                {
                    if (ReferenceEquals(e.Value.Factor, ready.Factor))
                    {
                        _entries.Remove(e);
                        _entries.AddFirst(e);
                        Hits++;
                        return ready;
                    }
                }

                return null;
            }
        }

        internal void Remember(string key, Assembled assembled)
        {
            lock (_entries)
            {
                if (_entries.Any(e => ReferenceEquals(e.Factor, assembled.Factor)))
                {
                    _assembled[key] = assembled;
                }
            }
        }

        private readonly System.Collections.Concurrent.ConcurrentDictionary<(StructuralModel, LoadCase), CaseFixedEnds> _caseEnds = new();

        /// <summary>Cargas de um caso nas barras, montadas uma vez para todas as combinações.</summary>
        internal CaseFixedEnds CaseEnds(StructuralModel model, LoadCase loadCase) =>
            _caseEnds.GetOrAdd((model, loadCase), k => new CaseFixedEnds(BuildLocalLoads(k.Item1, k.Item2)));

        private readonly object _checkGate = new();
        private (StructuralModel Model, IReadOnlyList<ModelIssue> Issues)? _checked;

        /// <summary>Conferência do modelo, uma vez para todos os casos e combinações (o modelo não muda entre eles).</summary>
        public IReadOnlyList<ModelIssue> Validate(StructuralModel model)
        {
            lock (_checkGate)
            {
                if (_checked is not { } kept || !ReferenceEquals(kept.Model, model))
                {
                    _checked = kept = (model, model.Validate().ToList());
                }

                return kept.Issues;
            }
        }

        private readonly object _elasticGate = new();
        private (StructuralModel Model, SparseMatrix Stiffness)? _shells;
        private (Member[] Members, SparseMatrix Stiffness)? _elastic;

        /// <summary>Rigidez elástica de todas as cascas do modelo já montada; quem soma alguma coisa a ela copia antes.</summary>
        internal SparseMatrix ShellStiffness(StructuralModel model, IReadOnlyDictionary<int, int> index, int size)
        {
            lock (_elasticGate)
            {
                if (_shells is { } kept && ReferenceEquals(kept.Model, model))
                {
                    return kept.Stiffness;
                }

                var k = new SparseMatrix(size);
                foreach (var shell in model.Shells)
                {
                    var map = ShellMap(shell, index);
                    var ke = ShellCache.Of(shell).Global;
                    for (var i = 0; i < map.Length; i++)
                    {
                        for (var j = 0; j < map.Length; j++)
                        {
                            k.Add(map[i], map[j], ke[i, j]);
                        }
                    }
                }

                _shells = (model, k);
                _elastic = null;
                return k;
            }
        }

        /// <summary>
        /// <see cref="ShellStiffness"/> mais a rigidez elástica das barras (menos as de base elástica), para as iterações do
        /// P-Delta. As barras são conferidas: a malha de uma ligação tira e põe barras de contato no mesmo modelo.
        /// </summary>
        internal SparseMatrix ElasticStiffness(StructuralModel model, IReadOnlyDictionary<int, int> index, int size)
        {
            lock (_elasticGate)
            {
                var shells = ShellStiffness(model, index, size);
                if (_elastic is { } kept && kept.Members.SequenceEqual(model.Members))
                {
                    return kept.Stiffness;
                }

                var k = shells.Clone();
                foreach (var m in model.Members.Where(m => m.Foundation is not { IsActive: true }))
                {
                    var global = MemberCache.Of(m).Global;
                    var (start, end) = (DofPerNode * index[m.Start.Id], DofPerNode * index[m.End.Id]);
                    for (var i = 0; i < MemberMatrices.Size; i++)
                    {
                        for (var j = 0; j < MemberMatrices.Size; j++)
                        {
                            k.Add(i < DofPerNode ? start + i : end + i - DofPerNode, j < DofPerNode ? start + j : end + j - DofPerNode, global[i, j]);
                        }
                    }
                }

                _elastic = (model.Members.ToArray(), k);
                return k;
            }
        }

        private readonly object _predictorGate = new();
        private (StructuralModel Model, Cholesky Factor, PDeltaPredictor? Predictor)? _predictor;

        private (StructuralModel Model, IReadOnlyList<IReadOnlyList<(AnalysisResult Result, double Factor)>> Combinations)? _expected;

        /// <summary>
        /// Combinações (pelos resultados de 1ª ordem dos seus casos) que vão passar pelo P-Delta com este cache: a conferência de
        /// estabilidade confere de uma vez uma envoltória que cobre todas.
        /// </summary>
        public void ExpectCombinations(StructuralModel model, IReadOnlyList<IReadOnlyList<(AnalysisResult Result, double Factor)>> combinations)
        {
            lock (_predictorGate)
            {
                _expected = (model, combinations);
            }
        }

        /// <summary>Ponto de partida do P-Delta das combinações deste modelo, preparado uma vez para todas.</summary>
        internal PDeltaPredictor? Predictor(StructuralModel model, LoadCase anyCase, CaseData data, Cholesky factor)
        {
            lock (_predictorGate)
            {
                if (_predictor is not { } kept || !ReferenceEquals(kept.Model, model) || !ReferenceEquals(kept.Factor, factor))
                {
                    _predictor = kept = (model, factor, PDeltaPredictor.For(model, anyCase, data, factor, this));
                    if (_expected is { } expected && ReferenceEquals(expected.Model, model))
                    {
                        kept.Predictor?.Expect(expected.Combinations);
                    }
                }

                return kept.Predictor;
            }
        }

        /// <summary>Solta as fatorações: os resultados que passaram por elas continuam valendo.</summary>
        public void Clear()
        {
            lock (_entries)
            {
                _entries.Clear();
                _assembled.Clear();
                _stored = 0;
                _caseEnds.Clear();
            }

            lock (_checkGate)
            {
                _checked = null;
            }

            lock (_elasticGate)
            {
                _shells = null;
                _elastic = null;
            }

            lock (_predictorGate)
            {
                _predictor = null;
                _expected = null;
            }
        }
    }

    /// <summary>
    /// O que a solução de outra carga com a mesma rigidez aproveita: a fatoração, as rotações travadas e as linhas da rigidez nos
    /// apoios, para as reações. As partes do modelo são conferidas: a malha de uma ligação tira e põe barras no mesmo modelo.
    /// </summary>
    internal sealed class Assembled(StructuralModel model, Cholesky factor, List<(int[] Dofs, double[] Direction, double Stiffness)> locks, Dictionary<int, SparseRow> supportRows)
    {
        private readonly object[] _parts = Parts(model).ToArray();

        public Cholesky Factor => factor;

        public List<(int[] Dofs, double[] Direction, double Stiffness)> Locks => locks;

        public Dictionary<int, SparseRow> SupportRows => supportRows;

        public bool Of(StructuralModel other) => Parts(other).SequenceEqual(_parts, ReferenceEqualityComparer.Instance);

        private static IEnumerable<object> Parts(StructuralModel m) => m.Nodes.Concat<object>(m.Members).Concat(m.Shells).Concat(m.Supports).Concat(m.BracingPairs);

        /// <summary>
        /// Se o conjunto de barras desligadas basta para dizer a rigidez: sem base elástica (o contato a muda), sólidos, grupos de
        /// estacas, restrições entre nós nem apoio inclinado.
        /// </summary>
        public static bool Applies(StructuralModel m) => m.Solids.Count == 0 && m.PileGroups.Count == 0 && m.Diaphragms.Count == 0 && m.RigidBodies.Count == 0
            && m.EqualConstraints.Count == 0 && m.Supports.All(s => s.Axes is null) && m.Members.All(x => x.Foundation is not { IsActive: true })
            && m.Shells.All(x => x.FoundationModulus <= 0);
    }

    /// <summary>
    /// Matrizes da barra que não dependem das cargas nem do estado da análise, guardadas por barra (a barra, os nós, a
    /// seção e o material não mudam depois de criados): rigidez local, ligações condensadas, transformação e rigidez
    /// global. O engastamento e a recuperação condensados são lineares no engastamento perfeito: F = A·f, r0 = C·f.
    /// </summary>
    internal sealed class MemberCache
    {
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Member, MemberCache> Table = new();

        private MemberCache(Member m)
        {
            Stiffness = MemberMatrices.Stiffness(m);
            Local = MemberMatrices.LocalStiffness(Stiffness);
            var n = MemberMatrices.Size;
            (Connected, _, Recover, var r0) = MemberMatrices.ApplyConnections(m, Stiffness.GJ, (double[,])Local.Clone(), new double[n]);
            LoadMap = new double[n, n];
            Recover0Map = r0 is null ? null : new double[n, n];
            for (var j = 0; j < n; j++)
            {
                var unit = new double[n];
                unit[j] = 1;
                var (_, f, _, r) = MemberMatrices.ApplyConnections(m, Stiffness.GJ, (double[,])Local.Clone(), unit);
                for (var i = 0; i < n; i++)
                {
                    LoadMap[i, j] = f[i];
                    if (Recover0Map is not null)
                    {
                        Recover0Map[i, j] = r![i];
                    }
                }
            }

            Axes = m.LocalAxes();
            NodeToLocal = MemberMatrices.NodeToLocal(m);
            Global = MemberMatrices.ToGlobal(NodeToLocal, Connected);
            LinkGeometric = MemberMatrices.LinkGeometric(m);
            _geometricLocal = new Lazy<double[,]>(() => MemberMatrices.GeometricStiffness(Stiffness.L, 1));
            _geometricGlobal = new Lazy<double[,]>(() => MemberMatrices.ToGlobal(NodeToLocal, GeometricLocal));
        }

        /// <summary>Parcela geométrica dos trechos rígidos para esforço normal unitário (<see cref="MemberMatrices.LinkGeometric(Member)"/>).</summary>
        public double[,]? LinkGeometric { get; }

        private readonly Lazy<double[,]> _geometricLocal;

        /// <summary>Rigidez geométrica local para esforço normal unitário (ninguém altera).</summary>
        public double[,] GeometricLocal => _geometricLocal.Value;

        private readonly Lazy<double[,]> _geometricGlobal;

        /// <summary>Rigidez geométrica global para esforço normal unitário (só usada sem ligação condensada).</summary>
        public double[,] GeometricGlobal => _geometricGlobal.Value;

        public static MemberCache Of(Member m) => Table.GetValue(m, x => new MemberCache(x));

        public MemberStiffness Stiffness { get; }

        public double[,] Local { get; }

        public double[,] Connected { get; }

        public double[,]? Recover { get; }

        public double[,] LoadMap { get; }

        public double[,]? Recover0Map { get; }

        public double[,] Axes { get; }

        public double[,] NodeToLocal { get; }

        public double[,] Global { get; }
    }

    /// <summary>
    /// Matrizes da casca que não dependem das cargas nem do estado da análise, guardadas por elemento, como as da barra
    /// (<see cref="MemberCache"/>).
    /// </summary>
    internal sealed class ShellCache(ShellElement shell)
    {
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ShellElement, ShellCache> Table = new();
        private readonly IShellMatrices _matrices = shell.IsTriangle ? new TriangleShellMatrices(shell) : new ShellMatrices(shell);
        private double[,]? _global;

        public static ShellCache Of(ShellElement shell) => Table.GetValue(shell, s => new ShellCache(s));

        /// <summary>Com temperatura ou retração as matrizes guardam a deformação imposta: só aí cada resolução usa uma cópia.</summary>
        public IShellMatrices Matrices(bool imposedStrain) => imposedStrain ? _matrices.Copy() : _matrices;

        /// <summary>Rigidez nos eixos globais; quem muda clona.</summary>
        public double[,] Global => _global ??= _matrices.GlobalStiffness();
    }

    /// <summary>Opções de uma resolução do sistema.</summary>
    /// <summary>
    /// Resolve K·x = f com a fatoração de uma matriz vizinha P (gradientes conjugados precondicionados por P). Serve
    /// quando K − P é pequena diante de K, como entre as iterações do P-Delta (só a rigidez geométrica muda). Nulo
    /// quando não converge depressa (K longe de P, ou perto da flambagem): aí quem chama fatora K.
    /// </summary>
    private static double[]? Refine(SparseMatrix k, Cholesky nearby, double[] f, double[]? start)
    {
        // Gradientes conjugados com a fatoração vizinha como precondicionador: K é simétrica e, enquanto não há
        // flambagem, positiva definida. Converge em menos passos que o refinamento iterativo simples (cada passo custa
        // o mesmo: um produto por K e uma solução com a fatoração). Curvatura não positiva = perda de rigidez: devolve
        // nulo e a matriz é fatorada (a fatoração acusa a flambagem).
        var n = f.Length;
        var x = start is null ? nearby.Solve(f) : (double[])start.Clone();
        // Vetores de trabalho reaproveitados entre os passos (cada um passa de 85 kB nas malhas).
        var (kp, work, z) = (new double[n], new double[n], new double[n]);
        k.Multiply(x, kp);
        var r = new double[n];
        for (var i = 0; i < n; i++)
        {
            r[i] = f[i] - kp[i];
        }

        nearby.Solve(r, z, work);
        var p = (double[])z.Clone();
        var rz = Dot(r, z);
        var previous = double.PositiveInfinity;
        for (var iteration = 0; iteration < 40; iteration++)
        {
            k.Multiply(p, kp);
            var curvature = Dot(p, kp);
            if (!(curvature > 0))
            {
                return rz == 0 ? x : null;
            }

            var alpha = rz / curvature;
            double size = 0, step = 0;
            for (var i = 0; i < n; i++)
            {
                x[i] += alpha * p[i];
                r[i] -= alpha * kp[i];
                size = Math.Max(size, Math.Abs(x[i]));
                step = Math.Max(step, Math.Abs(alpha * p[i]));
            }

            if (step <= 1e-13 * size)
            {
                return x;
            }

            if (double.IsNaN(step) || (iteration >= 2 && step > previous))
            {
                // Parou de cair: no piso do arredondamento a solução já é tão boa quanto a da fatoração direta; acima
                // dele, converge devagar demais.
                return step <= 1e-10 * size ? x : null;
            }

            previous = step;
            nearby.Solve(r, z, work);
            var next = Dot(r, z);
            var beta = next / rz;
            rz = next;
            for (var i = 0; i < n; i++)
            {
                p[i] = z[i] + beta * p[i];
            }
        }

        return null;
    }

    private static double Dot(double[] a, double[] b)
    {
        var sum = 0.0;
        for (var i = 0; i < a.Length; i++)
        {
            sum += a[i] * b[i];
        }

        return sum;
    }

    internal sealed class SolveOptions
    {
        /// <summary>
        /// Fatoração de uma matriz vizinha (a da iteração anterior do P-Delta): quando cabe, o sistema é resolvido por
        /// refinamento iterativo com ela, sem fatorar de novo; a fatoração feita (ou reaproveitada) volta aqui.
        /// </summary>
        public Cholesky? Nearby { get; set; }

        /// <summary>
        /// Solução de partida do refinamento com <see cref="Nearby"/> (a da iteração anterior); a solução desta
        /// resolução volta aqui.
        /// </summary>
        public double[]? Start { get; set; }

        /// <summary>Quem chama só usa o resultado: a rigidez repetida não é montada, e a da <see cref="Snapshot"/> pode vir vazia.</summary>
        public bool OnlyResult { get; init; }

        /// <summary>
        /// Recebe os alongamentos das barras de um só sentido assim que o sistema é resolvido; verdadeiro descarta a tentativa, e a
        /// resolução devolve nulo sem calcular o resto.
        /// </summary>
        public Func<IReadOnlyDictionary<int, double>, bool>? Discard { get; init; }

        /// <summary>Fatoração de matriz parecida que só empresta a ordem de eliminação (o sistema é sempre fatorado).</summary>
        public Cholesky? Ordering { get; init; }

        /// <summary>O que não muda entre as tentativas do mesmo modelo e caso (<see cref="Check"/>); nulo = prepara de novo.</summary>
        public CaseData? Case { get; init; }

        /// <summary>Barras sem rigidez nesta resolução (só de tração ou só de compressão, desligadas).</summary>
        public IReadOnlySet<int> Inactive { get; init; } = new HashSet<int>();

        /// <summary>
        /// <see cref="Inactive"/> é o conjunto das barras de um só sentido no sentido proibido (e não o das barras
        /// que ainda não existem): os pares de contraventamento com as duas nele ficam com metade da rigidez.
        /// </summary>
        public bool HalvePairs { get; init; }

        /// <summary>As barras de um só sentido desligadas guardam a fração <see cref="SlackStiffnessRatio"/> da rigidez.</summary>
        public bool SlackStiffness { get; init; }

        /// <summary>Fatoração da última matriz reduzida, para reaproveitar quando a próxima for igual; nulo = não guarda.</summary>
        public FactorCache? Factors { get; init; }

        /// <summary>Guarda a rigidez montada das cascas entre as iterações do P-Delta e entre combinações do mesmo modelo.</summary>
        public FactorCache? Shared { get; init; }

        /// <summary>
        /// Cascas fora da estrutura (construção em etapas): um nó que só toca barras e cascas desligadas fica parado.
        /// A rigidez e o peso delas saem por <see cref="ShellScale"/> (zero) e <see cref="ShellsWithoutSelfWeight"/>.
        /// </summary>
        public IReadOnlySet<int>? InactiveShells { get; init; }

        /// <summary>Cascas e sólidos fora da estrutura (construção em etapas): não recebem o peso próprio.</summary>
        public IReadOnlySet<int>? ShellsWithoutSelfWeight { get; init; }

        public IReadOnlySet<int>? SolidsWithoutSelfWeight { get; init; }

        /// <summary>Esforço normal por barra (tração positiva) para a rigidez geométrica; nulo = análise de 1ª ordem.</summary>
        public IReadOnlyDictionary<int, double>? AxialForces { get; init; }

        /// <summary>
        /// Monta a rigidez geométrica numa matriz à parte (<see cref="Snapshot.ReducedExtra"/>), sem somá-la à
        /// rigidez: é o que a análise de flambagem precisa.
        /// </summary>
        public bool SeparateGeometric { get; init; }

        /// <summary>
        /// Flambagem: resultado linear de onde saem cortante, momentos e torção das barras para a rigidez geométrica
        /// (<see cref="MemberMatrices.MomentGeometric"/>); com ele a rigidez ganha a parcela de empenamento.
        /// </summary>
        public AnalysisResult? MemberState { get; init; }

        /// <summary>Monta a matriz de massa em <see cref="Snapshot.ReducedExtra"/>.</summary>
        public MassFormulation? Mass { get; init; }

        /// <summary>Com a massa consistente, soma a inércia de rotação da seção (<see cref="ModalOptions.RotaryInertia"/>).</summary>
        public bool RotaryInertia { get; init; }

        /// <summary>Resolve por gradientes conjugados precondicionados em vez da fatoração direta.</summary>
        public bool Iterative { get; init; }

        /// <summary>Só monta as matrizes, sem resolver (para análises que resolvem por conta própria).</summary>
        public bool AssembleOnly { get; init; }

        /// <summary>Falso = a massa específica dos materiais não entra (a massa vem só dos nós, por exemplo das cargas).</summary>
        public bool MaterialMass { get; init; } = true;

        /// <summary>Massas concentradas nos nós (somadas às três translações).</summary>
        public IReadOnlyList<NodalMass> NodalMasses { get; init; } = Array.Empty<NodalMass>();

        /// <summary>Base elástica de um só lado: trechos em contato por barra (nulo = todos).</summary>
        public IReadOnlyDictionary<int, bool[]>? FoundationContact { get; init; }

        /// <summary>Cascas descoladas da base elástica de um só sentido (sem a rigidez da base nesta resolução).</summary>
        public IReadOnlySet<int> LiftedShells { get; init; } = new HashSet<int>();

        /// <summary>Esforços de membrana (Nx, Ny, Nxy locais) de cada casca para a rigidez geométrica.</summary>
        public IReadOnlyDictionary<int, (double Nx, double Ny, double Nxy)>? ShellMembrane { get; init; }

        /// <summary>
        /// Esforços de membrana nos nós de cada casca de quatro nós (eixos locais): quando informados, a rigidez
        /// geométrica usa o esforço interpolado dentro do elemento em vez do valor do centro.
        /// </summary>
        public IReadOnlyDictionary<int, ShellForces[]>? ShellMembraneNodes { get; init; }

        /// <summary>Fator que multiplica a rigidez (e os esforços calculados) de cada casca listada.</summary>
        public IReadOnlyDictionary<int, double>? ShellScale { get; init; }

        /// <summary>Fator que multiplica a rigidez (e as tensões calculadas) de cada sólido listado.</summary>
        public IReadOnlyDictionary<int, double>? SolidScale { get; init; }

        /// <summary>Deformação livre (retração) de cascas, no plano, igual nas duas direções; multiplicada pelo fator da casca.</summary>
        public IReadOnlyDictionary<int, double>? ShellFreeStrain { get; init; }

        /// <summary>Deformação livre volumétrica (retração) de sólidos, igual nas três direções.</summary>
        public IReadOnlyDictionary<int, double>? SolidFreeStrain { get; init; }

        /// <summary>Tensões de cada sólido para a rigidez geométrica (flambagem e 2ª ordem).</summary>
        public IReadOnlyDictionary<int, SolidStress>? SolidStresses { get; init; }

        /// <summary>Ligações de extremidade que substituem as do modelo nesta resolução (rótulas plásticas).</summary>
        public IReadOnlyDictionary<int, (EndConnection Start, EndConnection End)>? Connections { get; init; }

        /// <summary>Não resolve o sistema: usa estes valores nos graus de liberdade independentes e só recupera os resultados.</summary>
        public double[]? Imposed { get; init; }
    }

    /// <summary>Dados internos de uma resolução, usados pelas análises que reaproveitam o sistema montado.</summary>
    internal sealed class Snapshot
    {
        public required IReadOnlyList<Node> Nodes { get; init; }

        private Dictionary<int, int>? _index;

        /// <summary>Posição do nó em <see cref="Nodes"/>, ou −1 (procurar na lista a cada linha tomava um quarto da ligação elastoplástica).</summary>
        public int IndexOf(int nodeId)
        {
            _index ??= Nodes.Select((n, i) => (n.Id, i)).ToDictionary(x => x.Id, x => x.i);
            return _index.GetValueOrDefault(nodeId, -1);
        }

        public required int[] Free { get; init; }
        /// <summary>Grau de liberdade global de cada incógnita independente (igual a Free sem diafragmas).</summary>
        public required int[] Independent { get; init; }

        /// <summary>Diafragmas: combinação de incógnitas independentes que dá cada grau de liberdade livre.</summary>
        public List<(int Q, double Coefficient)>[]? Transform { get; init; }

        /// <summary>Vetor de cargas nas incógnitas independentes.</summary>
        public required double[] ReducedLoad { get; init; }

        /// <summary>Rigidez nas incógnitas independentes (esparsa).</summary>
        public required SparseMatrix Stiffness { get; init; }

        /// <summary>Massa ou rigidez geométrica nas incógnitas independentes (esparsa), quando pedida.</summary>
        public SparseMatrix? Extra { get; init; }

        /// <summary>Verdadeiro se havia massa ou rigidez geométrica em rotações travadas (retirada).</summary>
        public bool LockedExtra { get; init; }

        private double[,]? _denseStiffness;
        private double[,]? _denseExtra;

        /// <summary>Rigidez em matriz cheia, para as análises de autovalores e de integração no tempo.</summary>
        public double[,] ReducedStiffness => _denseStiffness ??= Stiffness.ToDense();

        /// <summary>Rigidez geométrica ou massa em matriz cheia, quando pedida nas opções.</summary>
        public double[,]? ReducedExtra => Extra is null ? null : _denseExtra ??= Extra.ToDense();

        /// <summary>Vetor de cargas nodais equivalentes de todo o modelo (6 por nó, na ordem de <see cref="Nodes"/>).</summary>
        public double[] NodalLoad { get; init; } = Array.Empty<double>();

        /// <summary>Massa total das barras e dos nós (soma das massas de translação).</summary>
        public double TotalMass { get; init; }

        /// <summary>
        /// Flambagem com pressão seguidora: razão entre as partes antissimétrica (desprezada) e simétrica da rigidez de
        /// carga. Pequena em superfície fechada ou de bordas presas; grande em superfície aberta com borda livre.
        /// </summary>
        public double FollowerAsymmetry { get; init; }

        /// <summary>
        /// Parte antissimétrica da rigidez de carga da pressão seguidora, reduzida como <see cref="Extra"/> (nula sem
        /// pressão seguidora). <see cref="Extra"/> + esta matriz é a rigidez de carga completa.
        /// </summary>
        public SparseMatrix? FollowerSkew { get; init; }
        public required IReadOnlyList<(int Offset, double[,] Axes)> InclinedNodes { get; init; }
        public required IReadOnlyDictionary<int, (double[,] B, int[] Map)> Members { get; init; }

        /// <summary>Alongamento de cada barra entre as extremidades (positivo = afasta).</summary>
        public required IReadOnlyDictionary<int, double> Elongation { get; init; }

        /// <summary>Base de um só lado: trechos em contato de cada barra, pelo deslocamento calculado.</summary>
        public IReadOnlyDictionary<int, bool[]> FoundationContact { get; init; } = new Dictionary<int, bool[]>();

        /// <summary>Cascas com base de um só sentido que, pelo deslocamento do centro, ficam descoladas.</summary>
        public HashSet<int> LiftedShells { get; init; } = new();

        /// <summary>
        /// Vetor de influência de um movimento de corpo rígido na direção global dada (0 = X, 1 = Y, 2 = Z), nas
        /// incógnitas independentes: é o deslocamento de cada uma quando a base anda uma unidade.
        /// </summary>
        public double[] Influence(int direction)
        {
            var inclined = InclinedNodes.ToDictionary(n => n.Offset, n => n.Axes);
            var r = new double[Independent.Length];
            for (var i = 0; i < Independent.Length; i++)
            {
                var component = Independent[i] % DofPerNode;
                if (component >= 3)
                {
                    continue;
                }

                var offset = Independent[i] - component;
                r[i] = inclined.TryGetValue(offset, out var axes)
                    ? axes[component, direction]
                    : component == direction ? 1.0 : 0.0;
            }

            return r;
        }

        /// <summary>Leva um vetor das incógnitas independentes para deslocamentos de nó em eixos globais.</summary>
        public IReadOnlyDictionary<int, NodeDisplacement> Expand(double[] freeValues, double scale = 1.0)
        {
            var u = new double[DofPerNode * Nodes.Count];
            var expanded = Transform is null ? freeValues : Apply(Transform, freeValues);
            for (var i = 0; i < Free.Length; i++)
            {
                u[Free[i]] = expanded[i] * scale;
            }

            foreach (var (offset, axes) in InclinedNodes)
            {
                var local = new double[DofPerNode];
                Array.Copy(u, offset, local, 0, DofPerNode);
                Array.Copy(ToGlobalAxes(axes, local), 0, u, offset, DofPerNode);
            }

            var result = new Dictionary<int, NodeDisplacement>();
            for (var n = 0; n < Nodes.Count; n++)
            {
                var a = DofPerNode * n;
                result[Nodes[n].Id] = new NodeDisplacement(Nodes[n].Id, u[a], u[a + 1], u[a + 2], u[a + 3], u[a + 4], u[a + 5]);
            }

            return result;
        }
    }

    /// <summary>
    /// O que não muda entre as tentativas de uma análise (barras que afrouxam, iterações do P-Delta): os avisos da
    /// conferência, as cargas das barras em eixos locais e o engastamento perfeito da barra inteira.
    /// </summary>
    internal sealed record CaseData(IReadOnlyList<ModelIssue> Issues, Dictionary<int, LocalLoadSet> MemberLoads)
    {
        private readonly Dictionary<int, double[]> _fixedEnd = new();

        /// <summary>
        /// Combinação resolvida como caso único: o engastamento perfeito de cada barra é a soma do de cada caso (é linear na
        /// carga), calculado uma vez por caso. Com milhares de combinações, refazê-lo em cada uma era um quarto da análise.
        /// </summary>
        public IReadOnlyList<(CaseFixedEnds Case, double Factor)>? Terms { get; init; }

        /// <summary>Cargas nodais equivalentes de cada casca sem temperatura nem deformação imposta (só leitura).</summary>
        public Dictionary<int, double[]> ShellLoads { get; } = new();

        public double[] FixedEnd(Member m, MemberCache cache)
        {
            if (!_fixedEnd.TryGetValue(m.Id, out var f))
            {
                _fixedEnd[m.Id] = f = Terms is null ? MemberMatrices.FixedEndForces(cache.Stiffness, cache.Local, MemberLoads[m.Id]) : Sum(m, cache, Terms);
            }

            return (double[])f.Clone();
        }

        private static double[] Sum(Member m, MemberCache cache, IReadOnlyList<(CaseFixedEnds Case, double Factor)> terms)
        {
            var f = new double[MemberMatrices.Size];
            foreach (var (c, factor) in terms)
            {
                if (c.Of(m, cache) is not { } part)
                {
                    continue;
                }

                for (var i = 0; i < f.Length; i++)
                {
                    f[i] += factor * part[i];
                }
            }

            return f;
        }
    }

    /// <summary>Cargas de um caso nas barras, com o engastamento perfeito de cada uma guardado (várias threads leem).</summary>
    internal sealed class CaseFixedEnds(Dictionary<int, LocalLoadSet> loads)
    {
        private readonly System.Collections.Concurrent.ConcurrentDictionary<int, double[]> _fixedEnd = new();

        /// <summary>Engastamento perfeito da barra (só leitura); nulo sem carga nela.</summary>
        public double[]? Of(Member m, MemberCache cache) => !loads.TryGetValue(m.Id, out var l) ? null
            : _fixedEnd.GetOrAdd(m.Id, _ => MemberMatrices.FixedEndForces(cache.Stiffness, cache.Local, l));
    }

    /// <summary>Graus de liberdade da estrutura em cada grau da casca.</summary>
    internal static int[] ShellMap(ShellElement shell, IReadOnlyDictionary<int, int> index)
    {
        var map = new int[DofPerNode * shell.Nodes.Count];
        for (var i = 0; i < map.Length; i++)
        {
            map[i] = DofPerNode * index[shell.Nodes[i / DofPerNode].Id] + i % DofPerNode;
        }

        return map;
    }

    /// <summary>Confere o modelo e o caso: com erro, lança; sem erro, devolve o que as tentativas da análise aproveitam.</summary>
    internal static CaseData Check(StructuralModel model, LoadCase loadCase, FactorCache? factors)
    {
        var issues = (factors?.Validate(model) ?? model.Validate()).Concat(ModelValidator.ValidateLoadCase(model, loadCase)).ToList();
        var errors = issues.Where(i => i.Severity == IssueSeverity.Error).ToList();
        return errors.Count > 0 ? throw new InvalidModelException(errors) : new CaseData(issues, BuildLocalLoads(model, loadCase));
    }

    internal static AnalysisResult RunOnce(
        StructuralModel model, LoadCase loadCase, SolveOptions options, out Snapshot snapshot)
    {
        var caseData = options.Case ?? Check(model, loadCase, options.Shared ?? options.Factors);
        var issues = caseData.Issues;

        // Par de contraventamento com as duas barras no sentido proibido: ficam ativas com metade da rigidez axial.
        var halved = options.HalvePairs ? HalvedPairs(model, options.Inactive) : new HashSet<int>();
        IReadOnlySet<int> off = halved.Count == 0 ? options.Inactive : options.Inactive.Where(id => !halved.Contains(id)).ToHashSet();
        var plane = model.Space == ModelSpace.PlaneXZ;
        var notes = new List<Diagnostic>();
        var nodes = model.Nodes.OrderBy(n => n.Id).ToList();
        var index = new Dictionary<int, int>();
        for (var i = 0; i < nodes.Count; i++)
        {
            index[nodes[i].Id] = i;
        }

        var nDof = DofPerNode * nodes.Count;
        // A rigidez elástica das cascas é a mesma em todos os casos, combinações e iterações: é montada uma vez e copiada. No
        // P-Delta, a das barras também, a menos de barra desligada, com meia rigidez ou com outra ligação.
        var shared = options.Shared ?? options.Factors;
        var plainShells = shared is not null && options.ShellScale is null && model.Shells.All(x => x.FoundationModulus <= 0);
        var assembled = plainShells && options.AxialForces is not null && options.Connections is null && options.Inactive.Count == 0;
        var keepShells = assembled || (plainShells && model.Shells.Count > 0);
        // A rigidez deste conjunto de barras desligadas já montada e fatorada: só as cargas mudam.
        var readyKey = options.OnlyResult && options.Factors is not null && Assembled.Applies(model)
            ? $"{plane}|{options.SlackStiffness}|{string.Join(",", options.Inactive.Order())}" : null;
        var ready = readyKey is null || loadCase.SupportDisplacements.Count > 0 ? null : options.Factors!.Ready(model, readyKey);
        var k = ready is not null ? new SparseMatrix(0) : assembled ? shared!.ElasticStiffness(model, index, nDof).Clone()
            : keepShells ? shared!.ShellStiffness(model, index, nDof).Clone() : new SparseMatrix(nDof);
        var f = new double[nDof];
        var wantsExtra = options.Mass is not null
            || (options.SeparateGeometric && (options.AxialForces is not null || options.ShellMembrane is not null || options.SolidStresses is not null));
        var extra = wantsExtra ? new SparseMatrix(nDof) : null;
        // Partes simétrica e antissimétrica da rigidez de carga da pressão seguidora (aviso na flambagem).
        var followerSymmetric = new Dictionary<(int, int), double>();
        var followerSkew = new Dictionary<(int, int), double>();
        var totalMass = 0.0;
        var geometric = new Dictionary<int, (double[,] K, double Scale)>();

        // Cargas locais por barra (inclui peso próprio)
        var memberLoads = caseData.MemberLoads;
        foreach (var tl in loadCase.TemperatureLoads.Where(t => t.Member.Material.ThermalExpansion <= 0))
        {
            notes.Add(Diagnostic.Create(
                "TEMPERATURA_SEM_EFEITO_BARRA",
                $"A carga de temperatura na barra {tl.Member.Id} não tem efeito: o material não tem coeficiente de dilatação térmica.",
                EntityRef.Member(tl.Member.Id)));
        }

        // Montagem
        var memberData = new Dictionary<int, ElementData>();
        foreach (var m in model.Members)
        {
            var cache = MemberCache.Of(m);
            var stiffness = cache.Stiffness;
            memberLoads.TryGetValue(m.Id, out var loads);
            var slackOneWay = m.AxialLimit != AxialLimit.None && off.Contains(m.Id);
            if (slackOneWay && loads is not null)
            {
                // Barra de um só sentido frouxa: continua lá, então o peso e as cargas dela vão para os nós; só a
                // deformação imposta (esticador, temperatura) deixa de agir.
                loads = loads.Slice(0, stiffness.L, stiffness.L, includeEnd: true);
                loads.Elongation = 0;
                loads.FreeStrainVariation = 0;
                loads.FreeCurvatureXY = 0;
                loads.FreeCurvatureXZ = 0;
            }

            double[,] kl;
            double[] fef;
            FoundationElement? foundation = null;
            if (m.Foundation is { IsActive: true })
            {
                // Barra sobre base elástica: superelemento condensado (ver FoundationElement).
                bool[]? contact = null;
                options.FoundationContact?.TryGetValue(m.Id, out contact);
                (kl, fef, foundation) = FoundationElement.Build(m, stiffness, loads, contact);
            }
            else
            {
                var half = halved.Contains(m.Id);
                if (half && loads is not null)
                {
                    // Com metade de E·A, o alongamento imposto dá metade do esforço.
                    loads = loads.Slice(0, stiffness.L, stiffness.L, includeEnd: true);
                    loads.Elongation /= 2;
                }

                kl = half ? (double[,])cache.Local.Clone() : cache.Local;
                fef = loads is null ? new double[MemberMatrices.Size]
                    : slackOneWay || half ? MemberMatrices.FixedEndForces(stiffness, kl, loads)
                    : caseData.FixedEnd(m, cache);
                for (var i = 0; i < MemberMatrices.Size && half; i++)
                {
                    for (var j = 0; j < MemberMatrices.Size; j++)
                    {
                        kl[i, j] /= 2; // barra de treliça: toda a rigidez é axial
                    }
                }
            }

            (EndConnection Start, EndConnection End)? replaced =
                options.Connections is not null && options.Connections.TryGetValue(m.Id, out var pair) ? pair : null;
            double[,]? kLinear = null;
            double[,]? extraLocal = null;
            double? geometricGlobal = null;
            var inactive = off.Contains(m.Id);
            if (options.AxialForces is not null && options.AxialForces.TryGetValue(m.Id, out var axial) && axial != 0
                && !inactive)
            {
                // Na flambagem, a base elástica fica com a cúbica da barra inteira: a condensação estática da rigidez
                // geométrica (Tᵀ·Kg·T) daria fator acima do exato (contra a segurança); a cúbica dá abaixo, e a tela
                // divide as barras em 4 trechos (−0,5% no caso de Timoshenko e Gere, art. 2.10).
                var fast = !options.SeparateGeometric && foundation is null && ReferenceEquals(kl, cache.Local) && replaced is null && cache.Recover is null;
                var kgeo = fast ? cache.GeometricLocal : MemberMatrices.GeometricStiffness(stiffness.L, axial);
                if (options.SeparateGeometric)
                {
                    extraLocal = kgeo;
                }
                else if (foundation is not null)
                {
                    // Base elástica: a rigidez geométrica entra trecho a trecho, antes da condensação.
                    kLinear = MemberMatrices.ApplyConnections(m, stiffness.GJ, kl, fef, replaced).K;
                    bool[]? contact = null;
                    options.FoundationContact?.TryGetValue(m.Id, out contact);
                    (kl, fef, foundation) = FoundationElement.Build(m, stiffness, loads, contact, axial);
                }
                else if (fast)
                {
                    // Barra sem ligação a condensar (o caso comum do P-Delta): a diferença para a linear é a própria
                    // geométrica, e a global sai da guardada para N = 1 (Kg é linear em N), sem transformar de novo.
                    kl = (double[,])kl.Clone();
                    for (var i = 0; i < MemberMatrices.Size; i++)
                    {
                        for (var j = 0; j < MemberMatrices.Size; j++)
                        {
                            kl[i, j] += axial * kgeo[i, j];
                        }
                    }

                    geometric[m.Id] = (kgeo, axial);
                    geometricGlobal = axial;
                }
                else
                {
                    // Efeito de 2ª ordem (P-Delta): soma a rigidez geométrica antes de aplicar as ligações.
                    kLinear = ReferenceEquals(kl, cache.Local) && replaced is null ? cache.Connected : MemberMatrices.ApplyConnections(m, stiffness.GJ, kl, fef, replaced).K;
                    kl = (double[,])kl.Clone();
                    for (var i = 0; i < MemberMatrices.Size; i++)
                    {
                        for (var j = 0; j < MemberMatrices.Size; j++)
                        {
                            kl[i, j] += kgeo[i, j];
                        }
                    }
                }
            }

            if (options.MemberState is { } state && !inactive && m.Behavior != MemberBehavior.Truss)
            {
                var section = m.IsPrismatic ? m.Section : m.SectionAt(stiffness.L / 2);
                var moment = MemberMatrices.MomentGeometric(
                    stiffness.L, options.AxialForces?.GetValueOrDefault(m.Id) ?? 0,
                    section.Area > 0 ? (section.InertiaY + section.InertiaZ) / section.Area : 0, x => state.InternalForcesAt(m.Id, x));
                extraLocal ??= new double[MemberMatrices.Size, MemberMatrices.Size];
                for (var i = 0; i < MemberMatrices.Size; i++)
                {
                    for (var j = 0; j < MemberMatrices.Size; j++)
                    {
                        extraLocal[i, j] += moment[i, j];
                    }
                }
            }

            if (options.Mass is { } formulation && options.MaterialMass && !inactive && m.Material.MassDensity > 0)
            {
                // Seção variável: massa pela média das propriedades ao longo da barra (trapézios entre as seções
                // dadas; só com as duas extremidades, a média delas).
                var profile = m.SectionProfile();
                double Mean(Func<Section, double> f) => profile.Count == 2
                    ? 0.5 * (f(profile[0].Section) + f(profile[1].Section))
                    : Enumerable.Range(0, profile.Count - 1).Sum(i =>
                        0.5 * (f(profile[i].Section) + f(profile[i + 1].Section)) * (profile[i + 1].Position - profile[i].Position)) / m.Length;
                var area = Mean(x => x.Area);
                var polar = Mean(x => x.InertiaY + x.InertiaZ);
                var rho = m.Material.MassDensity;
                extraLocal = formulation == MassFormulation.Lumped
                    ? MemberMatrices.LumpedMass(stiffness.L, rho * area)
                    : MemberMatrices.ConsistentMass(
                        stiffness.L, rho * area, rho * polar,
                        options.RotaryInertia ? rho * Mean(x => x.InertiaY) : 0,
                        options.RotaryInertia ? rho * Mean(x => x.InertiaZ) : 0,
                        stiffness.GAz > 0 ? 12 * stiffness.EIy / (stiffness.GAz * stiffness.L * stiffness.L) : 0,
                        stiffness.GAy > 0 ? 12 * stiffness.EIz / (stiffness.GAy * stiffness.L * stiffness.L) : 0);
                totalMass += rho * area * stiffness.L;
            }

            // Caso comum (sem base, sem meia rigidez, sem rigidez geométrica, ligações do modelo): as matrizes que não
            // dependem das cargas vêm da barra guardada; o engastamento condensado é linear no perfeito.
            var plain = ReferenceEquals(kl, cache.Local) && replaced is null;
            // Pontas contínuas em barra de pórtico: não há o que condensar, nem com a geométrica somada.
            var rigidEnds = geometricGlobal is not null && m.Behavior != MemberBehavior.Truss
                && m.ConnectionAtStart == EndConnection.Rigid && m.ConnectionAtEnd == EndConnection.Rigid;
            var (kc, fc, recover, recover0) = plain
                ? (cache.Connected, MemberMatrices.Multiply(cache.LoadMap, fef), cache.Recover, cache.Recover0Map is null ? null : MemberMatrices.Multiply(cache.Recover0Map, fef))
                : rigidEnds ? (kl, fef, null, null) : MemberMatrices.ApplyConnections(m, stiffness.GJ, kl, fef, replaced);
            if (kLinear is not null)
            {
                var difference = new double[MemberMatrices.Size, MemberMatrices.Size];
                for (var i = 0; i < MemberMatrices.Size; i++)
                {
                    for (var j = 0; j < MemberMatrices.Size; j++)
                    {
                        difference[i, j] = kc[i, j] - kLinear[i, j];
                    }
                }

                geometric[m.Id] = (difference, 1);
            }
            if (inactive)
            {
                // Barra desligada: sem rigidez (só a residual, se pedida). A que ainda não existe também não tem carga.
                var residual = options.SlackStiffness && m.AxialLimit != AxialLimit.None ? SlackStiffnessRatio : 0;
                var slack = new double[MemberMatrices.Size, MemberMatrices.Size];
                for (var i = 0; i < MemberMatrices.Size && residual > 0; i++)
                {
                    for (var j = 0; j < MemberMatrices.Size; j++)
                    {
                        slack[i, j] = residual * kc[i, j];
                    }
                }

                kc = slack;
                if (!slackOneWay)
                {
                    fc = new double[MemberMatrices.Size];
                }

                foundation = null;
            }

            var b = cache.NodeToLocal;
            var kg = ReferenceEquals(kc, cache.Connected) || geometricGlobal is not null ? cache.Global : MemberMatrices.ToGlobal(b, kc);
            var unitGeometric = geometricGlobal is null ? null : cache.GeometricGlobal;
            var geometricAxial = geometricGlobal ?? 0;
            var feg = MemberMatrices.TransposeMultiply(b, fc);

            var start = DofPerNode * index[m.Start.Id];
            var end = DofPerNode * index[m.End.Id];
            var map = new int[MemberMatrices.Size];
            for (var i = 0; i < DofPerNode; i++)
            {
                map[i] = start + i;
                map[DofPerNode + i] = end + i;
            }

            // Com a elástica já montada só entra a diferença para ela: a geométrica, quase toda nula.
            var present = assembled && m.Foundation is not { IsActive: true };
            for (var i = 0; i < MemberMatrices.Size; i++)
            {
                f[map[i]] -= feg[i];
                for (var j = 0; j < MemberMatrices.Size && ready is null && !(present && ReferenceEquals(kg, cache.Global) && unitGeometric is null); j++)
                {
                    var value = (present ? kg[i, j] - cache.Global[i, j] : kg[i, j]) + (unitGeometric is null ? 0 : geometricAxial * unitGeometric[i, j]);
                    if (value != 0)
                    {
                        k.Add(map[i], map[j], value);
                    }
                }
            }

            if (extra is not null && extraLocal is not null)
            {
                // Condensação consistente com as ligações: os deslocamentos das extremidades da barra são R·u
                // (R = matriz de recuperação), logo a matriz condensada é Rᵀ·X·R (redução estática de Guyan).
                var condensed = recover is null ? extraLocal : MemberMatrices.ToGlobal(recover, extraLocal);
                var eg = MemberMatrices.ToGlobal(b, condensed);
                for (var i = 0; i < MemberMatrices.Size; i++)
                {
                    for (var j = 0; j < MemberMatrices.Size; j++)
                    {
                        extra[map[i], map[j]] += eg[i, j];
                    }
                }
            }

            if (options.MemberState is { } linkState && !inactive && extra is not null
                && MemberMatrices.LinkGeometric(m, linkState.MemberEnd(m.Id)) is { } fullLink)
            {
                for (var i = 0; i < MemberMatrices.Size; i++)
                {
                    for (var j = 0; j < MemberMatrices.Size; j++)
                    {
                        if (fullLink[i, j] != 0)
                        {
                            extra[map[i], map[j]] += fullLink[i, j];
                        }
                    }
                }
            }
            else if (cache.LinkGeometric is { } link && !inactive && options.AxialForces?.GetValueOrDefault(m.Id) is { } n && n != 0)
            {
                for (var i = 0; i < MemberMatrices.Size; i++)
                {
                    for (var j = 0; j < MemberMatrices.Size; j++)
                    {
                        if (link[i, j] == 0)
                        {
                            continue;
                        }

                        if (!options.SeparateGeometric)
                        {
                            k.Add(map[i], map[j], n * link[i, j]);
                        }
                        else if (extra is not null)
                        {
                            extra[map[i], map[j]] += n * link[i, j];
                        }
                    }
                }
            }

            memberData[m.Id] = new ElementData(kc, fc, b, map, recover, recover0, foundation);
        }

        if (options.MemberState is not null)
        {
            AddWarping(model, off, index, k);
        }

        if (extra is not null && options.Mass is not null)
        {
            foreach (var nm in options.NodalMasses)
            {
                var a = DofPerNode * index[nm.Node.Id];
                var values = nm.Values;
                for (var c = 0; c < DofPerNode; c++)
                {
                    extra[a + c, a + c] += values[c];
                }

                totalMass += Math.Max(values[0], Math.Max(values[1], values[2]));
            }
        }

        // Cascas: rigidez, cargas por área, peso próprio e massa (concentrada nos nós).
        var shellData = new Dictionary<int, (IShellMatrices Matrices, int[] Map)>();
        var shellElastic = new Dictionary<int, (double[,] Stiffness, double[] Load)>();
        var shellLoads = new List<(Node Node, double[] Force, double[] Moment)>();
        var shellFoundations = new List<(ShellElement Shell, double[,] Matrix, double[] Normal)>();
        // Rigidez geométrica de cada casca, refeita onde é usada: guardar um 4×4 por casca e iteração pesava no coletor.
        var shellGeometric = new List<(ShellElement Shell, IShellMatrices Matrices, ShellForces[]? Nodal, (double Nx, double Ny, double Nxy) Membrane)>();
        // Parte da rigidez geométrica da casca entre as translações c e d: na capa sobre nervuras (normal dada), só no plano.
        static double GeometricShare(double[]? normal, int c, int d) => (c == d ? 1 : 0) - (normal is { } n ? n[c] * n[d] : 0);

        static double[,] Geometric(IShellMatrices matrices, ShellForces[]? nodal, (double Nx, double Ny, double Nxy) membrane, double[,] buffer)
        {
            if (matrices is not ShellMatrices quad)
            {
                return matrices.GeometricIntegrals(membrane.Nx, membrane.Ny, membrane.Nxy);
            }

            if (nodal is not null)
            {
                quad.GeometricIntegrals(nodal, buffer);
            }
            else
            {
                quad.GeometricIntegrals(membrane.Nx, membrane.Ny, membrane.Nxy, buffer);
            }

            return buffer;
        }

        var oneSidedShells = new List<(ShellElement Shell, double[] Normal)>();
        var shellTemperatures = loadCase.ShellTemperatures.ToLookup(x => x.Shell);
        var shellPressures = loadCase.ShellPressures.ToLookup(x => x.Shell);
        var shellEdgeLoads = loadCase.ShellEdgeLoads.ToLookup(x => x.Shell);
        var shellPointLoads = loadCase.ShellPointLoads.ToLookup(x => x.Shell);
        var quadGeometric = new double[4, 4];
        foreach (var shell in model.Shells)
        {
            var shellCache = ShellCache.Of(shell);
            var freeStrain = options.ShellFreeStrain?.GetValueOrDefault(shell.Id) ?? 0.0;
            var imposedStrain = freeStrain != 0 || shellTemperatures[shell].Any();
            var matrices = shellCache.Matrices(imposedStrain);
            var size = matrices.Size;
            var count = shell.Nodes.Count;
            // A rigidez guardada só é copiada quando muda (fator de rigidez, base elástica); a geométrica vai direto para K.
            var ke = shellCache.Global;
            if (options.ShellScale is not null && options.ShellScale.TryGetValue(shell.Id, out var shellScale))
            {
                ke = (double[,])ke.Clone();
                for (var i = 0; i < size; i++)
                {
                    for (var j = 0; j < size; j++)
                    {
                        ke[i, j] *= shellScale;
                    }
                }
            }

            var map = ShellMap(shell, index);

            // Base elástica sob a casca: rigidez na direção normal, k_global = n·nᵀ·k_w entre os nós.
            var elastic = ke;
            var foundationMatrix = matrices.FoundationStiffness();

            if (foundationMatrix is not null && shell.FoundationContact != FoundationContact.Both)
            {
                oneSidedShells.Add((shell, matrices.Normal));
                if (options.LiftedShells.Contains(shell.Id))
                {
                    foundationMatrix = null;
                }
            }

            if (foundationMatrix is not null)
            {
                var normal = matrices.Normal;
                ke = (double[,])ke.Clone();
                for (var i = 0; i < count; i++)
                {
                    for (var j = 0; j < count; j++)
                    {
                        for (var c = 0; c < 3; c++)
                        {
                            for (var d = 0; d < 3; d++)
                            {
                                ke[DofPerNode * i + c, DofPerNode * j + d] += foundationMatrix[i, j] * normal[c] * normal[d];
                            }
                        }
                    }
                }

                shellFoundations.Add((shell, foundationMatrix, normal));
            }

            if (options.ShellMembrane is not null && options.ShellMembrane.TryGetValue(shell.Id, out var membrane))
            {
                // Rigidez geométrica da casca: o mesmo coeficiente nas três translações (não depende dos eixos); na capa, só no plano.
                var nodal = options.ShellMembraneNodes is not null && options.ShellMembraneNodes.TryGetValue(shell.Id, out var atNodes) && atNodes.Length == 4
                    ? atNodes : null;
                var g = Geometric(matrices, nodal, membrane, quadGeometric);
                var toppingNormal = shell.Modifiers is { Topping: true } ? matrices.Normal : null;

                for (var i = 0; i < count; i++)
                {
                    for (var j = 0; j < count; j++)
                    {
                        for (var c = 0; c < 3; c++)
                        {
                            for (var d = 0; d < 3; d++)
                            {
                                var share = GeometricShare(toppingNormal, c, d);
                                if (share == 0)
                                {
                                    continue;
                                }

                                if (options.SeparateGeometric)
                                {
                                    extra![map[DofPerNode * i + c], map[DofPerNode * j + d]] += g[i, j] * share;
                                }
                                else
                                {
                                    k.Add(map[DofPerNode * i + c], map[DofPerNode * j + d], g[i, j] * share);
                                }
                            }
                        }
                    }
                }

                if (!options.SeparateGeometric)
                {
                    shellGeometric.Add((shell, matrices, nodal, membrane));
                }
            }

            if (options.SeparateGeometric && extra is not null)
            {
                // Flambagem com pressão seguidora: a carga gira com a superfície. Rigidez de carga −∂f/∂x por fator de
                // carga unitário, simetrizada (é simétrica na soma sobre uma superfície fechada ou de bordas fixas).
                foreach (var pressure in shellPressures[shell].Where(p => p.Follower && p.Direction == ShellLoadDirection.LocalZ))
                {
                    var x = shell.Nodes.Select(n => new[] { n.X, n.Y, n.Z }).ToArray();
                    var unit = FollowerPressure.Forces(x, Enumerable.Repeat(1.0, count).ToArray());
                    var along = Enumerable.Range(0, count).Sum(i => unit[3 * i] * matrices.Normal[0] + unit[3 * i + 1] * matrices.Normal[1] + unit[3 * i + 2] * matrices.Normal[2]);
                    var values = (pressure.NodeValues ?? Enumerable.Repeat(pressure.Value, count).ToArray()).Select(v => along >= 0 ? v : -v).ToArray();
                    var kl = FollowerPressure.LoadStiffness(x, values);
                    for (var i = 0; i < 3 * count; i++)
                    {
                        for (var j = 0; j < 3 * count; j++)
                        {
                            var gi = map[DofPerNode * (i / 3) + i % 3];
                            var gj = map[DofPerNode * (j / 3) + j % 3];
                            extra[gi, gj] += 0.5 * (kl[i, j] + kl[j, i]);
                            followerSymmetric[(gi, gj)] = followerSymmetric.GetValueOrDefault((gi, gj)) + 0.5 * (kl[i, j] + kl[j, i]);
                            followerSkew[(gi, gj)] = followerSkew.GetValueOrDefault((gi, gj)) + 0.5 * (kl[i, j] - kl[j, i]);
                        }
                    }
                }
            }

            // Sem temperatura nem deformação imposta, as cargas da casca são as mesmas em todas as resoluções do caso.
            var reusable = !imposedStrain && options.ShellsWithoutSelfWeight is null;
            double[] fe;
            if (reusable && caseData.ShellLoads.TryGetValue(shell.Id, out var kept))
            {
                fe = kept;
            }
            else
            {
                fe = new double[size];
                void AddLoad(double[] direction, double value)
                {
                    var part = matrices.UniformLoad(direction, value);
                    for (var i = 0; i < size; i++)
                    {
                        fe[i] += part[i];
                    }
                }

                if (loadCase.IncludeSelfWeight && shell.Material.UnitWeight > 0 && options.ShellsWithoutSelfWeight?.Contains(shell.Id) != true)
                {
                    AddLoad(new[] { 0.0, 0.0, -1.0 }, loadCase.SelfWeightFactor * shell.Material.UnitWeight * shell.Thickness);
                }

                double temperatureMean = 0, temperatureGradient = 0;
                foreach (var temperature in shellTemperatures[shell])
                {
                    if (!matrices.HasThermalExpansion)
                    {
                        notes.Add(Diagnostic.Create(
                            "TEMPERATURA_SEM_EFEITO_CASCA",
                            $"A carga de temperatura na casca {shell.Id} não tem efeito: o material não tem coeficiente de dilatação térmica.",
                            EntityRef.Shell(shell.Id)));
                        continue;
                    }

                    temperatureMean += temperature.Uniform;
                    temperatureGradient += temperature.Gradient;
                }

                if (temperatureMean != 0 || temperatureGradient != 0 || freeStrain != 0)
                {
                    matrices.SetFreeStrain(freeStrain);
                    var thermal = matrices.ThermalLoad(temperatureMean, temperatureGradient);
                    // Com fator de rigidez (módulo efetivo da fluência), a força da deformação imposta segue o fator.
                    var thermalScale = options.ShellScale is not null && options.ShellScale.TryGetValue(shell.Id, out var ts) ? ts : 1.0;
                    for (var i = 0; i < size; i++)
                    {
                        fe[i] += thermalScale * thermal[i];
                    }
                }

                foreach (var pressure in shellPressures[shell])
                {
                    var direction = pressure.Direction switch
                    {
                        ShellLoadDirection.GlobalX => new[] { 1.0, 0.0, 0.0 },
                        ShellLoadDirection.GlobalY => new[] { 0.0, 1.0, 0.0 },
                        ShellLoadDirection.GlobalZ => new[] { 0.0, 0.0, 1.0 },
                        _ => matrices.Normal,
                    };
                    if (pressure.NodeValues is { } values)
                    {
                        if (values.Count != count)
                        {
                            throw new ArgumentException(
                                $"A carga variável na casca {shell.Id} precisa de um valor por nó ({count}), mas tem {values.Count}.");
                        }

                        var part = matrices.VaryingLoad(direction, values);
                        for (var i = 0; i < size; i++)
                        {
                            fe[i] += part[i];
                        }
                    }
                    else
                    {
                        AddLoad(direction, pressure.Value);
                    }
                }

                foreach (var edgeLoad in shellEdgeLoads[shell])
                {
                    // Carga linear no lado: (2·q1 + q2)·L/6 no primeiro nó e (q1 + 2·q2)·L/6 no segundo.
                    var ia = edgeLoad.Edge;
                    var ib = (edgeLoad.Edge + 1) % count;
                    var na = shell.Nodes[ia];
                    var nb = shell.Nodes[ib];
                    var side = Math.Sqrt(Math.Pow(nb.X - na.X, 2) + Math.Pow(nb.Y - na.Y, 2) + Math.Pow(nb.Z - na.Z, 2));
                    var q1 = edgeLoad.Force;
                    var q2 = edgeLoad.ForceAtEnd ?? q1;
                    var fa = (q1 * 2 + q2) * (side / 6);
                    var fb = (q1 + q2 * 2) * (side / 6);
                    fe[DofPerNode * ia] += fa.X;
                    fe[DofPerNode * ia + 1] += fa.Y;
                    fe[DofPerNode * ia + 2] += fa.Z;
                    fe[DofPerNode * ib] += fb.X;
                    fe[DofPerNode * ib + 1] += fb.Y;
                    fe[DofPerNode * ib + 2] += fb.Z;
                }

                foreach (var point in shellPointLoads[shell])
                {
                    var part = matrices.PointLoad(
                        new[] { point.Point.X, point.Point.Y, point.Point.Z }, new[] { point.Force.X, point.Force.Y, point.Force.Z })
                        ?? throw new ArgumentException($"A força concentrada na casca {shell.Id} está fora do elemento.");
                    for (var i = 0; i < size; i++)
                    {
                        fe[i] += part[i];
                    }
                }
                if (reusable)
                {
                    caseData.ShellLoads[shell.Id] = fe;
                }
            }

            for (var i = 0; i < size; i++)
            {
                f[map[i]] += fe[i];
                for (var j = 0; j < size && !keepShells && ready is null; j++)
                {
                    k.Add(map[i], map[j], ke[i, j]);
                }
            }

            for (var i = 0; i < count; i++)
            {
                shellLoads.Add((shell.Nodes[i], new[] { fe[6 * i], fe[6 * i + 1], fe[6 * i + 2] }, new[] { fe[6 * i + 3], fe[6 * i + 4], fe[6 * i + 5] }));
            }

            if (extra is not null && options.Mass is not null && options.MaterialMass && shell.Material.MassDensity > 0)
            {
                var perArea = shell.Material.MassDensity * shell.Thickness;
                if (options.Mass == MassFormulation.Lumped)
                {
                    var nodal = perArea * shell.Area / count;
                    for (var i = 0; i < count; i++)
                    {
                        for (var c = 0; c < 3; c++)
                        {
                            extra[map[DofPerNode * i + c], map[DofPerNode * i + c]] += nodal;
                        }
                    }
                }
                else
                {
                    // Massa consistente: ρ·t·∫NᵢNⱼ nas translações e ρ·t³/12·∫NᵢNⱼ nas rotações (inércia de rotação).
                    var integrals = matrices.ShapeIntegrals();
                    var rotary = perArea * shell.Thickness * shell.Thickness / 12;
                    for (var i = 0; i < count; i++)
                    {
                        for (var j = 0; j < count; j++)
                        {
                            for (var c = 0; c < DofPerNode; c++)
                            {
                                extra[map[DofPerNode * i + c], map[DofPerNode * j + c]] += (c < 3 ? perArea : rotary) * integrals[i, j];
                            }
                        }
                    }
                }

                totalMass += perArea * shell.Area;
            }

            shellData[shell.Id] = (matrices, map);
            shellElastic[shell.Id] = (elastic, fe);
        }

        // Sólidos: rigidez nas três translações de cada nó, peso próprio, cargas de face e massa concentrada.
        var solidData = new Dictionary<int, (SolidMatrices Matrices, int[] Map)>();
        var solidGeometric = new List<(SolidElement Solid, double[,] Matrix)>();
        var solidThermal = loadCase.SolidTemperatures.GroupBy(t => t.Solid.Id)
            .ToDictionary(g => g.Key, g => g.Sum(t => t.Solid.Material.ThermalExpansion * t.Uniform));
        foreach (var (id, strain) in options.SolidFreeStrain ?? new Dictionary<int, double>())
        {
            solidThermal[id] = solidThermal.GetValueOrDefault(id) + strain;
        }
        var solidFaceLoads = loadCase.SolidFaceLoads.ToLookup(x => x.Solid);
        var solidPressures = loadCase.SolidPressures.ToLookup(x => x.Solid);
        foreach (var solid in model.Solids)
        {
            var matrices = new SolidMatrices(solid);
            var size = matrices.Size;
            var map = new int[size];
            for (var i = 0; i < solid.Nodes.Count; i++)
            {
                for (var c = 0; c < 3; c++)
                {
                    map[3 * i + c] = DofPerNode * index[solid.Nodes[i].Id] + c;
                }
            }

            var ke = matrices.Stiffness();
            if (options.SolidScale is not null && options.SolidScale.TryGetValue(solid.Id, out var solidScale))
            {
                ke = (double[,])ke.Clone();
                for (var i = 0; i < size; i++)
                {
                    for (var j = 0; j < size; j++)
                    {
                        ke[i, j] *= solidScale;
                    }
                }
            }

            var fe = new double[size];
            if (loadCase.IncludeSelfWeight && solid.Material.UnitWeight > 0 && options.SolidsWithoutSelfWeight?.Contains(solid.Id) != true)
            {
                var weight = matrices.BodyForce(new[] { 0.0, 0.0, -loadCase.SelfWeightFactor * solid.Material.UnitWeight });
                for (var i = 0; i < size; i++)
                {
                    fe[i] += weight[i];
                }
            }

            if (options.SolidStresses is not null && options.SolidStresses.TryGetValue(solid.Id, out var initialStress))
            {
                var g = matrices.Geometric(initialStress);
                for (var i = 0; i < solid.Nodes.Count; i++)
                {
                    for (var j = 0; j < solid.Nodes.Count; j++)
                    {
                        for (var c = 0; c < 3; c++)
                        {
                            if (options.SeparateGeometric)
                            {
                                extra![map[3 * i + c], map[3 * j + c]] += g[i, j];
                            }
                            else
                            {
                                ke[3 * i + c, 3 * j + c] += g[i, j];
                            }
                        }
                    }
                }

                if (!options.SeparateGeometric)
                {
                    solidGeometric.Add((solid, g));
                }
            }

            var thermalNodal = new double[size];
            if (solidThermal.TryGetValue(solid.Id, out var thermalStrain) && thermalStrain != 0)
            {
                thermalNodal = matrices.ThermalLoad(thermalStrain);
                if (options.SolidScale is not null && options.SolidScale.TryGetValue(solid.Id, out var thermalScale))
                {
                    for (var i = 0; i < size; i++)
                    {
                        thermalNodal[i] *= thermalScale;
                    }
                }
            }

            foreach (var faceLoad in solidFaceLoads[solid])
            {
                var part = matrices.FaceLoad(faceLoad.Face, new[] { faceLoad.Traction.X, faceLoad.Traction.Y, faceLoad.Traction.Z });
                for (var i = 0; i < size; i++)
                {
                    fe[i] += part[i];
                }
            }

            foreach (var pressure in solidPressures[solid])
            {
                var part = matrices.FacePressure(pressure.Face, pressure.Value);
                for (var i = 0; i < size; i++)
                {
                    fe[i] += part[i];
                }
            }

            for (var i = 0; i < size; i++)
            {
                // A parcela térmica é autoequilibrada: entra no vetor de forças, mas não nas cargas aplicadas.
                f[map[i]] += fe[i] + thermalNodal[i];
                for (var j = 0; j < size; j++)
                {
                    k.Add(map[i], map[j], ke[i, j]);
                }
            }

            for (var i = 0; i < solid.Nodes.Count; i++)
            {
                shellLoads.Add((solid.Nodes[i], new[] { fe[3 * i], fe[3 * i + 1], fe[3 * i + 2] }, new double[3]));
            }

            if (extra is not null && options.Mass is not null && options.MaterialMass && solid.Material.MassDensity > 0)
            {
                var masses = matrices.LumpedMass(solid.Material.MassDensity);
                for (var i = 0; i < solid.Nodes.Count; i++)
                {
                    for (var c = 0; c < 3; c++)
                    {
                        extra[map[3 * i + c], map[3 * i + c]] += masses[i];
                    }

                    totalMass += masses[i];
                }
            }

            solidData[solid.Id] = (matrices, map);
        }

        foreach (var nl in loadCase.NodalLoads)
        {
            var a = DofPerNode * index[nl.Node.Id];
            f[a] += nl.Fx;
            f[a + 1] += nl.Fy;
            f[a + 2] += nl.Fz;
            f[a + 3] += nl.Mx;
            f[a + 4] += nl.My;
            f[a + 5] += nl.Mz;
        }

        if (plane)
        {
            EnsureLoadsInPlane(f, nodes);
        }

        // Apoios inclinados: os graus de liberdade do nó passam para os eixos do apoio (Logan, seções 3.9 e 5.3).
        var inclined = model.Supports.Where(s => s.Axes is not null).ToList();
        foreach (var s in inclined)
        {
            RotateNode(k, f, DofPerNode * index[s.Node.Id], s.Axes!);
            if (extra is not null)
            {
                RotateNode(extra, new double[nDof], DofPerNode * index[s.Node.Id], s.Axes!);
            }
        }

        // Classificação dos graus de liberdade
        var restrained = new bool[nDof];
        var supported = new bool[nDof];
        var springs = new double[nDof];
        if (plane)
        {
            for (var n = 0; n < nodes.Count; n++)
            {
                foreach (var c in OutOfPlaneDofs)
                {
                    restrained[DofPerNode * n + c] = true;
                }
            }
        }

        if (off.Count > 0 || options.InactiveShells is { Count: > 0 })
        {
            // Nó só com barras e cascas desligadas (ainda não construído ou já removido): fica parado até entrar na estrutura.
            var alive = new HashSet<int>();
            var attached = new HashSet<int>();
            foreach (var m in model.Members)
            {
                attached.Add(m.Start.Id);
                attached.Add(m.End.Id);
                if (!off.Contains(m.Id))
                {
                    alive.Add(m.Start.Id);
                    alive.Add(m.End.Id);
                }
            }

            foreach (var shell in model.Shells)
            {
                var on = options.InactiveShells?.Contains(shell.Id) != true;
                foreach (var n in shell.Nodes)
                {
                    attached.Add(n.Id);
                    if (on)
                    {
                        alive.Add(n.Id);
                    }
                }
            }

            foreach (var n in model.Solids.SelectMany(solid => solid.Nodes))
            {
                alive.Add(n.Id);
            }

            foreach (var node in nodes.Where(x => attached.Contains(x.Id) && !alive.Contains(x.Id)))
            {
                for (var c = 0; c < DofPerNode; c++)
                {
                    restrained[DofPerNode * index[node.Id] + c] = true;
                }
            }
        }

        foreach (var s in model.Supports)
        {
            var a = DofPerNode * index[s.Node.Id];
            for (var c = 0; c < DofPerNode; c++)
            {
                if (s.Fixes[c])
                {
                    restrained[a + c] = true;
                    supported[a + c] = true;
                }
                else if (!restrained[a + c])
                {
                    springs[a + c] = s.Springs[c];
                }
            }
        }

        // Estacas em grupo (ADR 0268): a mola vertical de cada estaca vira a linha da rigidez do grupo. O termo próprio
        // substitui a mola; os cruzados entram na montagem, no termo do terreno e na reação.
        var coupled = new Dictionary<int, (int Dof, double K)[]>();
        foreach (var group in model.PileGroups)
        {
            var dofs = group.Nodes.Select(id => DofPerNode * index[id] + 2).ToArray();
            var kg = group.Stiffness(group.Nodes.Select(model.GetNode).ToList(), model.GetSupport(group.Nodes[0])!.Springs[2])
                ?? throw new InvalidOperationException($"Grupo de estacas {group.Id}: há estacas perto demais para o método de interação.");
            for (var i = 0; i < dofs.Length; i++)
            {
                springs[dofs[i]] = kg[i, i];
                coupled[dofs[i]] = Enumerable.Range(0, dofs.Length).Where(j => j != i).Select(j => (dofs[j], kg[i, j])).ToArray();
            }
        }

        // Recalques: deslocamentos impostos nos graus de liberdade fixos (Martha, seção 2.5 e cap. 6).
        // Num grau de liberdade com mola, o deslocamento imposto é o do terreno: a mola aplica k·u_terreno ao nó
        // (mesmo tratamento do manual de referência do SAP2000, "Spring Displacements").
        var u = new double[nDof];
        var ground = new double[nDof];
        foreach (var sd in loadCase.SupportDisplacements)
        {
            var a = DofPerNode * index[sd.Node.Id];
            var values = sd.Values;
            for (var c = 0; c < DofPerNode; c++)
            {
                if (values[c] == 0)
                {
                    continue;
                }

                if (supported[a + c])
                {
                    u[a + c] += values[c];
                }
                else if (springs[a + c] > 0)
                {
                    ground[a + c] += values[c];
                }
                else
                {
                    notes.Add(Diagnostic.Create(
                        "RECALQUE_IGNORADO",
                        $"O deslocamento imposto em {DofNames[c]} no nó {sd.Node.Id} foi ignorado: esse grau de liberdade não tem apoio fixo nem mola.",
                        EntityRef.Node(sd.Node.Id),
                        ("grau", DofNames[c])));
                }
            }
        }

        // Rotações sem rigidez: travadas automaticamente (ver FindNullRotations).
        // Rotações presas a um diafragma não entram na busca: a rigidez delas vem do conjunto.
        var skipLock = (bool[])restrained.Clone();
        foreach (var d in model.Diaphragms)
        {
            foreach (var n in d.Nodes)
            {
                skipLock[DofPerNode * index[n.Id] + 5] = true;
            }
        }

        foreach (var n in model.RigidBodies.SelectMany(b => b.Nodes))
        {
            skipLock[DofPerNode * index[n.Id] + 3] = skipLock[DofPerNode * index[n.Id] + 4] = skipLock[DofPerNode * index[n.Id] + 5] = true;
        }

        foreach (var c in model.EqualConstraints)
        {
            foreach (var n in c.Nodes)
            {
                for (var r = 3; r < 6; r++)
                {
                    skipLock[DofPerNode * index[n.Id] + r] |= c.Dofs[r];
                }
            }
        }

        var locks = ready?.Locks ?? FindNullRotations(nodes, index, k, springs, skipLock);
        var ignoredMoment = new double[3];
        // Resto de arredondamento da montagem (10⁻⁴⁹ kN·m, por exemplo) sai do sistema sem aviso.
        var roundoff = 1e-9 * f.Select(Math.Abs).DefaultIfEmpty(0).Max();
        var fSolve = (double[])f.Clone();
        foreach (var (dofs, v, _) in locks)
        {
            var fv = 0.0;
            for (var i = 0; i < dofs.Length; i++)
            {
                fv += fSolve[dofs[i]] * v[i];
            }

            if (Math.Abs(fv) > 0)
            {
                var nodeId = nodes[dofs[0] / DofPerNode].Id;
                if (Math.Abs(fv) > roundoff)
                {
                    notes.Add(Diagnostic.Create(
                        "MOMENTO_IGNORADO",
                        string.Create(System.Globalization.CultureInfo.GetCultureInfo("pt-BR"), $"Um momento de {Math.Abs(fv):G4} kN·m aplicado no nó {nodeId} foi ignorado: nenhuma barra transmite momento a esse nó nessa direção."),
                        EntityRef.Node(nodeId), ("momento", Math.Abs(fv))));
                }

                for (var i = 0; i < dofs.Length; i++)
                {
                    fSolve[dofs[i]] -= fv * v[i];
                    ignoredMoment[dofs[i] % DofPerNode - 3] += fv * v[i];
                }
            }
        }

        if (locks.Count > 0)
        {
            notes.Add(Diagnostic.Create(
                "ROTACOES_TRAVADAS",
                $"{locks.Count} rotação(ões) de nó sem rigidez foram travadas automaticamente (nós só com barras rotuladas ou de treliça).",
                ("quantidade", locks.Count)));
        }

        // Sistema reduzido: K_ll·u_l = F_l − K_lr·u_r
        var free = Enumerable.Range(0, nDof).Where(d => !restrained[d]).ToArray();
        var prescribed = Enumerable.Range(0, nDof).Where(d => restrained[d] && u[d] != 0).ToArray();
        var position = new int[nDof];
        Array.Fill(position, -1);
        for (var i = 0; i < free.Length; i++)
        {
            position[free[i]] = i;
        }

        var nf = free.Length;
        var kff = new SparseMatrix(ready is null ? nf : 0);
        var ff = new double[nf];
        for (var i = 0; i < nf; i++)
        {
            var fi = fSolve[free[i]] + springs[free[i]] * ground[free[i]];
            foreach (var d in prescribed)
            {
                fi -= k[free[i], d] * u[d];
            }

            var piles = coupled.GetValueOrDefault(free[i]) ?? [];
            foreach (var (dof, value) in piles)
            {
                fi += value * ground[dof];
            }

            ff[i] = fi;
            if (ready is not null)
            {
                continue;
            }

            var row = k.Row(free[i]);
            kff.Row(i).Reserve(row.Count);
            foreach (var (column, value) in row)
            {
                if (position[column] >= 0 && value != 0.0)
                {
                    kff.Append(i, position[column], value);
                }
            }

            kff[i, i] += springs[free[i]];
            foreach (var (dof, value) in piles.Where(p => position[p.Dof] >= 0))
            {
                kff[i, position[dof]] += value;
            }
        }

        foreach (var (dofs, v, stiffness) in ready is null ? locks : [])
        {
            for (var i = 0; i < dofs.Length; i++)
            {
                for (var j = 0; j < dofs.Length; j++)
                {
                    kff[position[dofs[i]], position[dofs[j]]] += stiffness * v[i] * v[j];
                }
            }
        }

        // Diafragmas rígidos: u_livre = T·q, com q os graus de liberdade independentes.
        var transform = BuildTransform(model, index, free, position, out var independent, out var slaves);
        var kq = transform is null ? kff : Congruence(transform, kff, independent.Length);
        var fq = transform is null ? ff : TransposeApply(transform, ff, independent.Length);
        if (nf > 0)
        {
            double[] uq;
            if (options.Imposed is not null)
            {
                uq = options.Imposed;
            }
            else if (options.AssembleOnly)
            {
                uq = new double[independent.Length];
            }
            else
            {
                if (options.Iterative)
                {
                    double[] solution;
                    int iterations;
                    try
                    {
                        (solution, iterations) = ConjugateGradient.Solve(kq, fq);
                    }
                    catch (SingularDirectionException singular)
                    {
                        var dof = independent[singular.Index];
                        throw new MechanismException(nodes[dof / DofPerNode].Id, DofNames[dof % DofPerNode], () => ShortBar(model) ?? MechanismMode.Explain(kq, independent, nodes));
                    }

                    uq = solution;
                    notes.Add(Diagnostic.Create(
                        "GRADIENTES_CONJUGADOS",
                        $"Sistema resolvido por gradientes conjugados precondicionados em {iterations} iterações ({kq.Size} incógnitas).",
                        ("iteracoes", iterations),
                        ("incognitas", kq.Size)));
                }
                else
                {
                    var chol = ready?.Factor ?? options.Factors?.Find(kq);
                    var refined = chol is null && options.Nearby is { } nearby && nearby.Size == kq.Size
                        ? Refine(kq, nearby, fq, options.Start?.Length == kq.Size ? options.Start : null)
                        : null;
                    if (refined is not null)
                    {
                        uq = refined;
                    }
                    else
                    {
                        if (chol is null)
                        {
                            var failed = -1;
                            Cholesky? Factor() => Cholesky.TryFactor(kq, out failed, like: options.Nearby ?? options.Ordering);
                            chol = options.Factors is { } kept ? kept.GetOrFactor(kq, Factor) : Factor();
                            if (chol is null)
                            {
                                var dof = independent[failed];
                                throw new MechanismException(nodes[dof / DofPerNode].Id, DofNames[dof % DofPerNode], () => ShortBar(model) ?? MechanismMode.Explain(kq, independent, nodes));
                            }
                        }

                        options.Nearby = chol;
                        uq = chol.Solve(fq);
                        if (readyKey is not null && ready is null)
                        {
                            options.Factors!.Remember(readyKey, new Assembled(model, chol, locks,
                                Enumerable.Range(0, nDof).Where(d => supported[d]).ToDictionary(d => d, d => k.Row(d).Clone())));
                        }
                    }

                    options.Start = uq;
                    if ((refined is null ? chol! : options.Nearby!).WorstPivot is { Ratio: < IllConditioned, Index: >= 0 } worst)
                    {
                        var dof = independent[worst.Index];
                        var (node, name, digits) = (nodes[dof / DofPerNode].Id, DofNames[dof % DofPerNode], -Math.Log10(Math.Max(worst.Ratio, 1e-300)));
                        notes.Add(Diagnostic.Create(
                            "MAL_CONDICIONADO",
                            $"O nó {node} em {name} perde {digits:0} algarismos na solução: quase mecanismo (apoio, rótula ou ligação faltando) " +
                            "ou rigidezes muito desproporcionais ligadas a ele. Os resultados perto dele podem não valer.",
                            EntityRef.Node(node), ("grau", name), ("algarismos", Math.Round(digits))));
                    }
                }
            }

            var uf = transform is null ? uq : Apply(transform, uq);
            for (var i = 0; i < nf; i++)
            {
                u[free[i]] = uf[i];
            }
        }

        // Nó dependente de um mestre apoiado (corpo rígido, diafragma, igualdade): a força fora do equilíbrio no grau dependente
        // passa ao mestre pela restrição, com o braço (trabalho virtual: c·r no grau d do mestre, se u_dep = Σ c·u_d). Sem isso a
        // reação do apoio mestre saía sem a carga dos dependentes (−5,8 em vez de −14 kN num pórtico; relato da ponte OpenSees).
        var passed = new Dictionary<int, double>();
        if (slaves is not null && nf > 0)
        {
            var uf = Array.ConvertAll(free, d => u[d]);
            var residual = new double[nf];
            kff.Multiply(uf, residual);
            for (var i = 0; i < nf; i++)
            {
                if (slaves.TryGetValue(free[i], out var terms))
                {
                    foreach (var (dof, coefficient) in terms)
                    {
                        if (coefficient != 0 && supported[dof])
                        {
                            passed[dof] = passed.GetValueOrDefault(dof) + coefficient * (residual[i] - ff[i]);
                        }
                    }
                }
            }
        }

        // Reações (nos eixos do apoio): R = K·u − F nos graus fixos; molas: −k·u
        var reactions = new List<SupportReaction>();
        foreach (var s in model.Supports.OrderBy(s => s.Node.Id))
        {
            var a = DofPerNode * index[s.Node.Id];
            var r = new double[DofPerNode];
            for (var c = 0; c < DofPerNode; c++)
            {
                var d = a + c;
                if (supported[d])
                {
                    var sum = -f[d] + passed.GetValueOrDefault(d);
                    foreach (var (j, value) in ready is null ? k.Row(d) : ready.SupportRows[d])
                    {
                        sum += value * u[j];
                    }

                    r[c] = sum;
                }
                else if (springs[d] > 0)
                {
                    r[c] = -springs[d] * (u[d] - ground[d]);
                    foreach (var (dof, value) in coupled.GetValueOrDefault(d) ?? [])
                    {
                        r[c] -= value * (u[dof] - ground[dof]);
                    }
                }
            }

            if (s.Axes is not null)
            {
                r = ToGlobalAxes(s.Axes, r);
            }

            reactions.Add(new SupportReaction(s.Node.Id, r[0], r[1], r[2], r[3], r[4], r[5]));
        }

        // Deslocamentos de volta aos eixos globais nos nós com apoio inclinado
        foreach (var s in inclined)
        {
            var a = DofPerNode * index[s.Node.Id];
            var local = new double[DofPerNode];
            Array.Copy(u, a, local, 0, DofPerNode);
            Array.Copy(ToGlobalAxes(s.Axes!, local), 0, u, a, DofPerNode);
        }

        double Stretch(Member m, double[] ul) => ul[6] - ul[0] - (memberLoads.TryGetValue(m.Id, out var imposed) ? imposed.Elongation : 0);

        if (options.Discard is { } discard && discard(model.Members.Where(m => m.AxialLimit != AxialLimit.None).ToDictionary(m => m.Id,
                m => Stretch(m, MemberMatrices.Multiply(memberData[m.Id].B, memberData[m.Id].Map.Select(d => u[d]).ToArray())))))
        {
            snapshot = null!;
            return null!;
        }

        // Esforços de extremidade e reação da base elástica
        var elongation = new Dictionary<int, double>();
        var endForces = new Dictionary<int, MemberEndForces>();
        var nodeForces = new Dictionary<int, double[]>();
        var contactState = new Dictionary<int, bool[]>();
        var jumps = new Dictionary<int, double[]>();
        var resultLoads = memberLoads
            .Where(kv => !off.Contains(kv.Key))
            .ToDictionary(kv => kv.Key, kv => kv.Value);
        var foundationReactions = new Dictionary<int, Resultant>();
        var reactionAcc = new ResultantAccumulator();
        var secondOrder2 = new List<(Node Node, double[] Force, double[] Moment)>();
        var secondOrderData = new Dictionary<int, (double Axial, double[] Ends)>();
        foreach (var m in model.Members)
        {
            var data = memberData[m.Id];
            var ug = data.Map.Select(d => u[d]).ToArray();
            var ul = MemberMatrices.Multiply(data.B, ug);
            // Alongamento que dá esforço: o cinemático menos o imposto (esticador, retração, temperatura).
            elongation[m.Id] = Stretch(m, ul);
            // Barra desligada: esforço nulo (nem a rigidez residual nem a carga que a barra frouxa leva aos nós são
            // resultado dela).
            var fl = off.Contains(m.Id) ? new double[MemberMatrices.Size] : MemberMatrices.Multiply(data.KLocal, ul);
            if (geometric.TryGetValue(m.Id, out var kgeoCondensed))
            {
                var fgeoLocal = MemberMatrices.Multiply(kgeoCondensed.K, ul);
                for (var i = 0; i < fgeoLocal.Length; i++)
                {
                    fgeoLocal[i] *= kgeoCondensed.Scale;
                }

                // Forças nodais da parcela geométrica: têm resultante de força nula e momento N·Δ. É o momento
                // de 2ª ordem das cargas, que entra na verificação de equilíbrio feita na geometria indeformada.
                var fgeo = MemberMatrices.TransposeMultiply(data.B, fgeoLocal);
                if (MemberCache.Of(m).LinkGeometric is { } link)
                {
                    var moments = MemberMatrices.Multiply(link, ug);
                    for (var i = 0; i < moments.Length; i++)
                    {
                        fgeo[i] += options.AxialForces![m.Id] * moments[i];
                    }
                }

                secondOrder2.Add((m.Start, new[] { -fgeo[0], -fgeo[1], -fgeo[2] }, new[] { -fgeo[3], -fgeo[4], -fgeo[5] }));
                secondOrder2.Add((m.End, new[] { -fgeo[6], -fgeo[7], -fgeo[8] }, new[] { -fgeo[9], -fgeo[10], -fgeo[11] }));
                var memberEnds = ul;
                if (data.Recover is not null)
                {
                    memberEnds = MemberMatrices.Multiply(data.Recover, ul);
                    for (var i = 0; i < MemberMatrices.Size; i++)
                    {
                        memberEnds[i] += data.Recover0![i];
                    }
                }

                secondOrderData[m.Id] = (options.AxialForces![m.Id], memberEnds);
            }

            for (var i = 0; i < MemberMatrices.Size && !off.Contains(m.Id); i++)
            {
                fl[i] += data.FefLocal[i];
            }

            nodeForces[m.Id] = MemberMatrices.TransposeMultiply(data.B, fl);
            // Só a análise com rótulas plásticas (ligações explícitas) lê o salto; guardar em todo resultado custava ~10% da
            // memória de cada combinação no galpão com ponte rolante.
            if (data.Recover is not null && options.Connections is not null)
            {
                var memberSide = MemberMatrices.Multiply(data.Recover, ul);
                for (var i = 0; i < MemberMatrices.Size; i++)
                {
                    memberSide[i] += data.Recover0![i] - ul[i];
                }

                jumps[m.Id] = memberSide;
            }

            endForces[m.Id] = new MemberEndForces(
                m.Id, fl[0], fl[1], fl[2], fl[3], fl[4], fl[5], fl[6], fl[7], fl[8], fl[9], fl[10], fl[11]);

            if (data.Foundation is null)
            {
                continue;
            }

            // Deslocamentos das extremidades da barra (lado da barra nas ligações) e dos nós internos.
            var ends = ul;
            if (data.Recover is not null)
            {
                ends = MemberMatrices.Multiply(data.Recover, ul);
                for (var i = 0; i < MemberMatrices.Size; i++)
                {
                    ends[i] += data.Recover0![i];
                }
            }

            var inner = data.Foundation.NodeDisplacements(ends);
            if (m.Foundation!.Contact != FoundationContact.Both)
            {
                contactState[m.Id] = data.Foundation.ContactState(inner);
            }

            var withReaction = memberLoads.TryGetValue(m.Id, out var own) ? own.CopyLoads() : new LocalLoadSet();
            data.Foundation.AddReactionTo(withReaction, inner);
            resultLoads[m.Id] = withReaction;

            var axes = m.LocalAxes();
            var memberAcc = new ResultantAccumulator();
            foreach (var (along, force) in data.Foundation.NodalReactions(inner))
            {
                var at = PointAt(m, axes, along);
                var fg = FromLocal(axes, force[0], force[1], force[2]);
                var mg = FromLocal(axes, force[3], force[4], force[5]);
                memberAcc.AddForce(at, fg);
                memberAcc.AddMoment(mg);
                reactionAcc.AddForce(at, fg);
                reactionAcc.AddMoment(mg);
            }

            foundationReactions[m.Id] = memberAcc.ToResultant();
        }

        var displacements = nodes.ToDictionary(
            n => n.Id,
            n =>
            {
                var a = DofPerNode * index[n.Id];
                return new NodeDisplacement(n.Id, u[a], u[a + 1], u[a + 2], u[a + 3], u[a + 4], u[a + 5]);
            });

        var appliedAcc = AppliedResultant(model, loadCase, ignoredMoment);
        // 2ª ordem nas cascas: as forças da parcela geométrica têm resultante nula e momento N·Δ, que entra na
        // conferência de equilíbrio como momento de 2ª ordem das cargas (como nas barras).
        var geometricBuffer = new double[4, 4];
        foreach (var (shell, matrices, nodal, membrane) in shellGeometric)
        {
            var g = Geometric(matrices, nodal, membrane, geometricBuffer);
            var toppingNormal = shell.Modifiers is { Topping: true } ? matrices.Normal : null;
            var count = shell.Nodes.Count;
            for (var i = 0; i < count; i++)
            {
                var force = new double[3];
                for (var j = 0; j < count; j++)
                {
                    var o = DofPerNode * index[shell.Nodes[j].Id];
                    for (var c = 0; c < 3; c++)
                    {
                        for (var d = 0; d < 3; d++)
                        {
                            force[c] -= g[i, j] * GeometricShare(toppingNormal, c, d) * u[o + d];
                        }
                    }
                }

                var n = shell.Nodes[i];
                appliedAcc.AddForce(new Vector3(n.X, n.Y, n.Z), force);
            }
        }

        // Base de um só sentido: o elemento descola quando o centro se afasta da base.
        var liftedNow = new HashSet<int>();
        foreach (var (shell, normal) in oneSidedShells)
        {
            var w = shell.Nodes.Average(n =>
            {
                var o = DofPerNode * index[n.Id];
                return u[o] * normal[0] + u[o + 1] * normal[1] + u[o + 2] * normal[2];
            });
            if (shell.FoundationContact == FoundationContact.BelowOnly ? w > 0 : w < 0)
            {
                liftedNow.Add(shell.Id);
            }
        }

        // Reação da base elástica das cascas: −k·w nos nós, na direção normal.
        foreach (var (shell, matrix, normal) in shellFoundations)
        {
            var count = shell.Nodes.Count;
            var w = shell.Nodes.Select(n =>
            {
                var o = DofPerNode * index[n.Id];
                return u[o] * normal[0] + u[o + 1] * normal[1] + u[o + 2] * normal[2];
            }).ToArray();
            for (var i = 0; i < count; i++)
            {
                var value = 0.0;
                for (var j = 0; j < count; j++)
                {
                    value -= matrix[i, j] * w[j];
                }

                var n = shell.Nodes[i];
                reactionAcc.AddForce(new Vector3(n.X, n.Y, n.Z), new[] { value * normal[0], value * normal[1], value * normal[2] });
            }
        }

        foreach (var (node, force, moment) in shellLoads)
        {
            appliedAcc.AddForce(new Vector3(node.X, node.Y, node.Z), force);
            appliedAcc.AddMoment(moment);
        }

        var shellForces = new Dictionary<int, ShellForces>();
        var shellNodal = new Dictionary<int, (ShellForces[] AtNodes, double[,] Axes)>();
        var shellNodeForces = new Dictionary<int, double[]>();
        foreach (var (id, (matrices, map)) in shellData)
        {
            // Forças que os nós exercem sobre o elemento (globais): K·u − cargas equivalentes do elemento.
            var (elasticK, elementLoad) = shellElastic[id];
            var nodal = new double[map.Length];
            for (var i = 0; i < map.Length; i++)
            {
                var sum = -elementLoad[i];
                for (var j = 0; j < map.Length; j++)
                {
                    sum += elasticK[i, j] * u[map[j]];
                }

                nodal[i] = sum;
            }

            shellNodeForces[id] = nodal;
            var local = matrices.ToLocal(map.Select(d => u[d]).ToArray());
            var shellFactor = options.ShellScale is not null && options.ShellScale.TryGetValue(id, out var sf) ? sf : 1.0;
            ShellForces Scaled(ShellForces f) => shellFactor == 1.0
                ? f
                : new ShellForces(f.ShellId, shellFactor * f.Nx, shellFactor * f.Ny, shellFactor * f.Nxy, shellFactor * f.Mx, shellFactor * f.My, shellFactor * f.Mxy, shellFactor * f.Qx, shellFactor * f.Qy);
            shellForces[id] = Scaled(matrices.Forces(local));
            shellNodal[id] = (Enumerable.Range(0, matrices.Size / DofPerNode).Select(n => Scaled(matrices.ForcesAtNode(local, n))).ToArray(), matrices.Axes);
        }

        // Sólidos em 2ª ordem: a parcela geométrica K_g·u entra no balanço como força nos nós.
        foreach (var (solid, g) in solidGeometric)
        {
            for (var i = 0; i < solid.Nodes.Count; i++)
            {
                var force = new double[3];
                for (var j = 0; j < solid.Nodes.Count; j++)
                {
                    var o = DofPerNode * index[solid.Nodes[j].Id];
                    for (var c = 0; c < 3; c++)
                    {
                        force[c] -= g[i, j] * u[o + c];
                    }
                }

                secondOrder2.Add((solid.Nodes[i], force, new double[3]));
            }
        }

        foreach (var (node, force, moment) in secondOrder2)
        {
            appliedAcc.AddForce(new Vector3(node.X, node.Y, node.Z), force);
            appliedAcc.AddMoment(moment);
        }

        var applied = appliedAcc.ToResultant();
        foreach (var r in reactions)
        {
            var n = model.GetNode(r.NodeId);
            reactionAcc.AddForce(new Vector3(n.X, n.Y, n.Z), new[] { r.Fx, r.Fy, r.Fz });
            reactionAcc.AddMoment(new[] { r.Mx, r.My, r.Mz });
        }

        SolidStress ScaleSolid(SolidStress st, int id) =>
            options.SolidScale is not null && options.SolidScale.TryGetValue(id, out var factor)
                ? new SolidStress(st.SolidId, factor * st.Sx, factor * st.Sy, factor * st.Sz, factor * st.Sxy, factor * st.Syz, factor * st.Szx)
                : st;

        // Rotação travada: sem massa nem rigidez geométrica, para não gerar modo espúrio na modal e na flambagem.
        var lockedExtra = extra is not null && ProjectOutLocks(extra, locks);

        snapshot = new Snapshot
        {
            LockedExtra = lockedExtra,
            Nodes = nodes,
            Free = free,
            Independent = independent,
            Transform = transform,
            Stiffness = kq,
            ReducedLoad = fq,
            NodalLoad = f,
            Extra = extra is null
                ? null
                : transform is null ? Reduce(extra, free, position) : Congruence(transform, Reduce(extra, free, position), independent.Length),
            TotalMass = totalMass,
            FollowerAsymmetry = Asymmetry(followerSymmetric, followerSkew, position),
            FollowerSkew = followerSkew.Count == 0 ? null : Skew(followerSkew, nDof, free, position, transform, independent.Length),
            InclinedNodes = inclined.Select(s => (DofPerNode * index[s.Node.Id], s.Axes!)).ToList(),
            Members = memberData.ToDictionary(kv => kv.Key, kv => (kv.Value.B, kv.Value.Map)),
            Elongation = elongation,
            FoundationContact = contactState,
            LiftedShells = liftedNow,
        };

        return new AnalysisResult(
            loadCase.Name,
            displacements,
            reactions.ToDictionary(r => r.NodeId),
            endForces,
            resultLoads,
            foundationReactions,
            model,
            new EquilibriumCheck(
                applied,
                reactionAcc.ToResultant(),
                appliedAcc.ForceScale + reactionAcc.ForceScale,
                appliedAcc.MomentScale + reactionAcc.MomentScale),
            issues.Where(i => i.Severity == IssueSeverity.Warning).Select(i => i.Diagnostic).Concat(notes).ToList())
        {
            ShellStrain = loadCase.ShellTemperatures.Count > 0,
            SecondOrder = secondOrderData.Count > 0 ? secondOrderData : null,
            NodeForces = nodeForces,
            ConnectionJumps = jumps,
            ShellResults = shellForces,
            SolidResults = solidData.ToDictionary(kv => kv.Key, kv => ScaleSolid(
                kv.Value.Matrices.Stress(kv.Value.Map.Select(d => u[d]).ToArray(), solidThermal.GetValueOrDefault(kv.Key)), kv.Key)),
            SolidNodeForce = solidData.Count == 0 ? null : SolidNodeForces(solidData, solidThermal, options.SolidScale, u),
            SolidNodalResults = solidData.ToDictionary(kv => kv.Key, kv => kv.Value.Matrices
                .StressAtNodes(kv.Value.Map.Select(d => u[d]).ToArray(), solidThermal.GetValueOrDefault(kv.Key))
                .Select(st => ScaleSolid(st, kv.Key)).ToArray()),
            ShellNodeForces = shellNodeForces,
            ShellNodalResults = shellNodal,
        };
    }

    /// <summary>
    /// Força nodal de cada sólido, sob demanda. Fica fora de <see cref="RunOnce"/> porque a função capturada lá segura todas
    /// as variáveis do cálculo (matrizes, rigidez de cada casca) enquanto o resultado existir: 110 MB por combinação num
    /// prédio de 8 pavimentos.
    /// </summary>
    private static Func<int, double[]> SolidNodeForces(
        Dictionary<int, (SolidMatrices Matrices, int[] Map)> solidData, Dictionary<int, double> solidThermal, IReadOnlyDictionary<int, double>? scale, double[] u) =>
        id =>
        {
            var (matrices, map) = solidData[id];
            var ke = matrices.Stiffness();
            var factor = scale is not null && scale.TryGetValue(id, out var sc) ? sc : 1.0;
            var force = new double[map.Length];
            for (var i = 0; i < map.Length; i++)
            {
                for (var j = 0; j < map.Length; j++)
                {
                    force[i] += factor * ke[i, j] * u[map[j]];
                }
            }

            // Deformação imposta (temperatura, retração): a força nodal do elemento é K·(u − u_livre).
            if (solidThermal.TryGetValue(id, out var imposedStrain) && imposedStrain != 0)
            {
                var thermal = matrices.ThermalLoad(imposedStrain);
                for (var i = 0; i < map.Length; i++)
                {
                    force[i] -= factor * thermal[i];
                }
            }

            return force;
        };

    /// <summary>
    /// Monta a transformação dos diafragmas rígidos. Devolve nulo quando não há diafragma; nesse caso as incógnitas
    /// independentes são os próprios graus de liberdade livres.
    /// </summary>
    private static List<(int Q, double Coefficient)>[]? BuildTransform(
        StructuralModel model, IReadOnlyDictionary<int, int> index, int[] free, int[] position, out int[] independent,
        out Dictionary<int, (int Dof, double Coefficient)[]>? dependents)
    {
        dependents = null;
        if (!model.HasConstraints)
        {
            independent = free;
            return null;
        }

        var slaves = Dependents(model, index);
        dependents = slaves;
        independent = free.Where(d => !slaves.ContainsKey(d)).ToArray();
        var q = new Dictionary<int, int>();
        for (var i = 0; i < independent.Length; i++)
        {
            q[independent[i]] = i;
        }

        var transform = new List<(int, double)>[free.Length];
        for (var i = 0; i < free.Length; i++)
        {
            transform[i] = new List<(int, double)>();
            if (slaves.TryGetValue(free[i], out var terms))
            {
                foreach (var (dof, coefficient) in terms)
                {
                    // Mestre impedido (apoio ou modelo plano): parcela nula.
                    if (coefficient != 0 && q.TryGetValue(dof, out var column))
                    {
                        transform[i].Add((column, coefficient));
                    }
                }
            }
            else
            {
                transform[i].Add((q[free[i]], 1.0));
            }
        }

        return transform;
    }

    /// <summary>Para cada grau de liberdade dependente (diafragma, corpo rígido, igualdade): (grau do mestre, coeficiente).</summary>
    internal static Dictionary<int, (int Dof, double Coefficient)[]> Dependents(StructuralModel model, IReadOnlyDictionary<int, int> index)
    {
        var slaves = new Dictionary<int, (int Dof, double Coefficient)[]>();
        foreach (var d in model.Diaphragms)
        {
            var master = d.Nodes[0];
            var m = DofPerNode * index[master.Id];
            foreach (var n in d.Nodes.Skip(1))
            {
                var a = DofPerNode * index[n.Id];
                slaves[a] = new[] { (m, 1.0), (m + 5, -(n.Y - master.Y)) };
                slaves[a + 1] = new[] { (m + 1, 1.0), (m + 5, n.X - master.X) };
                slaves[a + 5] = new[] { (m + 5, 1.0) };
            }
        }

        // Corpo rígido: u = u_m + θ_m × r e θ = θ_m, com r do mestre ao nó.
        foreach (var body in model.RigidBodies)
        {
            var master = body.Nodes[0];
            var m = DofPerNode * index[master.Id];
            foreach (var n in body.Nodes.Skip(1))
            {
                var a = DofPerNode * index[n.Id];
                double rx = n.X - master.X, ry = n.Y - master.Y, rz = n.Z - master.Z;
                slaves[a] = new[] { (m, 1.0), (m + 4, rz), (m + 5, -ry) };
                slaves[a + 1] = new[] { (m + 1, 1.0), (m + 5, rx), (m + 3, -rz) };
                slaves[a + 2] = new[] { (m + 2, 1.0), (m + 3, ry), (m + 4, -rx) };
                slaves[a + 3] = new[] { (m + 3, 1.0) };
                slaves[a + 4] = new[] { (m + 4, 1.0) };
                slaves[a + 5] = new[] { (m + 5, 1.0) };
            }
        }

        foreach (var equal in model.EqualConstraints)
        {
            var m = DofPerNode * index[equal.Nodes[0].Id];
            foreach (var n in equal.Nodes.Skip(1))
            {
                var a = DofPerNode * index[n.Id];
                for (var c = 0; c < DofPerNode; c++)
                {
                    if (equal.Dofs[c])
                    {
                        slaves[a + c] = new[] { (m + c, 1.0) };
                    }
                }
            }
        }

        return slaves;
    }

    /// <summary>T·q.</summary>
    private static double[] Apply(List<(int Q, double Coefficient)>[] transform, double[] q)
    {
        var result = new double[transform.Length];
        for (var i = 0; i < transform.Length; i++)
        {
            foreach (var (column, coefficient) in transform[i])
            {
                result[i] += coefficient * q[column];
            }
        }

        return result;
    }

    /// <summary>Tᵀ·v.</summary>
    private static double[] TransposeApply(List<(int Q, double Coefficient)>[] transform, double[] v, int nq)
    {
        var result = new double[nq];
        for (var i = 0; i < transform.Length; i++)
        {
            foreach (var (column, coefficient) in transform[i])
            {
                result[column] += coefficient * v[i];
            }
        }

        return result;
    }

    /// <summary>Tᵀ·A·T.</summary>
    private static SparseMatrix Congruence(List<(int Q, double Coefficient)>[] transform, SparseMatrix a, int nq)
    {
        var result = new SparseMatrix(nq);
        for (var i = 0; i < a.Size; i++)
        {
            foreach (var (j, value) in a.Row(i))
            {
                foreach (var (row, ci) in transform[i])
                {
                    foreach (var (column, cj) in transform[j])
                    {
                        result.Add(row, column, ci * value * cj);
                    }
                }
            }
        }

        return result;
    }

    /// <summary>
    /// Razão entre as normas das partes antissimétrica e simétrica da rigidez de carga montada, só nos graus de
    /// liberdade livres (nos apoios as parcelas de borda não contam). Zero sem pressão seguidora.
    /// </summary>
    private static double Asymmetry(Dictionary<(int, int), double> symmetric, Dictionary<(int, int), double> skew, int[] position)
    {
        static double Norm(Dictionary<(int, int), double> m, int[] position) =>
            Math.Sqrt(m.Where(kv => position[kv.Key.Item1] >= 0 && position[kv.Key.Item2] >= 0).Sum(kv => kv.Value * kv.Value));

        var s = Norm(symmetric, position);
        return s == 0 ? 0 : Norm(skew, position) / s;
    }

    private static SparseMatrix Skew(Dictionary<(int, int), double> skew, int size, int[] free, int[] position, List<(int Q, double Coefficient)>[]? transform, int independent)
    {
        var full = new SparseMatrix(size);
        foreach (var ((i, j), value) in skew)
        {
            full[i, j] += value;
        }

        var reduced = Reduce(full, free, position);
        return transform is null ? reduced : Congruence(transform, reduced, independent);
    }

    /// <summary>
    /// Tira de <paramref name="m"/> (massa ou rigidez geométrica) as direções travadas: M' = P·M·P, com P = I − v·vᵀ
    /// em cada direção v. Como no momento ignorado da estática, a direção travada não tem rigidez própria; a inércia
    /// ou a rigidez geométrica nela dariam um modo espúrio com a rigidez fictícia da trava. Devolve verdadeiro se
    /// alguma parcela não nula foi retirada.
    /// </summary>
    private static bool ProjectOutLocks(SparseMatrix m, List<(int[] Dofs, double[] Direction, double Stiffness)> locks)
    {
        var removed = false;
        foreach (var (dofs, v, _) in locks)
        {
            // w = M·v (só as linhas acopladas aos graus da direção; M é simétrica) e s = vᵀ·M·v.
            var w = new Dictionary<int, double>();
            for (var i = 0; i < dofs.Length; i++)
            {
                foreach (var (row, value) in m.Row(dofs[i]))
                {
                    w[row] = w.GetValueOrDefault(row) + value * v[i];
                }
            }

            var s = 0.0;
            for (var i = 0; i < dofs.Length; i++)
            {
                s += v[i] * w.GetValueOrDefault(dofs[i]);
            }

            if (w.Values.All(x => x == 0))
            {
                continue;
            }

            removed = true;
            for (var i = 0; i < dofs.Length; i++)
            {
                foreach (var (row, value) in w)
                {
                    m[row, dofs[i]] -= value * v[i];
                    m[dofs[i], row] -= value * v[i];
                }
            }

            for (var i = 0; i < dofs.Length; i++)
            {
                for (var j = 0; j < dofs.Length; j++)
                {
                    m[dofs[i], dofs[j]] += s * v[i] * v[j];
                }
            }
        }

        return removed;
    }

    private static SparseMatrix Reduce(SparseMatrix full, int[] free, int[] position)
    {
        var reduced = new SparseMatrix(free.Length);
        for (var i = 0; i < free.Length; i++)
        {
            foreach (var (column, value) in full.Row(free[i]))
            {
                if (position[column] >= 0 && value != 0.0)
                {
                    reduced.Append(i, position[column], value);
                }
            }
        }

        return reduced;
    }

    private sealed record ElementData(
        double[,] KLocal,
        double[] FefLocal,
        double[,] B,
        int[] Map,
        double[,]? Recover,
        double[]? Recover0,
        FoundationElement? Foundation);

    /// <summary>
    /// Procura, em cada nó, direções de rotação sem nenhuma rigidez (nó ligado só a barras de treliça ou a
    /// extremidades rotuladas). Como a matriz de rigidez é positiva semidefinida, uma direção com rigidez nula
    /// no bloco de rotações do nó é um modo de corpo livre isolado de toda a estrutura: travá-la não altera
    /// nenhum outro resultado. A direção pode ser inclinada em relação aos eixos globais (barra rotulada que
    /// ainda transmite torção), por isso o bloco é diagonalizado.
    /// </summary>
    private static List<(int[] Dofs, double[] Direction, double Stiffness)> FindNullRotations(
        IReadOnlyList<Node> nodes,
        IReadOnlyDictionary<int, int> index,
        SparseMatrix k,
        double[] springs,
        bool[] restrained)
    {
        var nDof = k.Size;
        // Escala: maior rigidez à rotação dos graus de liberdade livres. Os fixos ficam de fora: no modelo plano as
        // rotações fora do plano usam a inércia fictícia de 1 m⁴ das seções planas e, somadas aqui, travavam
        // rotações verdadeiras de barras pequenas (pata de 27,5 mm do teste 01-0014 da GRAITEC).
        var scale = 0.0;
        for (var d = 0; d < nDof; d++)
        {
            if (d % DofPerNode >= 3 && !restrained[d])
            {
                scale = Math.Max(scale, k[d, d] + springs[d]);
            }
        }

        // Estrutura sem nenhuma rigidez à rotação (treliça pura): qualquer valor positivo serve.
        var lockStiffness = scale > 0 ? scale : 1.0;
        var tolerance = 1e-10 * scale;

        var result = new List<(int[], double[], double)>();
        foreach (var n in nodes)
        {
            var a = DofPerNode * index[n.Id];
            var dofs = Enumerable.Range(a + 3, 3).Where(d => !restrained[d]).ToArray();
            if (dofs.Length == 0)
            {
                continue;
            }

            var block = new double[dofs.Length, dofs.Length];
            for (var i = 0; i < dofs.Length; i++)
            {
                for (var j = 0; j < dofs.Length; j++)
                {
                    block[i, j] = k[dofs[i], dofs[j]];
                }

                block[i, i] += springs[dofs[i]];
            }

            var (values, vectors) = SymmetricEigen.Decompose(block);
            for (var e = 0; e < values.Length; e++)
            {
                if (values[e] > tolerance)
                {
                    continue;
                }

                var v = new double[dofs.Length];
                for (var i = 0; i < dofs.Length; i++)
                {
                    v[i] = vectors[i, e];
                }

                result.Add((dofs, v, lockStiffness));
            }
        }

        return result;
    }

    // Barra de poucos milímetros: a rigidez dela (1/L³) come os algarismos das vizinhas, e a fatoração acusa um mecanismo que não há.
    private static string? ShortBar(StructuralModel model) =>
        model.Members.Count > 0 && model.Members.MinBy(m => m.Length) is { Length: < 0.005 } m && m.Length < 1e-3 * model.Members.Max(x => x.Length)
            ? string.Create(System.Globalization.CultureInfo.GetCultureInfo("pt-BR"),
                $"A barra {m.Id} (nós {m.Start.Id} e {m.End.Id}) tem só {m.Length * 1000:0.###} mm, e uma barra tão curta estraga a precisão do cálculo: junte os dois nós ou apague a barra.")
            : null;

    /// <summary>Num modelo plano, nenhuma carga pode ter componente fora do plano XZ.</summary>
    private static void EnsureLoadsInPlane(double[] f, IReadOnlyList<Node> nodes)
    {
        var scale = Math.Max(1.0, f.Max(Math.Abs));
        for (var n = 0; n < nodes.Count; n++)
        {
            foreach (var c in OutOfPlaneDofs)
            {
                if (Math.Abs(f[DofPerNode * n + c]) > 1e-9 * scale)
                {
                    throw new InvalidModelException(new[]
                    {
                        new ModelIssue(IssueSeverity.Error, "CARGA_FORA_DO_PLANO",
                            $"Há carga com componente fora do plano XZ ({DofNames[c]} no nó {nodes[n].Id}) num modelo plano. Use o modelo espacial.")
                        {
                            Diagnostic = Diagnostic.Create(
                                "CARGA_FORA_DO_PLANO",
                                $"Há carga com componente fora do plano XZ ({DofNames[c]} no nó {nodes[n].Id}) num modelo plano. Use o modelo espacial.",
                                EntityRef.Node(nodes[n].Id),
                                ("grau", DofNames[c])),
                        },
                    });
                }
            }
        }
    }

    /// <summary>Passa os graus de liberdade de um nó para os eixos do apoio: K' = Q·K·Qᵀ e F' = Q·F.</summary>
    private static void RotateNode(SparseMatrix k, double[] f, int a, double[,] axes)
    {
        var tmp = new double[3];
        for (var block = 0; block < 2; block++)
        {
            var o = a + 3 * block;

            // Só as colunas com coeficientes nessas três linhas (a matriz é simétrica: são as mesmas linhas).
            var columns = k.Row(o).Concat(k.Row(o + 1)).Concat(k.Row(o + 2)).Select(c => c.Key).Distinct().ToList();
            foreach (var j in columns)
            {
                for (var i = 0; i < 3; i++)
                {
                    tmp[i] = axes[i, 0] * k[o, j] + axes[i, 1] * k[o + 1, j] + axes[i, 2] * k[o + 2, j];
                }

                k[o, j] = tmp[0];
                k[o + 1, j] = tmp[1];
                k[o + 2, j] = tmp[2];
            }

            foreach (var j in columns.Concat(new[] { o, o + 1, o + 2 }).Distinct().ToList())
            {
                for (var i = 0; i < 3; i++)
                {
                    tmp[i] = axes[i, 0] * k[j, o] + axes[i, 1] * k[j, o + 1] + axes[i, 2] * k[j, o + 2];
                }

                k[j, o] = tmp[0];
                k[j, o + 1] = tmp[1];
                k[j, o + 2] = tmp[2];
            }

            for (var i = 0; i < 3; i++)
            {
                tmp[i] = axes[i, 0] * f[o] + axes[i, 1] * f[o + 1] + axes[i, 2] * f[o + 2];
            }

            f[o] = tmp[0];
            f[o + 1] = tmp[1];
            f[o + 2] = tmp[2];
        }
    }

    /// <summary>
    /// Soma a <paramref name="k"/> a rigidez de empenamento (<see cref="MemberMatrices.WarpingStiffness"/>) de cada trecho de barras
    /// de pórtico seguidas, alinhadas e de mesma seção com Cw. A barra com <see cref="Member.WarpingRestraint"/> já tem o
    /// empenamento no fator de G·J e fica fora.
    /// </summary>
    private static void AddWarping(StructuralModel model, IReadOnlySet<int> off, Dictionary<int, int> index, SparseMatrix k)
    {
        bool Continuous(EndConnection c) => double.IsPositiveInfinity(c.Mx);
        var candidates = model.Members.Where(m => m.Behavior != MemberBehavior.Truss && !off.Contains(m.Id) && m.IsPrismatic
            && m.Section.WarpingConstant > 0 && m.WarpingRestraint == WarpingRestraint.None && MemberCache.Of(m).Stiffness.GJ > 0).ToList();
        var next = new Dictionary<Member, Member>();
        var followers = new HashSet<Member>();
        var starting = candidates.ToLookup(m => m.Start.Id);
        foreach (var m in candidates.Where(m => Continuous(m.ConnectionAtEnd)))
        {
            var axes = m.LocalAxes();
            var follower = starting[m.End.Id].FirstOrDefault(o => !followers.Contains(o) && Continuous(o.ConnectionAtStart) && o.Section == m.Section
                && o.LocalAxes() is var other && Enumerable.Range(0, 9).All(i => Math.Abs(other[i / 3, i % 3] - axes[i / 3, i % 3]) < 1e-6));
            if (follower is not null)
            {
                next[m] = follower;
                followers.Add(follower);
            }
        }

        foreach (var first in candidates.Where(m => !followers.Contains(m)))
        {
            var chain = new List<Member>();
            for (var m = first; m is not null; m = next.GetValueOrDefault(m))
            {
                chain.Add(m);
            }

            // Uma barra só, com as pontas livres para empenar, não ganha nada: φ′ se ajusta e sobra G·J/L.
            if (chain.Count == 1)
            {
                continue;
            }

            var added = MemberMatrices.WarpingStiffness(chain.Select(m =>
                (m.Length, MemberCache.Of(m).Stiffness.GJ, m.Material.ElasticModulus * m.Section.WarpingConstant * (m.Modifiers?.Torsion ?? 1))).ToList());
            var nodes = chain.Select(m => m.Start.Id).Append(chain[^1].End.Id).Select(id => DofPerNode * index[id] + 3).ToArray();
            var axis = first.LocalAxes();
            for (var a = 0; a < nodes.Length; a++)
            {
                for (var b = 0; b < nodes.Length; b++)
                {
                    for (var i = 0; i < 9; i++)
                    {
                        if (added[a, b] * axis[0, i / 3] * axis[0, i % 3] is var value && value != 0)
                        {
                            k.Add(nodes[a] + i / 3, nodes[b] + i % 3, value);
                        }
                    }
                }
            }
        }
    }

    /// <summary>Leva seis componentes (três de translação, três de rotação) dos eixos do apoio aos globais.</summary>
    private static double[] ToGlobalAxes(double[,] axes, double[] v)
    {
        var g = new double[6];
        for (var block = 0; block < 2; block++)
        {
            for (var i = 0; i < 3; i++)
            {
                g[3 * block + i] =
                    axes[0, i] * v[3 * block] + axes[1, i] * v[3 * block + 1] + axes[2, i] * v[3 * block + 2];
            }
        }

        return g;
    }

    /// <summary>
    /// Monta o resultado de um caso de carga a partir de deslocamentos, reações e esforços de extremidade calculados
    /// por outro motor (ver <see cref="AnalysisResult.FromEngine"/>). As cargas das barras e a resultante aplicada
    /// saem do próprio caso, como na análise do Reação.
    /// </summary>
    internal static AnalysisResult FromEngine(
        StructuralModel model,
        LoadCase loadCase,
        IReadOnlyDictionary<int, NodeDisplacement> displacements,
        IReadOnlyDictionary<int, SupportReaction> reactions,
        IReadOnlyDictionary<int, MemberEndForces> endForces,
        IReadOnlyList<Diagnostic> diagnostics)
    {
        if (model.Shells.Count > 0 || model.Solids.Count > 0)
        {
            throw new NotSupportedException("O resultado de outro motor só é aceito em modelos de barras (sem cascas nem sólidos).");
        }

        if (model.Members.FirstOrDefault(m => m.Foundation is { IsActive: true }) is { } founded)
        {
            throw new NotSupportedException(
                $"A barra {founded.Id} tem base elástica: o diagrama ao longo dela depende da reação da base, que o outro motor não informa.");
        }

        foreach (var node in model.Nodes)
        {
            if (!displacements.ContainsKey(node.Id))
            {
                throw new ArgumentException($"Falta o deslocamento do nó {node.Id}.", nameof(displacements));
            }
        }

        foreach (var member in model.Members)
        {
            if (!endForces.ContainsKey(member.Id))
            {
                throw new ArgumentException($"Faltam os esforços de extremidade da barra {member.Id}.", nameof(endForces));
            }
        }

        var applied = AppliedResultant(model, loadCase, new double[3]);
        var reactionAcc = new ResultantAccumulator();
        foreach (var r in reactions.Values)
        {
            var n = model.GetNode(r.NodeId);
            reactionAcc.AddForce(new Vector3(n.X, n.Y, n.Z), new[] { r.Fx, r.Fy, r.Fz });
            reactionAcc.AddMoment(new[] { r.Mx, r.My, r.Mz });
        }

        // Tirante (ou escora) que o outro motor desligou chega com as doze forças nulas: sem a carga dele no resultado, como
        // na análise do Reação, senão o diagrama mostra o momento do peso próprio de uma barra que não trabalha.
        var loads = BuildLocalLoads(model, loadCase);
        foreach (var member in model.Members)
        {
            if (member.AxialLimit != AxialLimit.None && endForces[member.Id] is var e
                && new[] { e.FxI, e.FyI, e.FzI, e.MxI, e.MyI, e.MzI, e.FxJ, e.FyJ, e.FzJ, e.MxJ, e.MyJ, e.MzJ }.All(v => v == 0))
            {
                loads.Remove(member.Id);
            }
        }

        return new AnalysisResult(
            loadCase.Name,
            displacements,
            reactions,
            endForces,
            loads,
            new Dictionary<int, Resultant>(),
            model,
            new EquilibriumCheck(
                applied.ToResultant(),
                reactionAcc.ToResultant(),
                applied.ForceScale + reactionAcc.ForceScale,
                applied.MomentScale + reactionAcc.MomentScale),
            diagnostics);
    }

    internal static Dictionary<int, LocalLoadSet> BuildLocalLoads(StructuralModel model, LoadCase loadCase)
    {
        var result = new Dictionary<int, LocalLoadSet>();
        LocalLoadSet For(Member m)
        {
            if (!result.TryGetValue(m.Id, out var l))
            {
                l = new LocalLoadSet();
                result[m.Id] = l;
            }

            return l;
        }

        foreach (var ul in loadCase.UniformLoads)
        {
            var axes = MemberCache.Of(ul.Member).Axes;
            var q = ToLocal(axes, GlobalPerUnitLength(axes, ul.Direction, ul.Value, ul.Projected));
            For(ul.Member).AddDistributed(0, ul.Member.Length, q, q, isMoment: false);
        }

        foreach (var dl in loadCase.DistributedLoads)
        {
            var axes = MemberCache.Of(dl.Member).Axes;
            var q1 = ToLocal(axes, GlobalPerUnitLength(axes, dl.Direction, dl.StartValue, dl.Projected));
            var q2 = ToLocal(axes, GlobalPerUnitLength(axes, dl.Direction, dl.EndValue, dl.Projected));
            For(dl.Member).AddDistributed(dl.StartPosition, dl.EndPosition ?? dl.Member.Length, q1, q2, isMoment: false);
        }

        foreach (var dm in loadCase.DistributedMoments)
        {
            var axes = MemberCache.Of(dm.Member).Axes;
            var m1 = ToLocal(axes, GlobalVector(axes, dm.Direction, dm.StartValue));
            var m2 = ToLocal(axes, GlobalVector(axes, dm.Direction, dm.EndValue));
            For(dm.Member).AddDistributed(dm.StartPosition, dm.EndPosition ?? dm.Member.Length, m1, m2, isMoment: true);
        }

        if (loadCase.IncludeSelfWeight)
        {
            foreach (var m in model.Members.Where(m => m.Material.UnitWeight > 0))
            {
                var axes = MemberCache.Of(m).Axes;
                // Peso linear entre as seções dadas (uma só carga na barra sem seções intermediárias).
                var profile = m.SectionProfile();
                for (var i = 0; i + 1 < profile.Count; i++)
                {
                    var q1 = ToLocal(axes, new[] { 0.0, 0.0, -loadCase.SelfWeightFactor * m.Material.UnitWeight * profile[i].Section.Area });
                    var q2 = ToLocal(axes, new[] { 0.0, 0.0, -loadCase.SelfWeightFactor * m.Material.UnitWeight * profile[i + 1].Section.Area });
                    For(m).AddDistributed(profile[i].Position, profile[i + 1].Position, q1, q2, isMoment: false);
                }
            }
        }

        foreach (var tl in loadCase.TemperatureLoads)
        {
            var alpha = tl.Member.Material.ThermalExpansion;
            var l = For(tl.Member);
            l.Elongation += alpha * (tl.Uniform + (tl.UniformAtEnd ?? tl.Uniform)) / 2 * tl.Member.Length;
            l.FreeStrainVariation += alpha * ((tl.UniformAtEnd ?? tl.Uniform) - tl.Uniform);
            l.FreeCurvatureXY -= alpha * tl.GradientY;
            l.FreeCurvatureXZ -= alpha * tl.GradientZ;
        }

        foreach (var el in loadCase.Elongations)
        {
            For(el.Member).Elongation += el.Value;
        }

        foreach (var pl in loadCase.PointLoads)
        {
            var axes = MemberCache.Of(pl.Member).Axes;
            For(pl.Member).AddPoint(pl.Position, ToLocal(axes, GlobalVector(axes, pl.Direction, pl.Value)), isMoment: false);
        }

        foreach (var pm in loadCase.PointMoments)
        {
            var axes = MemberCache.Of(pm.Member).Axes;
            For(pm.Member).AddPoint(pm.Position, ToLocal(axes, GlobalVector(axes, pm.Direction, pm.Value)), isMoment: true);
        }

        foreach (var loads in result.Values)
        {
            loads.Trim();
        }

        return result;
    }

    /// <summary>
    /// Resultante das cargas aplicadas, calculada direto das definições das cargas (não usa as matrizes das barras),
    /// para que a conferência de equilíbrio seja independente do solver.
    /// </summary>
    private static ResultantAccumulator AppliedResultant(StructuralModel model, LoadCase loadCase, double[] ignoredMoment)
    {
        var acc = new ResultantAccumulator();

        foreach (var nl in loadCase.NodalLoads)
        {
            acc.AddForce(new Vector3(nl.Node.X, nl.Node.Y, nl.Node.Z), new[] { nl.Fx, nl.Fy, nl.Fz });
            acc.AddMoment(new[] { nl.Mx, nl.My, nl.Mz });
        }

        // Momentos aplicados em rotações travadas automaticamente não entram na estrutura.
        acc.AddMoment(new[] { -ignoredMoment[0], -ignoredMoment[1], -ignoredMoment[2] });

        // Trecho com variação linear: parcela uniforme (g1) no meio do trecho mais parcela triangular (g2 − g1) a 2/3.
        void AddLinear(Member m, double[,] axes, double a, double b, double[] g1, double[] g2)
        {
            var len = b - a;
            acc.AddForce(PointAt(m, axes, a + len / 2), new[] { g1[0] * len, g1[1] * len, g1[2] * len });
            acc.AddForce(PointAt(m, axes, a + 2 * len / 3),
                new[] { (g2[0] - g1[0]) * len / 2, (g2[1] - g1[1]) * len / 2, (g2[2] - g1[2]) * len / 2 });
        }

        foreach (var ul in loadCase.UniformLoads)
        {
            var axes = MemberCache.Of(ul.Member).Axes;
            var g = GlobalPerUnitLength(axes, ul.Direction, ul.Value, ul.Projected);
            AddLinear(ul.Member, axes, 0, ul.Member.Length, g, g);
        }

        foreach (var dl in loadCase.DistributedLoads)
        {
            var axes = MemberCache.Of(dl.Member).Axes;
            AddLinear(dl.Member, axes, dl.StartPosition, dl.EndPosition ?? dl.Member.Length,
                GlobalPerUnitLength(axes, dl.Direction, dl.StartValue, dl.Projected),
                GlobalPerUnitLength(axes, dl.Direction, dl.EndValue, dl.Projected));
        }

        foreach (var dm in loadCase.DistributedMoments)
        {
            var axes = MemberCache.Of(dm.Member).Axes;
            var len = (dm.EndPosition ?? dm.Member.Length) - dm.StartPosition;
            acc.AddMoment(GlobalVector(axes, dm.Direction, (dm.StartValue + dm.EndValue) / 2 * len));
        }

        if (loadCase.IncludeSelfWeight)
        {
            foreach (var m in model.Members.Where(m => m.Material.UnitWeight > 0))
            {
                var profile = m.SectionProfile();
                for (var i = 0; i + 1 < profile.Count; i++)
                {
                    var w1 = new[] { 0.0, 0.0, -loadCase.SelfWeightFactor * m.Material.UnitWeight * profile[i].Section.Area };
                    var w2 = new[] { 0.0, 0.0, -loadCase.SelfWeightFactor * m.Material.UnitWeight * profile[i + 1].Section.Area };
                    AddLinear(m, MemberCache.Of(m).Axes, profile[i].Position, profile[i + 1].Position, w1, w2);
                }
            }
        }

        foreach (var pl in loadCase.PointLoads)
        {
            var axes = MemberCache.Of(pl.Member).Axes;
            acc.AddForce(PointAt(pl.Member, axes, pl.Position), GlobalVector(axes, pl.Direction, pl.Value));
        }

        foreach (var pm in loadCase.PointMoments)
        {
            acc.AddMoment(GlobalVector(MemberCache.Of(pm.Member).Axes, pm.Direction, pm.Value));
        }

        return acc;
    }

    private static Vector3 PointAt(Member m, double[,] axes, double x)
    {
        var s = m.StartPoint;
        return new Vector3(s.X + axes[0, 0] * x, s.Y + axes[0, 1] * x, s.Z + axes[0, 2] * x);
    }

    private static double[] GlobalVector(double[,] axes, LoadDirection direction, double value) => direction switch
    {
        LoadDirection.LocalX => new[] { axes[0, 0] * value, axes[0, 1] * value, axes[0, 2] * value },
        LoadDirection.LocalY => new[] { axes[1, 0] * value, axes[1, 1] * value, axes[1, 2] * value },
        LoadDirection.LocalZ => new[] { axes[2, 0] * value, axes[2, 1] * value, axes[2, 2] * value },
        LoadDirection.GlobalX => new[] { value, 0.0, 0.0 },
        LoadDirection.GlobalY => new[] { 0.0, value, 0.0 },
        LoadDirection.GlobalZ => new[] { 0.0, 0.0, value },
        _ => throw new ArgumentOutOfRangeException(nameof(direction)),
    };

    private static double[] GlobalPerUnitLength(double[,] axes, LoadDirection direction, double value, bool projected)
    {
        var g = GlobalVector(axes, direction, value);
        if (!projected)
        {
            return g;
        }

        // Comprimento projetado no plano perpendicular à carga: L·√(1 − c²), c = cosseno diretor da barra na direção da carga.
        var component = direction switch
        {
            LoadDirection.GlobalX => 0,
            LoadDirection.GlobalY => 1,
            LoadDirection.GlobalZ => 2,
            _ => -1,
        };
        if (component < 0)
        {
            return g;
        }

        var c = axes[0, component];
        var factor = Math.Sqrt(Math.Max(0.0, 1 - c * c));
        return new[] { g[0] * factor, g[1] * factor, g[2] * factor };
    }

    private static double[] FromLocal(double[,] axes, double x, double y, double z) => new[]
    {
        axes[0, 0] * x + axes[1, 0] * y + axes[2, 0] * z,
        axes[0, 1] * x + axes[1, 1] * y + axes[2, 1] * z,
        axes[0, 2] * x + axes[1, 2] * y + axes[2, 2] * z,
    };

    private static double[] ToLocal(double[,] axes, double[] g) => new[]
    {
        axes[0, 0] * g[0] + axes[0, 1] * g[1] + axes[0, 2] * g[2],
        axes[1, 0] * g[0] + axes[1, 1] * g[1] + axes[1, 2] * g[2],
        axes[2, 0] * g[0] + axes[2, 1] * g[1] + axes[2, 2] * g[2],
    };

    internal sealed class ResultantAccumulator
    {
        private readonly double[] _r = new double[6];

        /// <summary>Soma dos módulos das forças acumuladas.</summary>
        public double ForceScale { get; private set; }

        /// <summary>Soma dos módulos dos momentos acumulados (inclui o momento de cada força em torno da origem).</summary>
        public double MomentScale { get; private set; }

        public void AddForce(Vector3 at, double[] p)
        {
            var mx = at.Y * p[2] - at.Z * p[1];
            var my = at.Z * p[0] - at.X * p[2];
            var mz = at.X * p[1] - at.Y * p[0];
            ForceScale += Math.Sqrt(p[0] * p[0] + p[1] * p[1] + p[2] * p[2]);
            MomentScale += Math.Sqrt(mx * mx + my * my + mz * mz);
            _r[0] += p[0];
            _r[1] += p[1];
            _r[2] += p[2];
            _r[3] += at.Y * p[2] - at.Z * p[1];
            _r[4] += at.Z * p[0] - at.X * p[2];
            _r[5] += at.X * p[1] - at.Y * p[0];
        }

        public void AddMoment(double[] m)
        {
            MomentScale += Math.Sqrt(m[0] * m[0] + m[1] * m[1] + m[2] * m[2]);
            _r[3] += m[0];
            _r[4] += m[1];
            _r[5] += m[2];
        }

        public Resultant ToResultant() => new(_r[0], _r[1], _r[2], _r[3], _r[4], _r[5]);
    }
}

