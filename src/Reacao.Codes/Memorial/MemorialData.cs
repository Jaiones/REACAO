using Reacao.Core.Model;

namespace Reacao.Codes.Memorial;

/// <summary>Material usado no modelo, com as propriedades nas unidades do modelo.</summary>
public sealed record MemorialMaterial(string Name, double ElasticModulus, double ShearModulus, double UnitWeight, double ThermalExpansion, int Members, int Shells, int Solids);

/// <summary>Seção usada no modelo, com a quantidade de barras.</summary>
public sealed record MemorialSection(string Name, double Area, double InertiaY, double InertiaZ, double TorsionConstant, int Members);

/// <summary>Resumo do modelo para o memorial.</summary>
public sealed record MemorialModel(
    ModelSpace Space, int Nodes, int Members, int Shells, int Solids, int Supports,
    IReadOnlyList<MemorialMaterial> Materials, IReadOnlyList<MemorialSection> Sections)
{
    /// <summary>Lajes e paredes.</summary>
    public int Plates { get; init; }

    /// <summary>Panos de carga.</summary>
    public int Panels { get; init; }
}

/// <summary>Norma citada no memorial.</summary>
public sealed record MemorialCode(string Id, string Designation, string Edition, string Title, DataStatus Status, string DataSource);

/// <summary>Opção de critérios, com o valor adotado e se é o padrão da norma.</summary>
public sealed record MemorialOption(string Key, string Description, string Value, bool IsDefault);

/// <summary>Critérios de projeto para o memorial.</summary>
/// <param name="Code">Norma de ações; nulo quando o modelo não tem critérios ou a norma não está registrada.</param>
/// <param name="Level">Nível do perfil.</param>
/// <param name="Options">Opções, na ordem da norma.</param>
/// <param name="Overrides">Coeficientes trocados pelo usuário, com o valor da norma e a justificativa.</param>
/// <param name="Issues">Erros, desvios da norma e observações.</param>
public sealed record MemorialCriteria(
    MemorialCode? Code, CriteriaLevel Level, IReadOnlyList<MemorialOption> Options,
    IReadOnlyList<Coefficient> Overrides, IReadOnlyList<CriteriaIssue> Issues);

/// <summary>Caso de carga no memorial.</summary>
/// <param name="Name">Nome do caso.</param>
/// <param name="Nature">Natureza da ação.</param>
/// <param name="Occurrence">Ocorrência (normal, ou especial ou de construção).</param>
/// <param name="Group">Grupo de cargas e relação entre os casos; nulo quando o caso não está em grupo.</param>
/// <param name="SelfWeightFactor">Fator do peso próprio; nulo quando o caso não gera peso próprio.</param>
/// <param name="ImperfectionOf">Nome do caso de origem, quando é um caso de imperfeição global.</param>
/// <param name="ImperfectionAngle">Inclinação adotada na imperfeição (rad).</param>
/// <param name="LoadCount">Quantidade de cargas lançadas no caso.</param>
/// <param name="GammaClass">Classe de γ usada.</param>
/// <param name="PsiClass">Classe de ψ usada.</param>
/// <param name="Coefficients">Coeficientes do caso, com a origem de cada um.</param>
public sealed record MemorialCase(
    string Name, LoadNature Nature, LoadOccurrence Occurrence, string? Group, double? SelfWeightFactor,
    string? ImperfectionOf, double? ImperfectionAngle, int LoadCount,
    string? GammaClass, string? PsiClass, IReadOnlyList<Coefficient> Coefficients)
{
    /// <summary>Descrição livre do caso (formato 6); vazia quando o usuário não escreveu.</summary>
    public string Description { get; init; } = string.Empty;
}

/// <summary>Parcela de uma combinação no memorial.</summary>
/// <param name="Case">Nome do caso.</param>
/// <param name="Factor">Coeficiente final.</param>
/// <param name="Role">Papel do caso (permanente, variável principal…); vazio em combinação do usuário.</param>
/// <param name="Coefficients">Coeficientes que formam o fator, com a origem; vazio em combinação do usuário.</param>
public sealed record MemorialTerm(string Case, double Factor, string Role, IReadOnlyList<Coefficient> Coefficients);

/// <summary>Combinação no memorial.</summary>
/// <param name="Name">Nome.</param>
/// <param name="Kind">Tipo.</param>
/// <param name="Description">Expressão em texto.</param>
/// <param name="Rule">Item da norma que define a combinação; nulo em combinação do usuário ou sem origem identificada.</param>
/// <param name="Traceable">
/// Verdadeiro quando a origem de cada coeficiente foi identificada. Combinação gerada que não bate mais com os
/// critérios atuais (critérios mudaram depois da geração) fica com falso: é preciso gerar de novo.
/// </param>
/// <param name="Terms">Parcelas.</param>
public sealed record MemorialCombination(
    string Name, CombinationKind Kind, string Description, NormReference? Rule, bool Traceable, IReadOnlyList<MemorialTerm> Terms);

