using System.Collections.ObjectModel;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dock.Model.Mvvm.Controls;
using Reacao.App.Localization;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;

namespace Reacao.App.ViewModels.Panes;

/// <summary>Cor da paleta para um botão (pincel imutável: nada de objeto do Avalonia preso à thread da tela).</summary>
public sealed record LayerSwatch(string Hex, IBrush Brush)
{
    public static LayerSwatch Of(string hex) => new(hex, new ImmutableSolidColorBrush(LayerEdits.Argb(hex)));
}

/// <summary>Uma camada na lista: nome editável, cor, visível e quantos objetos tem.</summary>
public sealed partial class LayerRow : ObservableObject
{
    private readonly LayersViewModel _owner;
    private bool _loading;

    public LayerRow(LayersViewModel owner, string name, string color, bool visible, string count)
    {
        _owner = owner;
        _loading = true;
        Original = name;
        _name = name;
        _color = color;
        _visible = visible;
        Count = count;
        _loading = false;
    }

    /// <summary>Nome gravado no modelo (o <see cref="Name"/> é o da caixa, até confirmar).</summary>
    public string Original { get; }

    [ObservableProperty]
    private string _name;

    [ObservableProperty]
    private string _color;

    [ObservableProperty]
    private bool _visible;

    public string Count { get; }

    public IBrush Swatch => new ImmutableSolidColorBrush(LayerEdits.Argb(Color));

    partial void OnColorChanged(string value)
    {
        OnPropertyChanged(nameof(Swatch));
        if (!_loading)
            _owner.SetColor(this, value);
    }

    partial void OnVisibleChanged(bool value)
    {
        if (!_loading)
            _owner.SetVisible(this, value);
    }

    /// <summary>Confirma o nome digitado (Enter ou ao sair da caixa).</summary>
    [RelayCommand]
    private void CommitName() => _owner.Rename(this);

    [RelayCommand]
    private void Pick(LayerSwatch swatch) => Color = swatch.Hex;

    [RelayCommand]
    private void SelectObjects() => _owner.SelectObjects(this);

    [RelayCommand]
    private void AssignSelection() => _owner.AssignSelection(this);

    [RelayCommand]
    private void Delete() => _owner.Delete(this);
}

/// <summary>
/// Gerenciador de camadas (ADR 0026): criar, renomear, colorir, mostrar ou esconder, apagar, pôr a seleção numa camada
/// e selecionar os objetos de uma camada. Cada ação é uma edição do documento, com desfazer.
/// </summary>
public sealed partial class LayersViewModel : Document
{
    private readonly Func<EditCommand, bool> _execute;
    private readonly Func<SelectionSet> _selection;
    private readonly Action<SelectionSet> _select;
    private ModelDocument _document = ModelDocument.Empty();

    public LayersViewModel(Localizer l, Func<EditCommand, bool> execute, Func<SelectionSet> selection, Action<SelectionSet> select)
    {
        L = l;
        _execute = execute;
        _selection = selection;
        _select = select;
        Id = "Layers";
        CanClose = true;
        CanFloat = true;
        Title = l["layers.title"];
        L.OnLanguageChange(this, () =>
        {
            Title = L["layers.title"];
            Refresh(_document);
        });
    }

    public Localizer L { get; }

    public ObservableCollection<LayerRow> Rows { get; } = [];

    public IReadOnlyList<LayerSwatch> Palette { get; } = LayerEdits.Palette.Select(LayerSwatch.Of).ToList();

    /// <summary>Nome da camada nova (vazio usa "Camada N").</summary>
    [ObservableProperty]
    private string _newName = "";

    [ObservableProperty]
    private string _error = "";

    [ObservableProperty]
    private string _message = "";

    public bool HasNoLayers => Rows.Count == 0;

    public string SelectionText => _selection() is { IsEmpty: false } s
        ? L.Format("layers.selection", s.Nodes.Count, s.Members.Count)
        : L["layers.selection.none"];

