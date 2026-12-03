using System.Globalization;
using Reacao.Core.Model;

namespace Reacao.Codes;

/// <summary>Situação dos dados de uma norma no Reação.</summary>
public enum DataStatus
{
    /// <summary>Valores lançados, mas ainda não conferidos linha a linha contra o texto da norma. O memorial avisa.</summary>
    PendingReview,

    /// <summary>Valores conferidos contra o texto da norma.</summary>
    Reviewed,
}

/// <summary>
/// Origem de um valor normativo: norma, edição, item e tabela. O Reação guarda só a referência e o número; o texto
/// da norma nunca entra no repositório.
/// </summary>
public sealed record NormReference(string Code, string Edition, string? Item = null, string? Table = null)
{
    /// <summary>Por exemplo: <c>ABNT NBR 8681:2025, 5.1.4.1, Tabela 1</c>.</summary>
    public override string ToString() =>
        string.Join(", ", new[] { $"{Code}:{Edition}", Item, Table }.Where(p => !string.IsNullOrEmpty(p)));
}

/// <summary>
/// Um coeficiente usado numa combinação, com a origem.
/// </summary>
/// <param name="Symbol">Símbolo (γg, γq, ψ0, ψ1, ψ2…).</param>
/// <param name="Value">Valor usado.</param>
/// <param name="Source">Origem na norma; nulo quando o coeficiente não vem de norma.</param>
/// <param name="CodeValue">Valor da norma quando o usuário trocou o coeficiente; nulo quando o valor usado é o da norma.</param>
/// <param name="Justification">Justificativa do usuário para o desvio.</param>
public sealed record Coefficient(string Symbol, double Value, NormReference? Source, double? CodeValue = null, string? Justification = null)
{
    /// <summary>Verdadeiro quando o valor usado não é o da norma.</summary>
    public bool IsOverridden => CodeValue is not null;

    /// <summary>
    /// Ajuda do botão "?" (ADR 0049). Preenchida nos coeficientes de <see cref="IActionRules.OverridableCoefficients"/>;
    /// nula nos coeficientes das combinações.
    /// </summary>
    public HelpText? Help { get; init; }
}

/// <summary>
/// Texto curto de ajuda de uma opção ou coeficiente, em português e inglês: o que define, o que muda no cálculo e o
/// item da norma. Redação própria, nunca cópia do texto da norma (ADR 0049).
/// </summary>
/// <param name="Pt">Texto em português do Brasil.</param>
/// <param name="En">Texto em inglês (EUA).</param>
/// <param name="Source">Item da norma; nulo quando a opção é do programa, não da norma.</param>
public sealed record HelpText(string Pt, string En, NormReference? Source)
{
    /// <summary>Texto no idioma pedido (<c>pt</c> ou <c>en</c>, pelo prefixo); português quando o idioma não é inglês.</summary>
    public string For(string culture) =>
        culture.StartsWith("en", StringComparison.OrdinalIgnoreCase) ? En : Pt;
}

/// <summary>Gravidade de uma observação sobre os critérios.</summary>
public enum CriteriaIssueKind
{
    /// <summary>Informação: padrão adotado, hipótese assumida.</summary>
    Note,

    /// <summary>Desvio da norma escolhido pelo usuário. Não impede o cálculo; vai para o memorial.</summary>
    Deviation,

    /// <summary>Erro: os critérios não podem ser aplicados (chave desconhecida, opção fora do nível do perfil).</summary>
    Error,
}

/// <summary>Observação da norma sobre os critérios do projeto ou sobre a geração das combinações.</summary>
/// <param name="Kind">Gravidade.</param>
/// <param name="Id">Código estável, para a interface filtrar e traduzir (por exemplo <c>DESVIO_COEFICIENTE</c>).</param>
/// <param name="Message">Frase pronta para a tela, em PT-BR.</param>
/// <param name="Reference">Item da norma a que a observação se refere, quando há.</param>
public sealed record CriteriaIssue(CriteriaIssueKind Kind, string Id, string Message, NormReference? Reference = null);

/// <summary>Parcela de uma combinação gerada: o caso, o coeficiente final e os coeficientes que o compõem.</summary>
/// <param name="Case">Caso de carga.</param>
/// <param name="Factor">Coeficiente final (produto dos coeficientes, com o sinal).</param>
/// <param name="Coefficients">Coeficientes que formam o <paramref name="Factor"/>, cada um com a origem.</param>
/// <param name="Role">Papel do caso na combinação (permanente, principal, secundária, excepcional, imperfeição).</param>
public sealed record GeneratedTerm(LoadCase Case, double Factor, IReadOnlyList<Coefficient> Coefficients, string Role);

