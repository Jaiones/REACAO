using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Reacao.App.ViewModels.Panes;
using Reacao.Catalogs;
using Reacao.Catalogs.Profiles;
using Reacao.Core.Model;
using Reacao.Editor.Scene;

namespace Reacao.App.ViewModels;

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

    /// <summary>Seção do núcleo do perfil escolhido (nula sem escolha).</summary>
    public Section? Result => Selected?.Profile.ToCoreSection();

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
        // "w360" acha "W 360 x ...": compara sem espaços.
        return d.Replace(" ", "").Contains(q.Replace(" ", ""), StringComparison.Ordinal)
               || (p.Alias is { } a && CommandSearchViewModel.Fold(a).Contains(q, StringComparison.Ordinal));
    }
}
