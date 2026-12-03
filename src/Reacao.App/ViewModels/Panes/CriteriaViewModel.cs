using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dock.Model.Mvvm.Controls;
using Reacao.App.Localization;
using Reacao.Codes;
using Reacao.Codes.Nbr;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;

namespace Reacao.App.ViewModels.Panes;

/// <summary>Seções do documento de critérios.</summary>
public enum CriteriaSection
{
    General,
    Actions,
    Equations,
}

/// <summary>Norma adotada ou prevista, para a lista da seção geral.</summary>
public sealed record CodeRow(string Designation, string Title, string Status, bool Available);

/// <summary>Opção da norma: descrição, padrão e o campo para mudar (lista ou texto).</summary>
public sealed record OptionRow(string Key, string Description, string Default, InspectorField Field, bool IsChanged);

/// <summary>Coeficiente que o nível especialista pode trocar: valor da norma, fonte e o valor adotado.</summary>
public sealed class CoefficientRow(CriteriaViewModel owner, Coefficient norm, CoefficientOverride? current)
{
    public string Symbol { get; } = norm.Symbol;

    public double CodeValue { get; } = norm.Value;

    public string Source { get; } = norm.Source?.ToString() ?? "";

    /// <summary>Valor adotado; vazio usa o da norma.</summary>
    public double? Adopted
    {
        get => current?.Value;
        set => owner.Run(CriteriaEdits.SetOverride(Symbol, value is { } v && Math.Abs(v - CodeValue) > 1e-12 ? v : null, Justification));
    }

    public string Justification
    {
        get => current?.Justification ?? "";
        set
        {
            if (current is not null && value != current.Justification)
                owner.Run(CriteriaEdits.SetOverride(Symbol, current.Value, value));
        }
    }

    public bool IsOverridden => current is not null;
}

/// <summary>Coeficientes que a norma atribui a um caso (classe efetiva e cada γ e ψ com a origem).</summary>
public sealed record CaseCoefficientRow(string Case, string Gamma, string Psi, string Coefficients);

/// <summary>Equação de uma família de combinações, na notação do Reação, com o item da norma.</summary>
public sealed record EquationRow(string Title, string Formula, string Reference);

/// <summary>Combinação gerada com a origem de cada coeficiente (a equação aplicada ao projeto).</summary>
public sealed record AppliedRow(string Name, string Expression, string Detail, string Rule);

/// <summary>Observação da conferência dos critérios.</summary>
public sealed record CriteriaIssueRow(string Kind, string Text, bool IsError, bool IsDeviation);

/// <summary>
/// Critérios do projeto (aba Critérios): dados gerais da obra, norma de ações e combinações com o nível do perfil,
/// as opções e os coeficientes, e as equações das combinações com os valores aplicados ao projeto. Quem interpreta é a
/// norma em <c>Reacao.Codes</c>; a tela só mostra e grava os critérios no documento (com desfazer).
/// </summary>
public sealed partial class CriteriaViewModel : Document
{
    /// <summary>
    /// Itens da NBR 8681:2025 de cada família de combinações, iguais aos do arquivo de dados da norma
    /// (<c>Reacao.Codes/Data/nbr8681-2025.json</c>, chave "regras"); um teste confere contra as combinações geradas.
    /// </summary>
    public static readonly IReadOnlyDictionary<CombinationKind, string> Items = new Dictionary<CombinationKind, string>
    {
        [CombinationKind.UltimateNormal] = "5.1.3.1",
        [CombinationKind.UltimateSpecial] = "5.1.3.2",
        [CombinationKind.UltimateExceptional] = "5.1.3.3",
        [CombinationKind.ServiceQuasiPermanent] = "5.1.5.2",
        [CombinationKind.ServiceFrequent] = "5.1.5.3",
        [CombinationKind.ServiceRare] = "5.1.5.4",
    };

