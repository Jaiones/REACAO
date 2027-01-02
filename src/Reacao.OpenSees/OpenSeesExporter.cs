using System.Text.Json;
using Reacao.Core.Diagnostics;
using Reacao.Core.Model;
using Reacao.Core.Validation;
using Reacao.Solver;

namespace Reacao.OpenSees;

/// <summary>Linguagem do script gerado: Python (OpenSeesPy) ou Tcl (executável do OpenSees).</summary>
public enum ScriptLanguage
{
    Python,
    Tcl,
}

/// <summary>
/// Resultado da exportação: o script ou, quando algo do modelo não tem equivalente, a lista do que faltou (o modo
/// OpenSees fica bloqueado; nada é aproximado em silêncio — ADR 0017, item 3).
/// </summary>
/// <param name="Script">Script completo; nulo quando a exportação foi bloqueada.</param>
/// <param name="Blocking">O que impediu a exportação: um <c>OPENSEES_MODO_BLOQUEADO</c> e um <c>OPENSEES_SEM_EQUIVALENTE</c> por recurso.</param>
/// <param name="Notes">Avisos da exportação que não bloqueiam (rotações travadas, modelo plano exportado como espacial, apoio inclinado por penalidade).</param>
/// <param name="Analyses">As análises exportadas, na ordem dos resultados.</param>
public sealed record ExportResult(
    string? Script,
    IReadOnlyList<Diagnostic> Blocking,
    IReadOnlyList<Diagnostic> Notes,
    IReadOnlyList<EngineAnalysis> Analyses)
{
    /// <summary>Linguagem do script.</summary>
    public ScriptLanguage Language { get; init; }

    /// <summary>Verdadeiro quando o modelo inteiro e todas as análises pedidas têm equivalente.</summary>
    public bool Supported => Script is not null;
}

/// <summary>
/// Exportador: modelo do Reação → script do OpenSees (Python para o OpenSeesPy ou Tcl para o executável), pela
/// tabela de correspondência de <c>docs/opensees/correspondencia.md</c>. O script é determinístico (mesmo modelo,
/// mesmo texto), não depende de nada além do OpenSees e grava os resultados num arquivo JSON, já indexados pelos
/// números do Reação. Os dois scripts têm os mesmos comandos do OpenSees, na mesma ordem.
/// <para>
/// O modelo vai sempre como espacial (<c>-ndm 3 -ndf 6</c>; nós só de sólidos com <c>-ndf 3</c>), com os eixos
/// globais e os eixos locais das barras iguais aos do Reação: o vetor do plano x–z da transformação geométrica é o z
/// local da barra. O modelo plano é o caso particular com Uy, Rx e Rz impedidos em todos os nós, como no próprio Reação.
/// </para>
/// </summary>
public static partial class OpenSeesExporter
{
    /// <summary>Versão do formato do script e do arquivo de resultados (2: flambagem, cascas, sólidos e Tcl).</summary>
    public const int FormatVersion = 2;

    /// <summary>
    /// Fator da rigidez de penalidade do apoio inclinado sobre a maior rigidez de referência do modelo: o desvio em
    /// relação ao apoio exato é da ordem do inverso.
    /// </summary>
    public const double PenaltyFactor = 1e10;

    /// <summary>
    /// Fator da penalidade dos graus rígidos da ligação de ponta por zeroLength. Menor que o do apoio inclinado: com
    /// 10¹⁰ o autovalor do OpenSees perde algarismos (períodos 10⁻⁴ diferentes). O erro da estática cai e o da modal
    /// sobe com o fator; com 10⁶ os dois ficam abaixo de 2·10⁻⁸ (EndConnectionsBridgeTests).
    /// </summary>
    public const double LinkPenaltyFactor = 1e6;

    private static readonly string[] DofNames = { "Ux", "Uy", "Uz", "Rx", "Ry", "Rz" };

    private static readonly string[] LocalDofNames = { "N", "Vy", "Vz", "T", "My", "Mz" };

    /// <summary>Mantém os acentos no texto e escapa só aspas, barra invertida e caracteres de controle.</summary>
    private static readonly JsonSerializerOptions TextOptions = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>Exporta o modelo e as análises pedidas.</summary>
    public static ExportResult Export(StructuralModel model, IReadOnlyList<EngineAnalysis> analyses, ScriptLanguage language = ScriptLanguage.Python)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(analyses);
        var errors = model.Validate().Where(i => i.Severity == IssueSeverity.Error).ToArray();
        if (errors.Length > 0)
        {
            return new ExportResult(null, errors.Select(e => e.Diagnostic).ToArray(), Array.Empty<Diagnostic>(), analyses) { Language = language };
        }

        var export = new Exportation(model, analyses);
        export.Plan();
        if (export.Blocked.Count > 0)
        {
            var blocking = export.Blocked
                .Prepend(BridgeDiagnostics.Create(BridgeDiagnostics.ModeBlocked, ("quantidade", export.Blocked.Count)))
                .ToArray();
            return new ExportResult(null, blocking, Array.Empty<Diagnostic>(), analyses) { Language = language };
        }

