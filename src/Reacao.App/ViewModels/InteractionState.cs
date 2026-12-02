using CommunityToolkit.Mvvm.ComponentModel;
using Reacao.Editor.Editing;
using Reacao.Editor.Scene;

namespace Reacao.App.ViewModels;

/// <summary>Ferramenta ativa nas vistas.</summary>
public enum ToolMode
{
    /// <summary>Clique e retângulo selecionam.</summary>
    Select,

    /// <summary>Cada clique (ou coordenada digitada) cria um nó.</summary>
    Node,
}

/// <summary>
/// Estado de interação comum a todas as vistas (só de tela, fora do modelo): seleção, filtro, ferramenta, atração,
/// ortogonal e o último ponto usado, que serve de base ao ortogonal e às coordenadas relativas.
/// </summary>
public sealed partial class InteractionState : ObservableObject
{
    [ObservableProperty]
    private SelectionSet _selection = SelectionSet.Empty;

    [ObservableProperty]
    private ElementKinds _filter = ElementKinds.All;

    [ObservableProperty]
    private ToolMode _tool = ToolMode.Select;

    [ObservableProperty]
    private bool _snap = true;

    [ObservableProperty]
    private bool _ortho;

    [ObservableProperty]
    private bool _grid = true;

    [ObservableProperty]
    private Vec3? _lastPoint;

    /// <summary>Quem recebe os pontos das ferramentas (a janela principal cria o nó com desfazer).</summary>
    public Func<Vec3, bool>? PlacePoint { get; set; }

    public SnapOptions SnapOptions => new() { Snap = Snap, Ortho = Ortho, Grid = Grid };

    public bool FilterNodes
    {
        get => Filter.HasFlag(ElementKinds.Nodes);
        set => SetFilter(ElementKinds.Nodes, value);
    }

    public bool FilterMembers
    {
        get => Filter.HasFlag(ElementKinds.Members);
        set => SetFilter(ElementKinds.Members, value);
    }

    partial void OnFilterChanged(ElementKinds value)
    {
        OnPropertyChanged(nameof(FilterNodes));
        OnPropertyChanged(nameof(FilterMembers));
    }

    partial void OnToolChanged(ToolMode value)
    {
        if (value == ToolMode.Select)
            LastPoint = null;
    }

    private void SetFilter(ElementKinds kind, bool on) => Filter = on ? Filter | kind : Filter & ~kind;

    /// <summary>Aplica uma seleção nova vinda de um clique ou retângulo, conforme as teclas.</summary>
    public void Apply(SelectionSet picked, SelectionModifier modifier)
    {
        picked = picked.Filter(Filter);
        Selection = modifier switch
        {
            SelectionModifier.Add => Selection.Union(picked),
            SelectionModifier.Toggle => Selection.Toggle(picked),
            _ => picked,
        };
    }
}

/// <summary>Teclas junto do clique: nenhuma substitui; Shift acrescenta; Ctrl alterna.</summary>
public enum SelectionModifier
{
    Replace,
    Add,
    Toggle,
}
