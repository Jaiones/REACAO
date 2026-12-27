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
    Units,
    Analysis,
    Steel,
    Concrete,
    Materials,
    Library,

    /// <summary>Madeira: classes D20 a D60 e critérios de projeto (no fim, para não mudar os números das outras páginas).</summary>
    Timber,
}

/// <summary>Material do catálogo na página Materiais (nome, norma e propriedades principais em texto).</summary>
public sealed record MaterialRow(string Name, string Standard, string Strength, string Modulus, string Weight, bool InUse);

/// <summary>
/// Material em uso no modelo (página Materiais do modelo, ADR 0027): nome, propriedades, quantos elementos usam e o
/// tipo (formato 6), que decide o γg do peso próprio. Trocar o tipo é uma edição com desfazer.
/// </summary>
public sealed partial class ModelMaterialRow : CommunityToolkit.Mvvm.ComponentModel.ObservableObject
{
    private readonly Action<MaterialKind> _commit;
    private readonly bool _ready;

    public ModelMaterialRow(string name, string properties, string usage, IReadOnlyList<Choice<MaterialKind>> kinds, MaterialKind kind,
        string? suggestion, Action<MaterialKind> commit)
    {
        Name = name;
        Properties = properties;
        Usage = usage;
        Kinds = kinds;
        Suggestion = suggestion;
        _commit = commit;
        _kind = kinds.FirstOrDefault(k => k.Value == kind);
        _ready = true;
    }

    public string Name { get; }

    public string Properties { get; }

    public string Usage { get; }

    public IReadOnlyList<Choice<MaterialKind>> Kinds { get; }

    /// <summary>Sugestão para material sem tipo (pelo nome), ou nulo.</summary>
    public string? Suggestion { get; }

    public bool HasSuggestion => Suggestion is not null;

    [CommunityToolkit.Mvvm.ComponentModel.ObservableProperty]
    private Choice<MaterialKind>? _kind;

    partial void OnKindChanged(Choice<MaterialKind>? value)
    {
        if (_ready && value is not null)
            _commit(value.Value);
    }

    /// <summary>
    /// Resistências digitadas (formatos 37 e 48), em MPa: "fy; fu" no aço e no alumínio, "fck" no concreto e na madeira;
    /// vazio = a norma acha pelo nome. Grava ao sair do campo.
    /// </summary>
    public string Strength
    {
        get => _strength;
        set
        {
            if (value == _strength)
                return;
            _strength = value;
            StrengthCommit?.Invoke(value, Grade);
        }
    }

    private string _strength = "";

    /// <summary>Classe como texto ("C30", "D40"), só no concreto e na madeira; vazio = pelo nome.</summary>
    public string Grade
    {
        get => _grade;
        set
        {
            if (value == _grade)
                return;
            _grade = value;
            StrengthCommit?.Invoke(Strength, value);
        }
    }

    private string _grade = "";

    /// <summary>Marca d'água do campo: o que digitar e o que vale vazio.</summary>
    public string StrengthHint { get; init; } = "";

    public bool HasGrade { get; init; }

    /// <summary>Grava (resistência, classe); quem monta a linha valida e mostra o erro.</summary>
    public Action<string, string>? StrengthCommit { get; init; }

    /// <summary>Texto inicial sem gravar.</summary>
    public void Load(string strength, string grade)
    {
        _strength = strength;
        _grade = grade;
    }

    [CommunityToolkit.Mvvm.ComponentModel.ObservableProperty]
    private string _strengthError = "";
}

/// <summary>Norma adotada ou prevista, para a lista da seção geral.</summary>
public sealed record CodeRow(string Designation, string Title, string Status, bool Available);

/// <summary>Opção da norma: descrição, padrão e o campo para mudar (lista ou texto).</summary>
public sealed record OptionRow(string Key, string Description, string Default, InspectorField Field, bool IsChanged)
{
    /// <summary>Texto do balão "?": o que a opção define e o que muda no cálculo.</summary>
    public string Help { get; init; } = "";

    public bool HasHelp => Help.Length > 0;
}

/// <summary>Coeficiente que o nível especialista pode trocar: valor da norma, fonte e o valor adotado.</summary>
public sealed class CoefficientRow(CriteriaViewModel owner, Coefficient norm, CoefficientOverride? current)
{
    public string Symbol { get; } = norm.Symbol;

