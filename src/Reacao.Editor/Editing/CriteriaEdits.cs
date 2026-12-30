using Reacao.Core.Model;
using Reacao.Editor.Document;

namespace Reacao.Editor.Editing;

/// <summary>
/// Edições dos critérios de projeto (aba Critérios): dados gerais, norma de ações, nível do perfil, opções e
/// coeficientes trocados. Os critérios do núcleo são uma classe mutável: cada edição trabalha numa cópia.
/// </summary>
public static class CriteriaEdits
{
    /// <summary>Identificador da norma de ações padrão do Reação.</summary>
    public const string DefaultCode = "NBR8681:2025";

    private static ProjectCriteria Current(ModelDocument d) => d.Criteria?.Clone() ?? new ProjectCriteria { Code = DefaultCode };

    private static EditCommand Change(string key, Func<ProjectCriteria, bool> change, params object[] args) =>
        new(key, d =>
        {
            var c = Current(d);
            return change(c) || d.Criteria is null ? d with { Criteria = c } : d;
        }, args);

    public static EditCommand SetProject(ProjectInfo info) =>
        new("edit.setProject", d => d.Project == info ? d : d with { Project = info });

    /// <summary>Troca o motor oficial da análise, que é do projeto (formato 5, ADR 0048).</summary>
    /// <summary>
    /// Modelo espacial ou pórtico plano XZ. O plano exige todos os nós em Y = 0 e nenhuma casca, laje ou sólido; fora
    /// disso, recusa com o motivo.
    /// </summary>
    public static EditCommand SetSpace(ModelSpace space) =>
        new("edit.setSpace", d =>
        {
            if (d.Space == space)
                return d;
            if (space == ModelSpace.PlaneXZ)
            {
                if (d.Nodes.Values.Any(n => Math.Abs(n.Y) > 1e-6))
                    throw new ArgumentException("O pórtico plano fica no plano XZ: todos os nós precisam ter Y = 0.");
                if (d.Shells.Count + d.Plates.Count + d.Solids.Count > 0)
                    throw new ArgumentException("Cascas, lajes e sólidos só entram no modelo espacial.");
            }

            return d with { Space = space };
        });

    public static EditCommand SetEngine(AnalysisEngine engine) =>
        new("edit.setEngine", d => d.Analysis.Engine == engine ? d : d with { Analysis = d.Analysis with { Engine = engine } });

    /// <summary>
    /// P-Delta das combinações (formato 7, ADR 0050): ligado ou não, a tolerância do esforço normal entre iterações e o
    /// máximo de iterações (formato 13, ADR 0057).
    /// </summary>
    public static EditCommand SetPDelta(bool? enabled = null, double? tolerance = null, int? maxIterations = null, bool? singleGeometricStiffness = null) =>
        new("edit.setPDelta", d =>
        {
            if (tolerance is { } t && !(t > 0 && double.IsFinite(t)))
                throw new ArgumentOutOfRangeException(nameof(tolerance), "A tolerância do P-Delta precisa ser maior que zero.");
            if (maxIterations is < 1)
                throw new ArgumentOutOfRangeException(nameof(maxIterations), "O máximo de iterações do P-Delta precisa ser 1 ou mais.");
            var p = d.Analysis.PDelta with
            {
                Enabled = enabled ?? d.Analysis.PDelta.Enabled,
                Tolerance = tolerance ?? d.Analysis.PDelta.Tolerance,
                MaxIterations = maxIterations ?? d.Analysis.PDelta.MaxIterations,
                SingleGeometricStiffness = singleGeometricStiffness ?? d.Analysis.PDelta.SingleGeometricStiffness,
            };
            return p == d.Analysis.PDelta ? d : d with { Analysis = d.Analysis with { PDelta = p } };
        });

    /// <summary>Divisões iguais de cada barra no P-Delta, na flambagem e na modal (1 a 100; formato 13, 4.3c).</summary>
    public static EditCommand SetMemberDivisions(int divisions) =>
        new("edit.setMemberDivisions", d =>
        {
            if (divisions is < 1 or > 100)
                throw new ArgumentOutOfRangeException(nameof(divisions), "As divisões por barra vão de 1 a 100.");
            return d.Analysis.MemberDivisions == divisions ? d : d with { Analysis = d.Analysis with { MemberDivisions = divisions } };
        });