/// <summary>Combinação gerada por uma norma, com a regra e a origem de cada coeficiente.</summary>
public sealed record GeneratedCombination(
    string Name, CombinationKind Kind, IReadOnlyList<GeneratedTerm> Terms, NormReference Rule)
{
    /// <summary>Expressão em texto: <c>1,25·PP + 1,5·SC + 0,84·V0</c>.</summary>
    public string Description => Describe(Terms.Select(t => (t.Case, t.Factor)));

    /// <summary>Combinação do núcleo, pronta para o modelo e para o <c>Reacao.Solver</c>.</summary>
    public LoadCombination ToLoadCombination() =>
        new(Name, Terms.Select(t => (t.Case, t.Factor)).ToList()) { Kind = Kind, Description = Description };

    internal static string Describe(IEnumerable<(LoadCase Case, double Factor)> terms)
    {
        var culture = CultureInfo.GetCultureInfo("pt-BR");
        var parts = terms.Select((t, i) =>
        {
            var magnitude = Math.Abs(t.Factor).ToString("0.####", culture);
            var sign = t.Factor < 0 ? (i == 0 ? "−" : " − ") : (i == 0 ? string.Empty : " + ");
            return $"{sign}{magnitude}·{t.Case.Name}";
        });
        return string.Concat(parts);
    }
}

/// <summary>Resultado da geração de combinações.</summary>
/// <param name="Combinations">Combinações geradas, sem repetição. Vazio quando há erro nos critérios.</param>
/// <param name="Issues">Erros, desvios da norma e observações.</param>
public sealed record CombinationSet(IReadOnlyList<GeneratedCombination> Combinations, IReadOnlyList<CriteriaIssue> Issues)
{
    /// <summary>Verdadeiro quando há erro nos critérios (e nenhuma combinação foi gerada).</summary>
    public bool HasErrors => Issues.Any(i => i.Kind == CriteriaIssueKind.Error);

    /// <summary>Desvios da norma escolhidos pelo usuário.</summary>
    public IEnumerable<CriteriaIssue> Deviations => Issues.Where(i => i.Kind == CriteriaIssueKind.Deviation);

    /// <summary>
    /// Grava as combinações no modelo: troca as geradas anteriormente e mantém as do usuário. Não faz nada (e devolve
    /// zero) quando há erro.
    /// </summary>
    /// <returns>Quantidade de combinações gravadas.</returns>
    public int ApplyTo(StructuralModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        if (HasErrors)
        {
            return 0;
        }

        model.RemoveCombinations(c => c.IsGenerated);
        foreach (var c in Combinations)
        {
            model.AddCombination(c.ToLoadCombination());
        }

        return Combinations.Count;
    }
}

/// <summary>Classe de ação que a norma oferece para classificar um caso (chave, descrição e naturezas a que se aplica).</summary>
/// <param name="Key">Chave gravada em <see cref="LoadCase.GammaClass"/> ou <see cref="LoadCase.PsiClass"/>.</param>
/// <param name="Description">Descrição curta para a lista de escolha.</param>
/// <param name="Source">Tabela de origem.</param>
/// <param name="Selectable">Falso para as classes que a norma aplica sozinha pelas opções (ações agrupadas).</param>
public sealed record ActionClass(string Key, string Description, NormReference Source, bool Selectable = true)
{
    /// <summary>Descrição em inglês, para a interface em EN-US; nula quando a norma não a cadastrou.</summary>
    public string? DescriptionEn { get; init; }
}

/// <summary>Fator de redução para a combinação frequente de fadiga (NBR 8681:2025, 5.1.4.5, Tabela 7).</summary>
/// <param name="Key">Chave da linha.</param>
/// <param name="Description">Descrição curta (redação própria).</param>
/// <param name="Psi1Fat">ψ1,fad; nas linhas que dependem do vão, o valor para vão até 100 m.</param>
/// <param name="Cycles">Número de repetições N; nulo quando a tabela não indica.</param>
/// <param name="DependsOnSpan">Verdadeiro quando o valor é interpolado pelo vão.</param>
/// <param name="Source">Origem na norma.</param>
public sealed record FatigueFactor(string Key, string Description, double Psi1Fat, long? Cycles, bool DependsOnSpan, NormReference Source);

/// <summary>Opção de critérios que a norma aceita, para a interface montar o painel de cada nível.</summary>
/// <param name="Key">Chave em <see cref="ProjectCriteria.Options"/>.</param>
/// <param name="Description">O que a opção decide.</param>
/// <param name="Values">Valores aceitos; vazio = texto livre validado pela norma.</param>
/// <param name="Default">Valor adotado quando a opção não é informada.</param>
/// <param name="Level">Nível mínimo do perfil em que a opção pode ser alterada.</param>
public sealed record CriteriaOption(string Key, string Description, IReadOnlyList<string> Values, string Default, CriteriaLevel Level)
{
    /// <summary>Ajuda do botão "?" da tela de critérios (ADR 0049).</summary>
    public HelpText? Help { get; init; }
}