    /// <summary>Nome legível do coeficiente ("γ · peso próprio · metálica · normal · desfavorável").</summary>
    public string Label { get; } = CriteriaViewModel.Readable(norm.Symbol);

    public double CodeValue { get; } = norm.Value;

    public string Source { get; } = norm.Source?.ToString() ?? "";

    /// <summary>
    /// Valor adotado como texto (aceita vírgula ou ponto); vazio volta ao da norma. Texto que não é número é ignorado.
    /// </summary>
    public string Adopted
    {
        get => current?.Value.ToString("0.###", owner.L.Culture) ?? "";
        set
        {
            var text = (value ?? "").Trim();
            if (text.Length == 0)
            {
                owner.Run(CriteriaEdits.SetOverride(Symbol, null));
                return;
            }

            if (!double.TryParse(text.Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v)
                || !double.IsFinite(v) || v < 0)
                return;
            owner.Run(CriteriaEdits.SetOverride(Symbol, Math.Abs(v - CodeValue) > 1e-12 ? v : null, Justification));
        }
    }

    /// <summary>Justificativa; pode ser escrita antes do valor (fica guardada até o valor ser trocado).</summary>
    public string Justification
    {
        get => current?.Justification ?? owner.PendingJustification(Symbol);
        set
        {
            if (current is null)
                owner.SetPendingJustification(Symbol, value ?? "");
            else if (value != current.Justification)
                owner.Run(CriteriaEdits.SetOverride(Symbol, current.Value, value ?? ""));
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
        L.OnLanguageChange(this, () => Refresh(_document));
        Refresh(_document);
    }

    public Localizer L { get; }

    /// <summary>Unidades de exibição em uso; a janela grava nas preferências e aplica nas vistas.</summary>
    public Func<Reacao.Editor.Scene.DisplayUnits>? GetUnits { get; set; }

    public Action<Reacao.Editor.Scene.DisplayUnits>? SetUnits { get; set; }

    /// <summary>Abre o painel do OpenSees (documento Motores de cálculo).</summary>
    public Action? OpenEngines { get; set; }

    /// <summary>Abre a janela de configurações do concreto (análise, dimensionamento, detalhamento e biblioteca).</summary>
    public Action? OpenConcreteSettings { get; set; }

    [RelayCommand]
    private void ShowConcreteSettings() => OpenConcreteSettings?.Invoke();

    /// <summary>Cadastro de perfis do usuário, mostrado na página Perfis do usuário.</summary>
    [ObservableProperty]
    private UserProfilesViewModel? _userProfiles;

    /// <summary>Biblioteca de perfis (a escolha de seção, só para consultar).</summary>
    [ObservableProperty]
    private SectionPickerViewModel? _library;

    public ObservableCollection<InspectorField> UnitFields { get; } = [];

    public ObservableCollection<InspectorField> AnalysisFields { get; } = [];

    public ObservableCollection<MaterialRow> SteelMaterials { get; } = [];

    public ObservableCollection<MaterialRow> ConcreteMaterials { get; } = [];

    /// <summary>Classes de madeira D20 a D60 das folhosas (ABNT NBR 7190-1:2022), na página Madeira.</summary>
    public ObservableCollection<MaterialRow> TimberMaterials { get; } = [];

    /// <summary>Materiais em uso, com o tipo editável (página Materiais do modelo).</summary>
    public ObservableCollection<ModelMaterialRow> ModelMaterials { get; } = [];

    [RelayCommand]
    private void ShowEngines() => OpenEngines?.Invoke();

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

    private readonly Dictionary<string, string> _pendingJustifications = new(StringComparer.Ordinal);

    public bool Run(EditCommand edit) => _execute(edit);

    internal string PendingJustification(string symbol) => _pendingJustifications.GetValueOrDefault(symbol, "");

    internal void SetPendingJustification(string symbol, string text) => _pendingJustifications[symbol] = text;

    /// <summary>
    /// Nome legível de um coeficiente da norma a partir da chave ("gamma:pp-metalica:normal:desfavoravel" vira
    /// "γ · pp metalica · normal · desfavoravel").
    /// </summary>
    public static string Readable(string symbol)
    {
        var parts = symbol.Split(':');
        if (parts.Length == 0)
            return symbol;
        var head = parts[0] switch
        {
            "gamma" => "γ",
            "psi0" => "ψ0",
            "psi1" => "ψ1",
            "psi2" => "ψ2",
            var x => x,
        };
        return string.Join(" · ", new[] { head }.Concat(parts.Skip(1).Select(p => p.Replace('-', ' '))));
    }

    public void Show(CriteriaSection section) => SelectedSection = (int)section;

    /// <summary>Aba da Biblioteca de perfis: 0 = catálogo, 1 = perfis do usuário.</summary>
    [ObservableProperty]
    private int _libraryPage;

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
            BuildUnits();
            BuildAnalysis();
            BuildMaterials();
            BuildDesignCriteria();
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
        General.Add(new ReadOnlyField(L["criteria.project.units"], (GetUnits?.Invoke() ?? Reacao.Editor.Scene.DisplayUnits.Default).Summary));

        Codes.Clear();
        foreach (var c in CodeRegistry.All)
            Codes.Add(new CodeRow($"{c.Designation}:{c.Edition}", c.Title, Status(c.Status), true));
        var loads = Nbr6120.Edition2019;
        Codes.Add(new CodeRow($"{loads.Designation}:{loads.Edition}", loads.Title, Status(loads.Status), true));
        // Normas de verificação e de cargas que o programa já usa (antes apareciam como "previstas", o que enganava).
        foreach (var (designation, key) in new[]
                 {
                     ("ABNT NBR 8800", "steel"), ("ABNT NBR 14762", "coldFormed"), ("ABNT NBR 6118", "concrete"),
                     ("ABNT NBR 6123", "wind"), ("ABNT NBR 15421", "seismic"),
                 })
            Codes.Add(new CodeRow(designation, L["criteria.code." + key], L["criteria.code.inUse." + key], true));
    }

