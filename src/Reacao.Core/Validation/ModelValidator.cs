using Reacao.Core.Diagnostics;
using Reacao.Core.Model;

namespace Reacao.Core.Validation;

public enum IssueSeverity
{
    /// <summary>Impede o cálculo.</summary>
    Error,

    /// <summary>O cálculo roda, mas o resultado pode não ser o esperado.</summary>
    Warning,
}

/// <summary>
/// Problema encontrado na verificação do modelo. <see cref="Code"/> é a categoria (vários textos podem ter a mesma);
/// <see cref="Diagnostic"/> traz o código de cada texto, os argumentos e os elementos envolvidos.
/// </summary>
public sealed record ModelIssue(IssueSeverity Severity, string Code, string Message)
{
    private readonly Diagnostic? _diagnostic;

    /// <summary>Diagnóstico estruturado; sem um próprio, o código é <see cref="Code"/> e o texto, <see cref="Message"/>.</summary>
    public Diagnostic Diagnostic
    {
        get => _diagnostic ?? new Diagnostic(Code, Message);
        init => _diagnostic = value;
    }
}

/// <summary>
/// Verificação do modelo antes do cálculo (galho "Modelo → Verificação do modelo" do mapa mental).
/// Mecanismos são detectados pelo solver, durante a fatoração da matriz de rigidez.
/// </summary>
public static partial class ModelValidator
{
    /// <summary>Tolerância geométrica para nós coincidentes e barras de comprimento nulo.</summary>
    public const double GeometricTolerance = 1e-9;

    /// <summary>Maior coordenada aceita (10 000 km em metros): acima dela é erro de digitação ou de unidade.</summary>
    public const double MaximumCoordinate = 1e7;

    private static readonly string[] ForceNames = { "normal", "cortante em y", "cortante em z", "torção" };

    /// <summary>Esforço no argumento "esforco" dos diagnósticos (ver docs/diagnosticos.md).</summary>
    private static readonly string[] ForceCodes = { "N", "Vy", "Vz", "T" };

    /// <summary>Problema com a categoria de sempre e o diagnóstico com código próprio, argumentos e elementos.</summary>
    private static ModelIssue Issue(IssueSeverity severity, string category, string code, string message, params DiagnosticPart[] parts) =>
        new(severity, category, message) { Diagnostic = Diagnostic.Create(code, message, parts) };

