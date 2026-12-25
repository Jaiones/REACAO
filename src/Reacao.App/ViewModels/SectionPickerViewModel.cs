using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Reacao.App.ViewModels.Panes;
using Reacao.Catalogs;
using Reacao.Catalogs.Profiles;
using Reacao.Core.Model;
using Reacao.Editor.Scene;

namespace Reacao.App.ViewModels;

/// <summary>Disposição válida para o perfil escolhido, com o desenho do contorno montado.</summary>
public sealed partial class ArrangementTile(CompositeOption option, ProfileOutline? outline) : ObservableObject
{
    public CompositeOption Option { get; } = option;

    public string Label => Option.Label;

    public ProfileOutline? Outline { get; } = outline;

    [ObservableProperty]
    private bool _isSelected;
}

/// <summary>Forma de ligação aceita pela disposição.</summary>
public sealed record ConnectionChoice(string Label, CompositeConnection Value)
{
    public override string ToString() => Label;
}

/// <summary>Dado adicional da disposição (mm), ou a caixa de trocar as abas da cantoneira.</summary>
public sealed partial class ArrangementDataField(string name, string label, bool isFlag, double value) : ObservableObject
{
    public string Name { get; } = name;

    public string Label { get; } = label;

    public bool IsFlag { get; } = isFlag;

    public bool IsNumber => !IsFlag;

    [ObservableProperty]
    private string _text = value.ToString("0.##", System.Globalization.CultureInfo.CurrentCulture);

    [ObservableProperty]
    private bool _flag = value != 0;
}

/// <summary>Série da biblioteca, com o caminho completo (fabricação › formato › série) e o nome curto da lista.</summary>
public sealed record SeriesItem(string Path, LibrarySeries Series)
{
    /// <summary>Nome na lista da série (fabricante ou norma e família).</summary>
    public string Label => Series.Label;

    public int Count => Series.Family.Profiles.Count;

    public override string ToString() => Path;
}

/// <summary>Perfil da lista, com as propriedades principais para comparar.</summary>
public sealed record ProfileItem(CatalogProfile Profile, string Designation, string Detail);

/// <summary>Aba de fabricação (laminado, soldado, formado a frio, concreto...). Sem séries, aparece desabilitada.</summary>
public sealed partial class FabricationTab(Fabrication fabrication, string label, bool enabled) : ObservableObject
{
    public Fabrication Fabrication { get; } = fabrication;

    public string Label { get; } = label;

    public bool IsEnabled { get; } = enabled;

    [ObservableProperty]
    private bool _isSelected;
}

/// <summary>Formato com o desenho de um perfil da primeira série (para escolher pela forma, como no CYPE 3D).</summary>
public sealed partial class ShapeTile(LibraryShape shape, ProfileOutline? outline) : ObservableObject
{
    public LibraryShape Shape { get; } = shape;

    public string Label => Shape.Label;

    public int Count => Shape.ProfileCount;

    public ProfileOutline? Outline { get; } = outline;

    [ObservableProperty]
    private bool _isSelected;
}

/// <summary>
/// Escolha de seção no catálogo completo (ProfileLibrary, ADR 0014), como no CYPE 3D: fabricação (abas) → formato
/// (desenhos) → série → perfil, com o desenho e as propriedades do perfil escolhido. A busca pela designação vale para
/// todas as séries. Devolve a seção do núcleo com o perfil em pé (eixo de maior inércia no y local).
/// </summary>
public sealed partial class SectionPickerViewModel : ObservableObject
{
    private readonly ProfileLibrary _library;
    private readonly System.Globalization.CultureInfo _culture;
    private bool _syncing;

    /// <summary>Fabricações mostradas sempre, mesmo sem séries (concreto espera o catálogo).</summary>
    private static readonly Fabrication[] Tabs = [Fabrication.Rolled, Fabrication.Welded, Fabrication.ColdFormed, Fabrication.Concrete];

