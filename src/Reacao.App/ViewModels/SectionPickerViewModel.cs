using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Reacao.Catalogs;
using Reacao.Catalogs.Profiles;
using Reacao.Core.Model;

namespace Reacao.App.ViewModels;

/// <summary>Série da biblioteca, com o caminho para mostrar na lista (fabricação › formato › série).</summary>
public sealed record SeriesItem(string Path, LibrarySeries Series)
{
    public override string ToString() => Path;
}

/// <summary>Perfil da lista, com as propriedades principais para comparar.</summary>
public sealed record ProfileItem(CatalogProfile Profile, string Designation, string Detail);

/// <summary>
/// Escolha de seção no catálogo completo (ProfileLibrary, ADR 0014): séries por fabricação e formato, e busca pela
/// designação em todas as séries. Devolve a seção do núcleo com o perfil em pé (eixo de maior inércia no y local).
/// </summary>
public sealed partial class SectionPickerViewModel : ObservableObject
{
    private readonly ProfileLibrary _library;
    private readonly System.Globalization.CultureInfo _culture;

    public SectionPickerViewModel(System.Globalization.CultureInfo culture, string? current = null, ProfileLibrary? library = null)
    {
        _library = library ?? Reacao.Editor.Catalog.UserProfileRegistry.Shared.Library;
        _culture = culture;
        foreach (var g in _library.Groups)
        foreach (var s in g.Shapes)
        foreach (var series in s.Series)
            AllSeries.Add(new SeriesItem($"{g.Label} › {s.Label} › {series.Label}", series));

        var start = current is null ? null : AllSeries.FirstOrDefault(s => s.Series.Family.Profiles.Any(p => p.Designation == current));
        SelectedSeries = start ?? AllSeries.FirstOrDefault();
        if (current is not null)
            Selected = Profiles.FirstOrDefault(p => p.Designation == current);
    }

    public ObservableCollection<SeriesItem> AllSeries { get; } = [];

    public ObservableCollection<ProfileItem> Profiles { get; } = [];

    [ObservableProperty]
    private SeriesItem? _selectedSeries;

    [ObservableProperty]
    private string _search = "";

    [ObservableProperty]
    private ProfileItem? _selected;

    /// <summary>Seção do núcleo do perfil escolhido (nula sem escolha).</summary>
    public Section? Result => Selected?.Profile.ToCoreSection();

    partial void OnSelectedSeriesChanged(SeriesItem? value) => Fill();

    partial void OnSearchChanged(string value) => Fill();

    private void Fill()
    {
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