    public void Refresh(ModelDocument d)
    {
        _document = d;
        Rows.Clear();
        foreach (var layer in d.Layers)
        {
            Rows.Add(new LayerRow(this, layer.Name, layer.Color, layer.Visible, CountText(d, layer.Name)));
        }

        OnPropertyChanged(nameof(HasNoLayers));
        OnPropertyChanged(nameof(SelectionText));
    }

    /// <summary>"8 barras · 2 nós · 1 apoio": só o que a camada tem; vazia diz "vazia".</summary>
    private string CountText(ModelDocument d, string name)
    {
        var (n, m, sh, s) = LayerEdits.Count(d, name);
        var parts = new List<string>();
        void Add(int count, string key)
        {
            if (count > 0)
                parts.Add(L.Format(count == 1 ? key + ".one" : key, count));
        }

        Add(m, "layers.count.members");
        Add(n, "layers.count.nodes");
        Add(s, "layers.count.supports");
        Add(sh, "layers.count.shells");
        return parts.Count == 0 ? L["layers.count.empty"] : string.Join(" · ", parts);
    }

    /// <summary>A seleção mudou na vista: atualiza o texto.</summary>
    public void SelectionChanged() => OnPropertyChanged(nameof(SelectionText));

    [RelayCommand]
    private void Add() => AddLayer(NewName);

    /// <summary>Cria a camada; com objetos selecionados, eles já vão para ela.</summary>
    public bool AddLayer(string? name)
    {
        var n = string.IsNullOrWhiteSpace(name) ? LayerEdits.NextName(_document, L["layers.defaultName"]) : name.Trim();
        if (LayerEdits.NameProblem(_document, n) is { } p)
        {
            Error = L.Format(p, n);
            return false;
        }

        Error = "";
        _execute(LayerEdits.Add(n));
        var sel = _selection();
        if (!sel.IsEmpty)
            _execute(LayerEdits.Assign(sel, n));
        NewName = "";
        Message = sel.IsEmpty ? L.Format("layers.created", n) : L.Format("layers.createdWith", n, sel.Count);
        return true;
    }

    [RelayCommand]
    private void ShowAll() => _execute(LayerEdits.ShowAll());

    [RelayCommand]
    private void ClearSelectionLayer()
    {
        var sel = _selection();
        if (sel.IsEmpty)
            return;
        _execute(LayerEdits.Assign(sel, null));
        Message = L.Format("layers.cleared", sel.Count);
    }

    internal void Rename(LayerRow row)
    {
        var name = row.Name.Trim();
        if (name == row.Original)
            return;
        if (LayerEdits.NameProblem(_document, name, row.Original) is { } p)
        {
            Error = L.Format(p, name);
            row.Name = row.Original;
            return;
        }

        Error = "";
        _execute(LayerEdits.Rename(row.Original, name));
    }

    internal void SetColor(LayerRow row, string hex)
    {
        if (LayerEdits.IsColor(hex))
            _execute(LayerEdits.SetColor(row.Original, hex));
    }

    internal void SetVisible(LayerRow row, bool visible) => _execute(LayerEdits.SetVisible(row.Original, visible));

    internal void SelectObjects(LayerRow row)
    {
        var objects = LayerEdits.Objects(_document, row.Original);
        _select(objects);
        Message = L.Format("layers.selected", objects.Count, row.Original);
    }

    internal void AssignSelection(LayerRow row)
    {
        var sel = _selection();
        if (sel.IsEmpty)
        {
            Message = L["layers.selection.none"];
            return;
        }

        _execute(LayerEdits.Assign(sel, row.Original));
        Message = L.Format("layers.assigned", sel.Count, row.Original);
    }

    internal void Delete(LayerRow row)
    {
        _execute(LayerEdits.Delete(row.Original));
        Message = L.Format("layers.deleted", row.Original);
    }
}