    public SectionPickerViewModel(System.Globalization.CultureInfo culture, string? current = null, ProfileLibrary? library = null)
    {
        _library = library ?? Reacao.Editor.Catalog.UserProfileRegistry.Shared.Library;
        _culture = culture;
        foreach (var g in _library.Groups)
        foreach (var s in g.Shapes)
        foreach (var series in s.Series)
            AllSeries.Add(new SeriesItem($"{g.Label} › {s.Label} › {series.Label}", series));

        // Abas: as quatro de sempre e as outras fabricações só se tiverem perfis (madeira, alumínio...).
        foreach (var f in Tabs.Concat(_library.Groups.Where(g => g.ProfileCount > 0).Select(g => g.Fabrication)).Distinct())
        {
            var has = _library.Groups.Any(g => g.Fabrication == f && g.ProfileCount > 0);
            Fabrications.Add(new FabricationTab(f, has ? ProfileLibrary.Label(f) : ProfileLibrary.Label(f) + " (" + Planned + ")", has));
        }

        var start = current is null ? null : AllSeries.FirstOrDefault(s => s.Series.Family.Profiles.Any(p => p.Designation == current));
        if (start is not null)
            GoTo(start);
        else
            SelectFabrication(Fabrications.First(t => t.IsEnabled));
        if (current is not null)
            Selected = Profiles.FirstOrDefault(p => p.Designation == current);
    }

    /// <summary>Só consulta (biblioteca na Configuração): sem os botões OK e Cancelar.</summary>
    public bool IsBrowser { get; init; }

    /// <summary>Texto das fabricações ainda sem catálogo.</summary>
    public string Planned { get; init; } = "prevista";

    public ObservableCollection<SeriesItem> AllSeries { get; } = [];

    public ObservableCollection<FabricationTab> Fabrications { get; } = [];

    public ObservableCollection<ShapeTile> Shapes { get; } = [];

    /// <summary>Séries do formato escolhido.</summary>
    public ObservableCollection<SeriesItem> Series { get; } = [];

    public ObservableCollection<ProfileItem> Profiles { get; } = [];

    /// <summary>Propriedades do perfil escolhido, para a ficha ao lado.</summary>
    public ObservableCollection<PropertyRow> Properties { get; } = [];

    [ObservableProperty]
    private FabricationTab? _selectedFabrication;

    [ObservableProperty]
    private ShapeTile? _selectedShape;

    [ObservableProperty]
    private SeriesItem? _selectedSeries;

    [ObservableProperty]
    private string _search = "";

    [ObservableProperty]
    private ProfileItem? _selected;

    /// <summary>Contorno do perfil escolhido (ficha ao lado da lista).</summary>
    [ObservableProperty]
    private ProfileOutline? _outline;

    [ObservableProperty]
    private string _selectedTitle = "";

    [ObservableProperty]
    private string _selectedPath = "";

    public bool IsSearching => Search.Trim().Length > 0;

    // ------------------------------------------------------------------ dados adicionais (disposição), na mesma tela

    /// <summary>Disposições válidas para o perfil escolhido (a primeira é a simples).</summary>
    public ObservableCollection<ArrangementTile> Arrangements { get; } = [];

    public ObservableCollection<ConnectionChoice> Connections { get; } = [];

    public ObservableCollection<ArrangementDataField> DataFields { get; } = [];

    /// <summary>Propriedades da seção montada, à vista.</summary>
    public ObservableCollection<PropertyRow> CompositeProperties { get; } = [];

    [ObservableProperty]
    private ArrangementTile? _selectedArrangement;

    [ObservableProperty]
    private ConnectionChoice? _selectedConnection;

    [ObservableProperty]
    private ProfileOutline? _compositeOutline;

    [ObservableProperty]
    private string _compositeTitle = "";