    /// <summary>
    /// Ajuda da opção: o texto da interface (até a frente de Normas mandar o dela, com o item da norma) e o padrão.
    /// </summary>
    private string HelpOf(string key, string defaultLabel)
    {
        var k = "help.option." + key;
        var body = L.Has(k) ? L[k] : "";
        return body.Length == 0 ? defaultLabel : body + "\n\n" + defaultLabel;
    }

    private void BuildUnits()
    {
        UnitFields.Clear();
        var u = GetUnits?.Invoke() ?? Reacao.Editor.Scene.DisplayUnits.Default;
        UnitFields.Add(new ChoiceField(L["units.force"],
            Enum.GetValues<Reacao.Editor.Scene.ForceUnit>().Select(f => new Choice<object>(L["units.force." + f], f)), u.Force,
            v => SetUnits?.Invoke((GetUnits?.Invoke() ?? u) with { Force = (Reacao.Editor.Scene.ForceUnit)v })));
        UnitFields.Add(new ChoiceField(L["units.length"],
            Enum.GetValues<Reacao.Editor.Scene.LengthUnit>().Select(f => new Choice<object>(Reacao.Editor.Scene.DisplayUnits.Symbol(f), f)), u.Length,
            v => SetUnits?.Invoke((GetUnits?.Invoke() ?? u) with { Length = (Reacao.Editor.Scene.LengthUnit)v })));
        UnitFields.Add(new ChoiceField(L["units.displacement"],
            Enum.GetValues<Reacao.Editor.Scene.LengthUnit>().Select(f => new Choice<object>(Reacao.Editor.Scene.DisplayUnits.Symbol(f), f)), u.Displacement,
            v => SetUnits?.Invoke((GetUnits?.Invoke() ?? u) with { Displacement = (Reacao.Editor.Scene.LengthUnit)v })));
        UnitFields.Add(new ReadOnlyField(L["units.example"], $"{u.Format(12.5, Reacao.Editor.Scene.Quantity.Force, L.Culture)} · "
            + $"{u.Format(40, Reacao.Editor.Scene.Quantity.Moment, L.Culture)} · {u.Format(5, Reacao.Editor.Scene.Quantity.ForcePerLength, L.Culture)}"));
    }

