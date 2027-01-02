using System.Globalization;
using System.Text.Json;
using Reacao.Core.Model;

namespace Reacao.Codes.Nbr;

/// <summary>
/// ABNT NBR 8681 — Ações e segurança nas estruturas: classes de ações, coeficientes γ e ψ e geração das combinações
/// últimas (normais, especiais ou de construção e excepcionais) e de serviço (quase permanentes, frequentes e raras).
/// <para>
/// Os valores vêm de um arquivo de dados embutido, um por edição, cada valor com o item e a tabela de origem
/// (ADR 0041). A geração segue a ADR 0042. Opções de critérios aceitas: ver <see cref="OptionKeys"/> e
/// <see cref="IActionRules.Options"/>.
/// </para>
/// </summary>
public sealed class Nbr8681 : IDesignCode, IActionRules
{
    /// <summary>Chaves das opções de critérios (<see cref="ProjectCriteria.Options"/>).</summary>
    public static class OptionKeys
    {
        /// <summary>
        /// Classe do peso próprio (γg da Tabela 1): <c>pelo-material</c> (padrão: sai do tipo do material de cada barra,
        /// casca e sólido) ou uma sobrescrita para o modelo inteiro, <c>metalica</c>, <c>pre-moldada-ou-madeira</c> ou
        /// <c>moldada-no-local</c>. O valor antigo <c>nao-informada</c> é lido como <c>pelo-material</c> (ADR 0049).
        /// </summary>
        public const string Structure = "estrutura";

        /// <summary>Classe de ψ adotada para as ações variáveis de uso sem classe própria (chave de <see cref="IActionRules.PsiClasses"/>).</summary>
        public const string Use = "uso";

        /// <summary>Ações permanentes <c>separadas</c> (um γ por classe) ou <c>agrupadas</c> (um γ só).</summary>
        public const string Permanent = "permanentes";

        /// <summary>Ações variáveis <c>separadas</c> ou <c>conjuntas</c>. As conjuntas exigem as permanentes agrupadas (nota da Tabela 5).</summary>
        public const string Variable = "variaveis";

        /// <summary>Famílias a gerar: <c>todas</c> ou lista separada por vírgula de <c>elu-normal</c>, <c>elu-especial</c>, <c>elu-excepcional</c>, <c>els-quase-permanente</c>, <c>els-frequente</c>, <c>els-rara</c>.</summary>
        public const string Families = "familias";

        /// <summary>
        /// Permanentes favoráveis: <c>auto</c> (padrão: por ação quando o modelo tem de 2 a <see cref="AutoPerActionLimit"/>
        /// ações permanentes independentes, em bloco fora disso), <c>sim</c> (todas desfavoráveis ou todas favoráveis, em
        /// bloco), <c>por-acao</c> (cada ação permanente favorável ou desfavorável de forma independente, para os casos em
        /// que parte das permanentes estabiliza e parte não, como na perda de equilíbrio de 5.1.7) ou <c>nao</c> (só
        /// desfavoráveis).
        /// </summary>
        public const string FavorablePermanent = "permanentes-favoraveis";

        /// <summary>Até quantas ações permanentes independentes o modo <c>auto</c> gera as favoráveis por ação (2ⁿ conjuntos).</summary>
        public const int AutoPerActionLimit = 4;

        /// <summary>Gerar todos os subconjuntos das ações variáveis (variável favorável fica de fora): <c>sim</c> ou <c>nao</c>.</summary>
        public const string Subsets = "subconjuntos";

        /// <summary>ψ0 efetivo nas combinações especiais ou de construção: <c>psi0</c> ou <c>psi2</c>.</summary>
        public const string EffectivePsiSpecial = "psi0-efetivo-especial";

        /// <summary>ψ0 efetivo nas combinações excepcionais: <c>psi2</c> ou <c>psi0</c>.</summary>
        public const string EffectivePsiExceptional = "psi0-efetivo-excepcional";

        /// <summary>Imperfeições globais nas combinações últimas: <c>elu</c> ou <c>nao</c>.</summary>
        public const string Imperfections = "imperfeicoes";

        /// <summary>
        /// Reduzir ψ2 (multiplicar por 0,7) nas combinações excepcionais em que a ação excepcional é o incêndio:
        /// <c>nao</c> ou <c>sim</c> (Tabela 6, nota c). Só vale com <see cref="EffectivePsiExceptional"/> igual a <c>psi2</c>.
        /// </summary>
        public const string FirePsi2Reduction = "reducao-psi2-incendio";

        /// <summary>
        /// Sobrecarga alternada entre vãos nas estruturas de concreto: <c>norma</c> (padrão: onde a NBR 6118, 14.6.6.3, não
        /// dispensa), <c>sempre</c> ou <c>nao</c>. Vale na hora de gerar as combinações, que criam os casos dos arranjos.
        /// </summary>
        public const string Arrangement = "alternancia";

        /// <summary>Número máximo de combinações geradas (inteiro).</summary>
        public const string Limit = "limite";
    }

    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");
    private static readonly string[] FamilyKeys =
        { "elu-normal", "elu-especial", "elu-excepcional", "els-quase-permanente", "els-frequente", "els-rara" };

    /// <summary>Classe de ψ das vigas de rolamento de pontes rolantes (Tabela 6), aceita também no nível básico.</summary>
    public const string CraneRunwayPsi = "viga-de-rolamento";

    /// <summary>Classe de ψ da multidão em passarela de pedestres, que o gerador de passarela grava em qualquer nível (Tabela 6: ψ₀ = 0,6).</summary>
    public const string FootbridgePsi = "passarela";

    private static readonly Lazy<Nbr8681> Lazy2025 = new(() => new Nbr8681(EmbeddedData.Read<Data>("nbr8681-2025.json")));

    private readonly Data _data;

