using System.Globalization;
using System.Text;
using System.Text.Json;
using Reacao.Core.Diagnostics;
using Reacao.Core.Model;
using Reacao.Core.Validation;
using Reacao.Solver;

namespace Reacao.OpenSees;

/// <summary>
/// Resultado da exportação: o script do OpenSeesPy ou, quando algo do modelo não tem equivalente, a lista do que
/// faltou (o modo OpenSees fica bloqueado; nada é aproximado em silêncio — ADR 0017, item 3).
/// </summary>
/// <param name="Script">Script Python completo; nulo quando a exportação foi bloqueada.</param>
/// <param name="Blocking">O que impediu a exportação: um <c>OPENSEES_MODO_BLOQUEADO</c> e um <c>OPENSEES_SEM_EQUIVALENTE</c> por recurso.</param>
/// <param name="Notes">Avisos da exportação que não bloqueiam (rotações travadas, modelo plano exportado como espacial).</param>
/// <param name="Analyses">As análises exportadas, na ordem dos resultados.</param>
public sealed record ExportResult(
    string? Script,
    IReadOnlyList<Diagnostic> Blocking,
    IReadOnlyList<Diagnostic> Notes,
    IReadOnlyList<EngineAnalysis> Analyses)
{
    /// <summary>Verdadeiro quando o modelo inteiro e todas as análises pedidas têm equivalente.</summary>
    public bool Supported => Script is not null;
}

/// <summary>
/// Exportador: modelo do Reação → script Python do OpenSeesPy, pela tabela de correspondência de
/// <c>docs/opensees/correspondencia.md</c>. O script é determinístico (mesmo modelo, mesmo texto), não depende de
/// nada além do <c>openseespy</c> e grava os resultados num arquivo JSON, já indexados pelos números do Reação.
/// <para>
/// O modelo vai sempre como espacial (<c>-ndm 3 -ndf 6</c>), com os eixos globais e os eixos locais das barras
/// iguais aos do Reação: o vetor do plano x–z da transformação geométrica é o z local da barra. O modelo plano é o
/// caso particular com Uy, Rx e Rz impedidos em todos os nós, como no próprio Reação.
/// </para>
/// </summary>
public static class OpenSeesExporter
{
    /// <summary>Versão do formato do script e do arquivo de resultados.</summary>
    public const int FormatVersion = 1;

    private static readonly string[] DofNames = { "Ux", "Uy", "Uz", "Rx", "Ry", "Rz" };

    /// <summary>Mantém os acentos no texto e escapa só aspas, barra invertida e caracteres de controle.</summary>
    private static readonly JsonSerializerOptions TextOptions = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>Exporta o modelo e as análises pedidas.</summary>
    public static ExportResult Export(StructuralModel model, IReadOnlyList<EngineAnalysis> analyses)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(analyses);
        var errors = model.Validate().Where(i => i.Severity == IssueSeverity.Error).ToArray();
        if (errors.Length > 0)
        {
            return new ExportResult(null, errors.Select(e => e.Diagnostic).ToArray(), Array.Empty<Diagnostic>(), analyses);
        }

        var export = new Exportation(model, analyses);
        export.Plan();
        if (export.Blocked.Count > 0)
        {
            var blocking = export.Blocked
                .Prepend(BridgeDiagnostics.Create(BridgeDiagnostics.ModeBlocked, ("quantidade", export.Blocked.Count)))
                .ToArray();
            return new ExportResult(null, blocking, Array.Empty<Diagnostic>(), analyses);
        }