    private void BuildAnalysis()
    {
        AnalysisFields.Clear();
        AnalysisFields.Add(new ChoiceField(L["engines.mode.title"],
            Enum.GetValues<AnalysisEngine>().Select(e => new Choice<object>(L["engines.mode." + e.ToString().ToLowerInvariant()], e)),
            _document.Analysis.Engine, v => Run(CriteriaEdits.SetEngine((AnalysisEngine)v))));
        AnalysisFields.Add(new ChoiceField(L["analysis.space"],
            [new Choice<object>(L["analysis.space.space"], ModelSpace.Space), new Choice<object>(L["analysis.space.planeXZ"], ModelSpace.PlaneXZ)],
            _document.Space, v => Run(CriteriaEdits.SetSpace((ModelSpace)v))));

        // P-Delta das combinações (formato 7; máximo de iterações no formato 13).
        var pd = _document.Analysis.PDelta;
        AnalysisFields.Add(new HeaderField(L["analysis.pdelta"]));
        AnalysisFields.Add(new ChoiceField(L["analysis.pdelta.enabled"],
            [new Choice<object>(L["analysis.pdelta.on"], true), new Choice<object>(L["analysis.pdelta.off"], false)],
            pd.Enabled, v => Run(CriteriaEdits.SetPDelta(enabled: (bool)v))));
        AnalysisFields.Add(new TextField(L["analysis.pdelta.tolerance"], pd.Tolerance.ToString("0.###E+0", L.Culture), "", text =>
        {
            if (!double.TryParse(text.Trim().Replace(',', '.'), System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var t) || !(t > 0) || !double.IsFinite(t))
                return L["analysis.pdelta.tolerance.error"];
            Run(CriteriaEdits.SetPDelta(tolerance: t));
            return null;
        }));
        AnalysisFields.Add(new TextField(L["analysis.pdelta.maxIterations"], pd.MaxIterations.ToString(L.Culture), "", text =>
        {
            if (!int.TryParse(text.Trim(), out var n) || n < 1 || n > 1000)
                return L.Format("analysis.count.error", 1000);
            Run(CriteriaEdits.SetPDelta(maxIterations: n));
            return null;
        }));
        // Rigidez geométrica única (#1312 do Motor): desligada por padrão; a explicação diz o ganho e o quanto muda.
        AnalysisFields.Add(new ChoiceField(L["analysis.pdelta.single"],
            [new Choice<object>(L["analysis.pdelta.single.off"], false), new Choice<object>(L["analysis.pdelta.single.on"], true)],
            pd.SingleGeometricStiffness, v => Run(CriteriaEdits.SetPDelta(singleGeometricStiffness: (bool)v))));
        AnalysisFields.Add(new ReadOnlyField("", L["analysis.pdelta.single.note"]));

        // Modal e flambagem: o que os botões da aba Análise usam (formato 7).
        TextField Count(string label, int value, int max, Func<int, Reacao.Editor.Editing.EditCommand> edit) =>
            new(label, value.ToString(L.Culture), "", text =>
            {
                if (!int.TryParse(text.Trim(), out var n) || n < 1 || n > max)
                    return L.Format("analysis.count.error", max);
                Run(edit(n));
                return null;
            });
        // Efeito construtivo (Motor, AnalysisSettings.ConstructionSequence): permanentes pavimento a pavimento.
        AnalysisFields.Add(new HeaderField(L["analysis.construction"]));
        AnalysisFields.Add(new ChoiceField(L["analysis.construction.enabled"],
            [new Choice<object>(L["analysis.pdelta.on"], true), new Choice<object>(L["analysis.pdelta.off"], false)],
            _document.Analysis.ConstructionSequence, v => Run(CriteriaEdits.SetConstructionSequence((bool)v))));
        AnalysisFields.Add(new ReadOnlyField(L["analysis.construction.help.label"], L["analysis.construction.help"]));
        // Nó viga–pilar de concreto (formato 58): trecho rígido (NBR 6118, 14.6.2.1) e pilar alongado.
        AnalysisFields.Add(new HeaderField(L["analysis.joints"]));
        Choice<object>[] YesNo() => [new(L["analysis.pdelta.on"], true), new(L["analysis.pdelta.off"], false)];
        AnalysisFields.Add(new ChoiceField(L["analysis.joints.rigid"], YesNo(), _document.Analysis.RigidJoints, v => Run(CriteriaEdits.SetBeamColumnJoints(rigid: (bool)v))));
        AnalysisFields.Add(new ChoiceField(L["analysis.joints.flexible"], YesNo(), _document.Analysis.FlexibleWideColumns, v => Run(CriteriaEdits.SetBeamColumnJoints(flexible: (bool)v))));
        AnalysisFields.Add(new ReadOnlyField(L["analysis.construction.help.label"], L["analysis.joints.help"]));
        AnalysisFields.Add(new HeaderField(L["analysis.modal"]));
        AnalysisFields.Add(Count(L["analysis.modal.modes"], _document.Analysis.Modal.Modes, 200, CriteriaEdits.SetModalModes));
        AnalysisFields.Add(new HeaderField(L["analysis.buckling"]));
        AnalysisFields.Add(Count(L["analysis.buckling.modes"], _document.Analysis.Buckling.Modes, 50, n => CriteriaEdits.SetBuckling(modes: n)));

        // Divisões por barra (formato 13, 4.3c): valem para o P-Delta, a flambagem e a modal.
        AnalysisFields.Add(new HeaderField(L["analysis.divisions"]));
        AnalysisFields.Add(Count(L["analysis.divisions.count"], _document.Analysis.MemberDivisions, 100, CriteriaEdits.SetMemberDivisions));
        var sources = new List<Choice<object>> { new(L["analysis.buckling.auto"], "") };
        sources.AddRange(_document.Combinations.Select(c => new Choice<object>(c.Name, "c:" + c.Name)));
        sources.AddRange(_document.LoadCases.Select(c => new Choice<object>(c.Name, "k:" + c.Key.ToString(System.Globalization.CultureInfo.InvariantCulture))));
        var current = _document.AnalysisCases.BucklingCaseKey is { } bk ? "k:" + bk.ToString(System.Globalization.CultureInfo.InvariantCulture)
            : _document.Analysis.Buckling.Combination is { } bc ? "c:" + bc : "";
        AnalysisFields.Add(new ChoiceField(L["analysis.buckling.source"], sources, sources.FirstOrDefault(s => (string)s.Value == current)?.Value ?? "",
            v => Run((string)v switch
            {
                ['k', ':', .. var key] => CriteriaEdits.SetBuckling(caseKey: int.Parse(key, System.Globalization.CultureInfo.InvariantCulture), setSource: true),
                ['c', ':', .. var name] => CriteriaEdits.SetBuckling(combination: name, setSource: true),
                _ => CriteriaEdits.SetBuckling(setSource: true),
            })));
    }