    /// <summary>Por que a seção não monta (dado faltando ou fora da faixa); vazio quando monta.</summary>
    [ObservableProperty]
    private string _compositeError = "";

    /// <summary>Seção montada com a disposição, a ligação e os dados escolhidos (nula se não monta).</summary>
    public CompositeSection? Composite { get; private set; }

    public bool HasConnections => Connections.Count > 1;

    /// <summary>O perfil escolhido tem disposições (a faixa "Dados adicionais" aparece).</summary>
    public bool HasArrangements => Arrangements.Count > 1;

    public bool HasData => DataFields.Count > 0;

    /// <summary>Disposição diferente da simples: a ficha mostra a seção montada no lugar do perfil.</summary>
    public bool IsComposite => SelectedArrangement is { Option.Arrangement: not CompositeArrangement.Single };

    /// <summary>Dá para fechar com OK: perfil escolhido e, com disposição, a seção montada.</summary>
    public bool CanAccept => Selected is not null && (!IsComposite || Composite is not null);

    [RelayCommand]
    public void SelectArrangement(ArrangementTile tile) => SelectedArrangement = tile;

    partial void OnSelectedArrangementChanged(ArrangementTile? value)
    {
        foreach (var t in Arrangements)
            t.IsSelected = t == value;
        OnPropertyChanged(nameof(IsComposite));
        OnPropertyChanged(nameof(CanAccept));
        _typed.Clear();
        Connections.Clear();
        if (value is not null)
        {
            foreach (var c in value.Option.Connections)
                Connections.Add(new ConnectionChoice(CompositeSection.ConnectionLabel(c), c));
        }

        OnPropertyChanged(nameof(HasConnections));
        FillSecond(value?.Option);
        _selectedConnection = Connections.FirstOrDefault();
        OnPropertyChanged(nameof(SelectedConnection));
        FillData();
    }

    partial void OnSelectedConnectionChanged(ConnectionChoice? value) => FillData();

    /// <summary>
    /// Segundo perfil da disposição (formato 13): opcional nas duplas de peças diferentes ("o mesmo" primeiro), obrigatório
    /// no U de capa e nas mesas de madeira. Vazio quando a disposição usa um perfil só.
    /// </summary>
    public ObservableCollection<Choice<CatalogProfile?>> SecondChoices { get; } = [];

    [ObservableProperty]
    private Choice<CatalogProfile?>? _selectedSecond;

    public bool HasSecond => SecondChoices.Count > 0;

    partial void OnSelectedSecondChanged(Choice<CatalogProfile?>? value)
    {
        if (!_fillingSecond)
            Rebuild();
    }

    private bool _fillingSecond;

    /// <summary>Perfis que podem ser a segunda peça: U para a capa, peça retangular de madeira para as mesas, senão os da mesma família.</summary>
    private IEnumerable<CatalogProfile> SecondCandidates(CompositeOption o) => o.Arrangement switch
    {
        CompositeArrangement.CapChannel => AllSeries.SelectMany(s => s.Series.Family.Profiles)
            .Where(p => p.Shape is ProfileShape.TaperedFlangeChannel or ProfileShape.ColdFormedChannel or ProfileShape.ColdFormedLippedChannel),
        CompositeArrangement.TimberTee or CompositeArrangement.TimberI or CompositeArrangement.TimberBox =>
            AllSeries.SelectMany(s => s.Series.Family.Profiles).Where(p => p.Shape == ProfileShape.TimberRectangle),
        _ => AllSeries.FirstOrDefault(s => Selected is { } x && s.Series.Family.Profiles.Contains(x.Profile))?.Series.Family.Profiles ?? [],
    };

    /// <summary>Primeiro candidato com que a disposição monta (o U de capa precisa ser mais largo que a mesa, por exemplo).</summary>
    private CatalogProfile? DefaultSecond(CatalogProfile p, CompositeOption o) =>
        SecondCandidates(o).FirstOrDefault(s => Build(p, o, o.Connections[0], Defaults(p, o), s) is not null);