/// <summary>Motor com que os números do memorial foram obtidos (ADR 0017 e ADR 0048).</summary>
/// <param name="Engine">Motor oficial do projeto.</param>
/// <param name="Code">Código gravado no arquivo: <c>reacao</c>, <c>opensees</c> ou <c>comparacao</c>.</param>
/// <param name="Description">Frase pronta para o memorial, em PT-BR.</param>
public sealed record MemorialAnalysis(AnalysisEngine Engine, string Code, string Description)
{
    /// <summary>Dados do motor oficial de um projeto.</summary>
    public static MemorialAnalysis From(AnalysisSettings settings) => new(
        settings.Engine,
        AnalysisSettings.Code(settings.Engine),
        settings.Engine switch
        {
            AnalysisEngine.OpenSees => "Análise feita no OpenSees, motor externo, a partir do modelo do Reação.",
            AnalysisEngine.Comparison => "Análise feita no Reação e no OpenSees, com os resultados comparados lado a lado.",
            _ => "Análise feita no motor próprio do Reação.",
        });
}

/// <summary>
/// Dados do memorial básico (ADR 0045): modelo, critérios, casos e combinações, com a origem de cada coeficiente.
/// São só dados, sem formatação: a interface monta o documento e exporta.
/// </summary>
/// <param name="Model">Resumo do modelo.</param>
/// <param name="Criteria">Norma, nível, opções, desvios e observações.</param>
/// <param name="Cases">Casos de carga com os coeficientes e a origem.</param>
/// <param name="Combinations">Combinações com a regra e a origem de cada coeficiente.</param>
/// <param name="Analysis">Motor oficial com que os números foram obtidos.</param>
public sealed record MemorialData(
    MemorialModel Model, MemorialCriteria Criteria, IReadOnlyList<MemorialCase> Cases, IReadOnlyList<MemorialCombination> Combinations,
    MemorialAnalysis Analysis);