    public static IReadOnlyList<ModelIssue> Validate(StructuralModel model)
    {
        const double tol = GeometricTolerance;
        var plane = model.Space == ModelSpace.PlaneXZ;
        var issues = new List<ModelIssue>();

        // A laje desenhada só vira cascas no cálculo: laje sobre apoios, sem barras, é um modelo.
        if (model.Members.Count == 0 && model.Shells.Count == 0 && model.Solids.Count == 0 && model.Plates.Count == 0)
        {
            issues.Add(Issue(IssueSeverity.Error, "MODELO_VAZIO", "MODELO_VAZIO", "O modelo não tem barras, cascas nem sólidos."));
        }

        foreach (var shell in model.Shells)
        {
            if (model.Space == ModelSpace.PlaneXZ)
            {
                issues.Add(Issue(IssueSeverity.Error, "CASCA_INVALIDA", "CASCA_EM_MODELO_PLANO", $"A casca {shell.Id} está num modelo plano: cascas só entram no modelo espacial.", EntityRef.Shell(shell.Id)));
            }

            // Com ortotropia completa a rigidez vem só de E1, E2, ν12, G12, G13 e G23: E e G isótropos não são exigidos.
            var isotropic = shell.Orthotropy is null;
            if (!(shell.Thickness > 0) || (isotropic && (!(shell.Material.ElasticModulus > 0) || !(shell.Material.ShearModulus > 0))))
            {
                issues.Add(Issue(IssueSeverity.Error, "CASCA_INVALIDA", isotropic ? "CASCA_ESPESSURA_E_G" : "CASCA_ESPESSURA", $"A casca {shell.Id} precisa de espessura{(isotropic ? ", E e G" : "")} positivos.", EntityRef.Shell(shell.Id)));
            }
            else if (isotropic && !IsotropicPoisson(shell.PoissonRatio))
            {
                issues.Add(Issue(IssueSeverity.Error, "CASCA_INVALIDA", "CASCA_POISSON_INVALIDO", $"A casca {shell.Id} tem E e G incompatíveis com material isotrópico (−1 < ν < 0,5; ν = E/2G − 1 = {shell.PoissonRatio:F3}).", EntityRef.Shell(shell.Id), ("nu", shell.PoissonRatio)));
            }

            if (shell.Orthotropy is { } o && !(o.E1 > 0 && o.E2 > 0 && o.G12 > 0 && o.G13 > 0 && o.G23 > 0
                && double.IsFinite(o.E1 + o.E2 + o.G12 + o.G13 + o.G23 + o.Nu12) && o.Nu12 * o.Nu12 * o.E2 / o.E1 < 1))
            {
                issues.Add(Issue(IssueSeverity.Error, "CASCA_INVALIDA", "CASCA_ORTOTROPIA_INVALIDA", $"A casca {shell.Id} tem material ortotrópico inválido (módulos positivos, ν12²·E2/E1 < 1).", EntityRef.Shell(shell.Id)));
            }

            if (shell.Modifiers is { } sm && (sm.Membrane <= 0 || sm.Bending <= 0 || sm.Shear <= 0))
            {
                issues.Add(Issue(IssueSeverity.Error, "CASCA_INVALIDA", "CASCA_FATOR_DE_RIGIDEZ", $"A casca {shell.Id} tem fator de rigidez nulo ou negativo.", EntityRef.Shell(shell.Id)));
            }

            if (shell.BendingThickness is <= 0)
            {
                issues.Add(Issue(IssueSeverity.Error, "CASCA_INVALIDA", "CASCA_ESPESSURA_DE_FLEXAO", $"A casca {shell.Id} tem espessura de flexão nula ou negativa.", EntityRef.Shell(shell.Id)));
            }

            if (shell.MaterialDirection is { } direction && shell.Orthotropy is not null)
            {
                var (_, _, ez, _) = shell.LocalAxes();
                var inPlane = direction - ez * Vector3.Dot(direction, ez);
                if (inPlane.Length <= 1e-9 * Math.Max(1.0, direction.Length))
                {
                    issues.Add(Issue(IssueSeverity.Error, "CASCA_INVALIDA", "CASCA_DIRECAO_DO_MATERIAL", $"A direção do material da casca {shell.Id} é nula ou normal ao elemento.", EntityRef.Shell(shell.Id)));
                }
            }

            if (shell.Nodes.Select(n => n.Id).Distinct().Count() < shell.Nodes.Count || !(shell.Area > 0))
            {
                issues.Add(Issue(IssueSeverity.Error, "CASCA_INVALIDA", "CASCA_DEGENERADA", $"A casca {shell.Id} precisa de nós diferentes e área positiva.", EntityRef.Shell(shell.Id)));
                continue;
            }

            if (shell.MinimumJacobianRatio() is var shellJacobian && !(shellJacobian > JacobianTolerance))
            {
                issues.Add(Issue(IssueSeverity.Error, "CASCA_INVALIDA", "CASCA_JACOBIANO",
                    $"A casca {shell.Id} tem canto reentrante, degenerado ou invertido (jacobiano mínimo {shellJacobian:G3} do médio): o mapeamento bilinear perde a positividade. Corrija a ordem dos nós ou divida o elemento.", EntityRef.Shell(shell.Id), ("jacobiano", shellJacobian)));
            }

            // Empenamento: distância dos nós ao plano médio, em relação ao tamanho do elemento.
            var (_, _, normal, center) = shell.LocalAxes();
            var warp = shell.Nodes.Max(n => Math.Abs(Vector3.Dot(new Vector3(n.X, n.Y, n.Z) - center, normal)));
            if (warp > 0.02 * Math.Sqrt(shell.Area))
            {
                issues.Add(Issue(IssueSeverity.Warning, "CASCA_EMPENADA", "CASCA_EMPENADA", $"A casca {shell.Id} não é plana (os nós saem {warp:G3} do plano médio): o elemento é plano e o resultado perde precisão. Divida em elementos menores.", EntityRef.Shell(shell.Id), ("empenamento", warp)));
            }
        }

        if (model.Supports.Count == 0 && model.Plates.All(p => p.FoundationModulus is null))
        {
            issues.Add(Issue(IssueSeverity.Error, "SEM_APOIOS", "SEM_APOIOS", "O modelo não tem apoios."));
        }

        var nodes = model.Nodes.ToList();
        // A negação pega também NaN. Com coordenada absurda as conferências seguintes não têm sentido (nem acabam): para aqui.
        var far = nodes.Where(n => !(Math.Abs(n.X) <= MaximumCoordinate && Math.Abs(n.Y) <= MaximumCoordinate && Math.Abs(n.Z) <= MaximumCoordinate)).ToList();
        foreach (var node in far)
        {
            issues.Add(Issue(IssueSeverity.Error, "NO_INVALIDO", "NO_COORDENADA_INVALIDA", $"O nó {node.Id} tem coordenada que não é um número finito ou é grande demais. Confira a unidade.", EntityRef.Node(node.Id)));
        }

        if (far.Count > 0)
        {
            return issues;
        }

        foreach (var solid in model.Solids)
        {
            if (plane)
            {
                issues.Add(Issue(IssueSeverity.Error, "SOLIDO_INVALIDO", "SOLIDO_EM_MODELO_PLANO", $"O sólido {solid.Id} está num modelo plano: sólidos só entram no modelo espacial.", EntityRef.Solid(solid.Id)));
            }

            if (!(solid.Material.ElasticModulus > 0) || !(solid.Material.ShearModulus > 0) || !IsotropicPoisson(solid.PoissonRatio))
            {
                issues.Add(Issue(IssueSeverity.Error, "SOLIDO_INVALIDO", "SOLIDO_MATERIAL_INVALIDO", $"O sólido {solid.Id} precisa de E e G positivos e compatíveis com material isotrópico (−1 < ν < 0,5).", EntityRef.Solid(solid.Id)));
            }

            if (solid.Nodes.Select(n => n.Id).Distinct().Count() < solid.Nodes.Count || !(solid.Volume > 0))
            {
                issues.Add(Issue(IssueSeverity.Error, "SOLIDO_INVALIDO", "SOLIDO_DEGENERADO", $"O sólido {solid.Id} tem nós repetidos ou volume negativo (confira a ordem dos nós).", EntityRef.Solid(solid.Id)));
            }
            else if (solid.MinimumJacobianRatio() is var solidJacobian && !(solidJacobian > JacobianTolerance))
            {
                issues.Add(Issue(IssueSeverity.Error, "SOLIDO_INVALIDO", "SOLIDO_JACOBIANO",
                    $"O sólido {solid.Id} tem jacobiano nulo ou negativo num nó ou ponto de integração (mínimo {solidJacobian:G3} do ideal), embora o volume seja positivo: elemento distorcido demais ou invertido em parte.", EntityRef.Solid(solid.Id), ("jacobiano", solidJacobian)));
            }
        }

        // Só compara nós vizinhos na projeção sobre uma direção oblíqua (nós na mesma posição têm a mesma projeção):
        // comparar cada nó com todos os outros pesava em modelo grande.
        var along = nodes.Select(n => n.X + Math.Sqrt(2) * n.Y + Math.Sqrt(3) * n.Z).ToArray();
        var sorted = Enumerable.Range(0, nodes.Count).OrderBy(i => along[i]).ToArray();
        var rank = new int[nodes.Count];
        for (var r = 0; r < sorted.Length; r++)
        {
            rank[sorted[r]] = r;
        }

        IEnumerable<int> Near(int i)
        {
            bool InReach(int r) => r >= 0 && r < sorted.Length && Math.Abs(along[sorted[r]] - along[i]) < 5 * tol;
            var near = new List<int>();
            for (var r = rank[i] - 1; InReach(r); r--)
            {
                near.Add(sorted[r]);
            }

            for (var r = rank[i] + 1; InReach(r); r++)
            {
                near.Add(sorted[r]);
            }

            return near.Where(j => j > i).Order();
        }

        var tied = new HashSet<(int, int)>();
        for (var i = 0; i < nodes.Count; i++)
        {
            if (i == 0)
            {
                // Nós na mesma posição são aceitos quando uma igualdade ou um corpo rígido os liga (junta, rótula).
                foreach (var group in model.EqualConstraints.Select(c => c.Nodes).Concat(model.RigidBodies.Select(c => c.Nodes)))
                {
                    for (var a = 0; a < group.Count; a++)
                    {
                        for (var b = a + 1; b < group.Count; b++)
                        {
                            tied.Add((Math.Min(group[a].Id, group[b].Id), Math.Max(group[a].Id, group[b].Id)));
                        }
                    }
                }
            }

            if (plane && Math.Abs(nodes[i].Y) > tol)
            {
                issues.Add(Issue(IssueSeverity.Error, "FORA_DO_PLANO", "NO_FORA_DO_PLANO",
                    $"O nó {nodes[i].Id} está fora do plano XZ (Y ≠ 0) num modelo plano.", EntityRef.Node(nodes[i].Id)));
            }

            foreach (var j in Near(i))
            {
                if (Math.Abs(nodes[i].X - nodes[j].X) < tol &&
                    Math.Abs(nodes[i].Y - nodes[j].Y) < tol &&
                    Math.Abs(nodes[i].Z - nodes[j].Z) < tol &&
                    !tied.Contains((Math.Min(nodes[i].Id, nodes[j].Id), Math.Max(nodes[i].Id, nodes[j].Id))))
                {
                    issues.Add(Issue(IssueSeverity.Error, "NOS_COINCIDENTES", "NOS_COINCIDENTES",
                        $"Os nós {nodes[i].Id} e {nodes[j].Id} estão na mesma posição.", EntityRef.Node(nodes[i].Id), EntityRef.Node(nodes[j].Id)));
                }
            }
        }

        var connected = new HashSet<int>();
        var memberKeys = new Dictionary<(int, int), List<Member>>();
        foreach (var m in model.Members)
        {
            connected.Add(m.Start.Id);
            connected.Add(m.End.Id);
            ValidateMember(m, plane, issues);

            var key = m.Start.Id < m.End.Id ? (m.Start.Id, m.End.Id) : (m.End.Id, m.Start.Id);
            if (!memberKeys.TryGetValue(key, out var siblings))
            {
                memberKeys[key] = siblings = [];
            }

            siblings.Add(m);
            if (siblings.Count > 1 && siblings.SkipLast(1).Any(o => !OnDifferentAxes(o, m)))
            {
                issues.Add(Issue(IssueSeverity.Warning, "BARRAS_SOBREPOSTAS", "BARRAS_SOBREPOSTAS",
                    $"Há mais de uma barra entre os nós {key.Item1} e {key.Item2}.", EntityRef.Node(key.Item1), EntityRef.Node(key.Item2)));
            }
        }

        foreach (var n in model.Solids.SelectMany(x => x.Nodes))
        {
            connected.Add(n.Id);
        }

        foreach (var shell in model.Shells)
        {
            foreach (var n in shell.Nodes)
            {
                connected.Add(n.Id);
            }
        }

        ValidateConnectivity(model, connected, issues);
        CoarseEccentricMembers(model, memberKeys, issues);

        foreach (var n in nodes.Where(n => !connected.Contains(n.Id) && !model.Plates.Any(p => OnPlate(p, n))))
        {
            issues.Add(Issue(IssueSeverity.Warning, "NO_SOLTO", "NO_SOLTO", $"O nó {n.Id} não está ligado a nenhuma barra nem casca.", EntityRef.Node(n.Id)));
        }

        foreach (var s in model.Supports)
        {
            ValidateSupport(s, plane, issues);
        }


        // Igualdades e corpos rígidos: um nó dependente só pode depender de um mestre, e um mestre não pode depender
        // de outro nó (sem encadeamento).
        var masters = new HashSet<int>();
        var dependents = new Dictionary<int, bool[]>();
        void Depend(string kind, string name, IReadOnlyList<Node> group, IReadOnlyList<bool> dofs)
        {
            if (group.Count < 2 || group.Select(n => n.Id).Distinct().Count() < group.Count)
            {
                issues.Add(Issue(IssueSeverity.Error, "RESTRICAO_INVALIDA", "RESTRICAO_POUCOS_NOS", $"{kind} \"{name}\" precisa de pelo menos dois nós diferentes.", ("tipo", kind.Contains("igualdade") ? "igualdade" : "corpo_rigido"), ("nome", name)));
                return;
            }

            masters.Add(group[0].Id);
            foreach (var n in group.Skip(1))
            {
                if (!dependents.TryGetValue(n.Id, out var taken))
                {
                    dependents[n.Id] = taken = new bool[6];
                }

                for (var c = 0; c < 6; c++)
                {
                    if (!dofs[c])
                    {
                        continue;
                    }

                    if (taken[c])
                    {
                        issues.Add(Issue(IssueSeverity.Error, "RESTRICAO_INVALIDA", "RESTRICAO_DEPENDENCIA_DUPLA", $"O nó {n.Id} depende de mais de um nó no mesmo grau de liberdade ({kind.ToLowerInvariant()} \"{name}\").", EntityRef.Node(n.Id), ("tipo", kind.Contains("igualdade") ? "igualdade" : "corpo_rigido"), ("nome", name)));
                    }

                    taken[c] = true;
                    if (model.GetSupport(n.Id) is { } support && (support.Fixes[c] || support.Springs[c] != 0 || support.Axes is not null))
                    {
                        issues.Add(Issue(IssueSeverity.Error, "RESTRICAO_INVALIDA", "RESTRICAO_DEPENDENTE_APOIADO", $"O nó dependente {n.Id} ({kind.ToLowerInvariant()} \"{name}\") tem apoio ou mola no grau de liberdade que a restrição governa: apoie o primeiro nó da restrição.", EntityRef.Node(n.Id), ("tipo", kind.Contains("igualdade") ? "igualdade" : "corpo_rigido"), ("nome", name)));
                    }
                }
            }
        }

        var all6 = new[] { true, true, true, true, true, true };
        foreach (var c in model.EqualConstraints)
        {
            Depend("A igualdade", c.Name, c.Nodes, c.Dofs);
        }

        foreach (var c in model.RigidBodies)
        {
            Depend("O corpo rígido", c.Name, c.Nodes, all6);
        }

        foreach (var d in model.Diaphragms.Where(d => d.Nodes.Count >= 2))
        {
            masters.Add(d.Nodes[0].Id);
            foreach (var n in d.Nodes.Skip(1))
            {
                if (dependents.TryGetValue(n.Id, out var taken) && (taken[0] || taken[1] || taken[5]))
                {
                    issues.Add(Issue(IssueSeverity.Error, "RESTRICAO_INVALIDA", "RESTRICAO_DIAFRAGMA_E_OUTRA", $"O nó {n.Id} está num diafragma e em outra restrição nos mesmos graus de liberdade.", EntityRef.Node(n.Id)));
                }
            }
        }

        foreach (var id in masters.Where(dependents.ContainsKey))
        {
            issues.Add(Issue(IssueSeverity.Error, "RESTRICAO_INVALIDA", "RESTRICAO_ENCADEADA", $"O nó {id} é o primeiro nó de uma restrição e depende de outra: restrições encadeadas não são aceitas. Use o mesmo nó de referência.", EntityRef.Node(id)));
        }

        // Diafragmas rígidos
        var inDiaphragm = new HashSet<int>();
        foreach (var d in model.Diaphragms)
        {
            if (d.Nodes.Count < 2)
            {
                issues.Add(Issue(IssueSeverity.Error, "DIAFRAGMA_INVALIDO", "DIAFRAGMA_POUCOS_NOS", $"O diafragma \"{d.Name}\" precisa de pelo menos dois nós.", ("nome", d.Name)));
                continue;
            }

            var z0 = d.Nodes[0].Z;
            var span = d.Nodes.Max(n => Math.Max(Math.Abs(n.X - d.Nodes[0].X), Math.Abs(n.Y - d.Nodes[0].Y)));
            foreach (var n in d.Nodes)
            {
                if (!inDiaphragm.Add(n.Id))
                {
                    issues.Add(Issue(IssueSeverity.Error, "DIAFRAGMA_INVALIDO", "DIAFRAGMA_NO_REPETIDO", $"O nó {n.Id} está em mais de um diafragma (ou repetido no diafragma \"{d.Name}\").", EntityRef.Node(n.Id), ("nome", d.Name)));
                }

                if (Math.Abs(n.Z - z0) > 1e-6 * Math.Max(1.0, span))
                {
                    issues.Add(Issue(IssueSeverity.Error, "DIAFRAGMA_INVALIDO", "DIAFRAGMA_FORA_DA_COTA", $"O nó {n.Id} não está na cota do diafragma \"{d.Name}\".", EntityRef.Node(n.Id), ("nome", d.Name)));
                }

                var support = model.GetSupport(n.Id);
                if (support is null)
                {
                    continue;
                }

                if (support.Axes is not null)
                {
                    issues.Add(Issue(IssueSeverity.Error, "DIAFRAGMA_INVALIDO", "DIAFRAGMA_APOIO_INCLINADO", $"O nó {n.Id} do diafragma \"{d.Name}\" tem apoio inclinado.", EntityRef.Node(n.Id), ("nome", d.Name)));
                }

                var planar = new[] { 0, 1, 5 };
                if (!ReferenceEquals(n, d.Nodes[0]) && planar.Any(c => support.Fixes[c] || support.Springs[c] > 0))
                {
                    issues.Add(Issue(IssueSeverity.Error, "DIAFRAGMA_INVALIDO", "DIAFRAGMA_APOIO_NO_PLANO", $"O nó {n.Id} do diafragma \"{d.Name}\" tem apoio em Ux, Uy ou Rz; só o nó de referência (o primeiro) pode ter.", EntityRef.Node(n.Id), ("nome", d.Name)));
                }
            }
        }

        PileGroupIssues(model, issues);

        // Caso criado depois de gerar as combinações não entra em nenhuma e some da verificação sem aviso (achado da frente IA).
        if (model.Combinations.Count > 0)
        {
            var combined = model.Combinations.SelectMany(c => c.Terms.Select(t => t.Case)).ToHashSet();
            foreach (var loadCase in model.LoadCases.Where(c => !combined.Contains(c) && HasLoads(c)))
            {
                issues.Add(Issue(IssueSeverity.Warning, "CASO_FORA_DAS_COMBINACOES", "CASO_FORA_DAS_COMBINACOES",
                    $"O caso \"{loadCase.Name}\" tem cargas, mas não entra em nenhuma combinação: fica fora das verificações. Gere as combinações de novo ou inclua o caso.",
                    ("caso", loadCase.Name)));
            }
        }

        var cases = model.LoadCases.Concat(model.Combinations.SelectMany(c => c.Terms.Select(t => t.Case)));
        foreach (var loadCase in cases.Distinct())
        {
            issues.AddRange(ValidateLoadCase(model, loadCase));
        }

        return issues;
    }