    private void FillSecond(CompositeOption? o, CatalogProfile? keep = null)
    {
        _fillingSecond = true;
        SecondChoices.Clear();
        if (o is not null && Selected is { } sel && o.Second != SecondProfile.None)
        {
            if (o.Second == SecondProfile.Optional)
                SecondChoices.Add(new(Label("picker.second.same", "o mesmo perfil"), null));
            // Na família do perfil (duplas), só os que montam com a 1ª ligação e os dados iniciais: o caixão pede a mesma altura.
            // Nos de outro catálogo (U de capa, mesas de madeira) a lista é longa: todos, e o que não monta diz o motivo.
            var candidates = SecondCandidates(o).Distinct();
            if (o.Second == SecondProfile.Optional)
                candidates = candidates.Where(s => Build(sel.Profile, o, o.Connections[0], Defaults(sel.Profile, o), s) is not null);
            foreach (var s in candidates)
                SecondChoices.Add(new(s.Designation, s));
            keep ??= o.Second == SecondProfile.Required ? DefaultSecond(sel.Profile, o) : null;
        }

        SelectedSecond = SecondChoices.FirstOrDefault(c => c.Value == keep) ?? SecondChoices.FirstOrDefault();
        _fillingSecond = false;
        OnPropertyChanged(nameof(HasSecond));
    }

    /// <summary>Valores já digitados, para não se perderem ao trocar a ligação.</summary>
    private readonly Dictionary<string, ArrangementDataField> _typed = [];

    /// <summary>
    /// Campos dos dados da disposição que valem para a ligação escolhida: presilhas só com presilhas, o cordão só com solda descontínua e a chapa do
    /// caixão só com chapas contínuas, quando a disposição oferece outras ligações.
    /// </summary>
    private void FillData()
    {
        foreach (var f in DataFields)
            f.PropertyChanged -= DataChanged;
        DataFields.Clear();
        if (SelectedArrangement is { Option: var o } && Selected is not null && SelectedConnection is { Value: var c })
        {
            var several = o.Connections.Count > 1;
            foreach (var name in o.Data)
            {
                if (several && name.StartsWith("Batten", StringComparison.Ordinal) && c != CompositeConnection.BattenPlates)
                    continue;
                if (several && name.StartsWith("Weld", StringComparison.Ordinal) && c != CompositeConnection.IntermittentWeld)
                    continue;
                if (several && name is nameof(CompositeData.PlateWidth) or nameof(CompositeData.PlateThickness)
                    && o.Connections.Contains(CompositeConnection.ContinuousPlates) && c != CompositeConnection.ContinuousPlates)
                    continue;
                if (!_typed.TryGetValue(name, out var f))
                    _typed[name] = f = new ArrangementDataField(name, Label("composite.data." + name, name), name == nameof(CompositeData.SwapLegs),
                        DefaultData(Selected.Profile, o.Arrangement, name));
                f.PropertyChanged += DataChanged;
                DataFields.Add(f);
            }
        }

        OnPropertyChanged(nameof(HasData));
        Rebuild();
    }

    private void DataChanged(object? s, System.ComponentModel.PropertyChangedEventArgs e) => Rebuild();

    /// <summary>Textos das chaves de dados (a tela passa o tradutor; sem ele, o nome da chave).</summary>
    /// <remarks>Chega depois do construtor (que já escolheu o perfil): refaz a faixa para os nomes saírem traduzidos.</remarks>
    public Func<string, string?> Translate
    {
        get => _translate;
        init
        {
            _translate = value;
            FillArrangements();
        }
    }

    private Func<string, string?> _translate = _ => null;

    private string Label(string key, string fallback) => Translate(key) ?? fallback;