        return new ExportResult(export.Write(), Array.Empty<Diagnostic>(), export.Notes, analyses);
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
    }

    private sealed class Exportation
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
        private readonly Dictionary<int, bool[]> _fixity = new();
        private readonly Dictionary<int, int> _ground = new();
        private readonly Dictionary<int, bool[]> _slaveDofs = new();
        private readonly List<string> _constraintLines = new();
        private readonly HashSet<int> _trussAsBeam = new();
        private int _nextNodeTag;
        private int _nextElementTag;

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

        private void Block(string feature, string reason, params EntityRef[] entities)
        {
            if (!_blocked.TryGetValue((feature, reason), out var list))
            {
                _blocked[(feature, reason)] = list = new List<EntityRef>();
            }

            list.AddRange(entities);
        }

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
        }

        private void PlanModelLevel()
        {
            if (_model.Shells.Count > 0)
            {
                Block("cascas", "A exportação de cascas ainda não foi implementada nesta versão da ponte.", _model.Shells.OrderBy(s => s.Id).Select(s => EntityRef.Shell(s.Id)).ToArray());
            }

            if (_model.Solids.Count > 0)
            {
                Block("sólidos", "A exportação de sólidos ainda não foi implementada nesta versão da ponte.", _model.Solids.OrderBy(s => s.Id).Select(s => EntityRef.Solid(s.Id)).ToArray());
            }

            if (_members.Count == 0)
            {
                Block("modelo sem barras", "Esta versão da ponte só exporta modelos de barras.");
            }
        }

        private void PlanConstraints()
        {
            void Slave(Node node, bool[] dofs)
            {
                if (_slaveDofs.ContainsKey(node.Id))
                {
                    Block(
                        "nó dependente de mais de uma restrição",
                        "O OpenSees (restrições por transformação) aceita uma só restrição por nó dependente.",
                        EntityRef.Node(node.Id));
                    return;
                }

                _slaveDofs[node.Id] = dofs;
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
                    _constraintLines.Add($"ops.equalDOF({_nodeTag[c.Nodes[0].Id]}, {_nodeTag[n.Id]}, {string.Join(", ", dofs.Select(d => d + 1))})  # {Comment(c.Name)}");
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
                        _constraintLines.Add($"ops.equalDOF({_nodeTag[d.Nodes[0].Id]}, {_nodeTag[n.Id]}, 1)  # diafragma {Comment(d.Name)}");
                    }
                }
                else
                {
                    foreach (var n in d.Nodes.Skip(1))
                    {
                        Slave(n, new[] { true, true, false, false, false, true });
                    }

                    _constraintLines.Add($"ops.rigidDiaphragm(3, {string.Join(", ", d.Nodes.Select(n => _nodeTag[n.Id]))})  # diafragma {Comment(d.Name)}");
                }
            }

            foreach (var b in _model.RigidBodies)
            {
                foreach (var n in b.Nodes.Skip(1))
                {
                    Slave(n, new[] { true, true, true, true, true, true });
                    _constraintLines.Add($"ops.rigidLink('beam', {_nodeTag[b.Nodes[0].Id]}, {_nodeTag[n.Id]})  # corpo rígido {Comment(b.Name)}");
                }
            }

            var masters = _model.EqualConstraints.Select(c => c.Nodes).Concat(_model.Diaphragms.Select(d => d.Nodes)).Concat(_model.RigidBodies.Select(b => b.Nodes))
                .Where(n => n.Count > 0).Select(n => n[0].Id).ToHashSet();
            foreach (var id in masters.Where(_slaveDofs.ContainsKey).OrderBy(i => i))
            {
                Block(
                    "restrições encadeadas",
                    "O nó de referência de uma restrição depende de outra; o OpenSees (restrições por transformação) não resolve isso com exatidão.",
                    EntityRef.Node(id));
            }
        }

        /// <summary>
        /// Barra de treliça com carga ao longo dela (peso próprio ou carga de barra) ou em análise de 2ª ordem vai como
        /// barra elástica com as duas flexões liberadas nas duas pontas e sem rigidez à torção, que é a definição da
        /// treliça no Reação; o elemento <c>Truss</c> do OpenSees não recebe carga de barra nem tem rigidez geométrica.
        /// </summary>
        private void PlanTrussLoads()
        {
            var secondOrder = _analyses.OfType<StaticAnalysis>().Any(s => s.SecondOrder);
            foreach (var m in _members.Where(m => m.Behavior == MemberBehavior.Truss))
            {
                var loaded = StaticCases.Any(c =>
                    (c.IncludeSelfWeight && c.SelfWeightFactor != 0 && m.Material.UnitWeight * m.Section.Area != 0)
                    || c.UniformLoads.Any(l => ReferenceEquals(l.Member, m))
                    || c.DistributedLoads.Any(l => ReferenceEquals(l.Member, m))
                    || c.PointLoads.Any(l => ReferenceEquals(l.Member, m)));
                if (secondOrder || loaded)
                {
                    _trussAsBeam.Add(m.Id);
                }
            }
        }

        private void PlanMember(Member m)
        {
            var me = EntityRef.Member(m.Id);
            var blockedBefore = _blocked.Sum(b => b.Value.Count) + _blocked.Count;
            if (m.SectionAtEnd is not null)
            {
                Block("barra de seção variável", "O OpenSees não tem barra elástica de seção variável com as leis de inércia do Reação.", me);
            }

            if (m.Foundation is { IsActive: true })
            {
                Block("base elástica ao longo da barra", "Não há elemento de viga sobre base elástica no OpenSees; molas discretas seriam uma aproximação.", me);
            }

            if (m.WarpingRestraint != WarpingRestraint.None)
            {
                Block("empenamento impedido (torção não uniforme)", "As barras elásticas do OpenSees só têm a torção de Saint-Venant.", me);
            }

            if (m.AxialLimit != AxialLimit.None)
            {
                Block("barra só de tração ou só de compressão", "A exportação de barras de um só sentido ainda não foi implementada.", me);
            }

            var f = m.Modifiers ?? new StiffnessModifiers();
            var s = m.Section;
            var e = m.Material.ElasticModulus;
            var g = m.Material.ShearModulus;
            var a = s.Area * f.Axial;
            var iy = s.InertiaY * f.BendingY;
            var iz = s.InertiaZ * f.BendingZ;
            var j = s.TorsionConstant * f.Torsion;
            var asy = s.ShearAreaY * f.ShearY;
            var asz = s.ShearAreaZ * f.ShearZ;
            var mass = m.Material.MassDensity * s.Area;
            var tag = _memberTag[m.Id];

            if (m.Behavior == MemberBehavior.Truss)
            {
                if (!m.OffsetAtStart.IsZero || !m.OffsetAtEnd.IsZero)
                {
                    Block("barra de treliça com trecho rígido", "O elemento de treliça do OpenSees não tem trecho rígido.", me);
                }

                if (_trussAsBeam.Contains(m.Id))
                {
                    // Flexão liberada nas duas pontas e torção nula: a rigidez à flexão só serve às cargas ao longo da barra.
                    _plans.Add(new MemberPlan(m, tag, ElementKind.Elastic)
                    {
                        A = a, Iy = iy > 0 ? iy : 1.0, Iz = iz > 0 ? iz : 1.0, J = 0, G = 0, ReleaseY = 3, ReleaseZ = 3, MassPerLength = mass,
                    });
                }
                else
                {
                    _plans.Add(new MemberPlan(m, tag, ElementKind.Truss) { A = a, MassPerLength = mass });
                }

                return;
            }

            // Ligações das pontas. No modelo plano só contam Fx, Fz e My.
            double[] Connection(EndConnection c) => _plane
                ? new[] { c.Fx, double.PositiveInfinity, c.Fz, double.PositiveInfinity, c.My, double.PositiveInfinity }
                : c.Stiffnesses.ToArray();
            var ci = Connection(m.ConnectionAtStart);
            var cj = Connection(m.ConnectionAtEnd);
            if (new[] { ci[0], ci[1], ci[2], ci[3], cj[0], cj[1], cj[2], cj[3] }.Any(k => !double.IsPositiveInfinity(k)))
            {
                Block(
                    "liberação ou ligação semirrígida de força normal, cortante ou torção",
                    "Esta versão da ponte só exporta liberações e ligações semirrígidas de flexão (My e Mz).",
                    me);
            }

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

            if (timoshenko && (hasRelease || hasSpring))
            {
                Block(
                    "barra com deformação por cortante e rótula ou ligação semirrígida",
                    "A barra de Timoshenko do OpenSees não tem liberação de extremidade.",
                    me);
            }

            if (hasRelease && hasSpring)
            {
                Block(
                    "rótula e ligação semirrígida na mesma barra",
                    "O elemento usado para a ligação semirrígida não aceita momento liberado; a combinação ainda não foi implementada.",
                    me);
            }

            if (_plane)
            {
                // Fora do plano os graus de liberdade estão impedidos: propriedades que não influem no resultado.
                iz = iz > 0 ? iz : iy;
                j = j > 0 ? j : iy;
                g = g > 0 ? g : e;
                asy = asz;
            }
            else if ((hasSpring || timoshenko) && (iy <= 0 || iz <= 0 || j <= 0 || g <= 0))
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

            if (_blocked.Sum(b => b.Value.Count) + _blocked.Count != blockedBefore)
            {
                return;
            }

            static int Code(double start, double end) => (start == 0 ? 1 : 0) + (end == 0 ? 2 : 0);
            double? Spring(double k) => k > 0 && !double.IsPositiveInfinity(k) ? k : null;
            _plans.Add(new MemberPlan(m, tag, hasSpring ? ElementKind.ForceBased : timoshenko ? ElementKind.Timoshenko : ElementKind.Elastic)
            {
                A = a, Iy = iy, Iz = iz, J = j, G = g, Asy = asy, Asz = asz, MassPerLength = mass,
                ReleaseY = Code(ci[4], cj[4]),
                ReleaseZ = Code(ci[5], cj[5]),
                Springs = new[] { Spring(ci[4]), Spring(ci[5]), Spring(cj[4]), Spring(cj[5]) },
            });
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
                if (s.Axes is not null)
                {
                    Block("apoio inclinado", "A exportação de apoios com eixos próprios ainda não foi implementada.", EntityRef.Support(s.Node.Id));
                    continue;
                }

                var hasSpring = false;
                for (var d = 0; d < 6; d++)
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
                }
            }
        }

        private void PlanLoads()
        {
            MemberPlan? PlanOf(Member m) => _plans.FirstOrDefault(p => ReferenceEquals(p.Member, m));
            foreach (var c in StaticCases.Concat(_analyses.OfType<BucklingRequest>().Select(b => b.LoadCase)).Distinct())
            {
                void BlockLoad(string feature, string reason, params EntityRef[] entities) => Block($"{feature} (caso \"{c.Name}\")", reason, entities);
                if (c.PointMoments.Count > 0)
                {
                    BlockLoad("momento concentrado na barra", "O OpenSees não tem carga de momento ao longo do elemento.", c.PointMoments.Select(l => EntityRef.Member(l.Member.Id)).ToArray());
                }

                if (c.DistributedMoments.Count > 0)
                {
                    BlockLoad("momento distribuído na barra", "O OpenSees não tem carga de momento ao longo do elemento.", c.DistributedMoments.Select(l => EntityRef.Member(l.Member.Id)).ToArray());
                }

                if (c.TemperatureLoads.Count > 0)
                {
                    BlockLoad("temperatura na barra", "As barras elásticas do OpenSees não têm carga de temperatura equivalente.", c.TemperatureLoads.Select(l => EntityRef.Member(l.Member.Id)).ToArray());
                }

                if (c.Elongations.Count > 0)
                {
                    BlockLoad("variação de comprimento imposta", "As barras elásticas do OpenSees não têm deformação inicial equivalente.", c.Elongations.Select(l => EntityRef.Member(l.Member.Id)).ToArray());
                }

                if (c.ShellPressures.Count + c.ShellTemperatures.Count + c.ShellPointLoads.Count + c.ShellEdgeLoads.Count > 0)
                {
                    BlockLoad("cargas em cascas", "A exportação de cascas ainda não foi implementada nesta versão da ponte.");
                }

                if (c.SolidFaceLoads.Count + c.SolidTemperatures.Count + c.SolidPressures.Count > 0)
                {
                    BlockLoad("cargas em sólidos", "A exportação de sólidos ainda não foi implementada nesta versão da ponte.");
                }

                // O elemento formulado em forças (ligação semirrígida) integra a carga por pontos de Gauss: só é exato
                // para carga uniforme na barra inteira.
                foreach (var l in c.PointLoads.Where(l => PlanOf(l.Member)?.Kind == ElementKind.ForceBased))
                {
                    BlockLoad("carga concentrada em barra com ligação semirrígida", "No elemento do OpenSees usado para a ligação semirrígida a carga concentrada não é integrada com exatidão.", EntityRef.Member(l.Member.Id));
                }

                foreach (var l in c.PointLoads.Where(l => PlanOf(l.Member)?.Kind == ElementKind.Timoshenko))
                {
                    BlockLoad("carga concentrada em barra com deformação por cortante", "A barra de Timoshenko do OpenSees (3.8) só tem carga uniforme na barra inteira; a carga concentrada é ignorada.", EntityRef.Member(l.Member.Id));
                }

                foreach (var l in c.PointLoads.Where(l => PlanOf(l.Member) is { Kind: ElementKind.Elastic } p && (p.ReleaseY != 0 || p.ReleaseZ != 0)))
                {
                    BlockLoad("carga concentrada em barra com rótula", "Na barra elástica com liberação do OpenSees (3.8) os momentos de engastamento da carga concentrada não são liberados: os esforços de extremidade saem errados.", EntityRef.Member(l.Member.Id));
                }

                // Carga trapezoidal ou triangular: o OpenSeesPy 3.8 aceita os valores finais no modelo espacial, mas os
                // ignora (aplica a carga uniforme do valor inicial). Sem equivalente, portanto.
                foreach (var l in c.DistributedLoads.Where(l => l.StartValue != l.EndValue))
                {
                    BlockLoad("carga trapezoidal ou triangular na barra", "A barra elástica espacial do OpenSees só tem carga uniforme (na barra inteira ou num trecho) e carga concentrada; os valores finais de uma carga variável são ignorados.", EntityRef.Member(l.Member.Id));
                }

                foreach (var l in c.DistributedLoads.Where(l => l.StartValue == l.EndValue && !IsFullUniform(l)))
                {
                    switch (PlanOf(l.Member))
                    {
                        case { Kind: ElementKind.ForceBased }:
                            BlockLoad("carga parcial em barra com ligação semirrígida", "No elemento do OpenSees usado para a ligação semirrígida só a carga uniforme na barra inteira é integrada com exatidão.", EntityRef.Member(l.Member.Id));
                            break;
                        case { Kind: ElementKind.Timoshenko }:
                            BlockLoad("carga parcial em barra com deformação por cortante", "A barra de Timoshenko do OpenSees (3.8) só tem carga uniforme na barra inteira.", EntityRef.Member(l.Member.Id));
                            break;
                        case { Kind: ElementKind.Elastic } p when p.ReleaseY != 0 || p.ReleaseZ != 0:
                            BlockLoad("carga parcial em barra com rótula", "Na barra elástica com liberação do OpenSees (3.8) os momentos de engastamento da carga parcial não são liberados: os esforços de extremidade saem errados.", EntityRef.Member(l.Member.Id));
                            break;
                    }
                }

                foreach (var d in c.SupportDisplacements)
                {
                    if (_model.GetSupport(d.Node.Id) is { Axes: not null })
                    {
                        BlockLoad("recalque em apoio inclinado", "A exportação de apoios com eixos próprios ainda não foi implementada.", EntityRef.Support(d.Node.Id));
                    }
                }
            }
        }

        private void PlanAnalyses()
        {
            if (_analyses.Count == 0)
            {
                Block("nenhuma análise pedida", "Informe ao menos uma análise.");
            }

            foreach (var b in _analyses.OfType<BucklingRequest>())
            {
                Block(
                    $"flambagem linear (caso \"{b.LoadCase.Name}\")",
                    "O OpenSees não tem análise de autovalores de flambagem (K + λ·Kg); compare a 2ª ordem (P-Delta) ou use só o Reação.");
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
                    if (offset.Length > 0)
                    {
                        Block("massa consistente em barra com trecho rígido", "A massa consistente do OpenSees não acompanha o trecho rígido da transformação.", offset);
                    }

                    var special = _plans.Where(p => p.MassPerLength != 0 && (p.Kind is ElementKind.ForceBased or ElementKind.Timoshenko || p.ReleaseY != 0 || p.ReleaseZ != 0) && p.Member.Behavior == MemberBehavior.Frame)
                        .Select(p => EntityRef.Member(p.Member.Id)).ToArray();
                    if (special.Length > 0)
                    {
                        Block(
                            "massa consistente em barra com rótula, ligação semirrígida ou deformação por cortante",
                            "A massa consistente do OpenSees usa as funções de forma da barra contínua de Euler-Bernoulli; o Reação condensa as liberações e inclui o cortante.",
                            special);
                    }
                }
            }
        }

        /// <summary>
        /// Rotações de nó sem rigidez: o Reação trava sozinho (e avisa); no OpenSees a matriz ficaria singular. O
        /// script trava as mesmas rotações nos casos que a exportação reconhece: nó só com treliças (as três rotações) e,
        /// no modelo plano, nó em que todas as barras chegam rotuladas (Ry).
        /// </summary>
        private void PlanRotationLocks()
        {
            if (_blocked.Count > 0)
            {
                return;
            }

            var stiff = new HashSet<int>();
            foreach (var p in _plans)
            {
                if (p.Member.Behavior == MemberBehavior.Truss)
                {
                    continue;
                }

                if (!_plane || (p.ReleaseY & 1) == 0)
                {
                    stiff.Add(p.Member.Start.Id);
                }

                if (!_plane || (p.ReleaseY & 2) == 0)
                {
                    stiff.Add(p.Member.End.Id);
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
            foreach (var n in _nodes.Where(n => !stiff.Contains(n.Id) && !constrained.Contains(n.Id)))
            {
                var any = false;
                for (var d = 3; d < 6; d++)
                {
                    var governed = (d == 5 && !_plane && inPlaneRotation.Contains(n.Id)) || (equalRotation.TryGetValue(n.Id, out var mask) && mask[d]);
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

        // ------------------------------------------------------------------------------------------------------------
        // Escrita do script.

        public string Write()
        {
            var w = new StringBuilder();
            void Line(string text = "") => w.Append(text).Append('\n');

            Line("# -*- coding: utf-8 -*-");
            Line($"# Script do OpenSeesPy gerado pelo Reação (ponte OpenSees, formato {FormatVersion}).");
            Line("# Não edite: é gerado de novo a cada análise. Tabela de correspondência: docs/opensees/correspondencia.md.");
            Line($"# Modelo {(_plane ? "plano XZ (exportado como espacial com Uy, Rx e Rz impedidos)" : "espacial")}: {_nodes.Count} nós, {_members.Count} barras.");
            Line("# Unidades: as do modelo (o Reação não converte). Eixos globais e locais iguais aos do Reação.");
            Line("# O OpenSees é um programa externo, com licença própria da Universidade da Califórnia:");
            Line("# https://opensees.berkeley.edu/OpenSees/copyright.php");
            Line("import json");
            Line("import math");
            Line("import platform");
            Line("import sys");
            Line();
            Line("import openseespy.opensees as ops");
            Line();
            Line("SAIDA = sys.argv[1] if len(sys.argv) > 1 else 'resultado.json'");
            Line();
            Line("# Número do Reação -> identificador no OpenSees.");
            Line($"NOS = {{{string.Join(", ", _nodes.Select(n => $"{n.Id}: {_nodeTag[n.Id]}"))}}}");
            Line("# Apoios: nó do Reação -> (nó no OpenSees, graus fixos do apoio, nó do terreno das molas ou None).");
            Line("# A reação é a força do nó nos graus fixos mais a força das molas (a do nó do terreno).");
            Line("APOIOS = {");
            foreach (var s in _model.Supports.OrderBy(s => s.Node.Id))
            {
                Line($"    {s.Node.Id}: ({_nodeTag[s.Node.Id]}, [{string.Join(", ", s.Fixes.Select(x => x ? 1 : 0))}], {(_ground.TryGetValue(s.Node.Id, out var gt) ? gt.ToString(CultureInfo.InvariantCulture) : "None")}),");
            }

            Line("}");
            Line("# Barras: número do Reação -> (identificador, tipo, eixos locais x, y, z do Reação, trecho rígido inicial, final).");
            Line("BARRAS = {");
            foreach (var p in _plans)
            {
                if (p.Kind == ElementKind.Truss)
                {
                    Line($"    {p.Member.Id}: ({p.Tag}, 'trelica', None, None, None),");
                    continue;
                }

                var r = p.Member.LocalAxes();
                string Row(int i) => $"[{F(Clean(r[i, 0]))}, {F(Clean(r[i, 1]))}, {F(Clean(r[i, 2]))}]";
                static string Vector(Vector3 v) => $"[{F(v.X)}, {F(v.Y)}, {F(v.Z)}]";
                Line($"    {p.Member.Id}: ({p.Tag}, 'portico', [{Row(0)}, {Row(1)}, {Row(2)}], {Vector(p.Member.OffsetAtStart)}, {Vector(p.Member.OffsetAtEnd)}),");
            }

            Line("}");
            var modal = _analyses.Select((a, i) => (Analysis: a, Index: i)).Where(x => x.Analysis is ModalRequest).ToArray();
            Line("# Massa das barras em cada análise modal: índice -> (massa do material entra, massa consistente).");
            Line($"MASSA = {{{string.Join(", ", modal.Select(x => { var o = ((ModalRequest)x.Analysis).Options ?? new ModalOptions(); return $"{x.Index}: ({Py(o.MaterialMass)}, {Py(o.Mass == MassFormulation.Consistent)})"; }))}}}");
            Line("# Tolerância do incremento de deslocamento: 1e-12 do tamanho do modelo.");
            Line($"TOLERANCIA = {F(1e-12 * ModelSize())}");
            Line();
            w.Append(Runtime);
            Line();
            WriteModel(Line);
            for (var i = 0; i < _analyses.Count; i++)
            {
                switch (_analyses[i])
                {
                    case StaticAnalysis s:
                        WriteLoadCase(Line, i, s.LoadCase);
                        break;
                    case ModalRequest m:
                        WriteMasses(Line, i, m.Options ?? new ModalOptions());
                        break;
                }
            }

            Line();
            Line("ANALISES = [");
            for (var i = 0; i < _analyses.Count; i++)
            {
                switch (_analyses[i])
                {
                    case StaticAnalysis s:
                        Line($"    lambda: _estatica({i}, {Text(s.Name)}, {Py(s.SecondOrder)}, carga_{i}, RECALQUES_{i}),");
                        break;
                    case ModalRequest m:
                        Line($"    lambda: _modal({i}, {Text(m.Name)}, {m.Modes}, massas_{i}),");
                        break;
                }
            }

            Line("]");
            Line();
            Line("_executa()");
            return w.ToString();
        }

        private void WriteModel(Action<string> line)
        {
            line("def modelo(transformacao, massa, soltos):");
            line("    \"\"\"Monta o modelo. transformacao: 'Linear' ou 'PDelta'; massa: índice da análise modal ou None;");
            line("    soltos: pares (nó, grau) com deslocamento imposto no caso de carga, que não recebem fix.\"\"\"");
            line("    ops.wipe()");
            line("    ops.model('basic', '-ndm', 3, '-ndf', 6)");
            line("    # Nós");
            foreach (var n in _nodes)
            {
                line($"    ops.node({_nodeTag[n.Id]}, {F(n.X)}, {F(n.Y)}, {F(n.Z)})");
            }

            foreach (var (id, ground) in _ground.OrderBy(g => g.Value))
            {
                var n = _model.GetNode(id);
                line($"    ops.node({ground}, {F(n.X)}, {F(n.Y)}, {F(n.Z)})  # terreno das molas do nó {id}");
            }

            line("    # Apoios e graus de liberdade impedidos");
            foreach (var n in _nodes)
            {
                var fix = (bool[])_fixity[n.Id].Clone();
                if (_slaveDofs.TryGetValue(n.Id, out var slave))
                {
                    for (var d = 0; d < 6; d++)
                    {
                        fix[d] &= !slave[d];
                    }
                }

                if (fix.Any(x => x))
                {
                    line($"    _fixa({_nodeTag[n.Id]}, [{string.Join(", ", fix.Select(x => x ? 1 : 0))}], soltos)");
                }
            }

            foreach (var (_, ground) in _ground.OrderBy(g => g.Value))
            {
                line($"    _fixa({ground}, [1, 1, 1, 1, 1, 1], soltos)");
            }

            if (_constraintLines.Count > 0)
            {
                line("    # Restrições entre nós");
                foreach (var c in _constraintLines)
                {
                    line("    " + c);
                }
            }

            var material = 0;
            var section = 0;
            if (_ground.Count > 0)
            {
                line("    # Molas de apoio (zeroLength entre o nó e o terreno, eixos globais)");
                foreach (var (id, ground) in _ground.OrderBy(g => g.Value))
                {
                    var s = _model.GetSupport(id)!;
                    var dirs = Enumerable.Range(0, 6).Where(d => !_fixity[id][d] && s.Springs[d] > 0).ToArray();
                    var mats = new List<int>();
                    foreach (var d in dirs)
                    {
                        line($"    ops.uniaxialMaterial('Elastic', {++material}, {F(s.Springs[d])})  # mola {DofNames[d]} do nó {id}");
                        mats.Add(material);
                    }

                    line($"    ops.element('zeroLength', {_nextElementTag++}, {ground}, {_nodeTag[id]}, '-mat', {string.Join(", ", mats)}, '-dir', {string.Join(", ", dirs.Select(d => d + 1))})");
                }
            }

            line("    # Barras: transformação com o z local do Reação como vetor do plano x-z");
            foreach (var p in _plans)
            {
                var m = p.Member;
                var i = _nodeTag[m.Start.Id];
                var j = _nodeTag[m.End.Id];
                var e = m.Material.ElasticModulus;
                if (p.Kind == ElementKind.Truss)
                {
                    line($"    ops.uniaxialMaterial('Elastic', {++material}, {F(e)})");
                    line($"    ops.element('Truss', {p.Tag}, {i}, {j}, {F(p.A)}, {material}, *_massa_trelica(massa, {F(p.MassPerLength)}))");
                    continue;
                }

                var axes = m.LocalAxes();
                var offset = m.OffsetAtStart.IsZero && m.OffsetAtEnd.IsZero
                    ? string.Empty
                    : $", '-jntOffset', {F(m.OffsetAtStart.X)}, {F(m.OffsetAtStart.Y)}, {F(m.OffsetAtStart.Z)}, {F(m.OffsetAtEnd.X)}, {F(m.OffsetAtEnd.Y)}, {F(m.OffsetAtEnd.Z)}";
                line($"    ops.geomTransf(transformacao, {p.Tag}, {F(Clean(axes[2, 0]))}, {F(Clean(axes[2, 1]))}, {F(Clean(axes[2, 2]))}{offset})");
                switch (p.Kind)
                {
                    case ElementKind.Elastic:
                        var release = (p.ReleaseZ != 0 ? $", '-releasez', {p.ReleaseZ}" : string.Empty) + (p.ReleaseY != 0 ? $", '-releasey', {p.ReleaseY}" : string.Empty);
                        line($"    ops.element('elasticBeamColumn', {p.Tag}, {i}, {j}, {F(p.A)}, {F(e)}, {F(p.G)}, {F(p.J)}, {F(p.Iy)}, {F(p.Iz)}, {p.Tag}, *_massa_barra(massa, {F(p.MassPerLength)}){release})");
                        break;
                    case ElementKind.Timoshenko:
                        line($"    ops.element('ElasticTimoshenkoBeam', {p.Tag}, {i}, {j}, {F(e)}, {F(p.G)}, {F(p.A)}, {F(p.J)}, {F(p.Iy)}, {F(p.Iz)}, {F(p.Asy)}, {F(p.Asz)}, {p.Tag}, *_massa_barra(massa, {F(p.MassPerLength)}))");
                        break;
                    case ElementKind.ForceBased:
                        // Mola de ponta exata: um ponto de integração na ponta só com a flexibilidade da mola (peso 1,
                        // rigidez de seção k·L), mais três pontos de Gauss-Legendre com a seção elástica.
                        var length = m.Length;
                        line($"    ops.section('Elastic', {++section}, {F(e)}, {F(p.A)}, {F(p.Iz)}, {F(p.Iy)}, {F(p.G)}, {F(p.J)})");
                        var elastic = section;
                        int EndSection(double? ky, double? kz, string end)
                        {
                            if (ky is null && kz is null)
                            {
                                return 0;
                            }

                            var parts = new List<string>();
                            if (ky is not null)
                            {
                                line($"    ops.uniaxialMaterial('Elastic', {++material}, {F(ky.Value * length)})  # mola My {end} da barra {m.Id}: k·L");
                                parts.Add($"{material}, 'My'");
                            }

                            if (kz is not null)
                            {
                                line($"    ops.uniaxialMaterial('Elastic', {++material}, {F(kz.Value * length)})  # mola Mz {end} da barra {m.Id}: k·L");
                                parts.Add($"{material}, 'Mz'");
                            }

                            line($"    ops.section('Aggregator', {++section}, {string.Join(", ", parts)})");
                            return section;
                        }

                        var start = EndSection(p.Springs[0], p.Springs[1], "inicial");
                        var end = EndSection(p.Springs[2], p.Springs[3], "final");
                        var sections = new List<int>();
                        var points = new List<string>();
                        var weights = new List<string>();
                        if (start != 0)
                        {
                            sections.Add(start);
                            points.Add("0.0");
                            weights.Add("1.0");
                        }

                        sections.AddRange(new[] { elastic, elastic, elastic });
                        points.AddRange(new[] { "GAUSS[0]", "GAUSS[1]", "GAUSS[2]" });
                        weights.AddRange(new[] { "PESOS[0]", "PESOS[1]", "PESOS[2]" });
                        if (end != 0)
                        {
                            sections.Add(end);
                            points.Add("1.0");
                            weights.Add("1.0");
                        }

                        line($"    ops.beamIntegration('UserDefined', {p.Tag}, {sections.Count}, {string.Join(", ", sections)}, {string.Join(", ", points)}, {string.Join(", ", weights)})");
                        line($"    ops.element('forceBeamColumn', {p.Tag}, {i}, {j}, {p.Tag}, {p.Tag}, *_massa_barra(massa, {F(p.MassPerLength)}, False))");
                        break;
                }
            }

            line(string.Empty);
        }

        private void WriteLoadCase(Action<string> line, int index, LoadCase c)
        {
            line(string.Empty);
            line($"def carga_{index}():");
            line($"    \"\"\"Caso de carga {Comment(c.Name)}.\"\"\"");
            var count = 0;
            var nodal = new SortedDictionary<int, double[]>();
            foreach (var l in c.NodalLoads)
            {
                var v = nodal.TryGetValue(l.Node.Id, out var existing) ? existing : nodal[l.Node.Id] = new double[6];
                var add = new[] { l.Fx, l.Fy, l.Fz, l.Mx, l.My, l.Mz };
                for (var d = 0; d < 6; d++)
                {
                    v[d] += _plane && d is 1 or 3 or 5 ? 0 : add[d];
                }
            }

            foreach (var (id, v) in nodal.Where(n => n.Value.Any(x => x != 0)))
            {
                line($"    ops.load({_nodeTag[id]}, {string.Join(", ", v.Select(F))})");
                count++;
            }

            foreach (var p in _plans.Where(p => p.Kind != ElementKind.Truss))
            {
                var m = p.Member;
                var axes = m.LocalAxes();
                var length = m.Length;

                // Componentes locais (x, y, z) de uma carga de valor unitário na direção dada.
                double[] Local(LoadDirection direction, bool projected)
                {
                    var k = (int)direction;
                    if (k < 3)
                    {
                        var unit = new double[3];
                        unit[k] = 1;
                        return unit;
                    }

                    k -= 3;
                    var factor = projected ? Math.Sqrt(Math.Max(0, 1 - axes[0, k] * axes[0, k])) : 1.0;
                    return new[] { Clean(axes[0, k]) * factor, Clean(axes[1, k]) * factor, Clean(axes[2, k]) * factor };
                }

                var uniform = new double[3];
                void AddUniform(double[] unit, double value)
                {
                    for (var d = 0; d < 3; d++)
                    {
                        uniform[d] += unit[d] * value;
                    }
                }

                if (c.IncludeSelfWeight)
                {
                    AddUniform(Local(LoadDirection.GlobalZ, false), -m.Material.UnitWeight * m.Section.Area * c.SelfWeightFactor);
                }

                foreach (var l in c.UniformLoads.Where(l => ReferenceEquals(l.Member, m)))
                {
                    AddUniform(Local(l.Direction, l.Projected), l.Value);
                }

                foreach (var l in c.DistributedLoads.Where(l => ReferenceEquals(l.Member, m) && IsFullUniform(l)))
                {
                    AddUniform(Local(l.Direction, l.Projected), l.StartValue);
                }

                if (uniform.Any(x => x != 0))
                {
                    line($"    ops.eleLoad('-ele', {p.Tag}, '-type', '-beamUniform', {F(uniform[1])}, {F(uniform[2])}, {F(uniform[0])})");
                    count++;
                }

                foreach (var l in c.DistributedLoads.Where(l => ReferenceEquals(l.Member, m) && !IsFullUniform(l)))
                {
                    var u = Local(l.Direction, l.Projected);
                    var a = l.StartPosition / length;
                    var b = (l.EndPosition ?? length) / length;
                    if (l.StartValue == 0 || b <= a)
                    {
                        continue;
                    }

                    line($"    ops.eleLoad('-ele', {p.Tag}, '-type', '-beamUniform', {F(u[1] * l.StartValue)}, {F(u[2] * l.StartValue)}, {F(u[0] * l.StartValue)}, {F(a)}, {F(b)})");
                    count++;
                }

                foreach (var l in c.PointLoads.Where(l => ReferenceEquals(l.Member, m) && l.Value != 0))
                {
                    var u = Local(l.Direction, false);
                    line($"    ops.eleLoad('-ele', {p.Tag}, '-type', '-beamPoint', {F(u[1] * l.Value)}, {F(u[2] * l.Value)}, {F(l.Position / length)}, {F(u[0] * l.Value)})");
                    count++;
                }
            }

            // Recalques: deslocamento imposto no grau fixo do nó ou, com mola, no terreno da mola.
            var released = new List<string>();
            foreach (var d in c.SupportDisplacements.OrderBy(d => d.Node.Id))
            {
                var support = _model.GetSupport(d.Node.Id);
                if (support is null)
                {
                    continue;
                }

                for (var k = 0; k < 6; k++)
                {
                    if (d.Values[k] == 0 || (_plane && k is 1 or 3 or 5))
                    {
                        continue;
                    }

                    int tag;
                    if (support.Fixes[k])
                    {
                        tag = _nodeTag[d.Node.Id];
                    }
                    else if (support.Springs[k] > 0)
                    {
                        tag = _ground[d.Node.Id];
                    }
                    else
                    {
                        continue; // grau sem apoio nem mola: o Reação também ignora (RECALQUE_IGNORADO)
                    }

                    line($"    ops.sp({tag}, {k + 1}, {F(d.Values[k])})  # recalque {DofNames[k]} do nó {d.Node.Id}");
                    released.Add($"({tag}, {k + 1})");
                    count++;
                }
            }

            if (count == 0)
            {
                line("    pass");
            }

            line(string.Empty);
            line($"RECALQUES_{index} = {{{string.Join(", ", released)}}}");
        }

        private void WriteMasses(Action<string> line, int index, ModalOptions options)
        {
            line(string.Empty);
            line($"def massas_{index}():");
            line("    \"\"\"Massas concentradas nos nós desta análise modal.\"\"\"");
            var masses = new SortedDictionary<int, double[]>();
            foreach (var m in options.NodalMasses)
            {
                var v = masses.TryGetValue(m.Node.Id, out var existing) ? existing : masses[m.Node.Id] = new double[6];
                var add = m.Values;
                for (var d = 0; d < 6; d++)
                {
                    v[d] += _plane && d is 1 or 3 or 5 ? 0 : add[d];
                }
            }

            var count = 0;
            foreach (var (id, v) in masses.Where(m => m.Value.Any(x => x != 0)))
            {
                line($"    ops.mass({_nodeTag[id]}, {string.Join(", ", v.Select(F))})");
                count++;
            }

            if (count == 0)
            {
                line("    pass");
            }
        }

        private double ModelSize()
        {
            double Span(Func<Node, double> c) => _nodes.Count == 0 ? 0 : _nodes.Max(c) - _nodes.Min(c);
            var size = Math.Sqrt(Span(n => n.X) * Span(n => n.X) + Span(n => n.Y) * Span(n => n.Y) + Span(n => n.Z) * Span(n => n.Z));
            return size > 0 ? size : 1.0;
        }

        private static double Clean(double cosine) => Math.Abs(cosine) < 1e-15 ? 0.0 : cosine;

        private static string Py(bool value) => value ? "True" : "False";

        /// <summary>Número em Python, com todos os algarismos (ida e volta exata).</summary>
        private static string F(double value)
        {
            if (!double.IsFinite(value))
            {
                throw new InvalidOperationException("Valor não finito no modelo exportado.");
            }

            var text = value.ToString("R", CultureInfo.InvariantCulture);
            return text.Contains('.') || text.Contains('E') ? text : text + ".0";
        }

        /// <summary>Texto como literal de cadeia do Python (as sequências de escape do JSON valem nos dois).</summary>
        private static string Text(string value) => JsonSerializer.Serialize(value, TextOptions);

        private static string Comment(string value) => value.Replace('\n', ' ').Replace('\r', ' ').Replace("\"\"\"", "'''");
    }

    /// <summary>Parte fixa do script: funções que rodam as análises e gravam o JSON de resultados.</summary>
    private const string Runtime = """
GAUSS = [0.5 - math.sqrt(0.6) / 2.0, 0.5, 0.5 + math.sqrt(0.6) / 2.0]
PESOS = [5.0 / 18.0, 8.0 / 18.0, 5.0 / 18.0]


def _fixa(no, graus, soltos):
    graus = [0 if (no, k + 1) in soltos else g for k, g in enumerate(graus)]
    if any(graus):
        ops.fix(no, *graus)


def _massa_barra(massa, por_comprimento, aceita_consistente=True):
    if massa is None or not MASSA[massa][0] or por_comprimento == 0.0:
        return []
    return ['-mass', por_comprimento] + (['-cMass'] if MASSA[massa][1] and aceita_consistente else [])


def _massa_trelica(massa, por_comprimento):
    if massa is None or not MASSA[massa][0] or por_comprimento == 0.0:
        return []
    return ['-rho', por_comprimento, '-cMass', 1 if MASSA[massa][1] else 0]


def _ponta(forca, momento, eixos, trecho):
    # Esforços de uma ponta na convenção do Reação: força e momento que o nó aplica na barra (eixos globais, do
    # globalForce), levados do nó ao fim do trecho rígido e projetados nos eixos locais da barra indeformada.
    momento = [momento[0] - (trecho[1] * forca[2] - trecho[2] * forca[1]),
               momento[1] - (trecho[2] * forca[0] - trecho[0] * forca[2]),
               momento[2] - (trecho[0] * forca[1] - trecho[1] * forca[0])]
    return ([sum(eixos[i][k] * forca[k] for k in range(3)) for i in range(3)]
            + [sum(eixos[i][k] * momento[k] for k in range(3)) for i in range(3)])


def _finito(valores):
    return all(math.isfinite(v) for v in valores)


def _estatica(indice, nome, segunda_ordem, carga, soltos):
    modelo('PDelta' if segunda_ordem else 'Linear', None, soltos)
    ops.timeSeries('Linear', 1)
    ops.pattern('Plain', 1, 1)
    carga()
    ops.constraints('Transformation')
    ops.numberer('RCM')
    ops.system('UmfPack')
    # Newton mesmo na análise linear: o elemento formulado em forças (ligação semirrígida) só leva a carga de barra
    # ao equilíbrio depois da primeira atualização de estado. Na análise linear converge na segunda iteração.
    ops.test('NormDispIncr', TOLERANCIA, 50)
    ops.algorithm('Newton')
    ops.integrator('LoadControl', 1.0)
    ops.analysis('Static')
    retorno = ops.analyze(1)
    if retorno != 0:
        raise RuntimeError('analyze devolveu %d (sistema singular ou sem convergência)' % retorno)
    ops.reactions()
    nos = {str(n): [float(v) for v in ops.nodeDisp(t)] for n, t in NOS.items()}
    if not all(_finito(v) for v in nos.values()):
        raise RuntimeError('deslocamento não finito (estrutura instável ou mecanismo)')
    reacoes = {}
    for n, (t, fixos, terreno) in APOIOS.items():
        soma = [float(r) if f else 0.0 for r, f in zip(ops.nodeReaction(t), fixos)]
        if terreno is not None:
            soma = [a + float(b) for a, b in zip(soma, ops.nodeReaction(terreno))]
        reacoes[str(n)] = soma
    barras = {}
    for b, (t, tipo, eixos, inicio, fim) in BARRAS.items():
        if tipo == 'trelica':
            axial = float(ops.eleResponse(t, 'axialForce')[0])
            barras[str(b)] = [-axial, 0.0, 0.0, 0.0, 0.0, 0.0, axial, 0.0, 0.0, 0.0, 0.0, 0.0]
        else:
            g = [float(v) for v in ops.eleResponse(t, 'globalForce')]
            barras[str(b)] = _ponta(g[0:3], g[3:6], eixos, inicio) + _ponta(g[6:9], g[9:12], eixos, fim)
    return {'indice': indice, 'nome': nome, 'tipo': 'estatica', 'segunda_ordem': segunda_ordem, 'ok': True,
            'nos': nos, 'reacoes': reacoes, 'barras': barras, 'avisos': []}


def _modal(indice, nome, modos, massas):
    modelo('Linear', indice, ())
    massas()
    ops.constraints('Transformation')
    ops.numberer('RCM')
    avisos = []
    try:
        autovalores = ops.eigen(modos)
    except Exception:
        autovalores = []
    if len(autovalores) != modos or not all(math.isfinite(v) and v > 0.0 for v in autovalores):
        avisos.append('solver_completo')
        autovalores = ops.eigen('-fullGenLapack', modos)
    if len(autovalores) != modos or not all(math.isfinite(v) and v > 0.0 for v in autovalores):
        raise RuntimeError('eigen não devolveu %d autovalores positivos: %r' % (modos, list(autovalores)))
    formas = [{str(n): [float(v) for v in ops.nodeEigenvector(t, k + 1)] for n, t in NOS.items()} for k in range(modos)]
    if not all(_finito(v) for forma in formas for v in forma.values()):
        raise RuntimeError('forma de modo não finita (estrutura instável ou sem massa suficiente)')
    return {'indice': indice, 'nome': nome, 'tipo': 'modal', 'ok': True,
            'autovalores': [float(v) for v in autovalores], 'modos': formas, 'avisos': avisos}


def _versoes():
    try:
        from importlib.metadata import version
        pacote = version('openseespy')
    except Exception:
        pacote = None
    return {'opensees': str(ops.version()), 'openseespy': pacote, 'python': platform.python_version()}


def _executa():
    resultado = {'formato': 1, 'motor': _versoes(), 'analises': []}
    for indice, analise in enumerate(ANALISES):
        try:
            resultado['analises'].append(analise())
        except Exception as erro:  # o erro de uma análise não derruba as outras
            resultado['analises'].append({'indice': indice, 'ok': False, 'erro': '%s: %s' % (type(erro).__name__, erro)})
    ops.wipe()
    with open(SAIDA, 'w', encoding='utf-8') as arquivo:
        json.dump(resultado, arquivo, allow_nan=False)

""";
}