    private static bool HasLoads(LoadCase c) =>
        c.IncludeSelfWeight || c.HasAppliedLoads;

    private static void ValidateMember(Member m, bool plane, List<ModelIssue> issues)
    {
        const double tol = GeometricTolerance;
        var frame = m.Behavior == MemberBehavior.Frame;
        var s = m.Section;
        var a = m.ConnectionAtStart.Stiffnesses;
        var b = m.ConnectionAtEnd.Stiffnesses;

        if (m.Length < tol)
        {
            issues.Add(Issue(IssueSeverity.Error, "BARRA_COMPRIMENTO_NULO", "BARRA_COMPRIMENTO_NULO", $"A barra {m.Id} tem comprimento nulo.", EntityRef.Member(m.Id)));
        }

        if (!(s.Area > 0) || !(m.Material.ElasticModulus > 0))
        {
            issues.Add(Issue(IssueSeverity.Error, "PROPRIEDADE_INVALIDA", "BARRA_AREA_OU_E",
                $"A barra {m.Id} precisa de área e módulo de elasticidade positivos.", EntityRef.Member(m.Id)));
        }

        if (a.Concat(b).Any(k => k < 0 || double.IsNaN(k)))
        {
            issues.Add(Issue(IssueSeverity.Error, "LIGACAO_INVALIDA", "BARRA_LIGACAO_INVALIDA",
                $"A barra {m.Id} tem rigidez de ligação negativa ou indefinida.", EntityRef.Member(m.Id)));
        }

        if (m.Modifiers is { } modifiers && modifiers.Values.Any(v => v <= 0 || double.IsNaN(v)))
        {
            issues.Add(Issue(IssueSeverity.Error, "PROPRIEDADE_INVALIDA", "BARRA_FATOR_DE_RIGIDEZ", $"A barra {m.Id} tem fator de rigidez nulo ou negativo.", EntityRef.Member(m.Id)));
        }

        if (!m.IsPrismatic)
        {
            var profile = m.SectionProfile();
            if (Enumerable.Range(1, profile.Count - 1).Any(i => !(profile[i].Position - profile[i - 1].Position > 1e-9 * m.Length)))
            {
                issues.Add(Issue(IssueSeverity.Error, "PROPRIEDADE_INVALIDA", "BARRA_VARIAVEL_POSICAO",
                    $"As seções intermediárias da barra {m.Id} precisam estar em ordem, em posições diferentes, dentro da barra (entre 0 e {m.Length:0.###}).", EntityRef.Member(m.Id)));
            }

            if (profile.Any(st => !(st.Section.Area > 0)))
            {
                issues.Add(Issue(IssueSeverity.Error, "PROPRIEDADE_INVALIDA", "BARRA_VARIAVEL_AREA",
                    $"A barra de seção variável {m.Id} precisa de área positiva em todas as seções (as inércias são conferidas com os planos de flexão).", EntityRef.Member(m.Id)));
            }

            if (m.Foundation is { IsActive: true })
            {
                issues.Add(Issue(IssueSeverity.Error, "COMBINACAO_NAO_SUPORTADA", "BARRA_VARIAVEL_COM_BASE",
                    $"A barra {m.Id} combina seção variável com base elástica, o que ainda não é suportado. Divida a barra em trechos prismáticos.", EntityRef.Member(m.Id)));
            }
        }

        if (m.Foundation is { HasNegative: true })
        {
            issues.Add(Issue(IssueSeverity.Error, "PROPRIEDADE_INVALIDA", "BARRA_BASE_NEGATIVA",
                $"A barra {m.Id} tem rigidez de base elástica negativa.", EntityRef.Member(m.Id)));
        }

        if (plane)
        {
            // Meia volta deixa a seção no plano: é o que o desaprumo em −X desconta numa barra em pé.
            if (Math.Abs(Math.Sin(m.RollAngle)) > 1e-9)
            {
                issues.Add(Issue(IssueSeverity.Error, "FORA_DO_PLANO", "BARRA_GIRO_EM_MODELO_PLANO",
                    $"A barra {m.Id} tem giro de seção, que não cabe num modelo plano.", EntityRef.Member(m.Id)));
            }

            if (Math.Abs(m.OffsetAtStart.Y) > tol || Math.Abs(m.OffsetAtEnd.Y) > tol)
            {
                issues.Add(Issue(IssueSeverity.Error, "FORA_DO_PLANO", "BARRA_TRECHO_RIGIDO_FORA_DO_PLANO",
                    $"A barra {m.Id} tem trecho rígido fora do plano XZ num modelo plano.", EntityRef.Member(m.Id)));
            }
        }

        // Um esforço liberado nas duas pontas deixa a barra solta nessa direção.
        var lastForce = frame ? 3 : 2;
        for (var c = 0; c <= lastForce; c++)
        {
            if (a[c] == 0 && b[c] == 0)
            {
                issues.Add(Issue(IssueSeverity.Error, "LIBERACAO_NAS_DUAS_PONTAS", "BARRA_LIBERACAO_NAS_DUAS_PONTAS",
                    $"A barra {m.Id} tem {ForceNames[c]} liberado(a) nas duas extremidades e ficaria solta nessa direção. Libere em uma só.", EntityRef.Member(m.Id), ("esforco", ForceCodes[c])));
            }
        }

        // Rótula de flexão nas duas pontas mais cortante liberado numa delas, no mesmo plano: a barra gira solta.
        // (Mesma lista de liberações instáveis do manual de referência do SAP2000, "Unstable End Releases".)
        // Na treliça a flexão já é liberada nas duas pontas.
        var hingedXZ = !frame || (a[4] == 0 && b[4] == 0);
        var hingedXY = !frame || (a[5] == 0 && b[5] == 0);
        if ((hingedXZ && (a[2] == 0 || b[2] == 0) && !(a[2] == 0 && b[2] == 0)) ||
            (hingedXY && (a[1] == 0 || b[1] == 0) && !(a[1] == 0 && b[1] == 0)))
        {
            issues.Add(Issue(IssueSeverity.Error, "LIBERACOES_INSTAVEIS", "BARRA_LIBERACOES_INSTAVEIS",
                $"A barra {m.Id} tem a flexão liberada nas duas extremidades e o cortante liberado numa delas, no mesmo plano: giraria solta. Reveja as ligações.", EntityRef.Member(m.Id)));
        }

        if (frame)
        {
            var bendingYFree = a[4] == 0 && b[4] == 0;
            var bendingZFree = a[5] == 0 && b[5] == 0;
            var torsionFree = a[3] == 0 || b[3] == 0;
            var needsG = false;

            if (!bendingYFree && !m.SectionProfile().All(st => st.Section.InertiaY > 0))
            {
                issues.Add(Issue(IssueSeverity.Error, "PROPRIEDADE_INVALIDA", "BARRA_SEM_IY",
                    $"A barra de pórtico {m.Id} precisa de momento de inércia Iy positivo.", EntityRef.Member(m.Id)));
            }

            // No modelo plano não há flexão fora do plano nem torção: Iz, J e G não são exigidos.
            if (!plane)
            {
                if (!bendingZFree && !m.SectionProfile().All(st => st.Section.InertiaZ > 0))
                {
                    issues.Add(Issue(IssueSeverity.Error, "PROPRIEDADE_INVALIDA", m.IsPrismatic ? "BARRA_SEM_IZ" : "BARRA_VARIAVEL_SEM_IZ",
                        $"A barra de pórtico {m.Id} precisa de momento de inércia Iz positivo{(m.IsPrismatic ? "" : " em todas as seções")}.", EntityRef.Member(m.Id)));
                }

                if (!torsionFree && (s.TorsionConstant <= 0 || m.Material.ShearModulus <= 0))
                {
                    issues.Add(Issue(IssueSeverity.Error, "PROPRIEDADE_INVALIDA", "BARRA_SEM_J_OU_G",
                        $"A barra de pórtico {m.Id} precisa de constante de torção J e módulo transversal G positivos.", EntityRef.Member(m.Id)));
                }

                if (m.WarpingRestraint != WarpingRestraint.None && !torsionFree && s.WarpingConstant <= 0)
                {
                    issues.Add(Issue(IssueSeverity.Error, "PROPRIEDADE_INVALIDA", "BARRA_SEM_CW",
                        $"A barra {m.Id} declara empenamento impedido, mas a seção não tem constante de empenamento Cw.", EntityRef.Member(m.Id)));
                }
            }

            if (s.ShearAreaY < 0 || s.ShearAreaZ < 0)
            {
                issues.Add(Issue(IssueSeverity.Error, "PROPRIEDADE_INVALIDA", "BARRA_AREA_DE_CISALHAMENTO_NEGATIVA",
                    $"A barra {m.Id} tem área de cisalhamento negativa.", EntityRef.Member(m.Id)));
            }

            needsG |= s.ShearAreaZ > 0 || (!plane && s.ShearAreaY > 0);
            if (needsG && m.Material.ShearModulus <= 0)
            {
                issues.Add(Issue(IssueSeverity.Error, "PROPRIEDADE_INVALIDA", "BARRA_TIMOSHENKO_SEM_G",
                    $"A barra {m.Id} usa área de cisalhamento (viga de Timoshenko) e precisa do módulo transversal G.", EntityRef.Member(m.Id)));
            }
        }
    }