    /// <summary>Imperfeição geométrica inicial por desaprumo no cálculo (formato 16, ADR 0240); nula = nenhuma.</summary>
    public static EditCommand SetImperfection(SwayImperfection? imperfection) =>
        new("edit.setImperfection", d =>
        {
            var a = d.Analysis with { Imperfection = imperfection };
            if (a.Validate() is { Count: > 0 } errors)
                throw new ArgumentException(errors[0], nameof(imperfection));
            return a == d.Analysis ? d : d with { Analysis = a };
        });

    /// <summary>O desaprumo entra por casos de imperfeição nas duas direções, que a NBR 8681 combina com os dois sinais.</summary>
    public static bool HasSwayEnvelope(ModelDocument d) => d.Analysis.Imperfection is null
        && new[] { LoadDirection.GlobalX, LoadDirection.GlobalY }.All(dir => d.LoadCases.Any(c => c.Imperfection?.Direction == dir));

    /// <summary>
    /// Desaprumo do cálculo: uma direção (nós inclinados, <see cref="SetImperfection"/>), nenhuma ou, com
    /// <paramref name="envelope"/> (a razão h/n), +X, −X, +Y e −Y num cálculo só: casos de forças horizontais equivalentes
    /// (<see cref="GeneratorEdits.NotionalCases"/>) e as combinações da NBR 8681 geradas de novo com eles. Trocar de opção tira
    /// os casos da outra, para o desaprumo não entrar duas vezes.
    /// </summary>
    public static EditCommand SetSway(SwayImperfection? sway, double? envelope = null) =>
        new("edit.setImperfection", d =>
        {
            var next = SetImperfection(envelope is null ? sway : null).Apply(d);
            var notional = d.LoadCases.Where(c => c.Imperfection is not null).Select(c => c.Key).ToList();
            if (envelope is null && notional.Count == 0)
                return next;
            if (envelope is { } n && !(n > 0 && double.IsFinite(n)))
                throw new ArgumentException("A razão do desaprumo precisa ser positiva.", nameof(envelope));
            next = notional.Aggregate(next, (x, key) => PropertyEdits.DeleteLoadCase(key).Apply(x));
            if (envelope is { } ratio)
                next = GeneratorEdits.NotionalCases(next, 1 / ratio);
            else if (d.Combinations.All(c => c.Kind == CombinationKind.User))
                return next;
            next = CombinationEdits.Arrange(next);
            var (entries, notes, failed) = CombinationEdits.Nbr8681(next);
            var added = next.LoadCases.Where(c => c.Imperfection is not null).Select(c => c.Key).ToHashSet();
            if (failed || envelope is not null && !entries.Any(e => e.Terms.Any(t => added.Contains(t.CaseKey))))
                throw new ArgumentException("As combinações da NBR 8681 não saíram com o desaprumo nas quatro direções: "
                    + (failed || notes.Count > 0 ? string.Join(" ", notes) : "dê a natureza aos casos de carga e deixe as imperfeições globais ligadas nos critérios das combinações."));
            return PropertyEdits.ReplaceGenerated(entries).Apply(next);
        });

    /// <summary>Nó viga–pilar de concreto: trecho rígido e pilar alongado com faixa efetiva; nulo = não mexe.</summary>
    public static EditCommand SetBeamColumnJoints(bool? rigid = null, bool? flexible = null) =>
        new("edit.setBeamColumnJoints", d =>
        {
            var a = d.Analysis with { RigidJoints = rigid ?? d.Analysis.RigidJoints, FlexibleWideColumns = flexible ?? d.Analysis.FlexibleWideColumns };
            return a == d.Analysis ? d : d with { Analysis = a };
        });