/// <summary>Monta os dados do memorial básico a partir do modelo.</summary>
public static class MemorialBuilder
{
    /// <summary>
    /// Dados do memorial. A norma de ações é a indicada nos critérios do modelo (<see cref="CodeRegistry"/>), ou a
    /// passada em <paramref name="code"/>. Não altera o modelo.
    /// </summary>
    public static MemorialData Build(StructuralModel model, IDesignCode? code = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        code ??= CodeRegistry.For(model);
        var criteria = model.Criteria;
        var defaults = false;
        if (criteria is null && code is null && model.Combinations.Any(c => c.IsGenerated))
        {
            // Sem critério gravado, o programa gera as combinações pela NBR 8681 com os valores padrão (como a tela faz).
            code = Nbr.Nbr8681.Edition2025;
            criteria = Nbr.Nbr8681.Edition2025.NewCriteria();
            defaults = true;
        }

        var rules = code?.Actions;

        var materials = model.Members.Select(m => m.Material).Concat(model.Shells.Select(s => s.Material)).Concat(model.Solids.Select(s => s.Material))
            .Distinct()
            .Select(m => new MemorialMaterial(
                m.Name, m.ElasticModulus, m.ShearModulus, m.UnitWeight, m.ThermalExpansion,
                model.Members.Count(x => x.Material.Equals(m)), model.Shells.Count(x => x.Material.Equals(m)), model.Solids.Count(x => x.Material.Equals(m))))
            .ToList();
        var sections = model.Members.SelectMany(m => m.IsPrismatic ? new[] { m.Section } : m.SectionProfile().Select(st => st.Section))
            .Distinct()
            .Select(s => new MemorialSection(
                s.Name, s.Area, s.InertiaY, s.InertiaZ, s.TorsionConstant,
                model.Members.Count(x => x.SectionProfile().Any(st => st.Section.Equals(s)))))
            .ToList();
        var summary = new MemorialModel(
            model.Space, model.Nodes.Count, model.Members.Count, model.Shells.Count, model.Solids.Count, model.Supports.Count, materials, sections)
        { Plates = model.Plates.Count, Panels = model.LoadPanels.Count };

        var issues = new List<CriteriaIssue>();
        if (defaults)
            issues.Add(new(CriteriaIssueKind.Note, "CRITERIOS_PADRAO", "Critérios padrão da norma de ações: o projeto não alterou nenhuma opção."));
        var generated = Array.Empty<GeneratedCombination>() as IReadOnlyList<GeneratedCombination>;
        IReadOnlyList<CaseCoefficients> perCase = Array.Empty<CaseCoefficients>();
        var options = new List<MemorialOption>();
        var overrides = new List<Coefficient>();
        if (criteria is null)
        {
            issues.Add(new(CriteriaIssueKind.Note, "SEM_CRITERIOS", "O modelo não tem critérios de projeto: as combinações são as escritas pelo usuário."));
        }
        else if (rules is null)
        {
            issues.Add(new(CriteriaIssueKind.Error, "NORMA", $"A norma \"{criteria.Code}\" indicada nos critérios não está disponível nesta versão do Reação."));
        }
        else
        {
            var set = rules.Generate(model, criteria);
            issues.AddRange(set.Issues);
            generated = set.Combinations;
            perCase = rules.Describe(model, criteria);
            options.AddRange(rules.Options.Select(o =>
            {
                var value = criteria.Option(o.Key, o.Default);
                return new MemorialOption(o.Key, o.Description, value, value == o.Default);
            }));
            var norm = rules.OverridableCoefficients.ToDictionary(c => c.Symbol, StringComparer.Ordinal);
            overrides.AddRange(criteria.Overrides
                .Where(o => norm.ContainsKey(o.Key))
                .Select(o => new Coefficient(o.Key, o.Value, norm[o.Key].Source, norm[o.Key].Value, o.Justification)));
        }

        var memorialCode = code is null ? null : new MemorialCode(code.Id, code.Designation, code.Edition, code.Title, code.Status, code.DataSource);
        var memorialCriteria = new MemorialCriteria(memorialCode, criteria?.Level ?? CriteriaLevel.Basic, options, overrides, issues);

        var cases = model.LoadCases.Select(c =>
        {
            var info = perCase.FirstOrDefault(p => ReferenceEquals(p.Case, c));
            var group = model.GroupOf(c);
            return new MemorialCase(
                c.Name, c.Nature, c.Occurrence,
                group is null ? null : $"{group.Name} ({(group.Relation == LoadGroupRelation.Together ? "atuam juntos" : "um de cada vez")})",
                c.IncludeSelfWeight ? c.SelfWeightFactor : null,
                c.Imperfection?.Source.Name, c.Imperfection?.Angle, LoadCount(c),
                info?.GammaClass, info?.PsiClass, info?.Coefficients ?? Array.Empty<Coefficient>())
            {
                Description = c.Description,
            };
        }).ToList();

        var combinations = model.Combinations.Select(c =>
        {
            var match = c.IsGenerated ? generated.FirstOrDefault(g => g.Kind == c.Kind && SameTerms(g, c)) : null;
            var terms = match is not null
                ? match.Terms.Select(t => new MemorialTerm(t.Case.Name, t.Factor, t.Role, t.Coefficients)).ToList()
                : c.Terms.Select(t => new MemorialTerm(t.Case.Name, t.Factor, string.Empty, Array.Empty<Coefficient>())).ToList();
            return new MemorialCombination(
                c.Name, c.Kind, c.Description ?? GeneratedCombination.Describe(c.Terms), match?.Rule, !c.IsGenerated || match is not null, terms);
        }).ToList();
        if (combinations.Any(c => !c.Traceable))
        {
            issues.Add(new(CriteriaIssueKind.Error, "COMBINACOES_DESATUALIZADAS",
                "Há combinações geradas que não correspondem mais aos critérios atuais. Gere as combinações de novo."));
        }

        return new MemorialData(summary, memorialCriteria, cases, combinations, MemorialAnalysis.From(model.Analysis));
    }

    private static bool SameTerms(GeneratedCombination generated, LoadCombination stored) =>
        generated.Terms.Count == stored.Terms.Count
        && generated.Terms.All(t => stored.Terms.Any(s => ReferenceEquals(s.Case, t.Case) && Math.Abs(s.Factor - t.Factor) <= 1e-9));

    private static int LoadCount(LoadCase c) =>
        c.NodalLoads.Count + c.UniformLoads.Count + c.DistributedLoads.Count + c.PointLoads.Count + c.PointMoments.Count
        + c.DistributedMoments.Count + c.SupportDisplacements.Count + c.TemperatureLoads.Count + c.Elongations.Count
        + c.ShellPressures.Count + c.ShellTemperatures.Count + c.ShellPointLoads.Count + c.ShellEdgeLoads.Count
        + c.SolidFaceLoads.Count + c.SolidTemperatures.Count + c.SolidPressures.Count
        + c.PlatePressures.Count + c.PlateLineLoads.Count + c.PanelLoads.Count + c.StairLoads.Count;
}