    private void FillArrangements()
    {
        // Trocando de perfil do mesmo formato, a disposição e a ligação escolhidas ficam.
        var keep = SelectedArrangement?.Option.Arrangement;
        var keepConnection = SelectedConnection?.Value;
        Arrangements.Clear();
        if (Selected is null || IsBrowser)
        {
            OnPropertyChanged(nameof(HasArrangements));
            SelectedArrangement = null;
            return;
        }
        // A que não monta com este perfil (a cruz de um I de mesa larga, o U de capa sem U largo bastante) fica de fora:
        // tile sem desenho confunde. A que pede o segundo perfil é desenhada com o primeiro candidato que monta.
        foreach (var o in CompositeSection.OptionsFor(Selected.Profile.Shape))
        {
            var second = o.Second == SecondProfile.Required ? DefaultSecond(Selected.Profile, o) : null;
            if (o.Second == SecondProfile.Required && second is null)
                continue;
            var outline = o.Arrangement == CompositeArrangement.Single
                ? OutlineOf(Selected.Profile)
                : OutlineOf(Build(Selected.Profile, o, o.Connections[0], Defaults(Selected.Profile, o), second));
            if (outline is not null)
                Arrangements.Add(new ArrangementTile(o, outline));
        }

        OnPropertyChanged(nameof(HasArrangements));
        SelectedArrangement = Arrangements.FirstOrDefault(a => a.Option.Arrangement == keep) ?? Arrangements.FirstOrDefault();
        if (keepConnection is { } kc && Connections.FirstOrDefault(c => c.Value == kc) is { } same)
            SelectedConnection = same;
    }

    /// <summary>Monta a seção com as escolhas do passo 2 e atualiza o desenho e as propriedades.</summary>
    private void Rebuild()
    {
        Composite = null;
        CompositeProperties.Clear();
        CompositeOutline = null;
        CompositeError = "";
        CompositeTitle = "";
        if (Selected is null || SelectedArrangement is null || SelectedConnection is null)
        {
            OnPropertyChanged(nameof(CanAccept));
            return;
        }

        var data = new CompositeData();
        foreach (var f in DataFields)
        {
            var prop = typeof(CompositeData).GetProperty(f.Name)!;
            if (f.IsFlag)
            {
                prop.SetValue(data, f.Flag);
                continue;
            }

            if (!double.TryParse(f.Text.Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v)
                || !double.IsFinite(v) || v < 0)
            {
                CompositeError = f.Label + ": " + Label("composite.error.number", "número maior ou igual a zero");
                OnPropertyChanged(nameof(CanAccept));
                return;
            }

            prop.SetValue(data, v);
        }

        try
        {
            Composite = new CompositeSection(Selected.Profile, SelectedArrangement.Option.Arrangement, SelectedConnection.Value, data, SelectedSecond?.Value);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException)
        {
            CompositeError = e.Message;
        }

        if (Composite is { } c)
        {
            CompositeTitle = c.Name;
            CompositeOutline = c.Arrangement == CompositeArrangement.Single ? OutlineOf(c.Profile) : OutlineOf(c);
            var p = c.Properties;
            var cu = _culture;
            CompositeProperties.Add(new("A", (p.Area * 1e4).ToString("0.00", cu), "cm²"));
            CompositeProperties.Add(new("I_{x}", (p.Ix * 1e8).ToString("0.0", cu), "cm⁴"));
            CompositeProperties.Add(new("I_{y}", (p.Iy * 1e8).ToString("0.0", cu), "cm⁴"));
            CompositeProperties.Add(new("W_{x}", (p.Wx * 1e6).ToString("0.0", cu), "cm³"));
            CompositeProperties.Add(new("W_{y}", (p.Wy * 1e6).ToString("0.0", cu), "cm³"));
            CompositeProperties.Add(new("Z_{x}", (p.Zx * 1e6).ToString("0.0", cu), "cm³"));
            CompositeProperties.Add(new("Z_{y}", (p.Zy * 1e6).ToString("0.0", cu), "cm³"));
            CompositeProperties.Add(new("r_{x}", (p.Rx * 1e2).ToString("0.00", cu), "cm"));
            CompositeProperties.Add(new("r_{y}", (p.Ry * 1e2).ToString("0.00", cu), "cm"));
            CompositeProperties.Add(new("J", (c.Gross.J * 1e8).ToString("0.000", cu), "cm⁴"));
            if (c.Gross.Cw is { } cw)
                CompositeProperties.Add(new("C_{w}", (cw * 1e12).ToString("0", cu), "cm⁶"));
        }

        OnPropertyChanged(nameof(CanAccept));
    }