    /// <summary>
    /// Equações na notação do Reação (sintaxe: _{...} vira índice). São as expressões gerais dos estados-limites da
    /// NBR 8681, escritas como fórmulas; o texto da norma não é reproduzido.
    /// </summary>
    public static readonly IReadOnlyList<(CombinationKind Kind, string Formula)> Formulas =
    [
        (CombinationKind.UltimateNormal, "F_{d} = Σ γ_{g,i}·F_{G,i,k} + γ_{q}·[ F_{Q,1,k} + Σ ψ_{0,j}·F_{Q,j,k} ]"),
        (CombinationKind.UltimateSpecial, "F_{d} = Σ γ_{g,i}·F_{G,i,k} + γ_{q}·[ F_{Q,1,k} + Σ ψ_{0,j,ef}·F_{Q,j,k} ]"),
        (CombinationKind.UltimateExceptional, "F_{d} = Σ γ_{g,i}·F_{G,i,k} + F_{Q,exc} + γ_{q}·Σ ψ_{0,j,ef}·F_{Q,j,k}"),
        (CombinationKind.ServiceQuasiPermanent, "F_{d,ser} = Σ F_{G,i,k} + Σ ψ_{2,j}·F_{Q,j,k}"),
        (CombinationKind.ServiceFrequent, "F_{d,ser} = Σ F_{G,i,k} + ψ_{1}·F_{Q,1,k} + Σ ψ_{2,j}·F_{Q,j,k}"),
        (CombinationKind.ServiceRare, "F_{d,ser} = Σ F_{G,i,k} + F_{Q,1,k} + Σ ψ_{1,j}·F_{Q,j,k}"),
    ];

    private readonly Func<EditCommand, bool> _execute;
    private ModelDocument _document = ModelDocument.Empty();

    public CriteriaViewModel(Localizer l, Func<EditCommand, bool> execute)
    {
        L = l;
        _execute = execute;
        Id = "Criteria";
        CanClose = true;
        CanFloat = true;
        L.LanguageChanged += (_, _) => Refresh(_document);
        Refresh(_document);
    }

    public Localizer L { get; }

    public ObservableCollection<InspectorField> General { get; } = [];

    public ObservableCollection<CodeRow> Codes { get; } = [];

    public ObservableCollection<Choice<string>> CodeChoices { get; } = [];

    public ObservableCollection<Choice<CriteriaLevel>> Levels { get; } = [];

    public ObservableCollection<OptionRow> Options { get; } = [];

    public ObservableCollection<CoefficientRow> Coefficients { get; } = [];

    public ObservableCollection<CaseCoefficientRow> CaseCoefficients { get; } = [];

    public ObservableCollection<CriteriaIssueRow> Issues { get; } = [];

    public ObservableCollection<EquationRow> Equations { get; } = [];

    public ObservableCollection<AppliedRow> Applied { get; } = [];

    public ObservableCollection<string> Symbols { get; } = [];

    [ObservableProperty]
    private int _selectedSection;

    [ObservableProperty]
    private Choice<string>? _selectedCode;

    [ObservableProperty]
    private Choice<CriteriaLevel>? _selectedLevel;

    [ObservableProperty]
    private bool _isExpert;

    [ObservableProperty]
    private string _levelHint = "";

    [ObservableProperty]
    private string _codeInfo = "";

    [ObservableProperty]
    private string _appliedCaption = "";

    private bool _loading;

    public bool Run(EditCommand edit) => _execute(edit);

    public void Show(CriteriaSection section) => SelectedSection = (int)section;

    /// <summary>Norma de ações dos critérios (a padrão, NBR 8681:2025, quando o projeto ainda não tem critérios).</summary>
    public IDesignCode? Code => CodeRegistry.Find(_document.Criteria?.Code is { Length: > 0 } c ? c : CriteriaEdits.DefaultCode);

    partial void OnSelectedCodeChanged(Choice<string>? value)
    {
        if (!_loading && value is not null)
            Run(CriteriaEdits.SetCode(value.Value));
    }

    partial void OnSelectedLevelChanged(Choice<CriteriaLevel>? value)
    {
        if (!_loading && value is not null)
            Run(CriteriaEdits.SetLevel(value.Value));
    }

    /// <summary>Remonta tudo a partir do documento.</summary>
    public void Refresh(ModelDocument document)
    {
        _document = document;
        _loading = true;
        try
        {
            Title = L["criteria.title"];
            BuildGeneral();
            BuildActions();
            BuildEquations();
        }
        finally
        {
            _loading = false;
        }
    }

