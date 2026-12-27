using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dock.Model.Mvvm.Controls;
using Reacao.App.Localization;
using Reacao.Codes.Nbr;
using Reacao.Codes.Wind;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;

namespace Reacao.App.ViewModels.Panes;

/// <summary>Direção do vento marcada ou não na tela.</summary>
public sealed partial class WindDirectionRow(double angle) : ObservableObject
{
    public double Angle { get; } = angle;

    public string Label => $"{Angle:0}°";

    [ObservableProperty]
    private bool _isChecked = true;
}

/// <summary>Caso gerado, para a lista da tela.</summary>
public sealed record WindCaseRow(string Name, string Description);

/// <summary>Coeficiente de um pano numa direção, como a geração usou (memorial do gerador): para o novato ver o Ce sem abrir o memorial.</summary>
public sealed record WindCoefficientRow(string Direction, string Panel, string Kind, string Ce, string Q, string Source);

/// <summary>
/// Assistente de vento (5.1d): dados da NBR 6123 do projeto (formato 15, ADR 0059) e o botão que gera os casos de vento
/// sobre os panos de carga (<see cref="WindCaseGenerator"/>, 5.1c). Gerar grava os dados e troca os casos gerados antes
/// num passo do desfazer; os casos do usuário não mudam.
/// </summary>
public sealed partial class WindViewModel : Document
{
    private readonly Localizer _l;
    private readonly Action<EditCommand> _run;
    private ModelDocument _document = new();

    public WindViewModel(Localizer l, Action<EditCommand> run)
    {
        _l = l;
        _run = run;
        Id = "Wind";
        CanClose = true;
        CanFloat = true;
        Title = l["wind.title"];
        l.OnLanguageChange(this, () => Title = _l["wind.title"]);
        Editions = [new("ABNT NBR 6123:2023", "NBR6123:2023"), new("ABNT NBR 6123:1988", "NBR6123:1988")];
        Categories = Enum.GetNames<TerrainCategory>().Select(c => new Choice<string>(l["wind.category." + c], c)).ToList();
        Classes = [new(l["wind.class.auto"], null), .. Enum.GetNames<BuildingClass>().Select(c => new Choice<string?>(l["wind.class." + c], c))];
        DragModes = [new(l["wind.drag.faces"], false), new(l["wind.drag.global"], true)];
        Frictions = new[] { 0.0, 0.01, 0.02, 0.04 }.Select(f => new Choice<double>(l["wind.friction." + f.ToString("0.00", CultureInfo.InvariantCulture)], f)).ToList();
        Directions = new ObservableCollection<WindDirectionRow>(new[] { 0.0, 90, 180, 270 }.Select(a => new WindDirectionRow(a)));
    }

    public IReadOnlyList<Choice<string>> Editions { get; }

    public IReadOnlyList<Choice<string>> Categories { get; }

    public IReadOnlyList<Choice<string?>> Classes { get; }

    /// <summary>Cálculos avulsos (muros, rugosidade, vórtices, cabos) com o vento gravado no projeto.</summary>
    public WindToolsViewModel Tools => _tools ??= new WindToolsViewModel(_l, () => _document.Wind)
    {
        Document = () => _document, SelectedMembers = () => SelectedMembers?.Invoke() ?? [], Run = _run,
    };

    /// <summary>Barras selecionadas no modelo, para o vento direto nas barras (Seção 8).</summary>
    public Func<IReadOnlyCollection<int>>? SelectedMembers { get; init; }

    private WindToolsViewModel? _tools;

    /// <summary>
    /// Coeficiente de atrito da cobertura isolada (7.2.2), gravado em <see cref="WindSettings.IsolatedFriction"/>
    /// (formato 46); vazio usa o da edição (0,5 impresso na de 2023), de 0 a 1.
    /// </summary>
    [ObservableProperty]
    private string _isolatedFriction = "";

    /// <summary>Cf de atrito (6.1.5): 0 desliga; gravado em <see cref="WindSettings.Friction"/> (formato 33).</summary>
    public IReadOnlyList<Choice<double>> Frictions { get; }