        return new ExportResult(export.Write(language), Array.Empty<Diagnostic>(), export.Notes, analyses) { Language = language };
    }

    private enum ElementKind
    {
        Truss,
        Elastic,
        Timoshenko,
        ForceBased,
    }

    private sealed record MemberPlan(Member Member, int Tag, ElementKind Kind)
    {
        public int ReleaseY { get; init; }
        public int ReleaseZ { get; init; }

        /// <summary>Molas de flexão das pontas (My início, Mz início, My fim, Mz fim); nulo = contínua.</summary>
        public double?[] Springs { get; init; } = new double?[4];
        public double A { get; init; }
        public double Iy { get; init; }
        public double Iz { get; init; }
        public double J { get; init; }
        public double G { get; init; }
        public double Asy { get; init; }
        public double Asz { get; init; }

        /// <summary>Massa por comprimento (ρ·A, sem os fatores de rigidez).</summary>
        public double MassPerLength { get; init; }

        /// <summary>Barra de um só sentido (só treliça): material elástico com módulo nulo no sentido proibido.</summary>
        public AxialLimit AxialLimit { get; init; }

        /// <summary>
        /// Rótula feita com nó duplicado: a barra liga ao nó auxiliar, preso ao nó do modelo por <c>equalDOF</c> em
        /// todos os graus menos as rotações liberadas. Nulo = ponta ligada ao nó do modelo.
        /// </summary>
        public (int Tag, int[] Dofs)? DetachedStart { get; init; }

        public (int Tag, int[] Dofs)? DetachedEnd { get; init; }

        /// <summary>
        /// Ligação geral da ponta (liberação ou mola de força normal, cortante ou torção, ou rótula com mola): o nó
        /// duplicado recebe, além do <c>equalDOF</c> dos ternos todos rígidos, um <c>zeroLength</c> nos eixos locais da
        /// barra com a rigidez de cada grau (∞ = penalidade, 0 = livre). Nulo = sem ligação geral.
        /// </summary>
        public (int Element, double[] Stiffness)? LinkStart { get; init; }

        public (int Element, double[] Stiffness)? LinkEnd { get; init; }

        /// <summary>
        /// Barra de seção variável: cadeia de elementos formulados em forças (o OpenSeesPy aceita até 10 pontos de
        /// integração por elemento), cada um com os pontos de integração do Reação no seu trecho (posição e peso
        /// absolutos, rigidezes [EA, EIy, EIz, GJ, GAy, GAz]). O primeiro elemento tem o número da barra. Nulo = prismática.
        /// </summary>
        public IReadOnlyList<(int Element, double X0, double X1, (double X, double W, double[] R)[] Points)>? Chain { get; init; }

        /// <summary>Nós internos da cadeia (um entre cada dois elementos).</summary>
        public int[] ChainNodes { get; init; } = Array.Empty<int>();

        /// <summary>
        /// Trecho rígido com massa consistente ou na ElasticTimoshenkoBeam: nó no fim do trecho, preso ao nó do modelo por
        /// <c>rigidLink</c> (nenhuma das duas acompanha o <c>-jntOffset</c>). Nulo = sem nó (trecho na transformação ou sem trecho).
        /// </summary>
        public int? OffsetStart { get; init; }

        public int? OffsetEnd { get; init; }

        /// <summary>
        /// Elemento auxiliar em paralelo que leva a diferença da inércia de torção na massa consistente: o OpenSees usa
        /// ρ·A·J/A, o Reação ρ·(Iy + Iz). Rigidez e massa de translação 10⁻¹² das da barra. Nulo = sem elemento.
        /// </summary>
        public (int Tag, double E, double G, double J, double I, double Mass)? TorsionMass { get; init; }

        /// <summary>
        /// Barra sobre base elástica: <see cref="FoundationSegments"/> elementos iguais (o primeiro com o número da barra),
        /// os nós entre eles e, em cada um dos N + 1 nós, uma mola <c>zeroLength</c> nos eixos locais ligada a um nó de
        /// terreno, com a rigidez da base concentrada (k·h/2 de cada trecho vizinho). Nulo = sem base.
        /// </summary>
        public (int[] Elements, int[] Nodes, int[] Grounds, int[] Springs)? Foundation { get; init; }
    }

    /// <summary>
    /// Trechos da barra sobre base elástica no OpenSees. Molas concentradas convergem para a base contínua com h²: com
    /// 128 trechos, o desvio para a barra do Reação (base consistente, exata em 10⁻⁴) fica na ordem de 10⁻⁴.
    /// </summary>
    /// <summary>Rigidez de flexão e torção da barra de um só sentido na 2ª ordem, relativa a E·A·L²: só tira a singularidade.</summary>
    private const double OneSidedFlexure = 1e-12;

    private const int FoundationSegments = 128;

    /// <summary>
    /// Trechos do superelemento de base elástica do Reação (FoundationElement.Segments, interno ao Solver): a base
    /// variável é constante em cada um, com o valor do meio. FoundationSegments é múltiplo deste.
    /// </summary>
    private const int ReacaoFoundationSegments = 32;

    /// <param name="Springs">Molas da base elástica: uma por par de nós (i ≤ j), na ordem de <see cref="ShellPairs"/>; vazio sem base.</param>
    private sealed record ShellPlan(ShellElement Shell, int Tag, int Section, int[] Springs);

    private static readonly (int I, int J)[] ShellPairs = { (0, 0), (1, 1), (2, 2), (3, 3), (0, 1), (0, 2), (0, 3), (1, 2), (1, 3), (2, 3) };

    private sealed record SolidPlan(SolidElement Solid, int Tag, int Material);

    private sealed partial class Exportation
    {
        private readonly StructuralModel _model;
        private readonly IReadOnlyList<EngineAnalysis> _analyses;
        private readonly bool _plane;
        private readonly List<Node> _nodes;
        private readonly List<Member> _members;
        private readonly Dictionary<int, int> _nodeTag = new();
        private readonly Dictionary<int, int> _memberTag = new();
        private readonly Dictionary<(string Feature, string Reason), List<EntityRef>> _blocked = new();
        private readonly List<MemberPlan> _plans = new();
        private readonly List<ShellPlan> _shellPlans = new();

        /// <summary>Nó fixo do terreno, coincidente com cada nó de casca sobre base elástica.</summary>
        private readonly SortedDictionary<int, int> _shellGround = new();
        private readonly List<SolidPlan> _solidPlans = new();
        private readonly Dictionary<(double E, double Nu, double T, double Ratio, double Twist, bool Ribbed), int> _shellSections = new();
        private readonly Dictionary<(double E, double Nu), int> _solidMaterials = new();
        private readonly Dictionary<int, bool[]> _fixity = new();
        private readonly Dictionary<int, int> _ground = new();
        private readonly Dictionary<int, int> _groundElement = new();

        /// <summary>Estacas em grupo: rigidez própria de cada nó e molas que ligam nós e terrenos, com a tag do elemento.</summary>
        private readonly Dictionary<int, double> _pileStiffness = new();
        private readonly List<(int Element, int From, int To, double K)> _pileLinks = new();
        private readonly Dictionary<int, double[,]> _inclined = new();
        private readonly Dictionary<int, bool[]> _slaveDofs = new();

        /// <summary>Algum nó depende de duas restrições: as análises estáticas vão com multiplicadores de Lagrange.</summary>
        private bool _lagrange;
        private readonly List<Stmt> _constraints = new();
        private readonly HashSet<int> _trussAsBeam = new();

        /// <summary>Nós ligados por rigidLink a um nó do modelo (fim de trecho rígido): a força deles chega ao apoio do nó.</summary>
        private readonly List<(int Node, int Tag)> _linkedNodes = new();

        /// <summary>Nós no fim do trecho rígido (massa consistente): tag, coordenadas e barra.</summary>
        private readonly List<(int Tag, double X, double Y, double Z, int Member)> _offsetNodes = new();
        private readonly HashSet<int> _solidOnly = new();
        private readonly Dictionary<int, int> _solidTwin = new();
        private readonly List<(int Node, int Tag, double X, double Y, double Z)> _detachedNodes = new();
        private int _nextNodeTag;
        private int _nextElementTag;
        private double _penalty;

        public Exportation(StructuralModel model, IReadOnlyList<EngineAnalysis> analyses)
        {
            _model = model;
            _analyses = analyses;
            _plane = model.Space == ModelSpace.PlaneXZ;
            _nodes = model.Nodes.OrderBy(n => n.Id).ToList();
            _members = model.Members.OrderBy(m => m.Id).ToList();
        }

        public List<Diagnostic> Blocked { get; } = new();

        public List<Diagnostic> Notes { get; } = new();

        private IEnumerable<LoadCase> StaticCases => _analyses.OfType<StaticAnalysis>().Select(s => s.LoadCase);

        /// <summary>Casos de carga com análise estática ou de flambagem: os que vão ao script.</summary>
        private IEnumerable<LoadCase> LoadedCases =>
            StaticCases.Concat(_analyses.OfType<BucklingRequest>().Select(b => b.LoadCase))
                .Concat(_analyses.OfType<TimeHistoryRequest>().Select(t => t.History.Load).OfType<LoadCase>())
                .Concat(_analyses.OfType<LargeDisplacementRequest>().Select(l => l.LoadCase)).Distinct();

        private bool HasBuckling => _analyses.OfType<BucklingRequest>().Any();

        private bool HasSecondOrder => _analyses.OfType<StaticAnalysis>().Any(s => s.SecondOrder);

        /// <summary>Há análise que usa a rigidez geométrica: 2ª ordem ou flambagem.</summary>
        private bool HasGeometricStiffness => HasSecondOrder || _analyses.Any(a => a is BucklingRequest);

        /// <summary>Cabos com catenária das análises de grandes deslocamentos (as mesmas em todas, conferido no planejamento).</summary>
        private IReadOnlyList<CableElement> Cables => _analyses.OfType<LargeDisplacementRequest>().Select(a => a.Cables).FirstOrDefault(c => c is { Count: > 0 }) ?? Array.Empty<CableElement>();

        private int Ndf(int nodeId) => _solidOnly.Contains(nodeId) ? 3 : 6;

        private void Block(string feature, string reason, params EntityRef[] entities)
        {
            if (!_blocked.TryGetValue((feature, reason), out var list))
            {
                _blocked[(feature, reason)] = list = new List<EntityRef>();
            }

            list.AddRange(entities);
        }

        private int BlockCount => _blocked.Sum(b => b.Value.Count) + _blocked.Count;

        // ------------------------------------------------------------------------------------------------------------
        // Planejamento: decide o equivalente de cada coisa e junta o que não tem.

        public void Plan()
        {
            AssignTags();
            PlanModelLevel();
            PlanConstraints();
            PlanTrussLoads();
            foreach (var m in _members)
            {
                PlanMember(m);
            }

            PlanShells();
            PlanSolids();
            PlanSupports();
            PlanLoads();
            PlanAnalyses();
            PlanRotationLocks();

            foreach (var ((feature, reason), entities) in _blocked.OrderBy(b => b.Key.Feature, StringComparer.Ordinal).ThenBy(b => b.Key.Reason, StringComparer.Ordinal))
            {
                var parts = new List<DiagnosticPart> { ("recurso", feature), ("motivo", reason) };
                parts.AddRange(entities.Distinct().OrderBy(e => e.Kind).ThenBy(e => e.Number).Select(e => (DiagnosticPart)e));
                Blocked.Add(BridgeDiagnostics.Create(BridgeDiagnostics.NoEquivalent, parts.ToArray()));
            }

            if (_plane && Blocked.Count == 0)
            {
                Notes.Insert(0, BridgeDiagnostics.Create(BridgeDiagnostics.PlaneAsSpace));
            }

            var linked = _plans.Where(p => p.LinkStart is not null || p.LinkEnd is not null).Select(p => p.Member.Id).ToArray();
            if (linked.Length > 0 && Blocked.Count == 0)
            {
                Notes.Add(BridgeDiagnostics.Create(
                    BridgeDiagnostics.EndLinkPenalty,
                    Diagnostic.List(EntityKind.Member, "barras", linked).Append(("fator", LinkPenaltyFactor)).ToArray()));
            }

            if (_inclined.Count > 0 && Blocked.Count == 0)
            {
                Notes.Add(BridgeDiagnostics.Create(
                    BridgeDiagnostics.InclinedSupportPenalty,
                    Diagnostic.List(EntityKind.Node, "nos", _inclined.Keys.OrderBy(i => i))
                        .Append(("rigidez", _penalty))
                        .Append(("fator", PenaltyFactor)).ToArray()));
            }
        }

        private void AssignTags()
        {
            var sameNodes = _nodes.Count == 0 || _nodes[0].Id >= 1;
            for (var i = 0; i < _nodes.Count; i++)
            {
                _nodeTag[_nodes[i].Id] = sameNodes ? _nodes[i].Id : i + 1;
            }

            var sameMembers = _members.Count == 0 || _members[0].Id >= 1;
            for (var i = 0; i < _members.Count; i++)
            {
                _memberTag[_members[i].Id] = sameMembers ? _members[i].Id : i + 1;
            }

            _nextNodeTag = (_nodeTag.Count == 0 ? 0 : _nodeTag.Values.Max()) + 1;
            _nextElementTag = (_memberTag.Count == 0 ? 0 : _memberTag.Values.Max()) + 1;

            // Nós só de sólidos: três graus de liberdade (translações), como no Reação.
            var structural = _members.SelectMany(m => new[] { m.Start.Id, m.End.Id })
                .Concat(_model.Shells.SelectMany(s => s.Nodes).Select(n => n.Id)).ToHashSet();
            foreach (var id in _model.Solids.SelectMany(s => s.Nodes).Select(n => n.Id).Distinct())
            {
                if (!structural.Contains(id))
                {
                    _solidOnly.Add(id);
                }
            }
        }

        private void PlanModelLevel()
        {
            if (_members.Count == 0 && _model.Shells.Count == 0 && _model.Solids.Count == 0)
            {
                Block("modelo sem elementos", "Não há barras, cascas nem sólidos para exportar.");
            }

            if (_plane && (_model.Shells.Count > 0 || _model.Solids.Count > 0))
            {
                Block("cascas ou sólidos no modelo plano", "A ponte exporta cascas e sólidos só no modelo espacial.");
            }

            _penalty = PenaltyFactor * ReferenceStiffness();
        }

        /// <summary>Maior rigidez de referência do modelo, para a penalidade do apoio inclinado.</summary>
        private double ReferenceStiffness()
        {
            var k = 0.0;
            foreach (var m in _members)
            {
                var length = m.Length;
                var e = m.Material.ElasticModulus;
                var s = m.Section;
                var inertia = Math.Max(s.InertiaY, s.InertiaZ);
                k = Math.Max(k, Math.Max(e * s.Area / length, Math.Max(12 * e * inertia / (length * length * length), e * inertia / length)));
            }

            foreach (var s in _model.Shells)
            {
                k = Math.Max(k, s.Material.ElasticModulus * s.Thickness);
            }

            foreach (var s in _model.Solids)
            {
                k = Math.Max(k, s.Material.ElasticModulus * Math.Cbrt(Math.Abs(SolidVolume(s))));
            }

            return k > 0 ? k : 1.0;
        }

        private void PlanConstraints()
        {
            void Slave(Node node, bool[] dofs)
            {
                if (_slaveDofs.TryGetValue(node.Id, out var previous))
                {
                    // O OpenSees 3.8 com restrições por transformação aplica a primeira e ignora a segunda (medido, sem
                    // aviso); com multiplicadores de Lagrange as duas valem, desde que em graus diferentes.
                    if (previous.Zip(dofs).Any(p => p.First && p.Second))
                    {
                        Block(
                            "nó dependente de duas restrições no mesmo grau",
                            "Duas restrições prendem o mesmo grau do nó dependente a nós diferentes.",
                            EntityRef.Node(node.Id));
                        return;
                    }

                    _lagrange = true;
                    _slaveDofs[node.Id] = previous.Zip(dofs, (a, b) => a || b).ToArray();
                    return;
                }

                _slaveDofs[node.Id] = dofs;
            }

            var touched = _model.EqualConstraints.SelectMany(c => c.Nodes).Concat(_model.Diaphragms.SelectMany(d => d.Nodes))
                .Concat(_model.RigidBodies.SelectMany(b => b.Nodes)).Where(n => _solidOnly.Contains(n.Id)).Select(n => EntityRef.Node(n.Id)).Distinct().ToArray();
            if (touched.Length > 0)
            {
                Block("restrição em nó só de sólidos", "Nó só de sólidos tem três graus de liberdade no OpenSees; a exportação dessas restrições ainda não foi implementada.", touched);
                return;
            }

            foreach (var c in _model.EqualConstraints)
            {
                var dofs = Enumerable.Range(0, 6).Where(i => c.Dofs[i] && !(_plane && i is 1 or 3 or 5)).ToArray();
                if (dofs.Length == 0 || c.Nodes.Count < 2)
                {
                    continue;
                }

                var mask = Enumerable.Range(0, 6).Select(i => dofs.Contains(i)).ToArray();
                foreach (var n in c.Nodes.Skip(1))
                {
                    Slave(n, mask);
                    _constraints.Add(new Cmd("equalDOF", new[] { I(_nodeTag[c.Nodes[0].Id]), I(_nodeTag[n.Id]) }.Concat(dofs.Select(d => I(d + 1))).ToArray(), Comment(c.Name)));
                }
            }

            foreach (var d in _model.Diaphragms)
            {
                if (d.Nodes.Count < 2)
                {
                    continue;
                }

                if (_plane)
                {
                    foreach (var n in d.Nodes.Skip(1))
                    {
                        Slave(n, new[] { true, false, false, false, false, false });
                        _constraints.Add(new Cmd("equalDOF", new[] { I(_nodeTag[d.Nodes[0].Id]), I(_nodeTag[n.Id]), I(1) }, "diafragma " + Comment(d.Name)));
                    }
                }
                else
                {
                    foreach (var n in d.Nodes.Skip(1))
                    {
                        Slave(n, new[] { true, true, false, false, false, true });
                    }

                    _constraints.Add(new Cmd("rigidDiaphragm", new[] { I(3) }.Concat(d.Nodes.Select(n => I(_nodeTag[n.Id]))).ToArray(), "diafragma " + Comment(d.Name)));
                }
            }

            foreach (var b in _model.RigidBodies)
            {
                foreach (var n in b.Nodes.Skip(1))
                {
                    Slave(n, new[] { true, true, true, true, true, true });
                    _constraints.Add(new Cmd("rigidLink", new[] { S("beam"), I(_nodeTag[b.Nodes[0].Id]), I(_nodeTag[n.Id]) }, "corpo rígido " + Comment(b.Name)));
                }
            }

            var masters = _model.EqualConstraints.Select(c => c.Nodes).Concat(_model.Diaphragms.Select(d => d.Nodes)).Concat(_model.RigidBodies.Select(b => b.Nodes))
                .Where(n => n.Count > 0).Select(n => n[0].Id).ToHashSet();
            // O verificador do Reação já recusa restrições encadeadas (RESTRICAO_ENCADEADA); fica a guarda.
            foreach (var id in masters.Where(_slaveDofs.ContainsKey).OrderBy(i => i))
            {
                Block(
                    "restrições encadeadas",
                    "O nó de referência de uma restrição depende de outra; o OpenSees (restrições por transformação) não resolve isso com exatidão.",
                    EntityRef.Node(id));
            }
        }

        /// <summary>
        /// Barra de treliça com carga ao longo dela (peso próprio ou carga de barra), em análise de 2ª ordem ou de
        /// flambagem vai como barra elástica com as duas flexões liberadas nas duas pontas e sem rigidez à torção, que é
        /// a definição da treliça no Reação; o elemento <c>Truss</c> do OpenSees não recebe carga de barra nem tem
        /// rigidez geométrica.
        /// </summary>
        private void PlanTrussLoads()
        {
            var geometric = HasSecondOrder || HasBuckling;
            // A barra de um só sentido fica treliça de material bilinear: as cargas uniformes vão para os nós.
            foreach (var m in _members.Where(m => m.Behavior == MemberBehavior.Truss && m.AxialLimit == AxialLimit.None))
            {
                var loaded = LoadedCases.Any(c =>
                    (c.IncludeSelfWeight && c.SelfWeightFactor != 0 && m.Material.UnitWeight * m.Section.Area != 0)
                    || c.UniformLoads.Any(l => ReferenceEquals(l.Member, m))
                    || c.DistributedLoads.Any(l => ReferenceEquals(l.Member, m))
                    || c.PointLoads.Any(l => ReferenceEquals(l.Member, m)));
                if (geometric || loaded)
                {
                    _trussAsBeam.Add(m.Id);
                }
            }
        }

        /// <summary>Barra com carga concentrada ou em trecho num dos casos exportados.</summary>
        private bool HasPointOrPartialLoad(Member m) => LoadedCases.Any(c =>
            c.PointLoads.Any(l => ReferenceEquals(l.Member, m) && l.Value != 0)
            || c.DistributedLoads.Any(l => ReferenceEquals(l.Member, m) && !IsFullUniform(l)));

        private void PlanMember(Member m)
        {
            var me = EntityRef.Member(m.Id);
            var blockedBefore = BlockCount;
            var tapered = !m.IsPrismatic;
            if (tapered && m.Behavior == MemberBehavior.Truss)
            {
                Block("barra de treliça de seção variável", "A treliça do OpenSees tem área constante.", me);
            }

            if (tapered && HasGeometricStiffness)
            {
                Block(
                    "barra de seção variável em 2ª ordem ou flambagem",
                    "A barra de seção variável vai como cadeia de elementos com as cargas levadas aos nós pelas forças de engastamento, o que só vale na 1ª ordem.",
                    me);
            }

            if (tapered && (!m.OffsetAtStart.IsZero || !m.OffsetAtEnd.IsZero))
            {
                Block("barra de seção variável com trecho rígido", "A cadeia de elementos da barra de seção variável ainda não leva o trecho rígido às pontas.", me);
            }

            if (m.Foundation is { IsActive: true } foundation)
            {
                // Sem elemento de Winkler no OpenSees, a base vai por molas concentradas em trechos curtos da barra: a
                // diferença é a da discretização (FormulationCatalog.Foundation).
                if (_analyses.Any(x => x is LargeDisplacementRequest or TimeHistoryRequest) || ConsistentMass)
                {
                    Block("base elástica em barra com grandes deslocamentos, histórico no tempo ou massa consistente", "A barra vai em trechos com nós internos: a massa fica concentrada nos nós do modelo, e o esforço do histórico e dos grandes deslocamentos é lido de uma barra só.", me);
                }

                if (foundation.Contact != FoundationContact.Both || foundation.HasNegative)
                {
                    Block("base elástica de um lado só ou com rigidez negativa", "A ponte exporta só a base que age nos dois sentidos, com rigidez positiva.", me);
                }

                if (m.Behavior == MemberBehavior.Truss || tapered || !m.OffsetAtStart.IsZero || !m.OffsetAtEnd.IsZero)
                {
                    Block("base elástica em treliça, barra de seção variável ou com trecho rígido", "A barra sobre base elástica vai em trechos de elementos elásticos prismáticos, entre os nós do modelo.", me);
                }
            }

            if (m.AxialLimit != AxialLimit.None && m.Behavior == MemberBehavior.Frame)
            {
                Block(
                    "barra de pórtico só de tração ou só de compressão",
                    "No Reação a barra frouxa sai inteira da estrutura (também à flexão); no OpenSees o material de um só sentido tira só a rigidez axial. A ponte exporta barras de um só sentido como treliça.",
                    me);
            }

            if (m.AxialLimit != AxialLimit.None && m.Behavior == MemberBehavior.Truss && HasPointOrPartialLoad(m))
            {
                Block(
                    "barra de um só sentido com carga concentrada ou em trecho",
                    "A barra de um só sentido vai como treliça de material bilinear; só as cargas uniformes na barra inteira (e o peso próprio) são levadas aos nós.",
                    me);
            }

            var f = m.Modifiers ?? new StiffnessModifiers();
            var s = m.Section;
            var e = m.Material.ElasticModulus;
            var g = m.Material.ShearModulus;
            var a = s.Area * f.Axial;
            var iy = s.InertiaY * f.BendingY;
            var iz = s.InertiaZ * f.BendingZ;
            // Empenamento impedido: no Reação, G·J multiplicado pelo fator da torção de Vlasov (só em barra prismática).
            var j = s.TorsionConstant * f.Torsion * (tapered ? 1.0 : WarpingFactor(m));
            var asy = s.ShearAreaY * f.ShearY;
            var asz = s.ShearAreaZ * f.ShearZ;
            var mass = m.Material.MassDensity * (tapered ? MeanArea(m) : s.Area);
            var tag = _memberTag[m.Id];

            if (m.Behavior == MemberBehavior.Truss)
            {
                if (!m.OffsetAtStart.IsZero || !m.OffsetAtEnd.IsZero)
                {
                    Block("barra de treliça com trecho rígido", "O elemento de treliça do OpenSees não tem trecho rígido.", me);
                }

                if (BlockCount != blockedBefore)
                {
                    return;
                }

                if (_trussAsBeam.Contains(m.Id))
                {
                    // Flexão liberada nas duas pontas e torção nula: a rigidez à flexão só serve às cargas ao longo da
                    // barra. Com carga concentrada ou em trecho, rótulas por nó duplicado (a liberação do OpenSees não
                    // trata essas cargas).
                    var beam = new MemberPlan(m, tag, ElementKind.Elastic)
                    {
                        A = a, Iy = iy > 0 ? iy : 1.0, Iz = iz > 0 ? iz : 1.0, J = 0, G = 0, ReleaseY = 3, ReleaseZ = 3, MassPerLength = mass,
                    };
                    if (HasPointOrPartialLoad(m))
                    {
                        var detached = Detach(beam);
                        if (detached is not null)
                        {
                            _plans.Add(detached);
                        }
                    }
                    else
                    {
                        _plans.Add(beam);
                    }
                }
                else
                {
                    _plans.Add(new MemberPlan(m, tag, ElementKind.Truss) { A = a, MassPerLength = mass, AxialLimit = m.AxialLimit });
                }

                return;
            }

            // Ligações das pontas. No modelo plano só contam Fx, Fz e My.
            double[] Connection(EndConnection c) => _plane
                ? new[] { c.Fx, double.PositiveInfinity, c.Fz, double.PositiveInfinity, c.My, double.PositiveInfinity }
                : c.Stiffnesses.ToArray();
            var ci = Connection(m.ConnectionAtStart);
            var cj = Connection(m.ConnectionAtEnd);
            var otherThanBending = new[] { ci[0], ci[1], ci[2], ci[3], cj[0], cj[1], cj[2], cj[3] }.Any(k => !double.IsPositiveInfinity(k));
            var bending = new[] { ci[4], ci[5], cj[4], cj[5] };
            var hasRelease = bending.Any(k => k == 0);
            var hasSpring = bending.Any(k => k > 0 && !double.IsPositiveInfinity(k));
            var shearY = asy > 0;
            var shearZ = asz > 0;
            var timoshenko = _plane ? shearZ : shearY || shearZ;
            if (!_plane && shearY != shearZ)
            {
                Block(
                    "deformação por cortante em um só plano",
                    "A barra de Timoshenko do OpenSees exige área de cisalhamento nos dois planos.",
                    me);
            }

            if (timoshenko && g <= 0)
            {
                Block("área de cisalhamento sem módulo G", "A deformação por cortante precisa do módulo transversal do material.", me);
            }

            // Rotulada nas duas pontas nos dois planos, a barra não transmite cortante pelas pontas: a deformação por cortante
            // não muda a rigidez nem as forças de engastamento, e vale a barra elástica com liberação.
            if (!hasSpring && !otherThanBending && (_plane ? ci[4] == 0 && cj[4] == 0 : bending.All(k => k == 0)))
            {
                timoshenko = false;
            }

            // Ligação geral por nó duplicado e zeroLength: força normal, cortante ou torção liberadas ou com mola,
            // rótula e mola na mesma barra, e mola na barra de Timoshenko (a rótula dela vai por equalDOF, em Detach).
            var general = otherThanBending || (hasRelease && hasSpring) || (tapered && (hasRelease || hasSpring))
                || (timoshenko && (hasSpring || (hasRelease && ConsistentMass)));
            if (general)
            {
                var translationReleased = new[] { ci[0], ci[1], ci[2], cj[0], cj[1], cj[2] }.Any(k => !double.IsPositiveInfinity(k));
                if (translationReleased && _analyses.Any(x => x is ModalRequest))
                {
                    Block(
                        "liberação ou mola de força normal ou cortante com análise modal",
                        "A ponta solta vai para um nó duplicado que leva a massa da barra num grau que o Reação condensa: os modos não seriam os mesmos.",
                        me);
                }

                if (_analyses.OfType<ModalRequest>().Any(x => (x.Options ?? new ModalOptions()).Mass == MassFormulation.Consistent))
                {
                    Block(
                        "ligação de ponta por nó duplicado com massa consistente",
                        "A massa consistente da barra tem termos de rotação, que ficariam no nó duplicado em vez de no nó do Reação.",
                        me);
                }
            }

            if (_plane)
            {
                // Fora do plano os graus de liberdade estão impedidos: propriedades que não influem no resultado.
                iz = iz > 0 ? iz : iy;
                j = j > 0 ? j : iy;
                g = g > 0 ? g : e;
                asy = asz;
            }
            else if ((hasSpring || timoshenko || tapered) && (iy <= 0 || iz <= 0 || j <= 0 || g <= 0))
            {
                Block(
                    "barra espacial sem Iy, Iz, J ou G com ligação semirrígida ou deformação por cortante",
                    "O elemento do OpenSees usado nesses casos precisa de todas as rigidezes positivas.",
                    me);
            }

            if (iy <= 0)
            {
                Block("barra de pórtico sem inércia Iy", "A barra de pórtico precisa de rigidez à flexão.", me);
            }

            if (BlockCount != blockedBefore)
            {
                return;
            }

            static int Code(double start, double end) => (start == 0 ? 1 : 0) + (end == 0 ? 2 : 0);
            double? Spring(double k) => k > 0 && !double.IsPositiveInfinity(k) ? k : null;
            var plan = tapered
                ? TaperedPlan(new MemberPlan(m, tag, ElementKind.ForceBased) { A = a, Iy = iy, Iz = iz, J = j, G = g, Asy = asy, Asz = asz, MassPerLength = mass })
                : general
                ? new MemberPlan(m, tag, timoshenko ? ElementKind.Timoshenko : ElementKind.Elastic) { A = a, Iy = iy, Iz = iz, J = j, G = g, Asy = asy, Asz = asz, MassPerLength = mass }
                : new MemberPlan(m, tag, hasSpring ? ElementKind.ForceBased : timoshenko ? ElementKind.Timoshenko : ElementKind.Elastic)
                {
                    A = a, Iy = iy, Iz = iz, J = j, G = g, Asy = asy, Asz = asz, MassPerLength = mass,
                    ReleaseY = Code(ci[4], cj[4]),
                    ReleaseZ = Code(ci[5], cj[5]),
                    Springs = new[] { Spring(ci[4]), Spring(ci[5]), Spring(cj[4]), Spring(cj[5]) },
                };
            if (ConsistentMass && plan.Kind == ElementKind.Elastic && !general && mass > 0)
            {
                plan = ConsistentMassPlan(plan);
            }

            // A ElasticTimoshenkoBeam ignora o trecho rígido da transformação (-jntOffset), sem aviso: ele vai por nó e rigidLink.
            if (plan.OffsetStart is null && plan.OffsetEnd is null && (!m.OffsetAtStart.IsZero || !m.OffsetAtEnd.IsZero))
            {
                // A rótula por nó duplicado ficaria no mesmo nó do fim do trecho.
                var hinged = hasRelease && (plan.Kind == ElementKind.Timoshenko || HasPointOrPartialLoad(m));
                var linkable = !general && !hinged && !_slaveDofs.ContainsKey(m.Start.Id) && !_slaveDofs.ContainsKey(m.End.Id);
                if (plan.Kind == ElementKind.Timoshenko && !linkable)
                {
                    Block(
                        "barra com deformação por cortante e trecho rígido, com rótula, ligação geral ou em nó dependente de restrição",
                        "A barra de Timoshenko do OpenSees ignora o trecho rígido, que vai por nó e rigidLink; nesses casos isso encadearia restrições.",
                        me);
                    return;
                }

                var large = _analyses.Any(x => x is LargeDisplacementRequest);
                if (large && !linkable)
                {
                    Block(
                        "grandes deslocamentos em barra com trecho rígido, com rótula, ligação geral ou em nó dependente de restrição",
                        "A transformação corrotacional do OpenSees não leva o -jntOffset em conta; o trecho vai por nó e elemento rígido, e nesses casos isso encadearia restrições.",
                        me);
                    return;
                }

                if (linkable && (plan.Kind == ElementKind.Timoshenko
                    || (HasGeometricStiffness && plan.Kind is ElementKind.Elastic or ElementKind.ForceBased && plan.Chain is null && m.Foundation is not { IsActive: true })
                    || ((large || (MaterialMass && plan.Kind is ElementKind.Elastic)) && m.Behavior == MemberBehavior.Frame)))
                {
                    plan = plan with { OffsetStart = OffsetNode(m, m.Start, m.OffsetAtStart, plan), OffsetEnd = OffsetNode(m, m.End, m.OffsetAtEnd, plan) };
                }
            }

            if (m.Foundation is { IsActive: true })
            {
                if (plan.Kind is not (ElementKind.Elastic or ElementKind.Timoshenko) || general || hasRelease)
                {
                    Block("base elástica em barra com rótula ou ligação", "A barra sobre base elástica vai em trechos de elementos elásticos contínuos.", me);
                    return;
                }

                if (plan.Kind == ElementKind.Timoshenko && HasPointOrPartialLoad(m))
                {
                    Block("base elástica em barra com deformação por cortante e carga concentrada ou em trecho", "A ElasticTimoshenkoBeam ignora essas cargas; divida a barra no ponto da carga.", me);
                    return;
                }

                var n = FoundationSegments;
                plan = plan with
                {
                    Foundation = (
                        Enumerable.Range(0, n).Select(k => k == 0 ? tag : _nextElementTag++).ToArray(),
                        Enumerable.Range(0, n - 1).Select(_ => _nextNodeTag++).ToArray(),
                        Enumerable.Range(0, n + 1).Select(_ => _nextNodeTag++).ToArray(),
                        Enumerable.Range(0, n + 1).Select(_ => _nextElementTag++).ToArray()),
                };
            }

            if (general)
            {
                var linked = Link(plan, ci, cj);
                if (linked is null)
                {
                    return;
                }

                _plans.Add(linked);
                return;
            }

            if (hasRelease && (plan.Kind == ElementKind.Timoshenko || (plan.Kind == ElementKind.Elastic && HasPointOrPartialLoad(m))))
            {
                var detached = Detach(plan);
                if (detached is null)
                {
                    return;
                }

                plan = detached;
            }

            _plans.Add(plan);
        }

        /// <summary>
        /// Rótula com carga concentrada ou em trecho: a liberação do <c>elasticBeamColumn</c> não libera os momentos de
        /// engastamento dessas cargas (OpenSees 3.8). A barra vai contínua até um nó auxiliar na ponta rotulada, preso ao
        /// nó do modelo por <c>equalDOF</c> em todos os graus menos a rotação liberada; se o eixo dela não é global, pela
        /// ligação geral (<see cref="Link"/>). O nó não pode depender de outra restrição. Nulo = bloqueado.
        /// </summary>
        private MemberPlan? Detach(MemberPlan plan)
        {
            var m = plan.Member;
            var me = EntityRef.Member(m.Id);
            var axes = m.LocalAxes();

            // Grau global (4 a 6) que coincide com a rotação em torno do eixo local (1 = y, 2 = z); 0 = nenhum.
            int GlobalRotation(int row)
            {
                for (var k = 0; k < 3; k++)
                {
                    if (Math.Abs(Math.Abs(axes[row, k]) - 1) <= 1e-12)
                    {
                        return 4 + k;
                    }
                }

                return 0;
            }

            // Eixo inclinado: o equalDOF só libera graus globais, então a rótula vai pelo zeroLength nos eixos locais.
            if (!_plane && ((plan.ReleaseY != 0 && GlobalRotation(1) == 0) || (plan.ReleaseZ != 0 && GlobalRotation(2) == 0)))
            {
                if (ConsistentMass)
                {
                    Block(
                        "rótula com carga concentrada ou em trecho em barra fora dos eixos globais, com massa consistente",
                        "A massa consistente da barra tem termos de rotação, que ficariam no nó duplicado em vez de no nó do Reação.",
                        me);
                    return null;
                }

                double[] Stiffness(int bit) => Enumerable.Range(0, 6)
                    .Select(d => (d == 4 && (plan.ReleaseY & bit) != 0) || (d == 5 && (plan.ReleaseZ & bit) != 0) ? 0 : double.PositiveInfinity).ToArray();
                return Link(plan with { ReleaseY = 0, ReleaseZ = 0 }, Stiffness(1), Stiffness(2));
            }

            var failed = false;
            (int Tag, int[] Dofs)? End(Node node, bool releaseY, bool releaseZ)
            {
                if (!releaseY && !releaseZ)
                {
                    return null;
                }

                var released = new List<int>();
                if (releaseY)
                {
                    released.Add(_plane ? 5 : GlobalRotation(1));
                }

                if (releaseZ && !_plane)
                {
                    released.Add(GlobalRotation(2));
                }

                if (_slaveDofs.ContainsKey(node.Id))
                {
                    Block(
                        "rótula com carga concentrada ou em trecho em nó dependente de restrição",
                        "O nó duplicado da rótula encadearia restrições, o que o OpenSees (restrições por transformação) não resolve com exatidão.",
                        me, EntityRef.Node(node.Id));
                    failed = true;
                    return null;
                }

                var tag = _nextNodeTag++;
                _detachedNodes.Add((node.Id, tag, node.X, node.Y, node.Z));
                return (tag, Enumerable.Range(1, 6).Where(d => !released.Contains(d)).ToArray());
            }

            var start = End(m.Start, (plan.ReleaseY & 1) != 0, (plan.ReleaseZ & 1) != 0);
            var end = End(m.End, (plan.ReleaseY & 2) != 0, (plan.ReleaseZ & 2) != 0);
            return failed ? null : plan with { DetachedStart = start, DetachedEnd = end };
        }

        /// <summary>
        /// Ligação geral: em cada ponta com algum grau não rígido, nó duplicado preso ao nó do modelo por equalDOF nos
        /// ternos (translações, rotações) todos rígidos e por um zeroLength nos eixos locais da barra nos outros graus:
        /// mola com a rigidez do Reação, grau rígido com penalidade, grau liberado sem material. Nulo = bloqueado.
        /// </summary>
        private MemberPlan? Link(MemberPlan plan, double[] ci, double[] cj)
        {
            var m = plan.Member;
            var failed = false;
            ((int Tag, int[] Dofs)? Node, (int Element, double[] Stiffness)? Link) End(Node node, double[] c)
            {
                if (c.All(double.IsPositiveInfinity))
                {
                    return (null, null);
                }

                if (_slaveDofs.ContainsKey(node.Id))
                {
                    Block(
                        "ligação de ponta em nó dependente de restrição",
                        "O nó duplicado da ligação encadearia restrições, o que o OpenSees (restrições por transformação) não resolve com exatidão.",
                        EntityRef.Member(m.Id), EntityRef.Node(node.Id));
                    failed = true;
                    return (null, null);
                }

                var tied = new List<int>();
                var local = (double[])c.Clone();
                foreach (var first in new[] { 0, 3 })
                {
                    if (Enumerable.Range(first, 3).All(d => double.IsPositiveInfinity(c[d])))
                    {
                        tied.AddRange(Enumerable.Range(first + 1, 3));
                        for (var d = first; d < first + 3; d++)
                        {
                            local[d] = 0;
                        }
                    }
                }

                var tag = _nextNodeTag++;
                _detachedNodes.Add((node.Id, tag, node.X, node.Y, node.Z));
                return ((tag, tied.ToArray()), (_nextElementTag++, local));
            }

            var (startNode, startLink) = End(m.Start, ci);
            var (endNode, endLink) = End(m.End, cj);
            return failed ? null : plan with { DetachedStart = startNode, DetachedEnd = endNode, LinkStart = startLink, LinkEnd = endLink };
        }

        // Gauss-Legendre de 5 pontos em 16 subtrechos de cada trecho entre seções: a quadratura da flexibilidade da barra
        // de seção variável no Reação (MemberMatrices.Integrate).
        private static readonly double[] Gauss5Points = { -0.906179845938664, -0.538469310105683, 0.0, 0.538469310105683, 0.906179845938664 };
        private static readonly double[] Gauss5Weights = { 0.236926885056189, 0.478628670499366, 0.568888888888889, 0.478628670499366, 0.236926885056189 };

        /// <summary>
        /// Rigidezes [EA, EIy, EIz, GJ, GAy, GAz] da barra de seção variável em x, como no Reação: entre duas seções
        /// dadas EA, GJ e GA variam linearmente e, em EI, a raiz de ordem n (lei de inércia) varia linearmente.
        /// </summary>
        private static double[] RigidityAt(Member m, double x)
        {
            var f = m.Modifiers ?? new StiffnessModifiers();
            var e = m.Material.ElasticModulus;
            var g = m.Material.ShearModulus;
            double[] Rigidities(Section s) => new[]
            {
                f.Axial * e * s.Area, f.BendingY * e * (s.InertiaY > 0 ? s.InertiaY : 1.0), f.BendingZ * e * (s.InertiaZ > 0 ? s.InertiaZ : 1.0),
                f.Torsion * g * s.TorsionConstant, g > 0 ? f.ShearY * g * s.ShearAreaY : 0.0, g > 0 ? f.ShearZ * g * s.ShearAreaZ : 0.0,
            };

            var profile = m.SectionProfile();
            var i = 0;
            while (i < profile.Count - 2 && x > profile[i + 1].Position)
            {
                i++;
            }

            var (ra, rb) = (Rigidities(profile[i].Section), Rigidities(profile[i + 1].Section));
            var t = (x - profile[i].Position) / (profile[i + 1].Position - profile[i].Position);
            var n = (int)m.InertiaVariation;
            double Linear(int k) => ra[k] + (rb[k] - ra[k]) * t;
            double Root(int k) => Math.Pow(Math.Pow(ra[k], 1.0 / n) * (1 - t) + Math.Pow(rb[k], 1.0 / n) * t, n);
            return new[] { Linear(0), Root(1), Root(2), Linear(3), Linear(4), Linear(5) };
        }

        /// <summary>Pontos da quadratura do Reação (16 subtrechos × Gauss de 5 pontos) num intervalo: (x, peso).</summary>
        private static IEnumerable<(double X, double W)> Quadrature(double a, double b)
        {
            const int parts = 16;
            var step = (b - a) / parts;
            for (var i = 0; i < parts; i++)
            {
                var mid = a + (i + 0.5) * step;
                for (var gp = 0; gp < Gauss5Points.Length; gp++)
                {
                    yield return (mid + step / 2 * Gauss5Points[gp], step / 2 * Gauss5Weights[gp]);
                }
            }
        }

        /// <summary>
        /// Cadeia da barra de seção variável: cada trecho entre seções dadas vira 8 elementos de 2 subtrechos (10
        /// pontos), com os pontos de integração do Reação: a flexibilidade da cadeia é a mesma soma.
        /// </summary>
        private MemberPlan TaperedPlan(MemberPlan plan)
        {
            var m = plan.Member;
            var chain = new List<(int, double, double, (double, double, double[])[])>();
            var profile = m.SectionProfile();
            for (var c = 0; c + 1 < profile.Count; c++)
            {
                var (x0, x1) = (profile[c].Position, profile[c + 1].Position);
                if (x1 <= x0)
                {
                    continue;
                }

                // Os mesmos 80 pontos do Reação, em 8 grupos de 10 (2 subtrechos de 5 pontos cada): o forceBeamColumn
                // do OpenSeesPy 3.8 aceita no máximo 10 pontos de integração.
                var all = Quadrature(x0, x1).Select(p => (p.X, p.W, RigidityAt(m, p.X))).ToArray();
                var step = (x1 - x0) / 16;
                for (var q = 0; q < 8; q++)
                {
                    var (a, b) = (x0 + 2 * q * step, q == 7 ? x1 : x0 + 2 * (q + 1) * step);
                    chain.Add((chain.Count == 0 ? plan.Tag : _nextElementTag++, a, b, all[(10 * q)..(10 * q + 10)]));
                }
            }

            var nodes = Enumerable.Range(0, chain.Count - 1).Select(_ => _nextNodeTag++).ToArray();
            return plan with { Chain = chain, ChainNodes = nodes };
        }

        /// <summary>Área média da barra de seção variável (trapézios entre as seções), como na massa do Reação.</summary>
        private static double MeanArea(Member m)
        {
            var p = m.SectionProfile();
            return p.Count == 2
                ? 0.5 * (p[0].Section.Area + p[1].Section.Area)
                : Enumerable.Range(0, p.Count - 1).Sum(i => 0.5 * (p[i].Section.Area + p[i + 1].Section.Area) * (p[i + 1].Position - p[i].Position)) / m.Length;
        }

        /// <summary>
        /// Fator que multiplica G·J com o empenamento impedido (torção não uniforme de Vlasov, torque constante), como no
        /// Reação: λ = √(GJ/ECw); duas pontas impedidas: 1/(1 − tanh(λL/2)/(λL/2)); uma ponta: 1/(1 − tanh(λL)/(λL)).
        /// </summary>
        private static double WarpingFactor(Member m)
        {
            var cw = m.Section.WarpingConstant;
            var gj = m.Material.ShearModulus * m.Section.TorsionConstant;
            if (m.WarpingRestraint == WarpingRestraint.None || cw <= 0 || gj <= 0)
            {
                return 1.0;
            }

            var lambda = Math.Sqrt(gj / (m.Material.ElasticModulus * cw));
            var a = m.WarpingRestraint == WarpingRestraint.Both ? lambda * m.Length / 2 : lambda * m.Length;
            var reduction = a < 1e-2 ? a * a / 3 - 2 * Math.Pow(a, 4) / 15 + 17 * Math.Pow(a, 6) / 315 : 1 - Math.Tanh(a) / a;
            return 1 / reduction;
        }

        /// <summary>
        /// Nó no fim do trecho rígido, preso ao nó do modelo por rigidLink; nulo sem trecho. O rigidLink é linear e não tem
        /// o momento do esforço normal no braço do trecho: na 2ª ordem e na flambagem, a parte do trecho ao longo da barra
        /// (a que tem rigidez geométrica no Reação, <c>MemberMatrices.LinkGeometric</c>) vai por um elemento com a transformação
        /// PDelta e 10⁶ vezes a rigidez da barra; a parte transversal segue no rigidLink. Trecho de até 1/50 da altura da seção
        /// fica todo no rigidLink: o momento que falta é desprezível, e a rigidez transversal do elemento, com 1/ℓ³, tirava a
        /// precisão do sistema inteiro (com ℓ = 0,14 mm, a 2ª ordem de um prédio divergia).
        /// </summary>
        private int? OffsetNode(Member m, Node node, Vector3 offset, MemberPlan? plan = null)
        {
            if (offset.IsZero)
            {
                return null;
            }

            int Add(Vector3 o)
            {
                _offsetNodes.Add((_nextNodeTag, node.X + o.X, node.Y + o.Y, node.Z + o.Z, m.Id));
                return _nextNodeTag++;
            }

            Cmd Link(int to, string note, Arg? when = null)
            {
                _linkedNodes.Add((node.Id, to));
                return new("rigidLink", new[] { S("beam"), I(_nodeTag[node.Id]), I(to) }, note, when);
            }

            var tag = Add(offset);
            var x = m.LocalAxes();
            var along = offset.X * x[0, 0] + offset.Y * x[0, 1] + offset.Z * x[0, 2];
            var inward = ReferenceEquals(node, m.Start) ? along : -along;
            var note = $"trecho rígido da barra {m.Id}";
            Cmd Rigid(MemberPlan p, int from, int element, double length, string text, Arg when)
            {
                var scale = 1e6 * length / m.Length;
                var (i, j) = ReferenceEquals(node, m.Start) ? (from, tag) : (tag, from);
                return new Cmd("element", new[]
                {
                    S("elasticBeamColumn"), I(element), I(i), I(j), D(scale * p.A), D(m.Material.ElasticModulus), D(p.G > 0 ? p.G : m.Material.ElasticModulus), D(scale * (p.J > 0 ? p.J : p.Iy)), D(scale * p.Iy), D(scale * p.Iz), I(element),
                }, text, when);
            }

            var shortest = plan is null ? 0.0 : Math.Sqrt(12 * Math.Max(plan.Iy, plan.Iz) / plan.A) / 50;
            var reach = Math.Sqrt(offset.X * offset.X + offset.Y * offset.Y + offset.Z * offset.Z);
            var large = plan is not null && reach > shortest && _analyses.Any(a => a is LargeDisplacementRequest);
            if (large)
            {
                // Grandes deslocamentos: o rigidLink é linear e a transformação corrotacional do OpenSees 3.8 não leva em
                // conta o -jntOffset (medido contra uma barra quase rígida no lugar dele): o trecho inteiro vai por um elemento.
                var whole = _nextElementTag++;
                var side = Math.Abs(offset.Z) <= Math.Min(Math.Abs(offset.X), Math.Abs(offset.Y)) ? (0.0, 0.0, 1.0) : Math.Abs(offset.Y) <= Math.Abs(offset.X) ? (0.0, 1.0, 0.0) : (1.0, 0.0, 0.0);
                _constraints.Add(new Cmd("geomTransf", new[] { S("Corotational"), I(whole), D(side.Item1), D(side.Item2), D(side.Item3) }, When: Corotational));
                _constraints.Add(Rigid(plan!, _nodeTag[node.Id], whole, reach, note, Corotational));
            }

            if (plan is not { } p || !HasGeometricStiffness || inward <= Math.Max(1e-9 * m.Length, shortest))
            {
                _constraints.Add(Link(tag, note, large ? NotCorotational : null));
                return tag;
            }

            _constraints.Add(Link(tag, note, FirstOrder));
            var from = _nodeTag[node.Id];
            var across = new Vector3(offset.X - along * x[0, 0], offset.Y - along * x[0, 1], offset.Z - along * x[0, 2]);
            if (Math.Max(Math.Abs(across.X), Math.Max(Math.Abs(across.Y), Math.Abs(across.Z))) > 1e-9 * m.Length)
            {
                from = Add(across);
                _constraints.Add(Link(from, note + ", parte transversal"));
            }

            var element = _nextElementTag++;
            _constraints.Add(new Cmd("geomTransf", new[] { S("PDelta"), I(element), D(Clean(x[2, 0])), D(Clean(x[2, 1])), D(Clean(x[2, 2])) }, When: SecondOrder));
            _constraints.Add(Rigid(p, from, element, inward, note + ", parte ao longo dela", SecondOrder));
            return tag;
        }

        /// <summary>
        /// Alguma análise modal usa a massa do material. Com -jntOffset o OpenSees a põe no nó; no Reação ela fica na ponta da
        /// parte deformável, com o braço do trecho rígido: por isso o trecho vai por nó também na massa concentrada.
        /// </summary>
        private bool MaterialMass => _analyses.OfType<ModalRequest>().Any(x => (x.Options ?? new ModalOptions()).MaterialMass);

        /// <summary>Alguma análise modal usa a massa consistente do material.</summary>
        private bool ConsistentMass => _analyses.OfType<ModalRequest>().Any(x => (x.Options ?? new ModalOptions()) is { MaterialMass: true, Mass: MassFormulation.Consistent });

        /// <summary>
        /// Massa consistente igual à do Reação: trecho rígido por nó e rigidLink, e a diferença da inércia de torção
        /// (ρ·(Iy + Iz) no Reação, ρ·J no OpenSees) num elemento auxiliar em paralelo, de rigidez e massa de translação
        /// desprezíveis (10⁻¹²).
        /// </summary>
        private MemberPlan ConsistentMassPlan(MemberPlan plan)
        {
            var m = plan.Member;
            int? Offset(Node node, Vector3 offset)
            {
                if (offset.IsZero)
                {
                    return null;
                }

                if (_slaveDofs.ContainsKey(node.Id))
                {
                    Block(
                        "massa consistente em barra com trecho rígido em nó dependente de restrição",
                        "O trecho rígido vai por nó e rigidLink com a massa consistente; no nó dependente isso encadearia restrições.",
                        EntityRef.Member(m.Id), EntityRef.Node(node.Id));
                    return null;
                }

                return OffsetNode(m, node, offset, _analyses.Any(a => a is LargeDisplacementRequest) ? plan : null);
            }

            var profile = m.SectionProfile();
            var polar = 0.5 * (profile[0].Section.InertiaY + profile[0].Section.InertiaZ + profile[^1].Section.InertiaY + profile[^1].Section.InertiaZ);
            var needed = m.Material.MassDensity * polar - plan.MassPerLength * plan.J / plan.A;
            (int, double, double, double, double, double)? torsion = null;
            if (Math.Abs(needed) > 1e-12 * m.Material.MassDensity * polar && plan.J > 0)
            {
                var tiny = 1e-12;
                var massD = tiny * plan.MassPerLength;
                var jD = needed / massD;
                var e = m.Material.ElasticModulus;
                torsion = (_nextElementTag++, tiny * e * plan.A, tiny * plan.G * plan.J / Math.Abs(jD), jD, Math.Min(plan.Iy, plan.Iz) / plan.A, massD);
            }

            return plan with { OffsetStart = Offset(m.Start, m.OffsetAtStart), OffsetEnd = Offset(m.End, m.OffsetAtEnd), TorsionMass = torsion };
        }

        private void PlanShells()
        {
            foreach (var s in _model.Shells.OrderBy(s => s.Id))
            {
                var me = EntityRef.Shell(s.Id);
                var before = BlockCount;
                if (s.Orthotropy is not null)
                {
                    Block("casca de material ortotrópico", "A ponte exporta só cascas isotrópicas (seção elástica de membrana e placa).", me);
                }

                var f = s.Modifiers ?? new ShellModifiers();
                if (!(f.Membrane > 0 && f.Bending > 0 && f.Shear > 0 && f.Twist > 0))
                {
                    Block("casca com fator de rigidez nulo", "A seção elástica de casca do OpenSees precisa das rigidezes de membrana, flexão e cortante positivas.", me);
                }

                if (s.IsTriangle && (f.Twist != 1 || f.Ribbed))
                {
                    Block("casca triangular com torção reduzida", "No triângulo do Reação o fator de torção quase não vale (aviso NERVURADA_EM_TRIANGULOS) e no do OpenSees vale: a diferença seria do elemento.", me);
                }

                if (s.FoundationModulus > 0 && s.FoundationContact != FoundationContact.Both)
                {
                    Block("casca sobre base elástica de um só sentido", "O Reação descola o elemento inteiro pelo deslocamento médio; a ponte exporta só a base que age nos dois sentidos.", me);
                }

                if (s.ThinPlate)
                {
                    Block("casca de placa fina (Kirchhoff)", "Os elementos de placa fina do OpenSees (ShellDKGQ, ShellDKGT) têm outra membrana; a ponte exporta só a casca de Mindlin.", me);
                }

                if (s.IsTriangle && (_analyses.Any(a => a is BucklingRequest) || s.FoundationModulus > 0))
                {
                    Block("casca triangular na flambagem ou sobre base elástica", "A rigidez geométrica e a base que a ponte monta são do quadrilátero; o triângulo (ASDShellT3) passa nas outras análises.", me);
                }

                if (BlockCount != before)
                {
                    continue;
                }

                // A seção do OpenSees tem módulo E', espessura h e razão r entre os módulos de flexão e de membrana: membrana
                // E'·h, flexão r·E'·h³/12 e cortante r·G'·h (5/6). Com as três resolvidas saem a espessura de flexão (laje
                // nervurada) e os fatores de rigidez.
                var tb = s.BendingThickness ?? s.Thickness;
                var h = tb * Math.Sqrt(f.Bending / f.Shear);
                var membrane = s.Thickness * f.Membrane;
                var key = (s.Material.ElasticModulus * (membrane / h), s.PoissonRatio, h, tb * f.Shear / membrane, f.Twist, f.Ribbed);
                if (!_shellSections.TryGetValue(key, out var section))
                {
                    _shellSections[key] = section = _shellSections.Count + 1;
                }

                var tag = _nextElementTag++;
                var springs = Array.Empty<int>();
                if (s.FoundationModulus > 0)
                {
                    springs = ShellPairs.Select(_ => _nextElementTag++).ToArray();
                    foreach (var n in s.Nodes.Where(n => !_shellGround.ContainsKey(n.Id)))
                    {
                        _shellGround[n.Id] = _nextNodeTag++;
                    }
                }

                _shellPlans.Add(new ShellPlan(s, tag, section, springs));
            }
        }

        private void PlanSolids()
        {
            foreach (var s in _model.Solids.OrderBy(s => s.Id))
            {
                var me = EntityRef.Solid(s.Id);
                if (s.Nodes.Count == 10)
                {
                    Block(
                        "tetraedro de 10 nós",
                        "O TenNodeTetrahedron do OpenSees 3.8 não reproduz o tetraedro quadrático do Reação (1,5% de diferença nos deslocamentos de um bloco só com cargas nodais, e a análise modal falha); a ponte exporta o tetraedro de 4 nós.",
                        me);
                    continue;
                }

                var key = (s.Material.ElasticModulus, s.PoissonRatio);
                if (!_solidMaterials.TryGetValue(key, out var material))
                {
                    _solidMaterials[key] = material = _solidMaterials.Count + 1;
                }

                _solidPlans.Add(new SolidPlan(s, _nextElementTag++, material));
            }

            // Nó compartilhado entre sólido e barra ou casca, e ponta de cabo (o CatenaryCable só aceita nós de três graus):
            // gêmeo de três graus preso ao nó por equalDOF.
            foreach (var id in _model.Solids.SelectMany(s => s.Nodes).Concat(Cables.SelectMany(c => new[] { c.Member.Start, c.Member.End })).Select(n => n.Id).Distinct().Where(id => !_solidOnly.Contains(id)).OrderBy(i => i))
            {
                if (_slaveDofs.ContainsKey(id))
                {
                    Block("sólido ou cabo ligado a nó dependente de restrição", "O nó de três graus do sólido ou do cabo encadearia restrições.", EntityRef.Node(id));
                    continue;
                }

                _solidTwin[id] = _nextNodeTag++;
            }
        }

        private void PlanSupports()
        {
            foreach (var n in _nodes)
            {
                _fixity[n.Id] = new bool[6];
                if (_plane)
                {
                    _fixity[n.Id][1] = _fixity[n.Id][3] = _fixity[n.Id][5] = true;
                }
            }

            foreach (var s in _model.Supports.OrderBy(s => s.Node.Id))
            {
                var solidOnly = _solidOnly.Contains(s.Node.Id);
                if (s.Axes is not null)
                {
                    if (solidOnly)
                    {
                        Block("apoio inclinado em nó só de sólidos", "A exportação do apoio inclinado em nó de três graus ainda não foi implementada.", EntityRef.Support(s.Node.Id));
                        continue;
                    }

                    var dofs = Enumerable.Range(0, 6).Where(d => !(_plane && d is 1 or 3 or 5) && (s.Fixes[d] || s.Springs[d] > 0)).ToArray();
                    if (dofs.Length > 0)
                    {
                        _inclined[s.Node.Id] = s.Axes;
                        _ground[s.Node.Id] = _nextNodeTag++;
                        _groundElement[s.Node.Id] = _nextElementTag++;
                    }

                    continue;
                }

                var hasSpring = false;
                for (var d = 0; d < (solidOnly ? 3 : 6); d++)
                {
                    if (s.Fixes[d])
                    {
                        _fixity[s.Node.Id][d] = true;
                    }
                    else if (s.Springs[d] > 0 && !_fixity[s.Node.Id][d])
                    {
                        hasSpring = true;
                    }
                }

                if (hasSpring)
                {
                    _ground[s.Node.Id] = _nextNodeTag++;
                    _groundElement[s.Node.Id] = _nextElementTag++;
                }
            }

            PlanPileGroups();
        }

        /// <summary>
        /// Rigidez K do grupo de estacas (ADR 0268), força K·(u − g) com g no terreno, montada por molas verticais: K_ij entre o
        /// nó i e o terreno j e −K_ij entre os dois nós e entre os dois terrenos. A reação da estaca sai no terreno dela.
        /// </summary>
        private void PlanPileGroups()
        {
            foreach (var group in _model.PileGroups)
            {
                if (group.Nodes.Any(id => _solidOnly.Contains(id) || _inclined.ContainsKey(id)))
                {
                    Block("estacas em grupo em nó só de sólidos ou com apoio inclinado", "A ponte liga as estacas pelo eixo Z global de nós com seis graus de liberdade.", group.Nodes.Select(EntityRef.Support).ToArray());
                    continue;
                }

                if (group.Stiffness(group.Nodes.Select(_model.GetNode).ToList(), _model.GetSupport(group.Nodes[0])!.Springs[2]) is not { } k)
                {
                    Block("estacas perto demais no grupo", "O método de interação não vale para esse espaçamento.", group.Nodes.Select(EntityRef.Support).ToArray());
                    continue;
                }

                for (var i = 0; i < group.Nodes.Count; i++)
                {
                    _pileStiffness[group.Nodes[i]] = k[i, i];
                    for (var j = 0; j < i; j++)
                    {
                        if (k[i, j] == 0) continue;
                        var (a, b) = (group.Nodes[i], group.Nodes[j]);
                        _pileLinks.Add((_nextElementTag++, _ground[b], _nodeTag[a], k[i, j]));
                        _pileLinks.Add((_nextElementTag++, _ground[a], _nodeTag[b], k[i, j]));
                        _pileLinks.Add((_nextElementTag++, _nodeTag[a], _nodeTag[b], -k[i, j]));
                        _pileLinks.Add((_nextElementTag++, _ground[a], _ground[b], -k[i, j]));
                    }
                }
            }
        }

        private void PlanLoads()
        {
            MemberPlan? PlanOf(Member m) => _plans.FirstOrDefault(p => ReferenceEquals(p.Member, m));
            foreach (var c in LoadedCases)
            {
                void BlockLoad(string feature, string reason, params EntityRef[] entities) => Block($"{feature} (caso \"{c.Name}\")", reason, entities);
                // Momentos ao longo da barra, temperatura e variação de comprimento: o OpenSees não tem essas cargas no
                // elemento; vão aos nós pelas forças de engastamento e voltam às pontas no resultado (ImposedFixedEnd),
                // o que só vale na estática de 1ª ordem.
                var firstOrderOnly = !HasGeometricStiffness
                    && !_analyses.OfType<LargeDisplacementRequest>().Any(a => ReferenceEquals(a.LoadCase, c))
                    && !_analyses.OfType<TimeHistoryRequest>().Any(t => ReferenceEquals(t.History.Load, c));
                var imposed = _members.Where(m => HasImposedLoads(m, c)).ToArray();
                if (imposed.Length > 0)
                {
                    if (!firstOrderOnly)
                    {
                        BlockLoad("momento, temperatura ou variação de comprimento na barra fora da estática de 1ª ordem", "Essas cargas vão aos nós pelas forças de engastamento, que voltam às pontas só no resultado da estática de 1ª ordem.", imposed.Select(m => EntityRef.Member(m.Id)).ToArray());
                    }

                    var unsupported = imposed.Where(m => PlanOf(m) is not { } p || p.Kind == ElementKind.Truss || m.Behavior == MemberBehavior.Truss || m.AxialLimit != AxialLimit.None
                        || p.Chain is not null || p.Foundation is not null || (p.DetachedStart ?? p.DetachedEnd) is not null || (p.LinkStart ?? p.LinkEnd) is not null || p.OffsetStart is not null || p.OffsetEnd is not null).ToArray();
                    if (unsupported.Length > 0)
                    {
                        BlockLoad("momento, temperatura ou variação de comprimento em treliça, barra de um só sentido, de seção variável, sobre base elástica ou com nó duplicado", "A ponte leva essas cargas pelas forças de engastamento só nas barras de pórtico contínuas entre os nós do modelo.", unsupported.Select(m => EntityRef.Member(m.Id)).ToArray());
                    }
                }

                if (c.ShellTemperatures.Count > 0 && !firstOrderOnly)
                {
                    BlockLoad("temperatura em casca fora da estática de 1ª ordem", "A dilatação impedida vai aos nós, e a rigidez geométrica do OpenSees não a desconta da força de membrana.", c.ShellTemperatures.Select(l => EntityRef.Shell(l.Shell.Id)).ToArray());
                }

                var outside = c.ShellPointLoads.Where(l => ShellShapeAt(l.Shell, l.Point) is null).Select(l => EntityRef.Shell(l.Shell.Id)).Distinct().ToArray();
                if (outside.Length > 0)
                {
                    BlockLoad("força concentrada fora da casca", "O ponto da carga cai fora do elemento; o Reação também recusa.", outside);
                }

                var hexaFaces = c.SolidFaceLoads.Select(l => l.Solid).Concat(c.SolidPressures.Select(l => l.Solid)).Where(s => s.IsHexahedron).Select(s => EntityRef.Solid(s.Id)).Distinct().ToArray();
                if (hexaFaces.Length > 0)
                {
                    BlockLoad("carga de face em hexaedro", "A ponte leva aos nós só as cargas de face dos tetraedros de 4 nós (área/3 em cada canto).", hexaFaces);
                }

                if (c.SolidTemperatures.Count > 0)
                {
                    BlockLoad("temperatura em sólido", "O material elástico de sólido do OpenSees não tem carga de temperatura.", c.SolidTemperatures.Select(l => EntityRef.Solid(l.Solid.Id)).ToArray());
                }

                var momentsOnSolidNodes = c.NodalLoads.Where(l => _solidOnly.Contains(l.Node.Id) && (l.Mx != 0 || l.My != 0 || l.Mz != 0)).Select(l => EntityRef.Node(l.Node.Id)).ToArray();
                if (momentsOnSolidNodes.Length > 0)
                {
                    BlockLoad("momento em nó só de sólidos", "O nó só de sólidos não tem rotação no OpenSees.", momentsOnSolidNodes);
                }
            }
        }

        private void PlanAnalyses()
        {
            if (_analyses.Count == 0)
            {
                Block("nenhuma análise pedida", "Informe ao menos uma análise.");
            }

            if (_lagrange && _analyses.Any(a => a is not (StaticAnalysis or LargeDisplacementRequest)))
            {
                Block(
                    "nó dependente de duas restrições em análise modal, dinâmica ou de flambagem",
                    "As duas restrições do nó só valem com multiplicadores de Lagrange, que o eigen e a extração de matrizes do OpenSees não aceitam; a ponte as leva só às análises estáticas.",
                    _slaveDofs.Keys.Order().Select(EntityRef.Node).ToArray());
            }

            var solids = _model.Solids.Select(s => EntityRef.Solid(s.Id)).ToArray();
            foreach (var b in _analyses.OfType<BucklingRequest>())
            {
                if (b.Modes < 1)
                {
                    Block("flambagem sem modos", "Peça ao menos um modo.");
                }

                if (solids.Length > 0)
                {
                    Block($"flambagem com sólidos (caso \"{b.LoadCase.Name}\")", "Os elementos de sólido do OpenSees exportados não têm rigidez geométrica.", solids);
                }
            }

            var masters = RigidShellNodes().Select(r => r.Slave).ToHashSet();
            var slaves = _model.Shells.Where(s => s.Nodes.Any(n => _slaveDofs.ContainsKey(n.Id) && !masters.Contains(n.Id))).Select(s => EntityRef.Shell(s.Id)).ToArray();
            if (slaves.Length > 0 && _analyses.Any(a => a is BucklingRequest))
            {
                Block("casca em nó dependente de diafragma ou vínculo, em flambagem", "A rigidez geométrica das cascas é somada nas equações dos nós, e a ponte só leva ao nó mestre a do corpo rígido.", slaves);
            }

            if (HasSecondOrder && solids.Length > 0)
            {
                Block("2ª ordem (P-Delta) com sólidos", "Os elementos de sólido do OpenSees exportados não têm rigidez geométrica.", solids);
            }

            // O cabo troca o elemento da barra no modelo inteiro, que é um só para todas as análises do script.
            if (Cables.Count > 0 && _analyses.Any(a => !Cables.SequenceEqual((a as LargeDisplacementRequest)?.Cables ?? Array.Empty<CableElement>())))
            {
                Block("cabos junto com outras análises", "Com cabos, todas as análises do pedido precisam ser de grandes deslocamentos com os mesmos cabos.", Cables.Select(x => EntityRef.Member(x.Member.Id)).ToArray());
            }

            foreach (var ld in _analyses.OfType<LargeDisplacementRequest>())
            {
                var c = ld.LoadCase;
                if (ld.Steps < 1)
                {
                    Block("grandes deslocamentos sem passos", "Peça ao menos um passo de carga.");
                }

                // A carga de barra vai aos nós pelas forças de engastamento na geometria inicial, como no Reação (a eleLoad
                // do OpenSees acompanharia a barra deformada, medido no PR #112). Na barra com nó duplicado ou ligação
                // geral, a carga iria ao nó auxiliar: bloqueia.
                bool Loaded(Member m) => (c.IncludeSelfWeight && m.Material.UnitWeight * m.Section.Area != 0)
                    || c.UniformLoads.Any(l => ReferenceEquals(l.Member, m)) || c.DistributedLoads.Any(l => ReferenceEquals(l.Member, m)) || c.PointLoads.Any(l => ReferenceEquals(l.Member, m));
                var detached = _plans.Where(p => (p.DetachedStart ?? p.DetachedEnd) is not null || (p.LinkStart ?? p.LinkEnd) is not null || p.Chain is not null)
                    .Where(p => Loaded(p.Member)).Select(p => EntityRef.Member(p.Member.Id)).ToArray();
                if (detached.Length > 0)
                {
                    Block(
                        $"carga de barra em grandes deslocamentos em barra com nó duplicado, ligação geral ou seção variável (caso \"{c.Name}\")",
                        "A carga de barra vai aos nós pelas forças de engastamento, e nessas barras a ponta está num nó auxiliar.",
                        detached);
                }

                if (_model.Solids.Count > 0)
                {
                    Block("grandes deslocamentos com sólidos", "A ponte exporta a análise corrotacional só de barras e cascas.", _model.Solids.Select(s => EntityRef.Solid(s.Id)).ToArray());
                }

                var following = c.ShellPressures.Where(l => l.Follower).Select(l => EntityRef.Shell(l.Shell.Id)).Distinct().ToArray();
                if (following.Length > 0)
                {
                    Block($"pressão que acompanha a casca deformada (caso \"{c.Name}\")", "A pressão vai aos nós na geometria inicial, sem girar com a casca.", following);
                }
            }

            foreach (var th in _analyses.OfType<TimeHistoryRequest>())
            {
                var h = th.History;
                var steps = Math.Round(h.Duration / h.TimeStep);
                if (!(h.TimeStep > 0) || !(h.Duration > 0) || steps < 1 || Math.Abs(steps * h.TimeStep - h.Duration) > 1e-9 * h.Duration)
                {
                    Block("histórico no tempo sem passo ou duração válidos", "Passo e duração positivos, com a duração múltipla inteira do passo (como no Reação).");
                }

                // O Newmark do OpenSees parte de aceleração nula; o Reação calcula a aceleração inicial de F(0). Só
                // coincidem com a excitação nula em t = 0.
                var force0 = (h.GroundAcceleration?.At(0) ?? 0) != 0 || (h.Load is not null && (h.LoadFunction?.At(0) ?? 1.0) != 0);
                var late = (h.GroundAcceleration?.Times[0] ?? 0) > 0 || (h.LoadFunction?.Times[0] ?? 0) > 0;
                if (force0 || late)
                {
                    Block(
                        "histórico no tempo com excitação diferente de zero em t = 0 ou que começa depois de t = 0",
                        "O Newmark do OpenSees parte de aceleração nula e a série do OpenSees não tem o degrau do Reação no primeiro ponto; comece as funções em t = 0 com valor 0.");
                }

                var o = th.Options ?? new ModalOptions();
                var massive = _plans.Where(p => p.MassPerLength > 0).ToArray();
                if (o.MaterialMass && o.Mass == MassFormulation.Consistent && massive.Length > 0)
                {
                    Block(
                        "massa consistente das barras no histórico no tempo",
                        "O esforço de extremidade do OpenSees inclui a inércia da massa consistente do elemento, e o do Reação é K·u; use a massa concentrada.",
                        massive.Select(p => EntityRef.Member(p.Member.Id)).ToArray());
                }

                var offset = massive.Where(p => !p.Member.OffsetAtStart.IsZero || !p.Member.OffsetAtEnd.IsZero).Select(p => EntityRef.Member(p.Member.Id)).ToArray();
                if (o.MaterialMass && offset.Length > 0)
                {
                    Block("massa de barra com trecho rígido no histórico no tempo", "A massa da barra vai aos nós do modelo; com trecho rígido o Reação a põe no fim do trecho.", offset);
                }

                if (h.Load is { SupportDisplacements.Count: > 0 })
                {
                    Block("recalque de apoio no histórico no tempo", "O deslocamento imposto variando no tempo não foi exportado.");
                }
            }

            if (_inclined.Count > 0 && _analyses.Any(a => a is SpectrumRequest or TimeHistoryRequest or LargeDisplacementRequest))
            {
                Block(
                    "apoio inclinado no espectro de resposta, no histórico no tempo ou em grandes deslocamentos",
                    "A reação do apoio inclinado é recalculada tirando as molas de penalidade, o que desfaz o modelo antes do modo seguinte.",
                    _inclined.Keys.OrderBy(i => i).Select(EntityRef.Node).ToArray());
            }

            foreach (var m in _analyses.OfType<ModalRequest>())
            {
                var o = m.Options ?? new ModalOptions();
                if (m.Modes < 1)
                {
                    Block("análise modal sem modos", "Peça ao menos um modo.");
                }

                if (o.RotaryInertia)
                {
                    Block("inércia de rotação da seção na massa (viga de Rayleigh)", "A massa das barras elásticas do OpenSees não tem esse termo.");
                }

                if (o.StiffnessCase is not null)
                {
                    Block("modal com a rigidez de um caso de carga (P-Delta)", "A exportação da modal sobre a estrutura carregada ainda não foi implementada.");
                }

                if (o.MaterialMass && o.Mass == MassFormulation.Consistent)
                {
                    var offset = _plans.Where(p => p.MassPerLength != 0 && (!p.Member.OffsetAtStart.IsZero || !p.Member.OffsetAtEnd.IsZero)).Select(p => EntityRef.Member(p.Member.Id)).ToArray();
                    _ = offset;

                    var special = _plans.Where(p => p.MassPerLength != 0 && (p.Kind is ElementKind.ForceBased or ElementKind.Timoshenko || p.ReleaseY != 0 || p.ReleaseZ != 0) && p.Member.Behavior == MemberBehavior.Frame)
                        .Select(p => EntityRef.Member(p.Member.Id)).ToArray();
                    if (special.Length > 0)
                    {
                        Block(
                            "massa consistente em barra com rótula, ligação semirrígida ou deformação por cortante",
                            "A massa consistente do OpenSees usa as funções de forma da barra contínua de Euler-Bernoulli; o Reação condensa as liberações e inclui o cortante.",
                            special);
                    }

                    var shells = _model.Shells.Where(s => s.Material.MassDensity > 0).Select(s => EntityRef.Shell(s.Id)).ToArray();
                    if (shells.Length > 0)
                    {
                        Block("massa consistente em casca", "A ponte leva a massa das cascas aos nós (massa concentrada); a consistente do Reação inclui a inércia de rotação da espessura.", shells);
                    }
                }
            }
        }

        /// <summary>
        /// Rotações de nó sem rigidez: o Reação trava sozinho (e avisa); no OpenSees a matriz ficaria singular. O
        /// script trava as mesmas rotações nos casos que a exportação reconhece: nó só com treliças (as três rotações) e,
        /// no modelo plano, nó em que todas as barras chegam rotuladas (Ry). Nó de casca tem as seis rigidezes; nó só de
        /// sólidos não tem rotação.
        /// </summary>
        private void PlanRotationLocks()
        {
            if (_blocked.Count > 0)
            {
                return;
            }

            var stiff = new HashSet<int>(_model.Shells.SelectMany(s => s.Nodes).Select(n => n.Id));
            var tiedOnly = new Dictionary<int, bool[]>();
            bool[] Tied(int node, int[] dofs)
            {
                var mask = tiedOnly.TryGetValue(node, out var m) ? m : new bool[6];
                foreach (var d in dofs)
                {
                    mask[d - 1] = true;
                }

                return mask;
            }

            foreach (var p in _plans)
            {
                if (p.Member.Behavior == MemberBehavior.Truss)
                {
                    continue;
                }

                // Ponta com zeroLength: as rotações globais que têm componente de um eixo local com rigidez (mola ou
                // penalidade) recebem rigidez; as dos eixos liberados, não.
                var axes = p.Member.LocalAxes();
                foreach (var (link, node) in new[] { (p.LinkStart, p.Member.Start), (p.LinkEnd, p.Member.End) })
                {
                    if (link is not { } l)
                    {
                        continue;
                    }

                    var mask = tiedOnly.TryGetValue(node.Id, out var existing) ? existing : tiedOnly[node.Id] = new bool[6];
                    for (var k = 0; k < 3; k++)
                    {
                        if (l.Stiffness[3 + k] == 0)
                        {
                            continue;
                        }

                        for (var g = 0; g < 3; g++)
                        {
                            mask[3 + g] |= Math.Abs(axes[k, g]) > 1e-9;
                        }
                    }
                }

                // Ponta rotulada no espaço: o nó só recebe rigidez nas rotações globais com componente de um eixo local
                // que não foi liberado (a torção, se houver, e a flexão não liberada).
                void Released(int nodeId, int bit)
                {
                    var mask = tiedOnly.TryGetValue(nodeId, out var existing) ? existing : tiedOnly[nodeId] = new bool[6];
                    var held = new[] { p.J > 0 && p.G > 0, (p.ReleaseY & bit) == 0, (p.ReleaseZ & bit) == 0 };
                    for (var k = 0; k < 3; k++)
                    {
                        for (var g = 0; g < 3 && held[k]; g++)
                        {
                            mask[3 + g] |= Math.Abs(axes[k, g]) > 1e-9;
                        }
                    }
                }

                bool Continuous(int bit) => (p.ReleaseY & bit) == 0 && (_plane || (p.ReleaseZ & bit) == 0);

                // Ponta em nó duplicado: o nó da estrutura só recebe as rotações ligadas pelo equalDOF.
                if (p.DetachedStart is { } ds)
                {
                    tiedOnly[p.Member.Start.Id] = Tied(p.Member.Start.Id, ds.Dofs);
                }
                else if (Continuous(1))
                {
                    stiff.Add(p.Member.Start.Id);
                }
                else if (!_plane)
                {
                    Released(p.Member.Start.Id, 1);
                }

                if (p.DetachedEnd is { } de)
                {
                    tiedOnly[p.Member.End.Id] = Tied(p.Member.End.Id, de.Dofs);
                }
                else if (Continuous(2))
                {
                    stiff.Add(p.Member.End.Id);
                }
                else if (!_plane)
                {
                    Released(p.Member.End.Id, 2);
                }
            }

            var constrained = _model.RigidBodies.SelectMany(b => b.Nodes).Select(n => n.Id).ToHashSet();
            var inPlaneRotation = _model.Diaphragms.SelectMany(d => d.Nodes).Select(n => n.Id).ToHashSet();
            var equalRotation = new Dictionary<int, bool[]>();
            foreach (var c in _model.EqualConstraints)
            {
                foreach (var n in c.Nodes)
                {
                    var mask = equalRotation.TryGetValue(n.Id, out var existing) ? existing : equalRotation[n.Id] = new bool[6];
                    for (var d = 3; d < 6; d++)
                    {
                        mask[d] |= c.Dofs[d];
                    }
                }
            }

            var locked = new List<int>();
            foreach (var n in _nodes.Where(n => !stiff.Contains(n.Id) && !constrained.Contains(n.Id) && !_solidOnly.Contains(n.Id)))
            {
                var any = false;
                for (var d = 3; d < 6; d++)
                {
                    var governed = (d == 5 && !_plane && inPlaneRotation.Contains(n.Id))
                        || (tiedOnly.TryGetValue(n.Id, out var tied) && tied[d])
                        || (equalRotation.TryGetValue(n.Id, out var mask) && mask[d])
                        || (_inclined.ContainsKey(n.Id) && _model.GetSupport(n.Id) is { } s && (s.Fixes[d] || s.Springs[d] > 0));
                    if (!_fixity[n.Id][d] && !governed)
                    {
                        _fixity[n.Id][d] = true;
                        any = true;
                    }
                }

                if (any)
                {
                    locked.Add(n.Id);
                }
            }

            if (locked.Count > 0)
            {
                Notes.Add(BridgeDiagnostics.Create(BridgeDiagnostics.RotationsLocked, Diagnostic.List(EntityKind.Node, "nos", locked)));
            }
        }

        private static bool IsFullUniform(MemberDistributedLoad l) =>
            l.StartValue == l.EndValue && l.StartPosition == 0 && (l.EndPosition is null || Math.Abs(l.EndPosition.Value - l.Member.Length) <= 1e-12 * l.Member.Length);

        private double ModelSize()
        {
            double Span(Func<Node, double> c) => _nodes.Count == 0 ? 0 : _nodes.Max(c) - _nodes.Min(c);
            var size = Math.Sqrt(Span(n => n.X) * Span(n => n.X) + Span(n => n.Y) * Span(n => n.Y) + Span(n => n.Z) * Span(n => n.Z));
            return size > 0 ? size : 1.0;
        }

        private static double Clean(double cosine) => Math.Abs(cosine) < 1e-15 ? 0.0 : cosine;

        /// <summary>Texto como literal de cadeia (JSON, que vale em Python e, entre aspas, em Tcl depois de escapar $ e [).</summary>
        private static string Text(string value) => JsonSerializer.Serialize(value, TextOptions);

        private static string Comment(string value) => value.Replace('\n', ' ').Replace('\r', ' ').Replace("\"\"\"", "'''");
    }
}