    private void BuildGeneral()
    {
        var p = _document.Project;
        General.Clear();
        TextField F(string key, string value, Func<ProjectInfo, string, ProjectInfo> set) =>
            new(L["criteria.project." + key], value, "", text =>
            {
                Run(CriteriaEdits.SetProject(set(_document.Project, text.Trim())));
                return null;
            });

        General.Add(F("work", p.Work, (x, v) => x with { Work = v }));
        General.Add(F("client", p.Client, (x, v) => x with { Client = v }));
        General.Add(F("location", p.Location, (x, v) => x with { Location = v }));
        General.Add(F("engineer", p.Engineer, (x, v) => x with { Engineer = v }));
        General.Add(F("registration", p.Registration, (x, v) => x with { Registration = v }));
        General.Add(F("revision", p.Revision, (x, v) => x with { Revision = v }));
        General.Add(F("date", p.Date, (x, v) => x with { Date = v }));
        General.Add(F("description", p.Description, (x, v) => x with { Description = v }));
        General.Add(new ReadOnlyField(L["criteria.project.units"], "kN · m · °C"));

        Codes.Clear();
        foreach (var c in CodeRegistry.All)
            Codes.Add(new CodeRow($"{c.Designation}:{c.Edition}", c.Title, Status(c.Status), true));
        var loads = Nbr6120.Edition2019;
        Codes.Add(new CodeRow($"{loads.Designation}:{loads.Edition}", loads.Title, Status(loads.Status), true));
        foreach (var (designation, key, version) in new[]
                 {
                     ("ABNT NBR 8800", "steel", "0.4"), ("ABNT NBR 6123", "wind", "0.5"), ("ABNT NBR 14762", "coldFormed", "0.6"),
                     ("ABNT NBR 15421", "seismic", "0.7"), ("ABNT NBR 6118", "concrete", "C1"),
                 })
            Codes.Add(new CodeRow(designation, L["criteria.code." + key], L.Format("criteria.code.planned", version), false));
    }

    private string Status(DataStatus s) => L[s == DataStatus.Reviewed ? "criteria.status.reviewed" : "criteria.status.pending"];

    private ProjectCriteria Criteria => _document.Criteria ?? (Code?.Actions is Nbr8681 n ? n.NewCriteria() : new ProjectCriteria { Code = CriteriaEdits.DefaultCode });