    /// <summary>Número de modos da análise modal (1 a 200).</summary>
    /// <summary>Efeito construtivo: casos permanentes aplicados pavimento a pavimento (<see cref="AnalysisSettings.ConstructionSequence"/>).</summary>
    /// <summary>Redução da NBR 6120 (6.12) na força normal de dimensionamento dos pilares (<see cref="AnalysisSettings.LoadReduction"/>).</summary>
    public static EditCommand SetLoadReduction(bool on) =>
        new("edit.setLoadReduction", d => d.Analysis.LoadReduction == on ? d : d with { Analysis = d.Analysis with { LoadReduction = on } });

    public static EditCommand SetConstructionSequence(bool on) =>
        new("edit.setConstructionSequence", d => d.Analysis.ConstructionSequence == on ? d
            : d with { Analysis = d.Analysis with { ConstructionSequence = on } });

    public static EditCommand SetModalModes(int modes) =>
        new("edit.setModal", d =>
        {
            if (modes is < 1 or > 200)
                throw new ArgumentOutOfRangeException(nameof(modes), "O número de modos vai de 1 a 200.");
            return d.Analysis.Modal.Modes == modes ? d : d with { Analysis = d.Analysis with { Modal = d.Analysis.Modal with { Modes = modes } } };
        });

    /// <summary>
    /// Flambagem: número de modos e de onde vêm os esforços normais, um caso (pela chave) ou uma combinação (pelo nome);
    /// os dois nulos = a primeira combinação na hora do cálculo.
    /// </summary>
    public static EditCommand SetBuckling(int? modes = null, int? caseKey = null, string? combination = null, bool setSource = false) =>
        new("edit.setBuckling", d =>
        {
            if (modes is < 1 or > 50)
                throw new ArgumentOutOfRangeException(nameof(modes), "O número de modos de flambagem vai de 1 a 50.");
            var b = d.Analysis.Buckling with { Modes = modes ?? d.Analysis.Buckling.Modes };
            var keys = d.AnalysisCases;
            if (setSource)
            {
                b = b with { Combination = caseKey is null ? combination : null };
                keys = keys with { BucklingCaseKey = caseKey };
            }

            return b == d.Analysis.Buckling && keys == d.AnalysisCases
                ? d
                : d with { Analysis = d.Analysis with { Buckling = b }, AnalysisCases = keys };
        });

    /// <summary>Troca a norma de ações; as opções e trocas de coeficiente da norma anterior não valem mais e saem.</summary>
    public static EditCommand SetCode(string code) => Change("edit.setCode", c =>
    {
        if (c.Code == code)
            return false;
        c.Code = code;
        c.Options.Clear();
        c.Overrides.Clear();
        return true;
    }, code);

    /// <summary>
    /// Troca o nível do perfil. Ao descer de especialista, os coeficientes trocados saem (o nível não permite mais).
    /// </summary>
    public static EditCommand SetLevel(CriteriaLevel level) => Change("edit.setLevel", c =>
    {
        if (c.Level == level)
            return false;
        c.Level = level;
        if (level != CriteriaLevel.Expert)
            c.Overrides.Clear();
        return true;
    });

    /// <summary>Define uma opção; valor vazio ou nulo volta ao padrão da norma (tira a chave).</summary>
    public static EditCommand SetOption(string key, string? value) => Change("edit.setOption", c =>
    {
        if (string.IsNullOrEmpty(value))
            return c.Options.Remove(key);
        if (c.Options.TryGetValue(key, out var v) && v == value)
            return false;
        c.Options[key] = value;
        return true;
    }, key);

    /// <summary>Troca um coeficiente (nível especialista); nulo volta ao valor da norma.</summary>
    public static EditCommand SetOverride(string key, double? value, string justification = "") => Change("edit.setOverride", c =>
    {
        var i = c.Overrides.ToList().FindIndex(o => o.Key == key);
        if (value is null)
        {
            if (i < 0)
                return false;
            c.Overrides.RemoveAt(i);
            return true;
        }

        var o = new CoefficientOverride(key, value.Value, justification);
        if (i >= 0)
        {
            if (c.Overrides[i] == o)
                return false;
            c.Overrides[i] = o;
        }
        else
        {
            c.Overrides.Add(o);
        }

        return true;
    }, key);
}