    private static CompositeSection? Build(CatalogProfile p, CompositeOption o, CompositeConnection c, CompositeData d, CatalogProfile? second = null)
    {
        try
        {
            return new CompositeSection(p, o.Arrangement, c, d, second);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }

    private static CompositeData Defaults(CatalogProfile p, CompositeOption o)
    {
        var data = new CompositeData();
        foreach (var name in o.Data)
        {
            var prop = typeof(CompositeData).GetProperty(name)!;
            var v = DefaultData(p, o.Arrangement, name);
            prop.SetValue(data, prop.PropertyType == typeof(bool) ? v != 0 : v);
        }

        return data;
    }

    /// <summary>Valor inicial de cada dado (mm), para a seção já montar ao escolher a disposição.</summary>
    private static double DefaultData(CatalogProfile p, CompositeArrangement arrangement, string name)
    {
        var (w, h) = (p.Properties.Width * 1e3, p.Properties.Height * 1e3);
        return name switch
        {
            // Cantoneiras abrem para a chapa de ligação; as outras peças ficam encostadas.
            nameof(CompositeData.Separation) or nameof(CompositeData.SeparationY) =>
                p.Shape is ProfileShape.Angle or ProfileShape.ColdFormedAngle or ProfileShape.ColdFormedLippedAngle ? 8 : 0,
            // Chapas laterais fecham o caixão: cobrem a altura toda; as outras chapas têm a largura da mesa.
            nameof(CompositeData.PlateWidth) when arrangement == CompositeArrangement.SidePlates => Math.Round(h),
            nameof(CompositeData.PlateWidth) or nameof(CompositeData.BottomPlateWidth) => Math.Round(Math.Max(w, 50)),
            nameof(CompositeData.PlateThickness) or nameof(CompositeData.BottomPlateThickness) => 8,
            nameof(CompositeData.CutHeight) => Math.Round(h / 2),
            nameof(CompositeData.HaunchDepth) => Math.Round(h / 2), // entre a mesa e a altura do perfil
            nameof(CompositeData.OpeningHeight) => Math.Round(h / 2),
            nameof(CompositeData.FinalDepth) => Math.Round(h * 1.5),
            // Furo com h/2: castelada em hexágono regular (passo √3·h_o, a_0 = h_o/√3); celular com passo 1,25·D.
            nameof(CompositeData.OpeningPitch) => Math.Round(arrangement == CompositeArrangement.Castellated ? Math.Sqrt(3) * h / 2 : 1.25 * h / 2),
            nameof(CompositeData.OpeningTopLength) => Math.Round(h / 2 / Math.Sqrt(3)),
            nameof(CompositeData.SlabWidth) => 1000,
            nameof(CompositeData.SlabThickness) => 100,
            nameof(CompositeData.ModularRatio) => 8,
            nameof(CompositeData.BattenWidth) => Math.Round(Math.Max(w, 50)),
            nameof(CompositeData.BattenHeight) => 150,
            nameof(CompositeData.BattenThickness) => 8,
            nameof(CompositeData.BattenSpacing) => 600,
            nameof(CompositeData.WeldLength) => 50,
            nameof(CompositeData.WeldSpacing) => 300,
            nameof(CompositeData.WeldLeg) => 5,
            _ => 0,
        };
    }

    private static ProfileOutline? OutlineOf(CompositeSection? c)
    {
        try
        {
            return c?.Properties.Contour is { } contour ? ProfileOutline.FromContour(contour) : null;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>Seção do núcleo do perfil escolhido (nula sem escolha).</summary>
    /// <remarks>A composta leva as quatro partes na referência ao catálogo (formato 11).</remarks>
    public Section? Result => IsComposite && Composite is { } c
        ? Reacao.Editor.Catalog.CompositeReferences.ToSection(c)
        : Selected?.Profile.ToCoreSection(Lying ? BendingAxis.Y : BendingAxis.X);

    /// <summary>Perfil deitado (ADR 0032 e 0046): o eixo y da seção vai para o y local. Não vale para a composta.</summary>
    [ObservableProperty]
    private bool _lying;

    /// <summary>
    /// Reabre a janela na composta gravada: perfil-base escolhido e disposição, ligação e dados de volta.
    /// </summary>
    public void OpenComposite(CatalogReference reference)
    {
        if (Reacao.Editor.Catalog.CompositeReferences.Build(reference) is not { } c)
            return;
        if (AllSeries.FirstOrDefault(x => x.Series.Family.Profiles.Contains(c.Profile)) is { } series)
            GoTo(series);
        Selected = Profiles.FirstOrDefault(p => p.Profile == c.Profile);
        if (Selected is null)
            return;
        SelectedArrangement = Arrangements.FirstOrDefault(a => a.Option.Arrangement == c.Arrangement) ?? SelectedArrangement;
        SelectedConnection = Connections.FirstOrDefault(x => x.Value == c.Connection) ?? SelectedConnection;
        if (c.Second is { } second)
            SelectedSecond = SecondChoices.FirstOrDefault(x => x.Value == second) ?? SelectedSecond;
        foreach (var f in DataFields)
        {
            var v = typeof(CompositeData).GetProperty(f.Name)!.GetValue(c.Data);
            if (v is bool b)
                f.Flag = b;
            else if (v is double d)
                f.Text = d.ToString("0.##", System.Globalization.CultureInfo.CurrentCulture);
        }
    }

    [RelayCommand]
    public void SelectFabrication(FabricationTab tab)
    {
        if (!tab.IsEnabled)
            return;
        SelectedFabrication = tab;
    }

    [RelayCommand]
    public void SelectShape(ShapeTile tile) => SelectedShape = tile;

    partial void OnSelectedFabricationChanged(FabricationTab? value)
    {
        foreach (var t in Fabrications)
            t.IsSelected = t == value;
        Shapes.Clear();
        if (value is null)
            return;
        var group = _library.Groups.FirstOrDefault(g => g.Fabrication == value.Fabrication);
        foreach (var s in group?.Shapes ?? [])
        {
            var profiles = s.Series.FirstOrDefault()?.Family.Profiles ?? [];
            Shapes.Add(new ShapeTile(s, OutlineOf(profiles.Count == 0 ? null : profiles[profiles.Count / 2])));
        }
        if (!_syncing)
            SelectedShape = Shapes.FirstOrDefault();
    }

    partial void OnSelectedShapeChanged(ShapeTile? value)
    {
        foreach (var t in Shapes)
            t.IsSelected = t == value;
        Series.Clear();
        foreach (var s in AllSeries.Where(x => value is not null && x.Series.Family.Shape == value.Shape.Shape
                                                && FabricationOf(x) == SelectedFabrication?.Fabrication))
            Series.Add(s);
        if (!_syncing)
            SelectedSeries = Series.FirstOrDefault();
    }

    partial void OnSelectedSeriesChanged(SeriesItem? value) => Fill();

    partial void OnSearchChanged(string value)
    {
        OnPropertyChanged(nameof(IsSearching));
        Fill();
    }

    partial void OnSelectedChanged(ProfileItem? value)
    {
        // Outro perfil: as disposições se refazem para o formato dele.
        FillArrangements();
        OnPropertyChanged(nameof(CanAccept));
        Properties.Clear();
        Outline = null;
        SelectedTitle = value?.Designation ?? "";
        SelectedPath = value is null ? "" : AllSeries.FirstOrDefault(s => s.Series.Family.Profiles.Contains(value.Profile))?.Path ?? "";
        if (value is null)
            return;
        var p = value.Profile.Properties;
        var c = _culture;
        Properties.Add(new("A", (p.Area * 1e4).ToString("0.00", c), "cm²"));
        Properties.Add(new("m", value.Profile.MassPerMeter.ToString("0.00", c), "kg/m"));
        Properties.Add(new("I_{x}", (p.Ix * 1e8).ToString("0.0", c), "cm⁴"));
        Properties.Add(new("I_{y}", (p.Iy * 1e8).ToString("0.0", c), "cm⁴"));
        Properties.Add(new("W_{x}", (p.Wx * 1e6).ToString("0.0", c), "cm³"));
        Properties.Add(new("W_{y}", (p.Wy * 1e6).ToString("0.0", c), "cm³"));
        Properties.Add(new("J", (p.J * 1e8).ToString("0.000", c), "cm⁴"));
        Outline = OutlineOf(value.Profile);
    }

    /// <summary>Leva as abas, o formato e a série até a série dada (abrir a janela com o perfil atual).</summary>
    public void GoTo(SeriesItem series)
    {
        _syncing = true;
        try
        {
            SelectedFabrication = Fabrications.FirstOrDefault(t => t.Fabrication == FabricationOf(series));
            SelectedShape = Shapes.FirstOrDefault(s => s.Shape.Shape == series.Series.Family.Shape);
        }
        finally
        {
            _syncing = false;
        }

        SelectedSeries = series;
    }

    private Fabrication FabricationOf(SeriesItem s) =>
        _library.Groups.First(g => g.Shapes.Any(x => x.Series.Contains(s.Series))).Fabrication;

    private void Fill()
    {
        var keep = Selected?.Designation;
        Profiles.Clear();
        var q = CommandSearchViewModel.Fold(Search.Trim().Replace(',', '.'));
        IEnumerable<CatalogProfile> source = q.Length > 0
            ? AllSeries.SelectMany(s => s.Series.Family.Profiles).Where(p => Matches(p, q)).DistinctBy(p => p.Designation).Take(300)
            : SelectedSeries?.Series.Family.Profiles ?? [];
        foreach (var p in source)
        {
            var props = p.Properties;
            Profiles.Add(new ProfileItem(p, p.Designation,
                string.Format(_culture, "A = {0:0.0} cm² · Ix = {1:0} cm⁴ · {2:0.0} kg/m", props.Area * 1e4, props.Ix * 1e8, p.MassPerMeter)));
        }

        Selected = Profiles.FirstOrDefault(p => p.Designation == keep);
    }

    private static ProfileOutline? OutlineOf(CatalogProfile? p)
    {
        if (p is null)
            return null;
        try
        {
            return ProfileOutline.FromCatalog(p);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or KeyNotFoundException)
        {
            return null;
        }
    }

    private static bool Matches(CatalogProfile p, string q)
    {
        var d = CommandSearchViewModel.Fold(p.Designation.Replace(',', '.'));
        if (d.Contains(q, StringComparison.Ordinal))
            return true;
        // "w360" acha "W 360 x ...", e "W 310x38,70" ou "W12X26" (designação em polegadas) acham o W 310 x 38,7: compara
        // pela chave do catálogo (sem espaços, vírgula ou ponto, sem zeros à direita).
        var k = ProfileCatalog.Key(q);
        var (designation, alias) = p.SearchKeys;
        return designation.Contains(k, StringComparison.Ordinal) || (alias?.Contains(k, StringComparison.Ordinal) ?? false);
    }
}