    private Nbr8681(Data data)
    {
        _data = data;
        Status = data.Conferencia == "conferida" ? DataStatus.Reviewed : DataStatus.PendingReview;
        PermanentClasses = data.GammaPermanentes
            .Select(r => new ActionClass(r.Chave, r.Descricao, Ref(r.Item, r.Tabela), !r.Agrupada) { DescriptionEn = r.DescricaoEn }).ToList();
        VariableClasses = data.GammaVariaveis
            .Select(r => new ActionClass(r.Chave, r.Descricao, Ref(r.Item, r.Tabela), !r.Agrupada) { DescriptionEn = r.DescricaoEn }).ToList();
        PsiClasses = data.Psi.Select(r => new ActionClass(r.Chave, r.Descricao, Ref(r.Item, r.Tabela)) { DescriptionEn = r.DescricaoEn }).ToList();
        ExceptionalClasses = data.ClassesExcepcionais
            .Select(r => new ActionClass(r.Chave, r.Descricao, Ref(r.Item, r.Tabela)) { DescriptionEn = r.DescricaoEn }).ToList();
        FatigueFactors = data.Fadiga
            .Select(r => new FatigueFactor(r.Chave, r.Descricao, r.Psi1Fad, r.Ciclos, r.Vaos.Count > 0, Ref(r.Item, r.Tabela))).ToList();
        Options = new List<CriteriaOption>
        {
            new(OptionKeys.Structure, "Classe do peso próprio: pelo material de cada elemento ou a mesma para o modelo inteiro", new[] { "pelo-material", "metalica", "pre-moldada-ou-madeira", "moldada-no-local" }, "pelo-material", CriteriaLevel.Basic),
            new(OptionKeys.Use, "Classe de ψ das cargas de uso sem classe própria", data.Psi.Where(p => p.Chave.StartsWith("uso-", StringComparison.Ordinal)).Select(p => p.Chave).ToList(), string.Empty, CriteriaLevel.Basic),
            new(OptionKeys.Permanent, "Ações permanentes separadas ou agrupadas", new[] { "separadas", "agrupadas" }, "separadas", CriteriaLevel.Advanced),
            new(OptionKeys.Variable, "Ações variáveis separadas ou conjuntas", new[] { "separadas", "conjuntas" }, "separadas", CriteriaLevel.Advanced),
            new(OptionKeys.Families, "Famílias de combinações a gerar", Array.Empty<string>(), "todas", CriteriaLevel.Advanced),
            new(OptionKeys.FavorablePermanent, "Permanentes favoráveis: automático, em bloco, por ação ou não gerar", new[] { "auto", "sim", "por-acao", "nao" }, "auto", CriteriaLevel.Advanced),
            new(OptionKeys.Subsets, "Gerar todos os subconjuntos das ações variáveis", new[] { "sim", "nao" }, "sim", CriteriaLevel.Advanced),
            new(OptionKeys.EffectivePsiSpecial, "ψ0 efetivo nas combinações especiais ou de construção", new[] { "psi0", "psi2" }, "psi0", CriteriaLevel.Advanced),
            new(OptionKeys.EffectivePsiExceptional, "ψ0 efetivo nas combinações excepcionais", new[] { "psi2", "psi0" }, "psi2", CriteriaLevel.Advanced),
            new(OptionKeys.Imperfections, "Imperfeições globais nas combinações últimas", new[] { "elu", "nao" }, "elu", CriteriaLevel.Advanced),
            new(OptionKeys.FirePsi2Reduction, "Reduzir ψ2 por 0,7 nas combinações excepcionais de incêndio", new[] { "nao", "sim" }, "nao", CriteriaLevel.Advanced),
            new(OptionKeys.Arrangement, "Sobrecarga alternada entre vãos (estruturas de concreto)", new[] { "norma", "sempre", "nao" }, "norma", CriteriaLevel.Advanced),
            new(OptionKeys.Limit, "Número máximo de combinações geradas", Array.Empty<string>(), "20000", CriteriaLevel.Advanced),
        };
        Options = Options.Select(o => o with { Help = OptionHelp(o.Key) }).ToList();
        OverridableCoefficients = BuildOverridable().Select(c => c with { Help = CoefficientHelp(c) }).ToList();
    }

    /// <summary>Edição de 2025 da norma (a vigente).</summary>
    public static Nbr8681 Edition2025 => Lazy2025.Value;

    public string Id => _data.Id;

    public string Designation => _data.Norma;

    public string Edition => _data.Edicao;

    public string Title => _data.Titulo;

    public DataStatus Status { get; }

    public string DataSource => _data.Fonte;

    public IActionRules Actions => this;

    public IReadOnlyList<ActionClass> PermanentClasses { get; }

    public IReadOnlyList<ActionClass> VariableClasses { get; }

    public IReadOnlyList<ActionClass> PsiClasses { get; }

    public IReadOnlyList<ActionClass> ExceptionalClasses { get; }

    /// <summary>
    /// Fatores de redução para a combinação frequente de fadiga ψ1,fad e número de ciclos N (5.1.4.5, Tabela 7). A
    /// verificação de fadiga em si é das normas de cada material (5.1.8).
    /// </summary>
    public IReadOnlyList<FatigueFactor> FatigueFactors { get; }

    /// <summary>
    /// ψ1,fad de uma linha da Tabela 7. Para as vigas longitudinais de pontes rodoviárias, informe o vão: o valor é
    /// interpolado linearmente entre 100 m e 300 m (nota da tabela) e fica constante fora dessa faixa.
    /// </summary>
    public double FatigueFactorFor(string key, double? span = null)
    {
        var row = _data.Fadiga.FirstOrDefault(r => r.Chave == key)
            ?? throw new ArgumentException($"A linha \"{key}\" não existe na Tabela 7 da {Id}.", nameof(key));
        if (row.Vaos.Count == 0)
        {
            return row.Psi1Fad;
        }

        if (span is not { } l || !(l > 0))
        {
            throw new ArgumentException("Informe o vão (m) para as vigas longitudinais de pontes rodoviárias.", nameof(span));
        }

        var points = row.Vaos.Select(v => (Span: v[0], Value: v[1])).OrderBy(v => v.Span).ToList();
        if (l <= points[0].Span)
        {
            return points[0].Value;
        }

        for (var i = 1; i < points.Count; i++)
        {
            if (l <= points[i].Span)
            {
                var (a, b) = (points[i - 1], points[i]);
                return a.Value + (b.Value - a.Value) * (l - a.Span) / (b.Span - a.Span);
            }
        }

        return points[^1].Value;
    }

    public IReadOnlyList<CriteriaOption> Options { get; }

    public IReadOnlyList<Coefficient> OverridableCoefficients { get; }

    /// <summary>Critérios novos para esta norma, no nível básico e com os padrões.</summary>
    public ProjectCriteria NewCriteria() => new() { Code = Id, Level = CriteriaLevel.Basic };