    private void BuildMaterials()
    {
        var c = L.Culture;
        var used = _document.MaterialsInUse.Select(m => m.Name).ToHashSet(StringComparer.Ordinal);
        SteelMaterials.Clear();
        foreach (var g in Reacao.Catalogs.Materials.SteelGrades.All)
        {
            SteelMaterials.Add(new MaterialRow(g.Name, g.Standard,
                $"fy {(g.Fy / 1000).ToString("0", c)} · fu {(g.Fu / 1000).ToString("0", c)} MPa",
                $"E {(g.ElasticModulus / 1e6).ToString("0", c)} GPa", $"{g.UnitWeight.ToString("0.0", c)} kN/m³", used.Contains(g.Name)));
        }

        ModelMaterials.Clear();
        var kinds = Enum.GetValues<MaterialKind>().Select(k => new Choice<MaterialKind>(L["materialKind." + k], k)).ToList();
        foreach (var m in _document.MaterialsInUse)
        {
            var (members, shells, solids) = MaterialEdits.Usage(_document, m);
            var suggested = m.Kind == MaterialKind.Unspecified && MaterialEdits.Suggest(m) is var s && s != MaterialKind.Unspecified
                ? L.Format("materials.model.suggestion", L["materialKind." + s]) : null;
            var material = m;
            var metal = m.Kind is MaterialKind.Steel or MaterialKind.Aluminum || (m.Kind == MaterialKind.Unspecified && MaterialEdits.Suggest(m) == MaterialKind.Steel);
            ModelMaterialRow? row = null;
            row = new ModelMaterialRow(m.Name,
                $"E {(m.ElasticModulus / 1e6).ToString("0.#", c)} GPa · γ {m.UnitWeight.ToString("0.0", c)} kN/m³",
                L.Format("materials.model.usage", members, shells + solids), kinds, m.Kind, suggested,
                k => Run(MaterialEdits.SetKind(material, k)))
            {
                StrengthHint = L[metal ? "materials.model.strength.metal" : "materials.model.strength.fck"],
                HasGrade = !metal,
                StrengthCommit = (text, grade) => CommitStrength(material, metal, text, grade, row!),
            };
            row.Load(metal
                    ? m.Fy is { } fy ? $"{(fy / 1000).ToString("0.#", c)}; {((m.Fu ?? 0) / 1000).ToString("0.#", c)}" : ""
                    : m.Fck is { } fck ? (fck / 1000).ToString("0.#", c) : "",
                m.Grade ?? "");
            ModelMaterials.Add(row);
        }

        ConcreteMaterials.Clear();
        foreach (var fck in new[] { 20.0, 25, 30, 35, 40, 45, 50 })
        {
            var k = Reacao.Catalogs.Materials.Concrete.FromFck(fck);
            ConcreteMaterials.Add(new MaterialRow(k.Name, "ABNT NBR 6118", $"fck {fck.ToString("0", c)} MPa",
                $"Ecs {(k.SecantModulus / 1e6).ToString("0.0", c)} GPa", "25,0 kN/m³", used.Contains(k.Name)));
        }

        TimberMaterials.Clear();
        foreach (var t in Reacao.Catalogs.Materials.TimberClasses.All)
            TimberMaterials.Add(new MaterialRow(t.Name, "ABNT NBR 7190-1", $"fc0,k {(t.Fc0k / 1e3).ToString("0", c)} MPa",
                $"E0,med {(t.E0Mean / 1e6).ToString("0.0", c)} GPa", $"{t.UnitWeight.ToString("0.0", c)} kN/m³", used.Contains(t.Name)));
    }

