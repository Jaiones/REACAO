using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dock.Model.Mvvm.Controls;
using Reacao.App.Localization;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;

namespace Reacao.App.ViewModels.Panes;

/// <summary>Caso na lista do gerenciador: cor, nome, natureza e quantas cargas tem.</summary>
public sealed record LoadCaseItem(int Key, string Name, string Nature, int Loads, string Swatch, LoadNature NatureValue);

/// <summary>Botão de natureza da ação, com a explicação curta do que ela é.</summary>
public sealed partial class NatureTile(LoadNature nature, string label, string help, string icon) : ObservableObject
{
    public LoadNature Nature { get; } = nature;

    public string Label { get; } = label;

    public string Help { get; } = help;

    public string Icon { get; } = icon;

    [ObservableProperty]
    private bool _isSelected;
}

/// <summary>
/// Gerenciador de casos de carga (item 20 da avaliação): lista com a cor de cada caso, botões para criar um caso já
/// com a natureza (permanente, uso, vento, temperatura, excepcional), a natureza escolhida por botões com a explicação
/// do que ela é, e as classes de γ e ψ, o peso próprio e o nome. A edição usa as mesmas linhas da tabela de casos.
/// </summary>
public sealed partial class LoadCasesViewModel : Document
{
    private readonly Func<EditCommand, bool> _execute;
    private readonly TablesViewModel _rows;
    private ModelDocument _document = ModelDocument.Empty();

    public LoadCasesViewModel(Localizer l, Func<EditCommand, bool> execute)
    {
        L = l;
        _execute = execute;
        _rows = new TablesViewModel(l, execute);
        Id = "LoadCases";
        CanClose = true;
        CanFloat = true;
        Title = l["cases.title"];
        BuildTiles();
        L.OnLanguageChange(this, () =>
        {
            Title = L["cases.title"];
            BuildTiles();
            Refresh(_document);
        });
    }

    public Localizer L { get; }

    /// <summary>Torna ativo o caso recém-criado (para lançar as cargas dele).</summary>
    public Action<int>? Activate { get; set; }

    public ObservableCollection<LoadCaseItem> Cases { get; } = [];

    public ObservableCollection<NatureTile> Natures { get; } = [];

    /// <summary>Botões "novo caso" por natureza.</summary>
    public ObservableCollection<NatureTile> NewCase { get; } = [];

    [ObservableProperty]
    private LoadCaseItem? _selected;

    /// <summary>Linha editável do caso escolhido (nome, natureza, γ, ψ, peso próprio).</summary>
    [ObservableProperty]
    private CaseRow? _editor;

    [ObservableProperty]
    private string _natureHelp = "";

    public bool HasSelection => Editor is not null;

    partial void OnSelectedChanged(LoadCaseItem? value)
    {
        Editor = value is null ? null : _rows.Cases.FirstOrDefault(c => c.Key == value.Key);
        OnPropertyChanged(nameof(HasSelection));
        SyncTiles();
    }

    /// <summary>Atualiza a lista pelo documento, mantendo o caso escolhido.</summary>
    public void Refresh(ModelDocument d, int? select = null)
    {
        _document = d;
        _rows.Refresh(d, null);
        var keep = select ?? Selected?.Key;
        Cases.Clear();
        for (var i = 0; i < d.LoadCases.Count; i++)
        {
            var c = d.LoadCases[i];
            Cases.Add(new LoadCaseItem(c.Key, c.Name, L["nature." + c.Nature], c.Loads.Count, CasePalette.Hex(c, i), c.Nature));
        }

        Selected = Cases.FirstOrDefault(c => c.Key == keep) ?? Cases.FirstOrDefault();
        OnSelectedChanged(Selected);
    }

    /// <summary>Cria um caso com a natureza do botão e um nome livre (G1, Q1, V1...).</summary>
    [RelayCommand]
    public void Add(NatureTile tile)
    {
        var prefix = tile.Nature switch
        {
            LoadNature.Permanent => "G",
            LoadNature.Variable => "Q",
            LoadNature.Wind => "V",
            LoadNature.Temperature => "T",
            LoadNature.Exceptional => "E",
            LoadNature.Seismic => "S",
            _ => "C",
        };
        var n = 1;
        while (_document.LoadCases.Any(c => c.Name == prefix + n || c.Name.StartsWith(prefix + n + " ", StringComparison.Ordinal)))
            n++;
        var name = $"{prefix}{n} — {L["cases.default." + tile.Nature]}";
        var key = _document.NextLoadCaseKey;
        if (_execute(PropertyEdits.AddLoadCase(name, tile.Nature)))
            Activate?.Invoke(key);
    }

    [RelayCommand]
    public void SetNature(NatureTile tile)
    {
        if (Editor is { } e)
            e.Nature = e.Natures.FirstOrDefault(n => n.Value == tile.Nature);
    }

    /// <summary>Novo caso igual ao escolhido (com as cargas), logo depois dele, já ativo.</summary>
    [RelayCommand]
    public void Duplicate()
    {
        if (Selected is not { } s)
            return;
        var key = _document.NextLoadCaseKey;
        if (_execute(LoadEdits.Duplicate(s.Key, L.Format("cases.duplicate.name", s.Name))))
        {
            Refresh(_document, key);
            Activate?.Invoke(key);
        }
    }

    [RelayCommand]
    public void Delete()
    {
        if (Selected is { } s)
            _execute(PropertyEdits.DeleteLoadCase(s.Key));
    }

    private void SyncTiles()
    {
        var nature = Selected?.NatureValue;
        foreach (var t in Natures)
            t.IsSelected = t.Nature == nature;
        NatureHelp = nature is { } v ? L["cases.help." + v] : "";
    }

    private void BuildTiles()
    {
        (LoadNature N, string Icon)[] natures =
        [
            (LoadNature.Permanent, "loadCase"), (LoadNature.Variable, "loadMember"), (LoadNature.Wind, "wind"),
            (LoadNature.Temperature, "temperature"), (LoadNature.Exceptional, "warning"), (LoadNature.Seismic, "seismic"),
        ];
        Natures.Clear();
        NewCase.Clear();
        foreach (var (n, icon) in natures)
        {
            Natures.Add(new NatureTile(n, L["nature." + n], L["cases.help." + n], icon));
            NewCase.Add(new NatureTile(n, L["cases.new." + n], L["cases.help." + n], icon));
        }
    }
}