    public IReadOnlyList<CriteriaIssue> Check(StructuralModel model, ProjectCriteria criteria)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(criteria);
        var resolver = new Resolver(this, criteria, model);
        resolver.CheckCriteria(model);
        return resolver.Issues;
    }

    public IReadOnlyList<CaseCoefficients> Describe(StructuralModel model, ProjectCriteria criteria)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(criteria);
        var resolver = new Resolver(this, criteria, model);
        var list = new List<CaseCoefficients>();
        foreach (var c in model.LoadCases)
        {
            var source = c.Imperfection?.Source ?? c;
            var coefficients = new List<Coefficient>();
            string? gammaClass = null;
            string? psiClass = null;
            try
            {
                switch (source.Nature)
                {
                    case LoadNature.Permanent:
                        gammaClass = resolver.PermanentRow(source).Chave;
                        foreach (var column in Columns)
                        {
                            coefficients.Add(resolver.GammaG(source, column, false) with { Symbol = $"γg ({column}, desfavorável)" });
                            coefficients.Add(resolver.GammaG(source, column, true) with { Symbol = $"γg ({column}, favorável)" });
                        }

                        break;
                    case LoadNature.Variable or LoadNature.Wind or LoadNature.Temperature:
                        gammaClass = resolver.VariableRow(source).Chave;
                        psiClass = resolver.PsiRow(source).Chave;
                        coefficients.AddRange(Columns.Select(column => resolver.GammaQ(source, column) with { Symbol = $"γq ({column})" }));
                        coefficients.AddRange(Enumerable.Range(0, 3).Select(i => resolver.Psi(source, i)));
                        break;
                    case LoadNature.Exceptional or LoadNature.Seismic:
                        gammaClass = source.GammaClass ?? "geral";
                        coefficients.Add(resolver.GammaExceptional());
                        break;
                }
            }
            catch (CriteriaException)
            {
                // Classe desconhecida: o erro já aparece em Check; o caso fica sem coeficientes.
            }

            list.Add(new CaseCoefficients(c, gammaClass, psiClass, coefficients));
        }

        return list;
    }

    public CombinationSet Generate(StructuralModel model, ProjectCriteria criteria)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(criteria);
        var resolver = new Resolver(this, criteria, model);
        resolver.CheckCriteria(model);
        if (resolver.Issues.Any(i => i.Kind == CriteriaIssueKind.Error))
        {
            return new CombinationSet(Array.Empty<GeneratedCombination>(), resolver.Issues);
        }

        try
        {
            var combinations = new Generator(this, model, criteria, resolver).Run();
            return new CombinationSet(combinations, resolver.Issues.Distinct().ToList());
        }
        catch (CriteriaException e)
        {
            resolver.Issues.Add(e.Issue);
            return new CombinationSet(Array.Empty<GeneratedCombination>(), resolver.Issues.Distinct().ToList());
        }
    }

    private static readonly string[] Columns = { "normal", "especial", "excepcional" };

    private NormReference Ref(string? item, string? table = null) => new(_data.Norma, _data.Edicao, item, table);

    private static string Number(double value) => value.ToString("0.####", PtBr);

    private HelpText? OptionHelp(string key) =>
        _data.Ajuda.Opcoes.TryGetValue(key, out var h)
            ? new HelpText(h.Pt, h.En, h.Item is null ? null : Ref(h.Item, h.Tabela))
            : null;

    /// <summary>
    /// Ajuda de um coeficiente sobrescrevível, montada com o modelo de texto do tipo (γg, γq, ψ0…) e a descrição da
    /// linha da tabela. A chave segue <see cref="OverridableCoefficients"/>: <c>gamma:classe:coluna[:efeito]</c>,
    /// <c>psiN:classe</c> ou uma chave única.
    /// </summary>
    private HelpText? CoefficientHelp(Coefficient c)
    {
        var help = _data.Ajuda;
        var parts = c.Symbol.Split(':');
        HelpEntry? template;
        string? classPt = null, classEn = null;
        string column = string.Empty, effect = string.Empty;
        if (help.Coeficientes.TryGetValue(c.Symbol, out var single))
        {
            template = single;
        }
        else if (parts[0] == "gamma" && _data.GammaPermanentes.FirstOrDefault(r => r.Chave == parts[1]) is { } g && parts.Length == 4)
        {
            template = help.Coeficientes.GetValueOrDefault("gamma-permanente");
            (classPt, classEn, column, effect) = (g.Descricao, g.DescricaoEn, parts[2], parts[3]);
        }
        else if (parts[0] == "gamma" && _data.GammaVariaveis.FirstOrDefault(r => r.Chave == parts[1]) is { } q)
        {
            template = help.Coeficientes.GetValueOrDefault("gamma-variavel");
            (classPt, classEn, column) = (q.Descricao, q.DescricaoEn, parts[2]);
        }
        else if (parts[0] is "psi0" or "psi1" or "psi2" && _data.Psi.FirstOrDefault(r => r.Chave == parts[1]) is { } p)
        {
            template = help.Coeficientes.GetValueOrDefault(parts[0]);
            (classPt, classEn) = (p.Descricao, p.DescricaoEn);
        }
        else
        {
            return null;
        }

        if (template is null)
        {
            return null;
        }

        string Fill(string text, bool en)
        {
            string Word(Dictionary<string, HelpEntry> words, string key) =>
                words.TryGetValue(key, out var w) ? (en ? w.En : w.Pt) : key;
            return text
                .Replace("{classe}", (en ? classEn ?? classPt : classPt) ?? string.Empty, StringComparison.Ordinal)
                .Replace("{coluna}", Word(help.Colunas, column), StringComparison.Ordinal)
                .Replace("{efeito}", Word(help.Efeitos, effect), StringComparison.Ordinal);
        }

        return new HelpText(Fill(template.Pt, false), Fill(template.En, true), c.Source);
    }

    private List<Coefficient> BuildOverridable()
    {
        var list = new List<Coefficient>();
        foreach (var r in _data.GammaPermanentes)
        {
            foreach (var column in Columns)
            {
                list.Add(new($"gamma:{r.Chave}:{column}:desfavoravel", r.Column(column)[0], Ref(r.Item, r.Tabela)));
                list.Add(new($"gamma:{r.Chave}:{column}:favoravel", r.Column(column)[1], Ref(r.Item, r.Tabela)));
            }
        }

        foreach (var r in _data.GammaVariaveis)
        {
            list.AddRange(Columns.Select(column => new Coefficient($"gamma:{r.Chave}:{column}", r.Column(column), Ref(r.Item, r.Tabela))));
        }

        foreach (var r in _data.Psi)
        {
            list.Add(new($"psi0:{r.Chave}", r.Psi0, Ref(r.Item, r.Tabela)));
            list.Add(new($"psi1:{r.Chave}", r.Psi1, Ref(r.Item, r.Tabela)));
            list.Add(new($"psi2:{r.Chave}", r.Psi2, Ref(r.Item, r.Tabela)));
        }

        list.Add(new("gamma:excepcional", _data.Regras.GammaExcepcional.Valor, Ref(_data.Regras.GammaExcepcional.Item)));
        list.Add(new("fator:incendio-psi2", _data.Regras.IncendioPsi2.Valor, Ref(_data.Regras.IncendioPsi2.Item, _data.Regras.IncendioPsi2.Tabela)));
        return list;
    }

    private sealed class CriteriaException : Exception
    {
        public CriteriaException(CriteriaIssue issue)
            : base(issue.Message)
        {
            Issue = issue;
        }

        public CriteriaIssue Issue { get; }
    }

    /// <summary>Resolve classe e coeficiente de cada caso com os critérios do projeto e junta as observações.</summary>
    private sealed class Resolver
    {
        private readonly Nbr8681 _code;
        private readonly ProjectCriteria _criteria;
        private readonly StructuralModel _model;
        private HashSet<string>? _tendonCases;
        private (string? Key, string? Issue)? _selfWeight;
        private readonly Dictionary<string, CoefficientOverride> _overrides = new(StringComparer.Ordinal);
        private readonly Dictionary<string, Coefficient> _norm;

        public Resolver(Nbr8681 code, ProjectCriteria criteria, StructuralModel model)
        {
            _code = code;
            _criteria = criteria;
            _model = model;
            _norm = code.OverridableCoefficients.ToDictionary(c => c.Symbol, StringComparer.Ordinal);
            foreach (var o in criteria.Overrides)
            {
                _overrides[o.Key] = o;
            }
        }

        public List<CriteriaIssue> Issues { get; } = new();

        public string Option(string key)
        {
            var value = _criteria.Option(key, _code.Options.First(o => o.Key == key).Default);
            return key == OptionKeys.Structure && value == LegacyStructureDefault ? "pelo-material" : value;
        }

        /// <summary>Valor padrão antigo da opção <see cref="OptionKeys.Structure"/>, aceito como <c>pelo-material</c>.</summary>
        private const string LegacyStructureDefault = "nao-informada";

        public void CheckCriteria(StructuralModel model)
        {
            void Error(string id, string message) => Issues.Add(new(CriteriaIssueKind.Error, id, message));

            if (_code.Status == DataStatus.PendingReview)
            {
                Issues.Add(new(CriteriaIssueKind.Note, "DADOS_A_CONFERIR",
                    $"Os coeficientes da {_code.Designation}:{_code.Edition} cadastrados no Reação ainda não foram conferidos contra o texto da norma. Confira os valores do memorial antes de usar em projeto."));
            }

            if (!string.Equals(_criteria.Code, _code.Id, StringComparison.OrdinalIgnoreCase))
            {
                Error("NORMA", $"Os critérios indicam a norma \"{_criteria.Code}\", não a {_code.Id}.");
            }

            foreach (var (key, value) in _criteria.Options)
            {
                var option = _code.Options.FirstOrDefault(o => o.Key == key);
                if (option is null)
                {
                    Error("OPCAO_DESCONHECIDA", $"A opção \"{key}\" não existe na {_code.Id}.");
                    continue;
                }

                var valid = key switch
                {
                    OptionKeys.Families => value == "todas" || value.Split(',', StringSplitOptions.TrimEntries).All(f => FamilyKeys.Contains(f)),
                    OptionKeys.Limit => int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n > 0,
                    OptionKeys.Use => value.Length == 0 || option.Values.Contains(value),
                    OptionKeys.Structure => value == LegacyStructureDefault || option.Values.Contains(value),
                    _ => option.Values.Contains(value),
                };
                if (!valid)
                {
                    Error("OPCAO_INVALIDA", $"A opção \"{key}\" não aceita o valor \"{value}\".");
                }
                else if (option.Level > _criteria.Level && Option(key) != option.Default)
                {
                    Error("NIVEL", $"A opção \"{key}\" só pode ser alterada a partir do nível {LevelName(option.Level)} do perfil de critérios.");
                }
            }

            if (_criteria.Level == CriteriaLevel.Basic)
            {
                // A ponte rolante e a multidão da passarela vêm do gerador com a classe delas em qualquer nível: a de uso adotada na falta tem ψ₀ menor.
                foreach (var c in model.LoadCases.Where(c => c.GammaClass is not null || (c.PsiClass is not null && c.PsiClass != CraneRunwayPsi && c.PsiClass != FootbridgePsi)))
                {
                    Error("NIVEL", $"O caso \"{c.Name}\" tem classe própria de γ ou ψ; isso exige o nível avançado do perfil de critérios.");
                }
            }

            if (_criteria.Level != CriteriaLevel.Expert && _criteria.Overrides.Count > 0)
            {
                Error("NIVEL", "Trocar coeficientes da norma exige o nível especialista do perfil de critérios.");
            }

            foreach (var o in _criteria.Overrides)
            {
                if (!_norm.TryGetValue(o.Key, out var norm))
                {
                    Error("COEFICIENTE_DESCONHECIDO", $"O coeficiente \"{o.Key}\" não existe na {_code.Id}.");
                }
                else if (!double.IsFinite(o.Value) || o.Value < 0)
                {
                    Error("COEFICIENTE_INVALIDO", $"O valor informado para \"{o.Key}\" não é válido.");
                }
                else if (Math.Abs(o.Value - norm.Value) > 1e-12)
                {
                    var reason = string.IsNullOrWhiteSpace(o.Justification) ? "Sem justificativa informada." : $"Justificativa: {o.Justification}";
                    Issues.Add(new(CriteriaIssueKind.Deviation, "DESVIO_COEFICIENTE",
                        $"Coeficiente {o.Key}: adotado {Number(o.Value)}; a norma indica {Number(norm.Value)} ({norm.Source}). {reason}", norm.Source));
                }
            }

            if (Option(OptionKeys.Variable) == "conjuntas" && Option(OptionKeys.Permanent) != "agrupadas")
            {
                Issues.Add(new(CriteriaIssueKind.Error, "OPCAO_INVALIDA",
                    "Ações variáveis conjuntas exigem as ações permanentes agrupadas.", _code.Ref("5.1.4.2", "Tabela 5")));
            }

            if (Option(OptionKeys.FavorablePermanent) == "nao")
            {
                Issues.Add(new(CriteriaIssueKind.Deviation, "DESVIO_SEM_FAVORAVEIS",
                    "As combinações com as ações permanentes favoráveis não são geradas: os casos em que o peso alivia o esforço (sucção de vento, tombamento) ficam sem verificação.",
                    _code.Ref(_code._data.Regras.EluNormal.Item)));
            }

            if (Option(OptionKeys.Subsets) == "nao")
            {
                Issues.Add(new(CriteriaIssueKind.Deviation, "DESVIO_SEM_SUBCONJUNTOS",
                    "Todas as ações variáveis entram juntas em cada combinação: as variáveis de efeito favorável não são retiradas.",
                    _code.Ref(_code._data.Regras.EluNormal.Item)));
            }

            if (Option(OptionKeys.Arrangement) == "nao")
            {
                Issues.Add(new(CriteriaIssueKind.Deviation, "DESVIO_SEM_ALTERNANCIA",
                    "A sobrecarga entra em todos os vãos ao mesmo tempo, sem os arranjos alternados, mesmo onde a NBR 6118 não os dispensa.",
                    new NormReference("ABNT NBR 6118", "2023", "14.6.6.3", null)));
            }

            var families = Option(OptionKeys.Families);
            if (families != "todas" && _criteria.Options.ContainsKey(OptionKeys.Families))
            {
                Issues.Add(new(CriteriaIssueKind.Deviation, "DESVIO_FAMILIAS", $"Só as famílias escolhidas são geradas: {families}."));
            }

            foreach (var c in model.LoadCases.Where(c => c.Imperfection is null))
            {
                try
                {
                    switch (c.Nature)
                    {
                        case LoadNature.Unspecified:
                            Issues.Add(new(CriteriaIssueKind.Note, "SEM_NATUREZA", $"O caso \"{c.Name}\" não tem natureza e não entra nas combinações geradas."));
                            break;
                        case LoadNature.Permanent:
                            PermanentRow(c, note: true);
                            break;
                        case LoadNature.Variable or LoadNature.Wind or LoadNature.Temperature:
                            VariableRow(c);
                            PsiRow(c, note: true);
                            break;
                        case LoadNature.Exceptional or LoadNature.Seismic when c.GammaClass is { } key
                            && !_code._data.ClassesExcepcionais.Any(r => r.Chave == key):
                            throw Unknown(c, key, "ação excepcional");
                    }
                }
                catch (CriteriaException e)
                {
                    Issues.Add(e.Issue);
                }
            }

            foreach (var c in model.LoadCases.Where(c => c.Imperfection is not null))
            {
                var link = c.Imperfection!;
                if (!model.LoadCases.Any(x => ReferenceEquals(x, link.Source)) || link.Source.Imperfection is not null)
                {
                    Error("IMPERFEICAO", $"O caso de imperfeição \"{c.Name}\" não aponta para um caso de cargas do modelo.");
                }
                else if (link.Direction is not (LoadDirection.GlobalX or LoadDirection.GlobalY))
                {
                    Error("IMPERFEICAO", $"O caso de imperfeição \"{c.Name}\" precisa ter direção global X ou Y.");
                }
            }
        }

        public GammaPermanentRow PermanentRow(LoadCase c, bool note = false)
        {
            var rows = _code._data.GammaPermanentes;
            if (c.GammaClass is { } own && rows.FirstOrDefault(r => r.Chave == own) is { Indireta: true } indirect)
            {
                return indirect;
            }

            // Caso dos cabos de uma laje protendida, sem classe dada: protensão (Tabela 3; NBR 6118, 11.7.1: 1,2 e 0,9).
            if (c.GammaClass is null && (_tendonCases ??= _model.Plates.SelectMany(x => x.Tendons ?? []).Select(t => t.LoadCase).ToHashSet(StringComparer.Ordinal)).Contains(c.Name))
            {
                return rows.First(r => r.Chave == "protensao");
            }

            if (Option(OptionKeys.Permanent) == "agrupadas")
            {
                return rows.First(r => r.Chave == "agrupada");
            }

            if (c.GammaClass is { } key)
            {
                return rows.FirstOrDefault(r => r.Chave == key) ?? throw Unknown(c, key, "γ de ação permanente");
            }

            if (c.IncludeSelfWeight)
            {
                var structure = Option(OptionKeys.Structure);
                if (structure != "pelo-material")
                {
                    return rows.First(r => r.Chave == "pp-" + structure);
                }

                var (selfWeight, issue) = _selfWeight ??= SelfWeightClass();
                if (note && issue is not null)
                {
                    Issues.Add(new(CriteriaIssueKind.Note, "PP_MATERIAIS_MISTOS", $"Caso \"{c.Name}\": {issue}", _code.Ref("5.1.4.1", "Tabela 1")));
                }

                if (selfWeight is not null)
                {
                    return rows.First(r => r.Chave == selfWeight);
                }

                if (note)
                {
                    Issues.Add(new(CriteriaIssueKind.Note, "PP_SEM_TIPO",
                        $"Caso \"{c.Name}\": há elementos com peso cujo material não tem tipo (aço, concreto moldado no local, pré-moldado ou madeira); adotada a classe de maior coeficiente. Informe o tipo dos materiais ou escolha a classe do peso próprio nos critérios.",
                        _code.Ref("5.1.4.1", "Tabela 1")));
                }

                return rows.First(r => r.Chave == "construtivos-gerais");
            }

            if (note)
            {
                Issues.Add(new(CriteriaIssueKind.Note, "PADRAO_GAMMA",
                    $"Caso \"{c.Name}\": sem classe de ação permanente; adotada a de maior coeficiente (elementos construtivos em geral e equipamentos)."));
            }

            return rows.First(r => r.Chave == "construtivos-gerais");
        }

        /// <summary>
        /// Classe do peso próprio pelo tipo do material dos elementos com peso (ADR 0049). Um só tipo dá a classe dele;
        /// tipos diferentes dão a de maior γg desfavorável, com uma observação, porque o caso de peso próprio é um só
        /// e o solver não separa o peso por material. Algum elemento sem tipo devolve classe nula.
        /// </summary>
        private (string? Key, string? Issue) SelfWeightClass()
        {
            var materials = _model.Members.Select(m => m.Material)
                .Concat(_model.Shells.Select(x => x.Material))
                .Concat(_model.Solids.Select(x => x.Material))
                .Where(m => m.UnitWeight > 0)
                .ToList();
            var keys = materials.Select(m => SelfWeightKey(m.Kind)).Distinct().ToList();
            if (keys.Count == 0 || keys.Contains(null))
            {
                return (null, null);
            }

            if (keys.Count == 1)
            {
                return (keys[0], null);
            }

            var rows = _code._data.GammaPermanentes.Where(r => keys.Contains(r.Chave)).ToList();
            var worst = rows.OrderByDescending(r => r.Normal[0]).First();
            var names = string.Join(", ", rows.Select(r => r.Descricao.ToLowerInvariant()));
            return (worst.Chave, $"o modelo mistura materiais ({names}); o peso próprio usa o maior coeficiente entre eles ({worst.Descricao.ToLowerInvariant()}). Para coeficientes separados, ponha o peso de cada material num caso próprio.");
        }

        /// <summary>Linha da Tabela 1 que corresponde ao tipo do material, ou nula quando o tipo não basta.</summary>
        internal static string? SelfWeightKey(MaterialKind kind) => kind switch
        {
            MaterialKind.Steel or MaterialKind.Aluminum => "pp-metalica",
            MaterialKind.PrecastConcrete or MaterialKind.Timber => "pp-pre-moldada-ou-madeira",
            MaterialKind.CastInPlaceConcrete => "pp-moldada-no-local",
            MaterialKind.Masonry => "construtivos-gerais",
            _ => null,
        };

        public GammaVariableRow VariableRow(LoadCase c)
        {
            var rows = _code._data.GammaVariaveis;
            // Nota da Tabela 5: com as variáveis conjuntas, a temperatura pode continuar com o coeficiente da Tabela 4.
            if (Option(OptionKeys.Variable) == "conjuntas" && !(c.Nature == LoadNature.Temperature && c.GammaClass is null))
            {
                return rows.First(r => r.Chave == "conjunta");
            }

            var key = c.GammaClass ?? c.Nature switch
            {
                LoadNature.Wind => "vento",
                LoadNature.Temperature => "temperatura",
                _ => "geral",
            };
            return rows.FirstOrDefault(r => r.Chave == key) ?? throw Unknown(c, key, "γ de ação variável");
        }

        public PsiRow PsiRow(LoadCase c, bool note = false)
        {
            var rows = _code._data.Psi;
            var key = c.PsiClass ?? c.Nature switch
            {
                LoadNature.Wind => "vento",
                LoadNature.Temperature => "temperatura",
                _ => Option(OptionKeys.Use),
            };
            if (key.Length == 0)
            {
                if (note)
                {
                    Issues.Add(new(CriteriaIssueKind.Note, "PADRAO_PSI",
                        $"Caso \"{c.Name}\": sem classe de uso para os fatores ψ; adotada a de maiores fatores entre as de edifícios (bibliotecas, arquivos, depósitos, oficinas e garagens); reservatório, silo e ponte rolante pedem fatores maiores."));
                }

                key = "uso-deposito";
            }

            return rows.FirstOrDefault(r => r.Chave == key) ?? throw Unknown(c, key, "ψ");
        }

        public Coefficient GammaG(LoadCase c, string column, bool favorable)
        {
            var row = PermanentRow(c);
            return Make("γg", $"gamma:{row.Chave}:{column}:{(favorable ? "favoravel" : "desfavoravel")}");
        }

        public Coefficient GammaQ(LoadCase c, string column) => Make("γq", $"gamma:{VariableRow(c).Chave}:{column}");

        public Coefficient Psi(LoadCase c, int index) => Make($"ψ{index}", $"psi{index}:{PsiRow(c).Chave}");

        public Coefficient GammaExceptional() => Make("γf", "gamma:excepcional");

        public Coefficient FireFactor() => Make("fator de incêndio sobre ψ2", "fator:incendio-psi2");

        private Coefficient Make(string symbol, string key)
        {
            var norm = _norm[key];
            return _overrides.TryGetValue(key, out var o) && Math.Abs(o.Value - norm.Value) > 1e-12
                ? new Coefficient(symbol, o.Value, norm.Source, norm.Value, o.Justification)
                : norm with { Symbol = symbol, Help = null };
        }

        private CriteriaException Unknown(LoadCase c, string key, string what) => new(new CriteriaIssue(
            CriteriaIssueKind.Error, "CLASSE_DESCONHECIDA", $"Caso \"{c.Name}\": a classe \"{key}\" não existe na {_code.Id} para {what}."));

        private static string LevelName(CriteriaLevel level) => level switch
        {
            CriteriaLevel.Basic => "básico",
            CriteriaLevel.Advanced => "avançado",
            _ => "especialista",
        };
    }

    /// <summary>Uma ação: um caso sozinho ou um grupo de cargas. Cada alternativa é a lista de casos que atuam juntos.</summary>
    private sealed record ActionUnit(string Name, LoadNature Nature, LoadOccurrence Occurrence, IReadOnlyList<IReadOnlyList<LoadCase>> Alternatives)
    {
        /// <summary>Arranjos parciais da sobrecarga (<see cref="LoadGroup.IsArrangement"/>), fora das alternativas; o de mesma posição atua junto nas outras ações.</summary>
        public IReadOnlyList<LoadCase> Partials { get; init; } = [];
    }

    private sealed class Generator
    {
        private readonly Nbr8681 _code;
        private readonly StructuralModel _model;
        private readonly Resolver _resolver;
        private readonly List<GeneratedCombination> _result = new();
        private readonly HashSet<string> _seen = new(StringComparer.Ordinal);
        private readonly Dictionary<LoadCase, int> _index = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<string, int> _counters = new(StringComparer.Ordinal);
        private readonly List<LoadCase> _imperfections;
        private readonly Dictionary<LoadCase, LoadCase> _wholeOf = new(ReferenceEqualityComparer.Instance);
        private readonly int _limit;

        public Generator(Nbr8681 code, StructuralModel model, ProjectCriteria criteria, Resolver resolver)
        {
            _ = criteria;
            _code = code;
            _model = model;
            _resolver = resolver;
            for (var i = 0; i < model.LoadCases.Count; i++)
            {
                _index[model.LoadCases[i]] = i;
            }

            foreach (var g in model.LoadGroups.Where(g => g.IsArrangement))
            {
                foreach (var c in g.Cases)
                {
                    _wholeOf[c] = g.Cases[0];
                }
            }

            _imperfections = resolver.Option(OptionKeys.Imperfections) == "elu"
                ? model.LoadCases.Where(c => c.Imperfection is not null).ToList()
                : new List<LoadCase>();
            _limit = int.Parse(resolver.Option(OptionKeys.Limit), CultureInfo.InvariantCulture);
        }

        public List<GeneratedCombination> Run()
        {
            var units = Units();
            var permanent = units.Where(u => u.Nature == LoadNature.Permanent).ToList();
            var variable = units.Where(u => u.Nature is LoadNature.Variable or LoadNature.Wind or LoadNature.Temperature).ToList();
            var normal = variable.Where(u => u.Occurrence == LoadOccurrence.Normal).ToList();
            var special = variable.Where(u => u.Occurrence == LoadOccurrence.SpecialOrConstruction).ToList();
            var exceptional = units.Where(u => u.Nature is LoadNature.Exceptional or LoadNature.Seismic).ToList();
            if (normal.Count > 16)
            {
                throw new CriteriaException(new(CriteriaIssueKind.Error, "LIMITE",
                    $"Há {normal.Count} ações variáveis independentes; reúna casos em grupos de cargas para gerar as combinações."));
            }

            var familiesOption = _resolver.Option(OptionKeys.Families);
            var families = familiesOption == "todas" ? FamilyKeys : familiesOption.Split(',', StringSplitOptions.TrimEntries);
            var favorableOption = _resolver.Option(OptionKeys.FavorablePermanent);
            if (favorableOption == "auto")
            {
                // Com mais de uma permanente, uma pode estabilizar e outra não (5.1.7): por ação, enquanto 2ⁿ for pequeno.
                favorableOption = permanent.Count is >= 2 and <= OptionKeys.AutoPerActionLimit ? "por-acao" : "sim";
                if (permanent.Count > OptionKeys.AutoPerActionLimit)
                {
                    _resolver.Issues.Add(new(CriteriaIssueKind.Note, "PERMANENTES_EM_BLOCO",
                        $"Há {permanent.Count} ações permanentes independentes: as favoráveis foram geradas em bloco. Para gerá-las por ação, reúna casos em grupos de cargas (até {OptionKeys.AutoPerActionLimit}) ou escolha \"por ação\" nos critérios.",
                        _code.Ref(_code._data.Regras.EluNormal.Item)));
                }
            }

            var favorable = FavorableSets(permanent, favorableOption);
            var full = (1 << normal.Count) - 1;
            var masks = _resolver.Option(OptionKeys.Subsets) == "sim"
                ? Enumerable.Range(0, full + 1).OrderByDescending(BitCount).ThenBy(m => m).ToList()
                : new[] { full, 0 }.Distinct().ToList();
            List<ActionUnit> Subset(int mask) => normal.Where((_, i) => (mask & (1 << i)) != 0).ToList();
            // Sobrecarga alternada: um arranjo de cada vez, o mesmo em todas as sobrecargas, com as que não alternam inteiras.
            // Temperatura e grupos alternativos (ponte rolante) ficam fora, e o vento só entra no ELU, senão os arranjos multiplicariam tudo.
            var gravity = normal.Where(u => u.Nature == LoadNature.Variable && u.Alternatives.Count == 1).ToList();
            var arrangements = Enumerable.Range(0, gravity.Select(u => u.Partials.Count).DefaultIfEmpty(0).Max())
                .Select(k => gravity.Select(u => k < u.Partials.Count ? u with { Alternatives = new[] { new[] { u.Partials[k] } } } : u).ToList()).ToList();
            var rules = _code._data.Regras;
            var psiSpecial = _resolver.Option(OptionKeys.EffectivePsiSpecial) == "psi2" ? 2 : 0;
            var psiExceptional = _resolver.Option(OptionKeys.EffectivePsiExceptional) == "psi2" ? 2 : 0;
            var fireReduction = _resolver.Option(OptionKeys.FirePsi2Reduction) == "sim";
            static bool IsFire(ActionUnit u) => u.Alternatives.All(a => a.All(x => x.GammaClass == "incendio"));

            TermSpec Permanent(LoadCase c, string column, bool fav)
            {
                var g = _resolver.GammaG(c, column, fav);
                return new(g.Value, new[] { g }, fav ? "permanente favorável" : "permanente");
            }

            TermSpec Accompanying(LoadCase c, string column, int psiIndex)
            {
                var g = _resolver.GammaQ(c, column);
                var p = _resolver.Psi(c, psiIndex);
                return new(g.Value * p.Value, new[] { g, p }, "variável secundária");
            }

            // Estados-limites últimos: Σ γg·G + γq·(Q1 + Σ ψ0·Qj), com a ação principal Q1 trocada a cada vez.
            if (families.Contains("elu-normal"))
            {
                var rule = _code.Ref(rules.EluNormal.Item);
                void Normal(HashSet<ActionUnit> favSet, List<ActionUnit> subset)
                {
                    foreach (var leading in subset.Count == 0 ? new ActionUnit?[] { null } : subset.Cast<ActionUnit?>())
                    {
                        Emit(CombinationKind.UltimateNormal, "ELU-N", rule, permanent.Concat(subset).ToList(), true, (u, c) =>
                        {
                            if (u.Nature == LoadNature.Permanent)
                            {
                                return Permanent(c, "normal", favSet.Contains(u));
                            }

                            if (!ReferenceEquals(u, leading))
                            {
                                return Accompanying(c, "normal", 0);
                            }

                            var g = _resolver.GammaQ(c, "normal");
                            return new(g.Value, new[] { g }, "variável principal");
                        });
                    }
                }

                foreach (var favSet in favorable)
                {
                    foreach (var mask in masks)
                    {
                        Normal(favSet, Subset(mask));
                    }
                }

                // Nos arranjos, as permanentes vão todas desfavoráveis ou todas favoráveis: por ação, os casos dobrariam a cada permanente.
                var wind = normal.Where(u => u.Nature == LoadNature.Wind).ToList();
                foreach (var favSet in favorable.Where(f => f.Count == 0 || f.Count == permanent.Count))
                {
                    foreach (var arrangement in arrangements)
                    {
                        Normal(favSet, arrangement);
                        if (wind.Count > 0)
                        {
                            Normal(favSet, [.. arrangement, .. wind]);
                        }
                    }
                }
            }

            if (families.Contains("elu-especial"))
            {
                var rule = _code.Ref(rules.EluEspecial.Item);
                foreach (var main in special)
                {
                    foreach (var favSet in favorable)
                    {
                        foreach (var mask in masks)
                        {
                            // Vento de construção (montagem, estrutura sem fechamento) já é o vento da etapa: o vento do prédio
                            // pronto não o acompanha, porque só sopra um vento de cada vez.
                            var others = Subset(mask).Where(u => !(main.Nature == LoadNature.Wind && u.Nature == LoadNature.Wind));
                            Emit(CombinationKind.UltimateSpecial, "ELU-E", rule, permanent.Append(main).Concat(others).ToList(), true, (u, c) =>
                            {
                                if (u.Nature == LoadNature.Permanent)
                                {
                                    return Permanent(c, "especial", favSet.Contains(u));
                                }

                                if (!ReferenceEquals(u, main))
                                {
                                    return Accompanying(c, "especial", psiSpecial);
                                }

                                var g = _resolver.GammaQ(c, "especial");
                                return new(g.Value, new[] { g }, "variável especial (principal)");
                            });
                        }
                    }
                }
            }

            if (families.Contains("elu-excepcional"))
            {
                var rule = _code.Ref(rules.EluExcepcional.Item);
                if (exceptional.Count > 0 && psiExceptional == 2)
                {
                    _resolver.Issues.Add(new(CriteriaIssueKind.Note, "PSI_EFETIVO_EXCEPCIONAL",
                        "Combinações excepcionais: a ação excepcional foi tomada como de duração muito curta, e as variáveis que a acompanham entram com ψ2.", rule));
                }

                if (fireReduction && psiExceptional != 2 && exceptional.Any(IsFire))
                {
                    _resolver.Issues.Add(new(CriteriaIssueKind.Note, "REDUCAO_INCENDIO_SEM_EFEITO",
                        "A redução de ψ2 em incêndio não foi aplicada: as variáveis das combinações excepcionais estão com ψ0.", rule));
                }

                foreach (var main in exceptional)
                {
                    var fire = fireReduction && psiExceptional == 2 && IsFire(main);
                    foreach (var favSet in favorable)
                    {
                        foreach (var mask in masks)
                        {
                            Emit(CombinationKind.UltimateExceptional, "ELU-X", rule, permanent.Append(main).Concat(Subset(mask)).ToList(), true, (u, c) =>
                            {
                                if (u.Nature == LoadNature.Permanent)
                                {
                                    return Permanent(c, "excepcional", favSet.Contains(u));
                                }

                                if (!ReferenceEquals(u, main))
                                {
                                    var spec = Accompanying(c, "excepcional", psiExceptional);
                                    if (!fire)
                                    {
                                        return spec;
                                    }

                                    var f = _resolver.FireFactor();
                                    return new(spec.Factor * f.Value, spec.Coefficients.Append(f).ToList(), spec.Role);
                                }

                                var g = _resolver.GammaExceptional();
                                return new(g.Value, new[] { g }, "excepcional");
                            });
                        }
                    }
                }
            }

            // Estados-limites de serviço: permanentes com o valor característico; variáveis com ψ1 e ψ2.
            static TermSpec Characteristic(string role) => new(1.0, Array.Empty<Coefficient>(), role);
            TermSpec Reduced(LoadCase c, int psiIndex, string role)
            {
                var p = _resolver.Psi(c, psiIndex);
                return new(p.Value, new[] { p }, role);
            }

            if (families.Contains("els-quase-permanente"))
            {
                var rule = _code.Ref(rules.ElsQuasePermanente.Item);
                foreach (var subset in masks.Select(Subset).Concat(arrangements))
                {
                    Emit(CombinationKind.ServiceQuasiPermanent, "ELS-QP", rule, permanent.Concat(subset).ToList(), false, (u, c) =>
                        u.Nature == LoadNature.Permanent ? Characteristic("permanente") : Reduced(c, 2, "variável quase permanente"));
                }
            }

            foreach (var (family, kind, prefix, item, main, others) in new[]
                     {
                         ("els-frequente", CombinationKind.ServiceFrequent, "ELS-F", rules.ElsFrequente.Item, 1, 2),
                         ("els-rara", CombinationKind.ServiceRare, "ELS-R", rules.ElsRara.Item, -1, 1),
                     })
            {
                if (!families.Contains(family))
                {
                    continue;
                }

                var rule = _code.Ref(item);
                foreach (var subset in masks.Select(Subset).Concat(arrangements))
                {
                    // Sem variáveis (todas aliviam), a combinação só das permanentes também é rara e frequente, como no ELU
                    // (achado do sorteio contra a enumeração completa: o pior da família ficava de fora).
                    foreach (var leading in subset.Count == 0 ? new ActionUnit?[] { null } : subset.Cast<ActionUnit?>())
                    {
                        Emit(kind, prefix, rule, permanent.Concat(subset).ToList(), false, (u, c) =>
                        {
                            if (u.Nature == LoadNature.Permanent)
                            {
                                return Characteristic("permanente");
                            }

                            if (!ReferenceEquals(u, leading))
                            {
                                return Reduced(c, others, "variável secundária");
                            }

                            return main < 0 ? Characteristic("variável principal") : Reduced(c, main, "variável principal");
                        });
                    }
                }
            }

            return _result;
        }

        private static int BitCount(int value) => System.Numerics.BitOperations.PopCount((uint)value);

        /// <summary>
        /// Conjuntos de ações permanentes tomadas como favoráveis. Em bloco: nenhuma ou todas. Por ação: todos os
        /// subconjuntos, para cobrir permanentes estabilizantes e não estabilizantes ao mesmo tempo (5.1.7).
        /// </summary>
        private static List<HashSet<ActionUnit>> FavorableSets(IReadOnlyList<ActionUnit> permanent, string option)
        {
            HashSet<ActionUnit> Set(IEnumerable<ActionUnit> units) => new(units, ReferenceEqualityComparer.Instance);
            switch (option)
            {
                case "nao":
                    return new() { Set(Array.Empty<ActionUnit>()) };
                case "por-acao":
                    if (permanent.Count > 10)
                    {
                        throw new CriteriaException(new(CriteriaIssueKind.Error, "LIMITE",
                            $"Há {permanent.Count} ações permanentes independentes; com as favoráveis por ação, reúna casos em grupos de cargas."));
                    }

                    return Enumerable.Range(0, 1 << permanent.Count)
                        .OrderBy(BitCount).ThenBy(m => m)
                        .Select(m => Set(permanent.Where((_, i) => (m & (1 << i)) != 0)))
                        .ToList();
                default:
                    return new() { Set(Array.Empty<ActionUnit>()), Set(permanent) };
            }
        }

        private List<ActionUnit> Units()
        {
            var units = new List<ActionUnit>();
            var done = new HashSet<LoadGroup>(ReferenceEqualityComparer.Instance);
            // Vento fora de grupo (lançado à mão ou importado): direções diferentes não atuam juntas, então os casos soltos
            // viram uma ação só, um caso de cada vez, como o grupo alternativo que o gerador de vento cria.
            var looseWind = _model.LoadCases.Where(c => c.Nature == LoadNature.Wind && c.Occurrence == LoadOccurrence.Normal && c.Imperfection is null && _model.GroupOf(c) is null).ToList();
            if (looseWind.Count > 1)
            {
                _resolver.Issues.Add(new(CriteriaIssueKind.Note, "VENTO_ALTERNATIVO",
                    $"Os {looseWind.Count} casos de vento fora de grupo foram combinados um de cada vez, como direções que não atuam juntas ({string.Join(", ", looseWind.Select(c => c.Name))}). Se alguns deles atuam juntos (por exemplo C_pe e C_pi da mesma direção em casos separados), reúna-os num grupo de cargas \"juntos\".",
                    _code.Ref(_code._data.Regras.EluNormal.Item)));
            }

            foreach (var c in _model.LoadCases)
            {
                if (c.Imperfection is not null || c.Nature == LoadNature.Unspecified)
                {
                    continue;
                }

                if (looseWind.Count > 1 && looseWind.Contains(c))
                {
                    if (c == looseWind[0])
                        units.Add(new("Vento", c.Nature, c.Occurrence, looseWind.Select(x => (IReadOnlyList<LoadCase>)new[] { x }).ToList()));
                }
                else if (_model.GroupOf(c) is not { } group)
                {
                    units.Add(new(c.Name, c.Nature, c.Occurrence, new[] { new[] { c } }));
                }
                else if (done.Add(group))
                {
                    var cases = group.Cases.Where(x => x.Nature != LoadNature.Unspecified && x.Imperfection is null).ToList();
                    if (group.IsArrangement)
                    {
                        units.Add(new(group.Name, c.Nature, c.Occurrence, new[] { new[] { cases[0] } }) { Partials = cases.Skip(1).ToList() });
                        continue;
                    }

                    IReadOnlyList<IReadOnlyList<LoadCase>> alternatives = group.Relation == LoadGroupRelation.Together
                        ? new[] { cases }
                        : cases.Select(x => (IReadOnlyList<LoadCase>)new[] { x }).ToList();
                    units.Add(new(group.Name, c.Nature, c.Occurrence, alternatives));
                }
            }

            return units;
        }

        private void Emit(
            CombinationKind kind, string prefix, NormReference rule, IReadOnlyList<ActionUnit> present, bool withImperfections,
            Func<ActionUnit, LoadCase, TermSpec> spec)
        {
            foreach (var choice in Choices(present, 0))
            {
                var terms = new List<GeneratedTerm>();
                foreach (var (unit, cases) in choice)
                {
                    foreach (var c in cases)
                    {
                        var s = spec(unit, c);
                        if (s.Factor != 0)
                        {
                            terms.Add(new(c, s.Factor, s.Coefficients, s.Role));
                        }
                    }
                }

                if (terms.Count == 0)
                {
                    continue;
                }

                var linked = withImperfections
                    ? _imperfections.Where(i => terms.Any(t => IsSource(t.Case, i))).ToList()
                    : new List<LoadCase>();
                if (linked.Count == 0)
                {
                    Add(kind, prefix, rule, terms);
                    continue;
                }

                // Imperfeição global: uma direção e um sentido de cada vez, com o coeficiente do caso de origem.
                foreach (var direction in linked.Select(i => i.Imperfection!.Direction).Distinct().OrderBy(d => d))
                {
                    foreach (var sign in new[] { 1.0, -1.0 })
                    {
                        var all = new List<GeneratedTerm>(terms);
                        foreach (var i in linked.Where(i => i.Imperfection!.Direction == direction))
                        {
                            var source = terms.First(t => IsSource(t.Case, i));
                            all.Add(new(i, sign * source.Factor, source.Coefficients, sign > 0 ? "imperfeição global (+)" : "imperfeição global (−)"));
                        }

                        Add(kind, prefix, rule, all);
                    }
                }
            }
        }

        // O arranjo parcial leva o desaprumo da sobrecarga inteira, a favor da segurança.
        private bool IsSource(LoadCase c, LoadCase imperfection) => ReferenceEquals(_wholeOf.GetValueOrDefault(c, c), imperfection.Imperfection!.Source);

        private void Add(CombinationKind kind, string prefix, NormReference rule, List<GeneratedTerm> terms)
        {
            terms.Sort((a, b) => _index[a.Case].CompareTo(_index[b.Case]));
            var key = kind + "|" + string.Join(";", terms.Select(t => $"{_index[t.Case]}:{Math.Round(t.Factor, 9).ToString("R", CultureInfo.InvariantCulture)}"));
            if (!_seen.Add(key))
            {
                return;
            }

            if (_result.Count >= _limit)
            {
                throw new CriteriaException(new(CriteriaIssueKind.Error, "LIMITE",
                    $"A geração passou de {_limit} combinações. Reúna casos em grupos de cargas, reduza as famílias ou aumente o limite nos critérios."));
            }

            var number = _counters[prefix] = _counters.GetValueOrDefault(prefix) + 1;
            _result.Add(new GeneratedCombination($"{prefix} {number}", kind, terms, rule));
        }

        private static IEnumerable<List<(ActionUnit Unit, IReadOnlyList<LoadCase> Cases)>> Choices(IReadOnlyList<ActionUnit> units, int start)
        {
            if (start == units.Count)
            {
                yield return new();
                yield break;
            }

            foreach (var alternative in units[start].Alternatives)
            {
                foreach (var rest in Choices(units, start + 1))
                {
                    rest.Insert(0, (units[start], alternative));
                    yield return rest;
                }
            }
        }

        private sealed record TermSpec(double Factor, IReadOnlyList<Coefficient> Coefficients, string Role);
    }

    internal sealed class Data
    {
        public string Id { get; set; } = string.Empty;
        public string Norma { get; set; } = string.Empty;
        public string Edicao { get; set; } = string.Empty;
        public string Titulo { get; set; } = string.Empty;
        public string Conferencia { get; set; } = string.Empty;
        public string Fonte { get; set; } = string.Empty;
        public RulesData Regras { get; set; } = new();
        public List<GammaPermanentRow> GammaPermanentes { get; set; } = new();
        public List<GammaVariableRow> GammaVariaveis { get; set; } = new();
        public List<PsiRow> Psi { get; set; } = new();
        public List<ExceptionalRow> ClassesExcepcionais { get; set; } = new();
        public List<FatigueRow> Fadiga { get; set; } = new();
        public HelpData Ajuda { get; set; } = new();
    }

    internal sealed class HelpData
    {
        public Dictionary<string, HelpEntry> Opcoes { get; set; } = new();
        public Dictionary<string, HelpEntry> Coeficientes { get; set; } = new();
        public Dictionary<string, HelpEntry> Colunas { get; set; } = new();
        public Dictionary<string, HelpEntry> Efeitos { get; set; } = new();
    }

    internal sealed class HelpEntry
    {
        public string Pt { get; set; } = string.Empty;
        public string En { get; set; } = string.Empty;
        public string? Item { get; set; }
        public string? Tabela { get; set; }
    }

    internal sealed class ExceptionalRow
    {
        public string Chave { get; set; } = string.Empty;
        public string Descricao { get; set; } = string.Empty;
        public string? DescricaoEn { get; set; }
        public string Item { get; set; } = string.Empty;
        public string? Tabela { get; set; }
    }

    internal sealed class FatigueRow
    {
        public string Chave { get; set; } = string.Empty;
        public string Descricao { get; set; } = string.Empty;
        public double Psi1Fad { get; set; }
        public long? Ciclos { get; set; }
        public List<double[]> Vaos { get; set; } = new();
        public string Item { get; set; } = string.Empty;
        public string Tabela { get; set; } = string.Empty;
    }

    internal sealed class RulesData
    {
        public RuleData EluNormal { get; set; } = new();
        public RuleData EluEspecial { get; set; } = new();
        public RuleData EluExcepcional { get; set; } = new();
        public RuleData ElsQuasePermanente { get; set; } = new();
        public RuleData ElsFrequente { get; set; } = new();
        public RuleData ElsRara { get; set; } = new();
        public RuleData GammaExcepcional { get; set; } = new();
        public RuleData IncendioPsi2 { get; set; } = new();
    }

    internal sealed class RuleData
    {
        public string Item { get; set; } = string.Empty;
        public string? Tabela { get; set; }
        public double Valor { get; set; }
    }

    internal sealed class GammaPermanentRow
    {
        public string Chave { get; set; } = string.Empty;
        public string Descricao { get; set; } = string.Empty;
        public string? DescricaoEn { get; set; }
        public string Item { get; set; } = string.Empty;
        public string Tabela { get; set; } = string.Empty;
        public bool Agrupada { get; set; }
        public bool Indireta { get; set; }
        public double[] Normal { get; set; } = Array.Empty<double>();
        public double[] Especial { get; set; } = Array.Empty<double>();
        public double[] Excepcional { get; set; } = Array.Empty<double>();

        public double[] Column(string column) => column switch { "normal" => Normal, "especial" => Especial, _ => Excepcional };
    }

    internal sealed class GammaVariableRow
    {
        public string Chave { get; set; } = string.Empty;
        public string Descricao { get; set; } = string.Empty;
        public string? DescricaoEn { get; set; }
        public string Item { get; set; } = string.Empty;
        public string Tabela { get; set; } = string.Empty;
        public bool Agrupada { get; set; }
        public double Normal { get; set; }
        public double Especial { get; set; }
        public double Excepcional { get; set; }

        public double Column(string column) => column switch { "normal" => Normal, "especial" => Especial, _ => Excepcional };
    }

    internal sealed class PsiRow
    {
        public string Chave { get; set; } = string.Empty;
        public string Descricao { get; set; } = string.Empty;
        public string? DescricaoEn { get; set; }
        public string Item { get; set; } = string.Empty;
        public string Tabela { get; set; } = string.Empty;
        public double Psi0 { get; set; }
        public double Psi1 { get; set; }
        public double Psi2 { get; set; }
    }
}

/// <summary>Leitura dos arquivos de dados embutidos no <c>Reacao.Codes</c>.</summary>
internal static class EmbeddedData
{
    private static readonly JsonSerializerOptions Options = new() { PropertyNameCaseInsensitive = true };

    public static T Read<T>(string file)
    {
        using var stream = typeof(EmbeddedData).Assembly.GetManifestResourceStream("Reacao.Codes.Data." + file)
            ?? throw new InvalidOperationException($"Arquivo de dados \"{file}\" não encontrado no Reacao.Codes.");
        return JsonSerializer.Deserialize<T>(stream, Options)
            ?? throw new InvalidOperationException($"Arquivo de dados \"{file}\" vazio.");
    }
}