    private void BuildActions()
    {
        var criteria = Criteria;
        var code = Code;
        CodeChoices.Clear();
        foreach (var c in CodeRegistry.All.Where(c => c.Actions is not null))
            CodeChoices.Add(new Choice<string>($"{c.Designation}:{c.Edition}", c.Id));
        SelectedCode = CodeChoices.FirstOrDefault(c => c.Value == (code?.Id ?? "")) ?? CodeChoices.FirstOrDefault();
        CodeInfo = code is null ? L.Format("criteria.code.missing", criteria.Code) : $"{code.Title} · {Status(code.Status)}";

        Levels.Clear();
        foreach (var level in Enum.GetValues<CriteriaLevel>())
            Levels.Add(new Choice<CriteriaLevel>(L["criteria.level." + level], level));
        SelectedLevel = Levels.First(x => x.Value == criteria.Level);
        IsExpert = criteria.Level == CriteriaLevel.Expert;
        LevelHint = L["criteria.level.hint." + criteria.Level];

        Options.Clear();
        Coefficients.Clear();
        CaseCoefficients.Clear();
        Issues.Clear();
        if (code?.Actions is not { } rules)
            return;

        foreach (var o in rules.Options.Where(o => o.Level <= criteria.Level))
        {
            var current = criteria.Options.TryGetValue(o.Key, out var v) ? v : null;
            InspectorField field;
            var defaultLabel = L.Format("criteria.option.default", ValueLabel(o.Key, o.Default, rules));
            if (o.Values.Count > 0)
            {
                var items = new[] { new Choice<object>(defaultLabel, "") }
                    .Concat(o.Values.Where(x => x != o.Default).Select(x => new Choice<object>(ValueLabel(o.Key, x, rules), x)));
                field = new ChoiceField(o.Description, items, current ?? "", value => Run(CriteriaEdits.SetOption(o.Key, (string)value)));
            }
            else
            {
                field = new TextField(o.Description, current ?? "", defaultLabel, text =>
                {
                    Run(CriteriaEdits.SetOption(o.Key, text.Trim()));
                    return null;
                });
            }

            Options.Add(new OptionRow(o.Key, o.Description, o.Default, field, current is not null));
        }

        if (criteria.Level == CriteriaLevel.Expert)
        {
            foreach (var c in rules.OverridableCoefficients)
                Coefficients.Add(new CoefficientRow(this, c, criteria.Overrides.FirstOrDefault(x => x.Key == c.Symbol)));
        }

        StructuralModel model;
        try
        {
            model = ModelBridge.ToModel(_document);
        }
        catch (InvalidOperationException)
        {
            return;
        }

        foreach (var cc in rules.Describe(model, criteria))
        {
            var text = string.Join(" · ", cc.Coefficients.Select(k => $"{k.Symbol} = {k.Value.ToString("0.###", L.Culture)}"));
            CaseCoefficients.Add(new CaseCoefficientRow(cc.Case.Name, ClassLabel(cc.GammaClass, rules), ClassLabel(cc.PsiClass, rules), text));
        }

        foreach (var i in rules.Check(model, criteria))
            Issues.Add(new CriteriaIssueRow(L["criteria.issue." + i.Kind], i.Reference is { } r ? $"{i.Message} ({r})" : i.Message,
                i.Kind == CriteriaIssueKind.Error, i.Kind == CriteriaIssueKind.Deviation));
    }

    /// <summary>Texto de um valor de opção: classes de ψ pela descrição da norma; os demais pela tradução, se houver.</summary>
    private string ValueLabel(string key, string value, IActionRules rules)
    {
        if (value.Length == 0)
            return L["criteria.value.none"];
        if (rules.PsiClasses.FirstOrDefault(c => c.Key == value) is { } psi)
            return psi.Description;
        var k = "criteria.value." + value;
        return L.Has(k) ? L[k] : value;
    }

    private string ClassLabel(string? key, IActionRules rules) => key is null
        ? "—"
        : rules.PermanentClasses.Concat(rules.VariableClasses).Concat(rules.PsiClasses).FirstOrDefault(c => c.Key == key)?.Description ?? key;

    private void BuildEquations()
    {
        Equations.Clear();
        var code = Code;
        foreach (var (kind, formula) in Formulas)
            Equations.Add(new EquationRow(L["combination.kind." + kind], formula,
                code is null ? "" : $"{code.Designation}:{code.Edition}, {Items[kind]}"));

        Symbols.Clear();
        foreach (var s in new[] { "Fd", "FGk", "FQ1k", "FQjk", "FQexc", "gamma", "psi0", "psi1", "psi2", "psief" })
            Symbols.Add(L["criteria.symbol." + s]);

        Applied.Clear();
        if (code?.Actions is not { } rules)
            return;
        StructuralModel model;
        try
        {
            model = ModelBridge.ToModel(_document);
        }
        catch (InvalidOperationException)
        {
            return;
        }

        if (model.LoadCases.Count == 0)
        {
            AppliedCaption = L["criteria.applied.noCases"];
            return;
        }

        var set = rules.Generate(model, Criteria);
        AppliedCaption = set.HasErrors ? L["criteria.applied.errors"] : L.Format("criteria.applied.caption", set.Combinations.Count);
        var c = L.Culture;
        foreach (var g in set.Combinations)
        {
            var expression = string.Join(" + ", g.Terms.Select(t => $"{t.Factor.ToString("0.###", c)}·{PropertyEdits.ShortName(t.Case.Name)}"));
            var detail = string.Join("   ", g.Terms.Select(t =>
                $"{PropertyEdits.ShortName(t.Case.Name)}: " + string.Join(" × ", t.Coefficients.Select(k => $"{k.Symbol} {k.Value.ToString("0.###", c)}"))));
            Applied.Add(new AppliedRow(g.Name, expression, detail, g.Rule.ToString()));
        }
    }

    /// <summary>Confere os critérios e devolve as observações (a janela principal manda para o painel Mensagens).</summary>
    public IReadOnlyList<CriteriaIssue> Check()
    {
        if (Code?.Actions is not { } rules)
            return [];
        return rules.Check(ModelBridge.ToModel(_document), Criteria);
    }
}