    [ObservableProperty]
    private Choice<double>? _friction;

    /// <summary>
    /// Paredes pelas faces (Ce, padrão) ou pela força de arrasto global (Ca, 6.1.2), gravada em
    /// <see cref="WindSettings.GlobalDrag"/> (formato 57); Ca vazio = Figura 4.
    /// </summary>
    public IReadOnlyList<Choice<bool>> DragModes { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasGlobalDrag))]
    private Choice<bool>? _dragMode;

    public bool HasGlobalDrag => DragMode?.Value == true;

    [ObservableProperty]
    private string _dragCaX = "";

    [ObservableProperty]
    private string _dragCaY = "";

    [ObservableProperty]
    private bool _highTurbulence;

    /// <summary>Casos com as forças de arrasto excêntricas (6.1.4), e+ e e−.</summary>
    [ObservableProperty]
    private bool _eccentric;

    /// <summary>
    /// Abertura dominante (6.3.2.2, formato 36): "nenhuma" ou um pano de parede do modelo; a razão é a área da abertura
    /// dominante dividida pela soma das demais.
    /// </summary>
    public System.Collections.ObjectModel.ObservableCollection<Choice<int?>> OpeningPanels { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOpening))]
    private Choice<int?>? _openingPanel;

    [ObservableProperty]
    private string _openingRatio = "";

    public bool HasOpening => OpeningPanel?.Value is not null;

    /// <summary>Grupos do S3 da edição escolhida (a tabela muda entre 1988 e 2023), com o valor e a descrição.</summary>
    [ObservableProperty]
    private IReadOnlyList<Choice<int>> _s3Groups = [];

    partial void OnEditionChanged(Choice<string>? value)
    {
        var group = S3Group?.Value;
        S3Groups = Code(value?.Value).S3Groups
            .Select(g => new Choice<int>($"{g.Group}: S3 = {g.S3.ToString("0.00", _l.Culture)} · {g.Description}", g.Group)).ToList();
        S3Group = S3Groups.FirstOrDefault(x => x.Value == group) ?? S3Groups.FirstOrDefault(x => x.Value == 2);
    }

    public ObservableCollection<WindDirectionRow> Directions { get; }

    public ObservableCollection<WindCaseRow> Cases { get; } = [];

    /// <summary>Ce e q de cada pano em cada direção da última geração.</summary>
    public ObservableCollection<WindCoefficientRow> Coefficients { get; } = [];

    public bool HasCoefficients => Coefficients.Count > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(V0Hint))]
    private Choice<string>? _edition;

    [ObservableProperty]
    private string _v0 = "";

    [ObservableProperty]
    private string _s1 = "1";

    [ObservableProperty]
    private Choice<string>? _category;

    [ObservableProperty]
    private Choice<string?>? _buildingClass;

    [ObservableProperty]
    private Choice<int>? _s3Group;

    /// <summary>Cpi separados por ponto e vírgula; cada um gera um caso por direção.</summary>
    [ObservableProperty]
    private string _cpi = "0,2; -0,3";

    [ObservableProperty]
    private string _error = "";

    [ObservableProperty]
    private string _summary = "";

    /// <summary>Faixa do mapa de isopletas da edição escolhida.</summary>
    public string V0Hint
    {
        get
        {
            var (min, max) = Code(Edition?.Value).BasicSpeedRange;
            return _l.Format("wind.v0.hint", min, max);
        }
    }

    public bool HasPanels => _document.LoadPanels.Count > 0;

    /// <summary>Lê os dados gravados (ou o padrão) e lista os casos gerados que o modelo já tem.</summary>
    public void Refresh(ModelDocument d)
    {
        var changed = !_loaded || !Equals(d.Wind, _document.Wind);
        _document = d;
        _loaded = true;
        RefreshNeighbors();
        OnPropertyChanged(nameof(HasPanels));
        var walls = d.LoadPanels.Values.Where(p => Reacao.Core.Model.Plate.IsVertical(p.Outline)).Select(p => p.Id).ToList();
        if (!OpeningPanels.Select(c => c.Value).SequenceEqual([null, .. walls.Cast<int?>()]))
        {
            var keep = OpeningPanel?.Value;
            OpeningPanels.Clear();
            OpeningPanels.Add(new(_l["wind.opening.none"], null));
            foreach (var id in walls)
                OpeningPanels.Add(new(_l.Format("wind.opening.panel", id), id));
            OpeningPanel = OpeningPanels.FirstOrDefault(c => c.Value == keep) ?? OpeningPanels[0];
        }

        if (changed)
            Load(d.Wind ?? new WindSettings { Cpi = [0.2, -0.3], S3Group = 3 }); // grupo 3 da edição de 2023: residências, comércio e indústria
        Cases.Clear();
        foreach (var c in d.LoadCases.Where(c => c.WindOrigin is not null))
            Cases.Add(new WindCaseRow(c.Name, c.Description));
    }

    private bool _loaded;

    private void Load(WindSettings w)
    {
        var c = _l.Culture;
        Edition = Editions.FirstOrDefault(e => e.Value == w.Edition) ?? Editions[0];
        V0 = w.V0 > 0 ? w.V0.ToString("0.##", c) : "";
        S1 = w.S1.ToString("0.###", c);
        Category = Categories.FirstOrDefault(x => x.Value == w.Category) ?? Categories[1];
        BuildingClass = Classes.FirstOrDefault(x => x.Value == w.BuildingClass) ?? Classes[0];
        S3Group = S3Groups.FirstOrDefault(x => x.Value == w.S3Group) ?? S3Groups[1];
        Cpi = string.Join("; ", w.Cpi.Select(x => x.ToString("0.0#", c)));
        var cf = w.Friction ?? WindCaseGenerator.DefaultFriction;
        Friction = Frictions.FirstOrDefault(x => Math.Abs(x.Value - cf) < 1e-9) ?? Frictions[^1];
        Eccentric = w.Eccentric;
        IsolatedFriction = w.IsolatedFriction is { } fi ? fi.ToString("0.0##", c) : "";
        DragMode = DragModes[w.GlobalDrag is null ? 0 : 1];
        DragCaX = w.GlobalDrag?.AlongX is { } cx ? cx.ToString("0.0##", c) : "";
        DragCaY = w.GlobalDrag?.AlongY is { } cy ? cy.ToString("0.0##", c) : "";
        HighTurbulence = w.GlobalDrag?.HighTurbulence == true;
        OpeningPanel = OpeningPanels.FirstOrDefault(x => x.Value == w.DominantOpening?.Panel) ?? OpeningPanels.FirstOrDefault();
        OpeningRatio = w.DominantOpening is { } o ? o.Ratio.ToString("0.##", c) : "";
        foreach (var row in Directions)
            row.IsChecked = w.Directions.Any(a => Math.Abs(a - row.Angle) < 1e-9);
        SyncChoices();
    }

    private static Nbr6123 Code(string? edition) => edition == "NBR6123:1988" ? Nbr6123.Edition1988 : Nbr6123.Edition2023;

    private static bool TryNumber(string text, out double value) =>
        double.TryParse(text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value);

    /// <summary>Dados da tela; nulo (com <see cref="Error"/>) quando algum valor não serve.</summary>
    private WindSettings? Read()
    {
        var (min, max) = Code(Edition?.Value).BasicSpeedRange;
        if (!TryNumber(V0, out var v0) || v0 <= 0)
            return Fail("wind.error.v0");
        if (v0 < min || v0 > max)
            return Fail("wind.error.v0range");
        if (!TryNumber(S1, out var s1) || s1 <= 0)
            return Fail("wind.error.s1");
        var cpi = new List<double>();
        foreach (var part in Cpi.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!TryNumber(part, out var x) || Math.Abs(x) > 2)
                return Fail("wind.error.cpi");
            cpi.Add(x);
        }

        if (cpi.Count == 0)
            return Fail("wind.error.cpi");
        var directions = Directions.Where(r => r.IsChecked).Select(r => r.Angle).ToList();
        if (directions.Count == 0)
            return Fail("wind.error.directions");
        double? isolated = null;
        if (!string.IsNullOrWhiteSpace(IsolatedFriction))
        {
            if (!TryNumber(IsolatedFriction, out var fi) || !(fi >= 0 && fi < 1))
                return Fail("wind.error.isolatedFriction");
            isolated = fi;
        }

        WindGlobalDrag? drag = null;
        if (HasGlobalDrag)
        {
            if (!Ca(DragCaX, out var cx) || !Ca(DragCaY, out var cy))
                return Fail("wind.error.drag");
            drag = new WindGlobalDrag(cx, cy, HighTurbulence);
        }

        Reacao.Core.Model.WindDominantOpening? opening = null;
        if (OpeningPanel?.Value is { } panel)
        {
            if (!TryNumber(OpeningRatio, out var ratio) || ratio <= 0)
                return Fail("wind.error.opening");
            opening = new Reacao.Core.Model.WindDominantOpening(panel, ratio);
        }
        return new WindSettings
        {
            Edition = Edition?.Value ?? "NBR6123:2023", V0 = v0, S1 = s1, Category = Category?.Value ?? "II",
            BuildingClass = BuildingClass?.Value, S3Group = S3Group?.Value ?? 2, Cpi = cpi, Directions = directions,
            Panels = _document.Wind?.Panels ?? WindEdits.EnvelopePanels(_document), // 0,04 é o padrão: fica nulo para o arquivo não mudar à toa.
            Friction = Friction is { } f && Math.Abs(f.Value - WindCaseGenerator.DefaultFriction) > 1e-9 ? f.Value : null, Eccentric = Eccentric,
            DominantOpening = opening,
            IsolatedFriction = isolated,
            GlobalDrag = drag,
        };

        static bool Ca(string text, out double? ca)
        {
            ca = null;
            if (string.IsNullOrWhiteSpace(text))
                return true;
            if (!TryNumber(text, out var v) || !(v > 0 && v < 5))
                return false;
            ca = v;
            return true;
        }

        WindSettings? Fail(string key)
        {
            Error = key == "wind.error.v0range" ? _l.Format(key, min, max) : _l[key];
            return null;
        }
    }

    /// <summary>Grava os dados e gera os casos (um passo do desfazer).</summary>
    [RelayCommand]
    private void Generate()
    {
        Error = "";
        if (Read() is not { } wind)
            return;
        // Prédio lançado à mão, sem panos: os panos das fachadas saem junto, no mesmo passo do desfazer (percurso de 25/12).
        var facades = HasPanels ? null : WindEdits.FacadePanels();
        var doc = facades is null ? _document : facades.Apply(_document);
        if (doc.LoadPanels.Count == 0)
        {
            Error = _l["wind.error.panels"];
            return;
        }

        WindGeneration g;
        try
        {
            var model = ModelBridge.ToModel(doc with { Wind = wind });
            g = WindCaseGenerator.Generate(model);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException)
        {
            Error = e.Message;
            return;
        }

        var made = doc.LoadPanels.Count - _document.LoadPanels.Count;
        var where = PanelWhere.For(doc, _l);
        Coefficients.Clear();
        foreach (var t in g.Memorial?.Panels ?? [])
            Coefficients.Add(new WindCoefficientRow($"{t.Direction:0}°", $"{t.Panel} {where(t.Panel)}", t.Kind,
                t.Ce.ToString("+0.00;-0.00;0.00", _l.Culture), t.Q.ToString("0.###", _l.Culture), $"{t.Source}, {t.Zones}"));
        OnPropertyChanged(nameof(HasCoefficients));
        var cases = WindEdits.ApplyGenerated(wind, g.Cases.Select(c => c.Case).ToList());
        _run(facades is null ? cases : cases with { Apply = d => cases.Apply(facades.Apply(d)) });
        Summary = string.Join(Environment.NewLine,
            new[] { _l.Format("wind.summary", g.Cases.Count, g.DynamicPressure.ToString("0.###", _l.Culture)) }
                .Concat(made > 0 ? [_l.Format("wind.facadePanels", made)] : [])
                .Concat(g.Warnings));
    }
}
