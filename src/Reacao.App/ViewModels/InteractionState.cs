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

    /// <summary>Dois pontos por barra; encadeada por padrão.</summary>
    Member,

    /// <summary>Clique em nós: põe o apoio escolhido.</summary>
    Support,

    /// <summary>Clique em nós: carga nodal no caso ativo.</summary>
    NodalLoad,

    /// <summary>Clique em barras: carga distribuída uniforme no caso ativo.</summary>
    MemberLoad,

    /// <summary>Ponto base e destino: move a seleção.</summary>
    Move,

    /// <summary>Ponto base e destino: copia a seleção.</summary>
    Copy,

    /// <summary>Dois pontos do eixo no plano da vista: espelha a seleção (mantém o original).</summary>
    Mirror,

    /// <summary>Ponto base e destino: n cópias repetindo o vetor.</summary>
    Array,

    /// <summary>Dois pontos: distância e componentes.</summary>
    Measure,

    /// <summary>Cantos do contorno da placa; fecha no primeiro ponto (ou em Fechar) e gera a malha.</summary>
    Plate,

    /// <summary>Máscara DWG: dois pontos sobre o desenho para escalar pela medida real (ADR 0038, revisão de 06/12).</summary>
    UnderlayMeasure,

    /// <summary>Máscara DWG: um ponto do desenho e o ponto do modelo onde ele deve ficar.</summary>
    UnderlayMove,

    /// <summary>Nova vista de corte: dois pontos da linha do corte, plano vertical (ADR 0038).</summary>
    ViewSection,

    /// <summary>Nova vista 2D de um plano por três pontos: pórtico, fachada, água do telhado (ADR 0038).</summary>
    ViewPlane,

    /// <summary>Clique ou janela em nós: pressão nas cascas cujos nós estão todos escolhidos.</summary>
    ShellLoad,

    /// <summary>Cantos do contorno do pano de carga; fecha no primeiro ponto (ou em Fechar) e cria o pano.</summary>
    LoadPanel,

    /// <summary>Dois pontos da linha de base em planta: parede vertical com a altura da ferramenta (7.1d); segue encadeada.</summary>
    Wall,

    /// <summary>Dois pontos em planta sobre uma laje: carga em linha (parede sobre laje sem viga) no caso ativo; segue encadeada.</summary>
    SlabLine,

    /// <summary>Cantos da abertura; fecha no primeiro ponto (ou Enter) e vaza a laje que a contém.</summary>
    Opening,

    /// <summary>Escada: dois pontos na reta (saída e chegada), três em L ou U (saída, fim do patamar e chegada).</summary>
    Stair,
}

/// <summary>
/// Estado de interação comum a todas as vistas (só de tela, fora do modelo): seleção, filtro, ferramenta, atração,
/// ortogonal e o último ponto usado, que serve de base ao ortogonal e às coordenadas relativas.
/// </summary>
public sealed partial class InteractionState : ObservableObject
{
    [ObservableProperty]
    private SelectionSet _selection = SelectionSet.Empty;

    /// <summary>
    /// Elementos da mensagem escolhida no painel Mensagens, marcados por cima do desenho (laranja no aviso, vermelho no
    /// erro); some quando a seleção muda.
    /// </summary>
    [ObservableProperty]
    private FlaggedElements? _flagged;

    partial void OnSelectionChanged(SelectionSet value) => Flagged = null;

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

    /// <summary>Último ponto do cursor numa vista com ferramenta de ponto: dá a direção do comprimento digitado.</summary>
    public Vec3? CursorPoint { get; set; }

    /// <summary>Entrada dinâmica junto do cursor (a janela principal liga; as vistas mostram).</summary>
    public DynamicInputViewModel? DynamicInput { get; set; }

    /// <summary>Texto digitado na caixa de coordenadas, mostrado na cota dinâmica junto do cursor.</summary>
    [ObservableProperty]
    private string _typed = "";

    /// <summary>Quem recebe os pontos das ferramentas, com o plano da vista onde foram dados.</summary>
    public Func<Vec3, WorkPlane, bool>? PlacePoint { get; set; }

    /// <summary>Lances que a ferramenta Escada lançaria com o cursor no ponto (prévia da vista; o executor liga).</summary>
    public Func<Vec3, IReadOnlyList<Reacao.Core.Model.StairRun>>? StairPreview { get; set; }

    /// <summary>Botão direito sem arrastar, como o Enter: conclui o contorno ou a etapa da ferramenta (o executor liga).</summary>
    public Action? Confirm { get; set; }

    /// <summary>Duplo clique numa barra no desenho (a janela principal abre a folha da barra quando há resultado).</summary>
    public Action<int>? OpenMember { get; set; }

    /// <summary>Duplo clique numa laje no desenho (a janela principal abre a folha da laje quando há resultado).</summary>
    public Action<int>? OpenPlate { get; set; }

    /// <summary>Quem recebe os elementos clicados com uma ferramenta de clique (apoio e cargas).</summary>
    public Action<SelectionSet>? PickElements { get; set; }

    /// <summary>Instrução da ferramenta ativa, mostrada sobre as vistas.</summary>
    [ObservableProperty]
    private string _prompt = "";

    /// <summary>A ferramenta ativa pede pontos (com snap); as outras pedem elementos.</summary>
    public bool IsPointTool => ToolRunner.IsPointTool(Tool);

    /// <summary>Última medida da ferramenta Medir, desenhada como cota até trocar de ferramenta.</summary>
    [ObservableProperty]
    private (Vec3 A, Vec3 B)? _measured;

    /// <summary>Cantos já clicados do contorno da placa (prévia na vista).</summary>
    [ObservableProperty]
    private IReadOnlyList<Vec3> _outline = [];

    /// <summary>Elementos que a ferramenta ativa aceita no clique.</summary>
    public ElementKinds ActiveKinds => Tool switch
    {
        ToolMode.Support or ToolMode.NodalLoad or ToolMode.ShellLoad => ElementKinds.Nodes,
        ToolMode.MemberLoad => ElementKinds.Members,
        _ => Filter,
    };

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

    public bool FilterSupports
    {
        get => Filter.HasFlag(ElementKinds.Supports);
        set => SetFilter(ElementKinds.Supports, value);
    }

    partial void OnFilterChanged(ElementKinds value)
    {
        OnPropertyChanged(nameof(FilterNodes));
        OnPropertyChanged(nameof(FilterMembers));
        OnPropertyChanged(nameof(FilterSupports));
    }

    partial void OnToolChanged(ToolMode value)
    {
        if (value == ToolMode.Select)
        {
            LastPoint = null;
            Prompt = ""; // o aviso da ferramenta anterior não fica na tela
        }
        if (value is not (ToolMode.Plate or ToolMode.LoadPanel or ToolMode.Opening))
            Outline = [];
        if (value != ToolMode.Measure)
            Measured = null;
        OnPropertyChanged(nameof(IsPointTool));
        OnPropertyChanged(nameof(ActiveKinds));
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

/// <summary>Nós (pontos) e barras (segmentos) de uma mensagem, com a gravidade dela.</summary>
public sealed record FlaggedElements(IReadOnlyList<Vec3> Points, IReadOnlyList<(Vec3 A, Vec3 B)> Segments, bool IsError);