    private static void ValidateSupport(Support s, bool plane, List<ModelIssue> issues)
    {
        // Grau fixo é rigidez infinita: a mola no mesmo grau não muda nada e não entra no cálculo. Sem aviso, o usuário
        // achava que o apoio era elástico.
        string[] names = ["Ux", "Uy", "Uz", "Rx", "Ry", "Rz"];
        var both = Enumerable.Range(0, 6).Where(i => s.Fixes[i] && s.Springs[i] > 0).Select(i => names[i]).ToList();
        if (both.Count > 0)
        {
            issues.Add(Issue(IssueSeverity.Warning, "MOLA_EM_GRAU_FIXO", "MOLA_EM_GRAU_FIXO",
                $"O apoio do nó {s.Node.Id} tem mola em {string.Join(", ", both)}, que também {(both.Count == 1 ? "está fixo" : "estão fixos")}: " +
                "o grau fixo vale e a mola não entra no cálculo. Solte o grau para a mola trabalhar.",
                EntityRef.Node(s.Node.Id), EntityRef.Support(s.Node.Id), ("graus", string.Join(",", both))));
        }

        if (s.Axes is null)
        {
            return;
        }

        var r = s.Axes;
        var ok = r.GetLength(0) == 3 && r.GetLength(1) == 3;
        for (var i = 0; ok && i < 3; i++)
        {
            for (var j = i; j < 3; j++)
            {
                var dot = r[i, 0] * r[j, 0] + r[i, 1] * r[j, 1] + r[i, 2] * r[j, 2];
                ok &= Math.Abs(dot - (i == j ? 1.0 : 0.0)) < 1e-9;
            }
        }

        if (!ok)
        {
            issues.Add(Issue(IssueSeverity.Error, "EIXOS_DE_APOIO_INVALIDOS", "APOIO_EIXOS_INVALIDOS",
                $"Os eixos do apoio do nó {s.Node.Id} precisam formar uma matriz 3×3 ortonormal.", EntityRef.Node(s.Node.Id), EntityRef.Support(s.Node.Id)));
        }
        else if (plane && (Math.Abs(r[1, 1]) < 1 - 1e-9))
        {
            issues.Add(Issue(IssueSeverity.Error, "FORA_DO_PLANO", "APOIO_INCLINADO_FORA_DO_PLANO",
                $"No modelo plano, o apoio inclinado do nó {s.Node.Id} precisa manter o eixo y' igual ao Y global.", EntityRef.Node(s.Node.Id), EntityRef.Support(s.Node.Id)));
        }
    }