/// <summary>Coeficientes que a norma atribui a um caso de carga, para a tela de casos e para o memorial.</summary>
/// <param name="Case">Caso de carga.</param>
/// <param name="GammaClass">Classe de γ efetivamente usada (a do caso, ou a adotada pela norma).</param>
/// <param name="PsiClass">Classe de ψ efetivamente usada; nulo quando o caso não tem ψ.</param>
/// <param name="Coefficients">Todos os coeficientes do caso, com símbolo descritivo e origem.</param>
public sealed record CaseCoefficients(LoadCase Case, string? GammaClass, string? PsiClass, IReadOnlyList<Coefficient> Coefficients);

/// <summary>
/// Regras de ações e combinações de uma norma. É a parte plugável: a NBR 8681 implementa agora; EN 1990 e
/// ASCE 7 implementam depois sem mudar quem consome. A interface não presume γ e ψ: cada parcela gerada traz a
/// lista de coeficientes que a norma usou, com a origem.
/// </summary>
public interface IActionRules
{
    /// <summary>Classes de γ para ações permanentes.</summary>
    IReadOnlyList<ActionClass> PermanentClasses { get; }

    /// <summary>Classes de γ para ações variáveis.</summary>
    IReadOnlyList<ActionClass> VariableClasses { get; }

    /// <summary>Classes de fatores de combinação e de redução (ψ) para ações variáveis.</summary>
    IReadOnlyList<ActionClass> PsiClasses { get; }

    /// <summary>
    /// Classes de ações excepcionais (por exemplo, incêndio), gravadas em <see cref="LoadCase.GammaClass"/> dos casos
    /// de natureza excepcional ou sismo. Nulo no caso = classe geral.
    /// </summary>
    IReadOnlyList<ActionClass> ExceptionalClasses { get; }

    /// <summary>Opções de critérios aceitas, com o nível do perfil que libera cada uma.</summary>
    IReadOnlyList<CriteriaOption> Options { get; }

    /// <summary>Chaves de coeficientes que o nível especialista pode trocar, com o valor da norma.</summary>
    IReadOnlyList<Coefficient> OverridableCoefficients { get; }

    /// <summary>Confere os critérios contra a norma e contra o nível do perfil: erros, desvios e observações.</summary>
    IReadOnlyList<CriteriaIssue> Check(StructuralModel model, ProjectCriteria criteria);

    /// <summary>Coeficientes que a norma atribui a cada caso do modelo com os critérios dados.</summary>
    IReadOnlyList<CaseCoefficients> Describe(StructuralModel model, ProjectCriteria criteria);

    /// <summary>Gera as combinações do modelo com os critérios dados. Não altera o modelo.</summary>
    CombinationSet Generate(StructuralModel model, ProjectCriteria criteria);
}

/// <summary>
/// Uma norma no Reação. Hoje só expõe as regras de ações e combinações; as verificações de dimensionamento
/// (NBR 8800, NBR 14762, NBR 6118) entram como novas propriedades opcionais, sem quebrar as normas já escritas.
/// </summary>
public interface IDesignCode
{
    /// <summary>Identificador estável, gravado no arquivo (por exemplo <c>NBR8681:2025</c>).</summary>
    string Id { get; }

    /// <summary>Designação da norma (por exemplo <c>ABNT NBR 8681</c>).</summary>
    string Designation { get; }

    /// <summary>Edição (ano).</summary>
    string Edition { get; }

    /// <summary>Título da norma.</summary>
    string Title { get; }

    /// <summary>Situação dos dados cadastrados.</summary>
    DataStatus Status { get; }

    /// <summary>De onde vieram os dados e o que falta conferir.</summary>
    string DataSource { get; }

    /// <summary>Regras de ações e combinações; nulo quando a norma não trata disso.</summary>
    IActionRules? Actions { get; }
}

/// <summary>Registro das normas disponíveis. As normas do próprio Reação já vêm registradas; outras podem ser acrescentadas.</summary>
public static class CodeRegistry
{
    private static readonly object Gate = new();
    private static readonly Dictionary<string, IDesignCode> Codes = new(StringComparer.OrdinalIgnoreCase);

    static CodeRegistry()
    {
        Register(Nbr.Nbr8681.Edition2025);
    }

    /// <summary>Normas registradas, em ordem de identificador.</summary>
    public static IReadOnlyList<IDesignCode> All
    {
        get
        {
            lock (Gate)
            {
                return Codes.Values.OrderBy(c => c.Id, StringComparer.Ordinal).ToList();
            }
        }
    }

    /// <summary>Registra uma norma (ou troca a que tem o mesmo identificador).</summary>
    public static void Register(IDesignCode code)
    {
        ArgumentNullException.ThrowIfNull(code);
        lock (Gate)
        {
            Codes[code.Id] = code;
        }
    }

    /// <summary>Norma pelo identificador, ou nulo.</summary>
    public static IDesignCode? Find(string id)
    {
        lock (Gate)
        {
            return Codes.TryGetValue(id, out var code) ? code : null;
        }
    }

    /// <summary>Norma de ações indicada nos critérios do modelo, ou nulo quando não há critérios ou a norma não está registrada.</summary>
    public static IDesignCode? For(StructuralModel model) => model.Criteria is { Code.Length: > 0 } c ? Find(c.Code) : null;
}