    // Resistências digitadas na linha do material: MPa na tela, kN/m² no modelo; texto inválido não grava e avisa na linha.
    private void CommitStrength(Material material, bool metal, string text, string grade, ModelMaterialRow row)
    {
        var parts = text.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var values = new List<double>();
        foreach (var p in parts)
        {
            if (!double.TryParse(p, System.Globalization.NumberStyles.Float, L.Culture, out var v) || v <= 0)
            {
                row.StrengthError = L["materials.model.strength.error"];
                return;
            }

            values.Add(v * 1000);
        }

        if (metal ? values.Count is not (0 or 2) || (values.Count == 2 && values[1] < values[0]) : values.Count > 1)
        {
            row.StrengthError = L["materials.model.strength.error"];
            return;
        }

        row.StrengthError = "";
        Run(metal
            ? MaterialEdits.SetStrength(material, values.Count == 2 ? values[0] : null, values.Count == 2 ? values[1] : null, material.Fck, material.Grade)
            : MaterialEdits.SetStrength(material, material.Fy, material.Fu, values.Count == 1 ? values[0] : null, grade));
    }

    private string Status(DataStatus s) => L[s == DataStatus.Reviewed ? "criteria.status.reviewed" : "criteria.status.pending"];

    private ProjectCriteria Criteria => _document.Criteria ?? (Code?.Actions is Nbr8681 n ? n.NewCriteria() : new ProjectCriteria { Code = CriteriaEdits.DefaultCode });

    private void BuildActions()
    {
        var criteria = Criteria;
        var code = Code;
        // As listas das caixas só são refeitas quando mudam (idioma): limpar a lista com a caixa aberta apaga a
        // seleção e a caixa fica em branco.
        var codeItems = CodeRegistry.All.Where(c => c.Actions is not null).Select(c => ($"{c.Designation}:{c.Edition}", c.Id)).ToList();
        if (!CodeChoices.Select(c => (c.Label, c.Value)).SequenceEqual(codeItems))
        {
            CodeChoices.Clear();
            foreach (var (label, id) in codeItems)
                CodeChoices.Add(new Choice<string>(label, id));
        }

        SelectedCode = CodeChoices.FirstOrDefault(c => c.Value == (code?.Id ?? "")) ?? CodeChoices.FirstOrDefault();
        CodeInfo = code is null ? L.Format("criteria.code.missing", criteria.Code) : $"{code.Title} · {Status(code.Status)}";

        var levelItems = Enum.GetValues<CriteriaLevel>().Select(level => (L["criteria.level." + level], level)).ToList();
        if (!Levels.Select(c => (c.Label, c.Value)).SequenceEqual(levelItems))
        {
            Levels.Clear();
            foreach (var (label, level) in levelItems)
                Levels.Add(new Choice<CriteriaLevel>(label, level));
        }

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

            Options.Add(new OptionRow(o.Key, o.Description, o.Default, field, current is not null) { Help = HelpOf(o.Key, defaultLabel) });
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