    /// <summary>
    /// Confere se cada nó, barra, casca e sólido citado pelas cargas do caso pertence a este modelo. Compara o
    /// objeto, não só o número: uma barra de outro modelo com o mesmo número levaria a carga para a barra errada
    /// (issue #4). Devolve um erro <c>CARGA_FORA_DO_MODELO</c> por referência estranha.
    /// </summary>
    public static IReadOnlyList<ModelIssue> ValidateLoadCase(StructuralModel model, LoadCase loadCase)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(loadCase);
        var issues = new List<ModelIssue>();
        void Foreign(string what, int id, string load) => issues.Add(Issue(IssueSeverity.Error, "CARGA_FORA_DO_MODELO", "CARGA_FORA_DO_MODELO",
            $"Caso \"{loadCase.Name}\": {load} cita {what} {id}, que não pertence a este modelo.", ("caso", loadCase.Name), ("carga", load), ("numero", id),
            new EntityRef(what switch { "o nó" => EntityKind.Node, "a barra" => EntityKind.Member, "a casca" => EntityKind.Shell, _ => EntityKind.Solid }, id)));

        foreach (var l in loadCase.NodalLoads) { if (!model.Contains(l.Node)) Foreign("o nó", l.Node.Id, "carga nodal"); }
        foreach (var l in loadCase.SupportDisplacements) { if (!model.Contains(l.Node)) Foreign("o nó", l.Node.Id, "recalque"); }

        var members = loadCase.UniformLoads.Select(l => (l.Member, "carga uniforme"))
            .Concat(loadCase.DistributedLoads.Select(l => (l.Member, "carga distribuída")))
            .Concat(loadCase.PointLoads.Select(l => (l.Member, "carga concentrada")))
            .Concat(loadCase.PointMoments.Select(l => (l.Member, "momento concentrado")))
            .Concat(loadCase.DistributedMoments.Select(l => (l.Member, "momento distribuído")))
            .Concat(loadCase.TemperatureLoads.Select(l => (l.Member, "temperatura")))
            .Concat(loadCase.Elongations.Select(l => (l.Member, "variação de comprimento")));
        foreach (var (member, load) in members) { if (!model.Contains(member)) Foreign("a barra", member.Id, load); }

        var shells = loadCase.ShellPressures.Select(l => (l.Shell, "pressão"))
            .Concat(loadCase.ShellTemperatures.Select(l => (l.Shell, "temperatura")))
            .Concat(loadCase.ShellPointLoads.Select(l => (l.Shell, "força concentrada")))
            .Concat(loadCase.ShellEdgeLoads.Select(l => (l.Shell, "carga no lado")));
        foreach (var (shell, load) in shells) { if (!model.Contains(shell)) Foreign("a casca", shell.Id, load); }

        var solids = loadCase.SolidFaceLoads.Select(l => (l.Solid, "carga de face"))
            .Concat(loadCase.SolidTemperatures.Select(l => (l.Solid, "temperatura")))
            .Concat(loadCase.SolidPressures.Select(l => (l.Solid, "pressão")));
        foreach (var (solid, load) in solids) { if (!model.Contains(solid)) Foreign("o sólido", solid.Id, load); }

        // Valores não finitos (NaN, ±∞) em qualquer número das cargas: comparações comuns deixam NaN passar e o erro
        // apareceria longe da entrada, no meio das matrizes.
        if (!double.IsFinite(loadCase.SelfWeightFactor))
        {
            issues.Add(Issue(IssueSeverity.Error, "CARGA_NAO_FINITA", "CARGA_PESO_PROPRIO_NAO_FINITO", $"Caso \"{loadCase.Name}\": o fator do peso próprio não é um número finito.", ("caso", loadCase.Name)));
        }

        var families = new (string Name, System.Collections.IEnumerable Items)[]
        {
            ("carga nodal", loadCase.NodalLoads), ("carga uniforme", loadCase.UniformLoads), ("carga distribuída", loadCase.DistributedLoads),
            ("carga concentrada", loadCase.PointLoads), ("momento concentrado", loadCase.PointMoments),
            ("momento distribuído", loadCase.DistributedMoments), ("recalque", loadCase.SupportDisplacements),
            ("temperatura em barra", loadCase.TemperatureLoads), ("variação de comprimento", loadCase.Elongations),
            ("pressão em casca", loadCase.ShellPressures), ("temperatura em casca", loadCase.ShellTemperatures),
            ("força concentrada em casca", loadCase.ShellPointLoads), ("carga no lado da casca", loadCase.ShellEdgeLoads),
            ("carga de face", loadCase.SolidFaceLoads), ("temperatura em sólido", loadCase.SolidTemperatures),
            ("pressão em sólido", loadCase.SolidPressures),
        };
        foreach (var (name, items) in families)
        {
            var index = 0;
            foreach (var item in items)
            {
                index++;
                foreach (var property in NonFinite(item!))
                {
                    issues.Add(Issue(IssueSeverity.Error, "CARGA_NAO_FINITA", "CARGA_NAO_FINITA",
                        $"Caso \"{loadCase.Name}\": {name} nº {index} tem {property} que não é um número finito (NaN ou infinito).", ("caso", loadCase.Name), ("carga", name), ("indice", index), ("propriedade", property)));
                }
            }
        }

        return issues;
    }

    /// <summary>Menor razão de jacobiano aceita (det J mínimo sobre o ideal) em sólidos e cascas.</summary>
    public const double JacobianTolerance = 1e-6;

    /// <summary>Coeficiente de Poisson admissível no material isotrópico (−1 &lt; ν &lt; 0,5; recusa NaN).</summary>
    private static bool IsotropicPoisson(double nu) => nu > -1 && nu < 0.5;

    /// <summary>
    /// Propriedades numéricas (double, double?, Vector3, Vector3? e listas de double) de um registro de carga que não
    /// são finitas. As referências a nós e elementos ficam de fora.
    /// </summary>
    private static IEnumerable<string> NonFinite(object item)
    {
        foreach (var (name, bad) in NumericProperties.GetOrAdd(item.GetType(), NumericPropertiesOf))
        {
            if (bad(item))
            {
                yield return name;
            }
        }
    }

    // A lista por tipo é guardada: cada resolução confere as cargas, e procurar as propriedades de novo em cada carga
    // levava um quinto do tempo do cálculo. O double é lido por função compilada: por reflexão, cada valor ainda pesava 15%
    // num galpão com mil combinações.
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<Type, (string Name, Func<object, bool> Bad)[]> NumericProperties = new();

    private static (string Name, Func<object, bool> Bad)[] NumericPropertiesOf(Type type) => type
        .GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance)
        .Where(p => p.GetIndexParameters().Length == 0
            && (p.PropertyType == typeof(double) || p.PropertyType == typeof(double?) || p.PropertyType == typeof(Vector3)
                || p.PropertyType == typeof(Vector3?) || typeof(IEnumerable<double>).IsAssignableFrom(p.PropertyType)))
        .Select(p => (p.Name, BadValue(type, p))).ToArray();

    private static Func<object, bool> BadValue(Type type, System.Reflection.PropertyInfo property)
    {
        if (property.PropertyType == typeof(double))
        {
            var item = System.Linq.Expressions.Expression.Parameter(typeof(object));
            var get = System.Linq.Expressions.Expression.Lambda<Func<object, double>>(
                System.Linq.Expressions.Expression.Property(System.Linq.Expressions.Expression.Convert(item, type), property), item).Compile();
            return x => !double.IsFinite(get(x));
        }

        return x => property.GetValue(x) switch
        {
            double d => !double.IsFinite(d),
            Vector3 v => !double.IsFinite(v.X) || !double.IsFinite(v.Y) || !double.IsFinite(v.Z),
            IEnumerable<double> list => list.Any(d => !double.IsFinite(d)),
            _ => false,
        };
    }
}
