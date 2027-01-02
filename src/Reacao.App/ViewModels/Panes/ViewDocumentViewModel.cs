using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Dock.Model.Mvvm.Controls;
using Reacao.App.Localization;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Scene;
using CutLine = Reacao.Core.Model.CutLine;
using ModelView = Reacao.Core.Model.ModelView;
using ModelViewKind = Reacao.Core.Model.ModelViewKind;
using ViewCamera = Reacao.Core.Model.ViewCamera;
using ViewElements = Reacao.Core.Model.ViewElements;

namespace Reacao.App.ViewModels.Panes;

/// <summary>Tipo de vista.</summary>
public enum ViewKind
{
    ThreeD,
    Plan,
    Elevation,
    Section,
}

/// <summary>
/// O que as vistas mostram, comum a todas e ligado aos botões da barra de status (estado só de tela).
/// </summary>
public sealed partial class ViewDisplaySettings : ObservableObject
{
    [ObservableProperty]
    private bool _showGrid = true;

    [ObservableProperty]
    private bool _showProfiles = true;

    [ObservableProperty]
    private bool _showSupports = true;

    [ObservableProperty]
    private bool _showNodeNumbers;

    /// <summary>Planta de um nível com os nomes, as seções e as cargas das peças, sem os símbolos dos nós (como no Eberick).</summary>
    [ObservableProperty]
    private bool _showPieceNames = true;

    [ObservableProperty]
    private bool _showJoints = true;

    [ObservableProperty]
    private bool _showLoads;

    /// <summary>Barras com a cor da camada (ADR 0026).</summary>
    [ObservableProperty]
    private bool _showLayerColors = true;

    /// <summary>Cor das barras pelo aproveitamento das verificações (4.1b); nula usa as cores normais.</summary>
    [ObservableProperty]
    private IReadOnlyDictionary<int, uint>? _memberColorOverride;

    /// <summary>Cor de cada laje (id da placa) pela verificação das lajes do concreto; nula usa as cores normais.</summary>
    [ObservableProperty]
    private IReadOnlyDictionary<int, uint>? _plateColorOverride;

    /// <summary>Cor de cada pano de carga (conferência das cargas); nula usa a cor do caso.</summary>
    [ObservableProperty]
    private IReadOnlyDictionary<int, uint>? _panelColorOverride;

    /// <summary>Texto da carga em cada laje ou pano na conferência das cargas; não nulo, o modelo está pintado por carga.</summary>
    [ObservableProperty]
    private IReadOnlyDictionary<(bool Panel, int Id), string>? _loadLabels;

    /// <summary>Texto de cada barra ao passar o mouse (aproveitamento e verificação que governa); nulo sem verificação.</summary>
    [ObservableProperty]
    private IReadOnlyDictionary<int, string>? _memberHoverNotes;

    /// <summary>Cor de cada nó com ligação pelo aproveitamento da verificação (aba Ligações); nula sem marcas.</summary>
    [ObservableProperty]
    private IReadOnlyDictionary<int, uint>? _nodeColorOverride;

    /// <summary>Barras pintadas pela tensão normal elástica: o maior |σ| da escala (kN/m²); nulo sem a vista das tensões.</summary>
    [ObservableProperty]
    private double? _stressLegend;

    /// <summary>Máscaras DWG ligadas (barra de status) e os segmentos delas no modelo.</summary>
    [ObservableProperty]
    private bool _showUnderlay = true;

    [ObservableProperty]
    private UnderlayGeometry _underlay = UnderlayGeometry.Empty;

    /// <summary>Mostra por cima das lajes a malha de elementos finitos que o cálculo vai gerar (ADR 0036).</summary>
    [ObservableProperty]
    private bool _showPlateMesh;

    /// <summary>Unidades de exibição (item 9): só a tela muda; o núcleo continua em kN e m.</summary>
    [ObservableProperty]
    private Reacao.Editor.Scene.DisplayUnits _units = Reacao.Editor.Scene.DisplayUnits.Default;

    /// <summary>Cor do caso ativo (ARGB), para as setas das cargas; nula usa a cor de carga do tema.</summary>
    [ObservableProperty]
    private uint? _activeCaseColor;

    /// <summary>Caso de carga cujas cargas aparecem nas vistas (chave do documento).</summary>
    [ObservableProperty]
    private int? _activeCaseKey;

    /// <summary>Tipos ocultos pelo olho do painel Projeto: "nodes", "members", "supports", "plates", "shells", "panels", "solids".</summary>
    [ObservableProperty]
    private IReadOnlySet<string> _hiddenKinds = new HashSet<string>();
}

/// <summary>Plano escolhido numa planta, elevação ou corte (nulo = tudo).</summary>
public sealed record PlaneChoice(string Label, double? Value);

/// <summary>
/// Vista do modelo, como documento do Dock: câmera, plano de trabalho e o quadro a desenhar (roteiro v0.2, item 3).
/// Tudo aqui é estado de tela e fica fora do modelo. O desenho em si é do <c>ModelViewport</c>.
/// </summary>
public sealed partial class ViewDocumentViewModel : Document
{
    private readonly Localizer _l;
    private SceneModel _scene = SceneModel.Empty;
    private ModelDocument _document = ModelDocument.Empty();
    private bool _needsFit = true;

    public ViewDocumentViewModel(Localizer l, ViewKind kind, ViewDisplaySettings? display = null, int number = 1,
        InteractionState? interaction = null, ResultsDisplay? results = null)
    {
        Results = results;
        if (results is not null)
            results.PropertyChanged += OnResultsChanged;
        _l = l;
        Kind = kind;
        Number = number;
        Display = display ?? new ViewDisplaySettings();
        Display.PropertyChanged += OnDisplayChanged;
        Interaction = interaction ?? new InteractionState();
        Interaction.PropertyChanged += OnInteractionChanged;
        Id = $"View.{kind}.{number}";
        CanClose = number > 1 || kind != ViewKind.ThreeD;
        CanFloat = true;
        Camera.SetOrientation(DefaultOrientation(kind));
        Refresh();
        _l.OnLanguageChange(this, () => Refresh());
    }

    public ViewKind Kind { get; }

    /// <summary>Número da vista entre as do mesmo tipo (Planta, Planta 2...).</summary>
    public int Number { get; }

    public Camera Camera { get; } = new();

    public ViewDisplaySettings Display { get; }

    /// <summary>Seleção, ferramenta e atração, comuns a todas as vistas.</summary>
    public InteractionState Interaction { get; }

    /// <summary>Resultados mostrados (comuns a todas as vistas), ou nulo.</summary>
    public ResultsDisplay? Results { get; }

    /// <summary>A barra de resultados (estado, esforço, escala) aparece sobre a vista quando há resultados.</summary>
    public bool ShowResultsBar => Results is { IsActive: true, DesignView: false };

    /// <summary>Ponto que a ferramenta usaria agora (marcador de atração), ou nulo.</summary>
    [ObservableProperty]
    private SnapResult? _snapPreview;

    /// <summary>Aviso da ferramenta ativa, mostrado sobre a vista.</summary>
    [ObservableProperty]
    private string _toolPrompt = "";

    public SceneModel Scene => _scene;

    /// <summary>Vista para a folha do PDF (<see cref="Services.PlanPdf"/>): tema claro, só o que está no plano, sem grade nem triedro.</summary>
    public bool ForPaper { get; init; }

    /// <summary>Só a vista 3D gira; planta, elevação e corte ficam presos na direção.</summary>
    public bool CanOrbit => Kind == ViewKind.ThreeD;

    /// <summary>A vista mudou e precisa ser redesenhada.</summary>
    public event EventHandler? Invalidated;

    /// <summary>Tamanho da área de desenho no último quadro (pixels).</summary>
    public (double Width, double Height) Viewport { get; private set; }

    public ObservableCollection<PlaneChoice> Planes { get; } = [];

    public bool HasPlanes => Kind != ViewKind.ThreeD && CustomPlane is null;

    /// <summary>Plano da vista criada por pontos (corte por dois pontos, plano por três), como no CYPE 3D; nulo nas outras.</summary>
    public WorkPlane? CustomPlane { get; private set; }

    /// <summary>Vista 3D de uma seleção: só estes elementos e os criados depois (CYPE 3D, "3D de uma seleção").</summary>
    public SelectionSet? Isolated { get; private set; }

    private SelectionSet _known = SelectionSet.Empty;
    private string? _customTitle;
    private CutLine? _cutLine;
    private double _depth;
    private double[][]? _points;

    /// <summary>Nome da vista guardada no arquivo que esta aba mostra (formato 9, ADR 0039); nulo se não foi salva.</summary>
    public string? SavedName { get; private set; }

    /// <summary>Barra da vista ativa (nome, guardar, apagar, profundidade e sentido do corte), dentro da própria vista.</summary>
    public PropertiesPaneViewModel? ViewBar { get; set; }

    /// <summary>É a vista ativa: só ela mostra a barra da vista.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowDynamicInput))]
    private bool _isActiveView;

    /// <summary>Entrada dinâmica à vista: vista ativa, ferramenta de ponto e um ponto já dado.</summary>
    public bool ShowDynamicInput => IsActiveView && Interaction.IsPointTool && Interaction.LastPoint is not null;

    /// <summary>Liga a aba à vista guardada com esse nome (o título passa a ser o nome); nulo desliga.</summary>
    public void Link(string? name)
    {
        SavedName = name;
        if (name is not null)
            _customTitle = name;
        Refresh();
        Invalidate();
    }

    /// <summary>
    /// Profundidade da vista 2D (m): a da linha no corte por linha, a da vista nas outras; nulo no 3D e na planta ou
    /// elevação de "todos os planos", em que não há um plano só.
    /// </summary>
    /// <summary>A aba é um corte por linha (tem sentido para inverter).</summary>
    public bool IsCutByLine => _cutLine is not null;

    public double? CutDepth => _cutLine?.Depth ?? (CustomPlane is not null || (Kind != ViewKind.ThreeD && SelectedPlane?.Value is not null) ? _depth : null);

    /// <summary>
    /// Muda a profundidade do corte por linha: além dos elementos no plano, aparecem os que estão até essa distância
    /// atrás dele, no sentido em que se olha (como a faixa de vista do Revit). Zero = só o plano.
    /// </summary>
    public void SetCutDepth(double depth)
    {
        if (!double.IsFinite(depth) || depth < 0 || CutDepth is null)
            return;
        if (_cutLine is { } c)
            _cutLine = c with { Depth = depth };
        else
            _depth = depth;
        Invalidate();
    }

    /// <summary>Abre a vista do corte guardado com esse nome (clique na marca do corte).</summary>
    public Action<string>? OpenSection { get; set; }

    /// <summary>Inverte o sentido do corte por linha (troca as pontas): passa a olhar para o outro lado.</summary>
    public void FlipCut()
    {
        if (_cutLine is not { } c)
            return;
        var title = _customTitle ?? Title;
        UseCutLine(new Vec3(c.X2, c.Y2, 0), new Vec3(c.X1, c.Y1, 0), title);
        SetCutDepth(c.Depth);
    }

    /// <summary>Corte pela linha desenhada na planta (de a para b), como vista 2D do plano vertical.</summary>
    public void UseCutLine(Vec3 a, Vec3 b, string title)
    {
        _cutLine = new CutLine(a.X, a.Y, b.X, b.Y, 0);
        UsePlane(ViewPlanes.Vertical(a, b) ?? throw new ArgumentException("A linha de corte precisa de dois pontos distintos em planta."), title);
    }

    /// <summary>Vista 2D do plano pelos três pontos.</summary>
    public void UsePoints(Vec3 a, Vec3 b, Vec3 c, string title)
    {
        _points = [[a.X, a.Y, a.Z], [b.X, b.Y, b.Z], [c.X, c.Y, c.Z]];
        UsePlane(ViewPlanes.Through(a, b, c) ?? throw new ArgumentException("Os três pontos estão alinhados."), title);
    }

    /// <summary>O que esta aba mostra agora, como vista guardada com o nome dado (tipo, plano, linha, pontos, elementos e câmera).</summary>
    public ModelView ToModelView(string name)
    {
        var camera = new ViewCamera([Camera.Target.X, Camera.Target.Y, Camera.Target.Z], Camera.Yaw * 180 / Math.PI, Camera.Pitch * 180 / Math.PI,
            Camera.ViewHeight, Camera.Projection == Projection.Perspective);
        if (Isolated is { } only)
        {
            static int[]? Ids(IEnumerable<int> ids) => ids.Any() ? ids.Order().ToArray() : null;
            return new ModelView(name, ModelViewKind.ThreeD, Camera: camera,
                Elements: new ViewElements(Ids(only.Nodes), Ids(only.Members), Ids(only.Plates), Ids(only.Panels)));
        }

        if (_cutLine is { } cut)
            return new ModelView(name, ModelViewKind.Section, CutLine: cut, Camera: camera);
        double? depth = _depth > 0 && CutDepth is not null ? _depth : null;
        if (_points is { } pts)
            return new ModelView(name, ModelViewKind.Plane, Points: pts, Camera: camera, Depth: depth);
        var kind = Kind switch { ViewKind.Plan => ModelViewKind.Plan, ViewKind.Elevation => ModelViewKind.Elevation, ViewKind.Section => ModelViewKind.Section, _ => ModelViewKind.ThreeD };
        return new ModelView(name, kind, Plane: HasPlanes ? SelectedPlane?.Value : null, Camera: camera, Depth: depth);
    }

    /// <summary>Monta a aba a partir de uma vista guardada (o tipo da aba já foi escolhido por quem a criou).</summary>
    public void Apply(ModelView v)
    {
        if (v.CutLine is { } c)
        {
            UseCutLine(new Vec3(c.X1, c.Y1, 0), new Vec3(c.X2, c.Y2, 0), v.Name);
            SetCutDepth(c.Depth);
        }
        else if (v.Kind == ModelViewKind.Plane && v.Points is [var a, var b, var p])
            UsePoints(new Vec3(a[0], a[1], a[2]), new Vec3(b[0], b[1], b[2]), new Vec3(p[0], p[1], p[2]), v.Name);
        else if (v.Elements is { } e)
            Isolate(SelectionSet.Of(nodes: e.Nodes ?? [], members: e.Members ?? [], plates: e.Plates ?? [], panels: e.LoadPanels ?? []), v.Name);
        else if (v.Plane is { } z && HasPlanes)
            SelectedPlane = Planes.FirstOrDefault(x => x.Value is { } y && Math.Abs(y - z) < 1e-3) ?? SelectedPlane;

        if (v.Depth is { } d)
            SetCutDepth(d);
        Link(v.Name);
        if (v.Camera is { Target: [var tx, var ty, var tz] } cam)
        {
            Camera.Target = new Vec3(tx, ty, tz);
            Camera.Yaw = cam.Azimuth * Math.PI / 180;
            Camera.Pitch = cam.Elevation * Math.PI / 180;
            Camera.ViewHeight = cam.Height;
            Camera.Projection = cam.Perspective ? Projection.Perspective : Projection.Orthographic;
            _needsFit = false;
            Invalidate();
        }
    }

    /// <summary>Faz desta uma vista 2D do plano dado; a câmera olha de frente, com o primeiro eixo do plano para a direita.</summary>
    public void UsePlane(WorkPlane plane, string title)
    {
        CustomPlane = plane;
        _customTitle = title;
        Camera.SetOrientation(Facing(plane));
        OnPropertyChanged(nameof(HasPlanes));
        Refresh();
        RequestFit();
        Invalidate();
    }

    /// <summary>Faz desta uma vista só dos elementos dados (e dos que forem criados depois nela ou em outra vista).</summary>
    public void Isolate(SelectionSet only, string title)
    {
        Isolated = only;
        _known = SelectionSet.All(_document);
        _customTitle = title;
        SetDocument(_document, refit: true);
        Refresh();
    }

    /// <summary>Faixa do plano da vista (normal n, posição v); com profundidade, vai do plano até ela, longe do olho.</summary>
    private ViewRange CutRange(Vec3 n, double v)
    {
        var depth = CutDepth ?? 0;
        // O olho fica do lado de Camera.EyeDirection; o que está atrás do plano tem coordenada menor nesse sentido.
        return Vec3.Dot(Camera.EyeDirection, n) >= 0 ? new ViewRange(n, v - depth, v) : new ViewRange(n, v, v + depth);
    }

    /// <summary>Orientação que olha o plano de frente: eixo A para a direita; plano horizontal vira planta.</summary>
    public static ViewOrientation Facing(WorkPlane plane)
    {
        var n = plane.Normal;
        if (Math.Abs(n.Z) > 0.999)
            return ViewOrientation.Top;
        var a = plane.AxisA;
        var e0 = new Vec3(a.Y, -a.X, 0); // a girado −90°: o olho que deixa a para a direita
        if (Vec3.Dot(n, e0) < 0)
            n = n * -1;
        return new ViewOrientation(Math.Atan2(n.Y, n.X), Math.Asin(Math.Clamp(n.Z, -1, 1)), "orient.custom");
    }

    [ObservableProperty]
    private PlaneChoice? _selectedPlane;

    [ObservableProperty]
    private string _emptyText = "";

    [ObservableProperty]
    private string _emptyHint = "";

    [ObservableProperty]
    private bool _isEmpty = true;

    /// <summary>Elemento sob o cursor (pré-seleção).</summary>
    [ObservableProperty]
    private PickHit? _hover;

    /// <summary>Descrição do elemento sob o cursor, para a barra de status.</summary>
    [ObservableProperty]
    private string _hoverText = "";

    /// <summary>Coordenadas do cursor no plano de trabalho, para a barra de status.</summary>
    [ObservableProperty]
    private string _cursorText = "";

    partial void OnSelectedPlaneChanged(PlaneChoice? value) => Invalidate();

    public static ViewOrientation DefaultOrientation(ViewKind kind) => kind switch
    {
        ViewKind.Plan => ViewOrientation.Top,
        ViewKind.Elevation => ViewOrientation.Front,
        ViewKind.Section => ViewOrientation.Right,
        _ => ViewOrientation.Isometric,
    };

    /// <summary>Eixo global perpendicular aos planos da vista (Z na planta, Y na elevação, X no corte).</summary>
    public int PlaneAxis => Kind switch
    {
        ViewKind.Plan => 2,
        ViewKind.Elevation => 1,
        ViewKind.Section => 0,
        _ => 2,
    };

    /// <summary>Barras unidas em peça: a vista as desenha em negrito, como no CYPE 3D (pedido do João, 20/12).</summary>
    public IReadOnlySet<int> PieceMembers { get; private set; } = new HashSet<int>();

    /// <summary>Troca o modelo mostrado; com <paramref name="refit"/>, reenquadra (projeto novo ou aberto).</summary>
    public void SetDocument(ModelDocument document, bool refit)
    {
        var wasEmpty = _scene.IsEmpty;
        _document = document;
        PieceMembers = document.Pieces.SelectMany(p => p.Members).ToHashSet();
        _scene = SceneModel.Build(document, loadCaseKey: Display.ActiveCaseKey).Without(Display.HiddenKinds);
        if (Isolated is { } only)
        {
            var k = _known;
            _scene = _scene.Only(n => only.Nodes.Contains(n) || !k.Nodes.Contains(n), m => only.Members.Contains(m) || !k.Members.Contains(m),
                p => only.Plates.Contains(p) || !k.Plates.Contains(p), p => only.Panels.Contains(p) || !k.Panels.Contains(p));
        }

        IsEmpty = _scene.IsEmpty;
        RebuildPlanes();
        if (refit || wasEmpty)
            RequestFit();
        if (Hover is { } h && !Exists(h))
            Hover = null;
        Invalidate();
    }

    /// <summary>Nós e barras que a vista mostra agora: os da cena (camadas e isolamento) dentro da faixa do plano.</summary>
    public (IReadOnlySet<int> Nodes, IReadOnlySet<int> Members) Shown()
    {
        var range = Options().Range;
        bool In(Vec3 p) => range is null || range.Contains(p);
        return (_scene.Nodes.Where(n => In(n.Position)).Select(n => n.Id).ToHashSet(),
            _scene.Members.Where(m => In(m.Start) && In(m.End)).Select(m => m.Id).ToHashSet());
    }

    /// <summary>Opções de desenho desta vista agora (barra de status mais o plano escolhido).</summary>
    public DisplayOptions Options()
    {
        var bounds = _scene.Bounds;
        var plane = SelectedPlane?.Value;
        var normal = PlaneAxis switch { 0 => Vec3.UnitX, 1 => Vec3.UnitY, _ => Vec3.UnitZ };
        WorkPlane grid = CustomPlane ?? Kind switch
        {
            ViewKind.Elevation => WorkPlane.FrontAt(plane ?? (bounds.IsEmpty ? 0 : bounds.Min.Y)),
            ViewKind.Section => WorkPlane.SideAt(plane ?? (bounds.IsEmpty ? 0 : bounds.Max.X)),
            ViewKind.Plan => WorkPlane.Horizontal(plane ?? (bounds.IsEmpty ? 0 : bounds.Min.Z)),
            _ => WorkPlane.Horizontal(bounds.IsEmpty ? 0 : bounds.Min.Z),
        };
        // Com resultados na tela, os valores deles ocupam o lugar dos nomes.
        var names = Display.ShowPieceNames && Kind == ViewKind.Plan && CustomPlane is null && plane is not null && !Simplified
            && Results is not { IsActive: true };
        return new DisplayOptions
        {
            ShowPieceNames = names,
            DiagramMembers = Interaction.Selection.Members.IsEmpty ? null : Interaction.Selection.Members,
            ShowGrid = Display.ShowGrid && !ForPaper,
            ShowGhosts = !ForPaper,
            ShowProfiles = Display.ShowProfiles && !Simplified,
            ShowSupports = Display.ShowSupports,
            ShowNodeNumbers = Display.ShowNodeNumbers && !Display.HiddenKinds.Contains("nodes"),
            ShowNodes = !Simplified && !Display.HiddenKinds.Contains("nodes"),
            // Os nós voltam com qualquer ferramenta de desenho, que precisa deles.
            ShowJoints = Display.ShowJoints && !Simplified && !(names && Interaction.Tool == ToolMode.Select),
            ShowLoads = Display.ShowLoads,
            ShowLayerColors = Display.ShowLayerColors,
            MemberColorOverride = Display.MemberColorOverride,
            PlateMesh = Display.ShowPlateMesh ? PlateMesh() : [],
            // Os outros cortes guardados aparecem como no Revit (o próprio corte não se marca).
            SectionMarksInPlan = Kind == ViewKind.Plan,
            // A máscara é planta: aparece nas plantas (no nível dela, pela faixa) e no 3D; as faces do IFC de fundo, só no 3D.
            Underlay = !(Display.ShowUnderlay && Kind is ViewKind.Plan or ViewKind.ThreeD && Isolated is null) ? UnderlayGeometry.Empty
                : Kind == ViewKind.Plan && Display.Underlay.Faces.Count > 0 ? Display.Underlay with { Faces = [] } : Display.Underlay,
            SectionMarks = Kind is not (ViewKind.Plan or ViewKind.ThreeD) || CustomPlane is not null ? [] : _document.Views
                .Where(v => v.CutLine is not null && !string.Equals(v.Name, SavedName, StringComparison.OrdinalIgnoreCase))
                .Select(v => new SectionMark(v.Name, new Vec3(v.CutLine!.X1, v.CutLine.Y1, 0), new Vec3(v.CutLine.X2, v.CutLine.Y2, 0), v.CutLine.Depth))
                .ToList(),
            Range = CustomPlane is { } cp ? CutRange(cp.Normal, Vec3.Dot(cp.Origin, cp.Normal))
                : plane is { } v ? CutRange(normal, v) : null,
            Results = Results is { IsActive: true } r ? r.Overlay : null,
            WindMap = Results?.WindMap,
            GridPlane = grid,
            GpuBodies = GpuBodies,
        };
    }

    private ModelDocument? _meshOf;
    private IReadOnlyList<IReadOnlyList<Vec3>> _mesh = [];

    /// <summary>Malha das lajes, refeita só quando o documento muda (o modelo de análise é montado uma vez).</summary>
    private IReadOnlyList<IReadOnlyList<Vec3>> PlateMesh()
    {
        if (!ReferenceEquals(_meshOf, _document))
        {
            _meshOf = _document;
            try
            {
                _mesh = PlateEdits.MeshAll(_document);
            }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException)
            {
                _mesh = []; // laje que o núcleo não malha: o Verificar e o Calcular dizem por quê
            }
        }

        return _mesh;
    }

    /// <summary>Monta o quadro para a área de desenho; enquadra na primeira vez que o tamanho é conhecido.</summary>
    public Frame BuildFrame(double width, double height)
    {
        Viewport = (width, height);
        if (_needsFit && width > 0 && height > 0)
        {
            _needsFit = false;
            FitScene(width, height);
        }

        // O quadro só se refaz quando algo do desenho muda; cursor, pré-seleção e atração só redesenham por cima.
        var key = (width, height, Camera.Target, Camera.Yaw, Camera.Pitch, Camera.ViewHeight, Camera.Projection);
        if (_frame is null || _frameDirty || key != _frameKey)
        {
            _frame = FrameBuilder.Build(_scene, Camera, width, height, Options());
            if (GpuBodies)
                AttachSurfacePick(_frame, width, height);
            _frameKey = key;
            _frameDirty = false;
        }

        return _frame;
    }

    private Frame? _frame;
    private bool _frameDirty = true;
    private (double, double, Vec3, double, double, double, Projection) _frameKey;

    /// <summary>Enquadra o modelo (agora, se o tamanho já é conhecido; senão no próximo quadro).</summary>
    /// <summary>
    /// Enquadra os pontos dados (os elementos de uma mensagem), com folga; uma caixa mínima de 2 m para um nó só não
    /// virar zoom infinito. Antes de a vista ter tamanho, não faz nada.
    /// </summary>
    public void FitTo(IReadOnlyList<Vec3> points)
    {
        if (points.Count == 0 || Viewport.Width <= 0 || Viewport.Height <= 0)
            return;
        var b = points.Aggregate(Bounds3.Empty, (box, p) => box.Include(p));
        var pad = new Vec3(1, 1, 1);
        Camera.Fit(new Bounds3(b.Min - pad, b.Max + pad), Viewport.Width, Viewport.Height, 0.25);
        Invalidate();
    }

    /// <summary>Modelo inteiro na vista; na planta e nas elevações, abaixo da barra do nível, que cobria a parte de cima.</summary>
    private void FitScene(double width, double height)
    {
        const double bar = 56;
        Camera.Fit(_scene.Bounds, width, height);
        if (CanOrbit || height < 4 * bar)
            return;
        Camera.ViewHeight *= height / (height - bar);
        Camera.Target += Camera.Up * (bar / 2 / Camera.Scale(height));
    }

    public void FitAll()
    {
        if (Viewport.Width > 0 && Viewport.Height > 0)
        {
            FitScene(Viewport.Width, Viewport.Height);
            _needsFit = false;
        }
        else
        {
            _needsFit = true;
        }

        Invalidate();
    }

    public void RequestFit() => _needsFit = true;

    /// <summary>Cubo de vistas: muda a orientação (só na 3D) e reenquadra.</summary>
    public void SetOrientation(ViewOrientation orientation)
    {
        if (!CanOrbit)
            return;
        Camera.SetOrientation(orientation);
        FitAll();
    }

    /// <summary>Barras a partir das quais o desenho por software não acompanha o mouse com tudo na tela.</summary>
    private const int SimplifyFrom = 1000;

    /// <summary>
    /// A câmera está andando num modelo grande sem a vista OpenGL: só eixos e a deformada em traço fino. O desenho completo
    /// volta quando o movimento para.
    /// </summary>
    public bool Simplified { get; private set; }

    private Avalonia.Threading.DispatcherTimer? _settle;

    private void SimplifyWhileMoving()
    {
        if (GpuBodies || _scene.Members.Count < SimplifyFrom)
            return;
        Simplified = true;
        _settle ??= new(TimeSpan.FromMilliseconds(200), Avalonia.Threading.DispatcherPriority.Background, (_, _) =>
        {
            _settle!.Stop();
            Simplified = false;
            Invalidate();
        });
        _settle.Stop();
        _settle.Start();
    }

    public void Orbit(double dx, double dy)
    {
        if (!CanOrbit)
            return;
        Camera.Orbit(dx, dy);
        SimplifyWhileMoving();
        Invalidate();
    }

    public void Pan(double dx, double dy)
    {
        Camera.Pan(dx, dy, Viewport.Height);
        SimplifyWhileMoving();
        Invalidate();
    }

    /// <summary>Roda do mouse: cada passo aproxima ou afasta 15 % em torno do cursor.</summary>
    public void Wheel(double steps, Vec2 at)
    {
        Camera.Zoom(Math.Pow(0.85, steps), at, Viewport.Width, Viewport.Height);
        SimplifyWhileMoving();
        Invalidate();
    }

    /// <summary>Alterna entre ortográfica e perspectiva (só na 3D).</summary>
    public void ToggleProjection()
    {
        if (!CanOrbit)
            return;
        Camera.Projection = Camera.Projection == Projection.Orthographic ? Projection.Perspective : Projection.Orthographic;
        Invalidate();
    }

    /// <summary>Plano de trabalho da vista (o da grade): onde caem os pontos das ferramentas e as coordenadas de dois valores.</summary>
    public WorkPlane WorkPlane => Options().GridPlane!;

    /// <summary>
    /// Vista que só escolhe nós (janela de Fundações): dá o nó do ponto da tela, ou nulo onde não há nada a escolher. O
    /// clique, o retângulo e a ferramenta da janela principal não valem nela.
    /// </summary>
    public Func<Vec2, int?>? NodePicker { get; set; }

    /// <summary>Cursor sobre a vista: coordenadas no plano de trabalho, ponto de atração da ferramenta e pré-seleção.</summary>
    public void PointerMoved(Vec2 at, Frame? frame)
    {
        if (NodePicker is { } picker)
        {
            Hover = frame is not null && picker(at) is { } node ? new PickHit(PickKind.Node, node) : null;
            return;
        }

        if (Interaction.IsPointTool && frame is not null)
        {
            var snap = Snapper.Resolve(at, frame, _scene, Camera, WorkPlane, Interaction.SnapOptions, Interaction.LastPoint);
            SnapPreview = snap;
            if (snap is { } at3)
                Interaction.CursorPoint = at3.Point;
            CursorText = snap is { } r ? FormatPoint(r.Point) : "";
            if (Hover is not null)
                Hover = null;
            return;
        }

        SnapPreview = null;
        _probeAt = at;
        _lastFrame = frame;

        var hit = frame?.Pick(at);
        if (hit is { } h0 && !Interaction.ActiveKinds.HasFlag(KindOf(h0.Kind)))
            hit = null;

        // Sobre o pórtico deformado: a sonda mostra o deslocamento do ponto da barra sob o cursor. Se o nó ou o eixo
        // original estiverem mais perto do cursor que a deformada, vale a sonda de sempre (esforços, que já traz |u|).
        if (frame is not null && Results is { IsActive: true, ShowDeformed: true, Probe: true } res
            && FrameBuilder.PickDeformed(frame, at) is { } dh && _scene.Member(dh.MemberId) is { } dm
            && (hit is null || ScreenDistance(frame, hit.Value, at) > (dh.Screen - at).Length))
        {
            var x = dh.T * (dm.End - dm.Start).Length;
            DeformedProbe = (dh.Screen, dh.MemberId, x);
            if (Hover is not null)
                Hover = null; // limpa o texto da pré-seleção; o da sonda vem logo abaixo
            HoverText = res.ProbeDeformed(dh.MemberId, x) ?? "";
            Redraw();
            return;
        }

        if (DeformedProbe is not null)
        {
            DeformedProbe = null;
            Redraw();
        }

        var plane = WorkPlane;
        var p = Camera.Unproject(at, Viewport.Width, Viewport.Height, plane.Origin, plane.Normal);
        CursorText = p is { } w ? FormatPoint(w) : "";
        if (hit != Hover)
            Hover = hit;
        else if (hit is not null && Results is { IsActive: true })
            HoverText = Describe(hit); // a sonda acompanha o cursor ao longo da mesma barra
    }

    /// <summary>Distância na tela do cursor ao nó ou ao eixo (indeformado) da barra apontada.</summary>
    private static double ScreenDistance(Frame frame, PickHit hit, Vec2 at)
    {
        if (hit.Kind == PickKind.Node)
            return frame.Nodes.FirstOrDefault(n => n.Id == hit.Id) is { } n ? (n.P - at).Length : double.MaxValue;
        var best = double.MaxValue;
        foreach (var (a, b, id) in frame.MemberAxes)
        {
            if (id != hit.Id)
                continue;
            var ab = b - a;
            var len2 = ab.X * ab.X + ab.Y * ab.Y;
            var t = len2 > 0 ? Math.Clamp(((at.X - a.X) * ab.X + (at.Y - a.Y) * ab.Y) / len2, 0, 1) : 0;
            best = Math.Min(best, (a + ab * t - at).Length);
        }

        return best;
    }

    /// <summary>Ponto da deformada sob o cursor (tela), a barra e a posição x (m): o marcador da sonda.</summary>
    public (Vec2 Screen, int MemberId, double X)? DeformedProbe { get; private set; }

    private Vec2 _probeAt;
    private Frame? _lastFrame;

    /// <summary>Posição (m, a partir do início) do ponto da barra mais perto do cursor, pela projeção na tela.</summary>
    private double? ProbeX(int memberId)
    {
        if (_lastFrame is null || _scene.Member(memberId) is not { } m)
            return null;
        foreach (var (a, b, id) in _lastFrame.MemberAxes)
        {
            if (id != memberId)
                continue;
            var ab = b - a;
            var len2 = ab.X * ab.X + ab.Y * ab.Y;
            var t = len2 > 0 ? Math.Clamp(((_probeAt.X - a.X) * ab.X + (_probeAt.Y - a.Y) * ab.Y) / len2, 0, 1) : 0;
            return t * (m.End - m.Start).Length;
        }

        return null;
    }

    public void PointerLeft()
    {
        CursorText = "";
        Hover = null;
        SnapPreview = null;
    }

    /// <summary>Clique esquerdo sem arrasto: seleciona o elemento sob o cursor ou, com uma ferramenta, usa o ponto.</summary>
    public void Click(Vec2 at, Frame? frame, SelectionModifier modifier)
    {
        if (frame is null)
            return;
        if (NodePicker is { } picker)
        {
            if (picker(at) is { } node)
                Interaction.Selection = SelectionSet.Of(nodes: [node]);
            return;
        }

        if (Interaction.IsPointTool)
        {
            if (Snapper.Resolve(at, frame, _scene, Camera, WorkPlane, Interaction.SnapOptions, Interaction.LastPoint) is { } snap)
                Interaction.PlacePoint?.Invoke(snap.Point, WorkPlane);
            PointerMoved(at, frame);
            return;
        }

        // Clique na marca de um corte abre a vista dele, como o duplo clique na cabeça do corte no Revit.
        if (frame.PickSectionMark(at) is { } section && OpenSection is { } open)
        {
            open(section);
            return;
        }

        var hit = frame.Pick(at);
        // Ferramenta que pega nós (apoio, carga nodal): o clique no símbolo do apoio vale como clique no nó.
        if (hit is { Kind: PickKind.Support } sh && !Interaction.ActiveKinds.HasFlag(ElementKinds.Supports))
            hit = new PickHit(PickKind.Node, sh.Id);
        if (hit is { } hk && !Interaction.ActiveKinds.HasFlag(KindOf(hk.Kind)))
            hit = null;
        var picked = hit switch
        {
            { Kind: PickKind.Node } h => SelectionSet.Of(nodes: [h.Id]),
            { Kind: PickKind.Member } h => SelectionSet.Of(members: [h.Id]),
            { Kind: PickKind.Panel } h => SelectionSet.Of(panels: [h.Id]),
            { Kind: PickKind.Plate } h => SelectionSet.Of(plates: [h.Id]),
            { Kind: PickKind.Support } h => SelectionSet.Of(supports: [h.Id]),
            { Kind: PickKind.Shell } h => SelectionSet.Of(shells: [h.Id]),
            { Kind: PickKind.Solid } h => SelectionSet.Of(solids: [h.Id]),
            { Kind: PickKind.Stair } h => SelectionSet.Of(stairs: [h.Id]),
            { Kind: PickKind.Load, Load: { } load } => SelectionSet.Empty with { Loads = SelectionSet.LoadSet([load]) },
            _ => SelectionSet.Empty,
        };
        if (Interaction.Tool != ToolMode.Select)
        {
            Interaction.PickElements?.Invoke(picked);
            return;
        }

        if (picked.IsEmpty && modifier != SelectionModifier.Replace)
            return;
        Interaction.Apply(picked, modifier);
    }

    /// <summary>Retângulo de seleção: da esquerda para a direita é janela; da direita para a esquerda, cruzada.</summary>
    public void BoxSelect(Vec2 from, Vec2 to, Frame? frame, SelectionModifier modifier)
    {
        if (frame is null || Interaction.IsPointTool || NodePicker is not null)
            return;
        var crossing = to.X < from.X;
        var picked = frame.SelectInRect(from, to, crossing, Interaction.ActiveKinds);
        if (Interaction.Tool != ToolMode.Select)
            Interaction.PickElements?.Invoke(picked);
        else
            Interaction.Apply(picked, modifier);
    }

    private void OnInteractionChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(InteractionState.Tool))
            SnapPreview = null;
        if (e.PropertyName is nameof(InteractionState.Typed) or nameof(InteractionState.Measured) or nameof(InteractionState.Flagged))
            Redraw();
        if (e.PropertyName is nameof(InteractionState.LastPoint) or nameof(InteractionState.Tool))
            OnPropertyChanged(nameof(ShowDynamicInput));
        if (e.PropertyName == nameof(InteractionState.Prompt))
            ToolPrompt = Interaction.Prompt;

        // A seleção só muda o quadro quando há diagramas (eles seguem as barras escolhidas); sem resultado, o desenho
        // pinta a seleção por cima do quadro, e refazê-lo levava centenas de ms num modelo de milhares de barras.
        if (e.PropertyName == nameof(InteractionState.Selection))
        {
            if (Results?.Overlay is { Diagrams.Count: > 0 })
                Invalidate();
            else
                Redraw();
        }
        if (e.PropertyName is nameof(InteractionState.Tool) or nameof(InteractionState.Filter) or nameof(InteractionState.Outline))
            Invalidate();
    }

    private void RefreshPrompt() => ToolPrompt = Interaction.Prompt;

    partial void OnSnapPreviewChanged(SnapResult? value) => Redraw();

    partial void OnHoverChanged(PickHit? value)
    {
        HoverText = Describe(value);
        Redraw();
    }

    /// <summary>Algo do desenho mudou: refaz o quadro e redesenha.</summary>
    public void Invalidate()
    {
        _frameDirty = true;
        Invalidated?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Só o que vai por cima do quadro mudou (cursor, pré-seleção, seleção, texto digitado): redesenha sem refazer.</summary>
    private void Redraw() => Invalidated?.Invoke(this, EventArgs.Empty);

    /// <summary>Texto de um ponto, com vírgula decimal no português.</summary>
    public string FormatPoint(Vec3 p) =>
        string.Format(_l.Culture, "X {0:0.00}   Y {1:0.00}   Z {2:0.00} m", Clean(p.X), Clean(p.Y), Clean(p.Z));

    private static double Clean(double v) => Math.Abs(v) < 5e-4 ? 0 : v;

    private string Describe(PickHit? hit)
    {
        if (hit is not { } h)
            return "";
        if (h.Kind == PickKind.Plate)
            return _document.Plates.TryGetValue(h.Id, out var plate)
                ? _l.Format("hover.plate", h.Id, (plate.Thickness * 100).ToString("0.#", _l.Culture), plate.Material.Name)
                : "";
        if (h.Kind == PickKind.Support)
            return _l.Format("hover.support", h.Id);
        if (h.Kind == PickKind.Load)
            return h.Load is { } load ? LoadText.Describe(load, _l) : "";
        if (h.Kind == PickKind.Shell)
            return _document.Shells.TryGetValue(h.Id, out var shell)
                ? _l.Format("hover.shell", h.Id, (shell.Thickness * 100).ToString("0.#", _l.Culture), shell.Material.Name)
                : "";
        if (h.Kind == PickKind.Solid)
            return _document.Solids.TryGetValue(h.Id, out var solid)
                ? _l.Format("hover.solid", h.Id, _l[solid.IsHexahedron ? "solid.hexahedron" : "solid.tetrahedron"], solid.Material.Name)
                : "";
        if (h.Kind == PickKind.Stair)
            return _document.Stairs.FirstOrDefault(s => s.Id == h.Id) is { } stair
                ? _l.Format("hover.stair", h.Id, stair.Risers, (stair.Riser * 100).ToString("0.#", _l.Culture), (stair.Tread * 100).ToString("0.#", _l.Culture), stair.Width.ToString("0.##", _l.Culture))
                : "";
        if (h.Kind == PickKind.Panel)
            return _document.LoadPanels.TryGetValue(h.Id, out var panel)
                ? _l.Format(panel.Distribution == Reacao.Core.Model.PanelDistribution.OneWay ? "hover.panel.oneWay" : "hover.panel.twoWay",
                    h.Id, PanelEdits.Area(panel).ToString("0.##", _l.Culture))
                : "";
        if (h.Kind == PickKind.Member && Display.MemberHoverNotes?.GetValueOrDefault(h.Id) is { } note)
            return note;
        if (Results is { IsActive: true } r)
        {
            var probe = h.Kind == PickKind.Node ? r.ProbeNode(h.Id) : ProbeX(h.Id) is { } x ? r.ProbeMember(h.Id, x) : null;
            if (probe is not null)
                return probe;
        }

        if (h.Kind == PickKind.Node && _document.Nodes.TryGetValue(h.Id, out var n))
            return _l.Format("hover.node", h.Id, FormatPoint(new Vec3(n.X, n.Y, n.Z)));
        if (h.Kind == PickKind.Member && _scene.Members.FirstOrDefault(m => m.Id == h.Id) is { } m)
        {
            var text = _l.Format("hover.member", h.Id, m.SectionName, ((m.End - m.Start).Length).ToString("0.00", _l.Culture));
            // Quanto a barra recebe dos panos no caso ativo: a mesma repartição que a vista desenha (pontos no meio de 25 trechos).
            var panels = _scene.PanelBeamLoads.Where(p => p.MemberId == h.Id).ToList();
            if (panels.Count == 0)
                return text;
            var length = (m.End - m.Start).Length;
            var total = panels.Aggregate(Vec3.Zero, (sum, p) => sum + p.Direction * (p.Values.Sum() * length / p.Values.Count));
            return _l.Format("hover.member.panel", text, total.Length.ToString("0.##", _l.Culture));
        }

        return "";
    }

    private bool Exists(PickHit h) => h.Kind switch
    {
        PickKind.Node => _document.Nodes.ContainsKey(h.Id),
        PickKind.Member => _document.Members.ContainsKey(h.Id),
        PickKind.Plate => _document.Plates.ContainsKey(h.Id),
        PickKind.Support => _document.Supports.ContainsKey(h.Id),
        PickKind.Shell => _document.Shells.ContainsKey(h.Id),
        PickKind.Solid => _document.Solids.ContainsKey(h.Id),
        PickKind.Stair => _document.Stairs.Any(s => s.Id == h.Id),
        PickKind.Load => h.Load is { } load && _document.LoadCases.Any(c => c.Loads.Contains(load, ReferenceEqualityComparer.Instance)),
        _ => _document.LoadPanels.ContainsKey(h.Id),
    };

    private static ElementKinds KindOf(PickKind k) => k switch
    {
        PickKind.Node => ElementKinds.Nodes,
        PickKind.Member => ElementKinds.Members,
        PickKind.Plate => ElementKinds.Plates,
        PickKind.Support => ElementKinds.Supports,
        PickKind.Shell => ElementKinds.Shells,
        PickKind.Solid => ElementKinds.Solids,
        PickKind.Stair => ElementKinds.Stairs,
        PickKind.Load => ElementKinds.Loads,
        _ => ElementKinds.Panels,
    };

    private void RebuildPlanes()
    {
        if (!HasPlanes)
            return;
        var previous = SelectedPlane?.Value;
        // Planos do modelo e, nas plantas, as cotas dos níveis; nas elevações e cortes, as linhas dos eixos.
        var values = WorkPlanes.Distinct(_document, PlaneAxis).ToList();
        if (Kind == ViewKind.Plan)
            values.AddRange(_document.Levels.Select(l => l.Elevation));
        else
        {
            foreach (var a in _document.GridAxes)
            {
                // Eixo paralelo a X dá elevação em Y; paralelo a Y dá corte em X.
                if (Kind == ViewKind.Elevation && Math.Abs(a.StartY - a.EndY) < 1e-6)
                    values.Add(a.StartY);
                else if (Kind == ViewKind.Section && Math.Abs(a.StartX - a.EndX) < 1e-6)
                    values.Add(a.StartX);
            }
        }

        values = values.OrderBy(x => x).Aggregate(new List<double>(), (acc, x) =>
        {
            if (acc.Count == 0 || Math.Abs(acc[^1] - x) > 1e-3)
                acc.Add(x);
            return acc;
        });
        Planes.Clear();
        if (Kind == ViewKind.Plan)
            Planes.Add(new PlaneChoice(_l["plane.all"], null));
        foreach (var v in values)
            Planes.Add(new PlaneChoice(PlaneLabel(v), v));
        if (Kind != ViewKind.Plan && values.Count == 0)
            Planes.Add(new PlaneChoice(_l["plane.all"], null));

        SelectedPlane = Planes.FirstOrDefault(p => previous is { } x && p.Value is { } y && Math.Abs(x - y) < 1e-3)
                        ?? Planes.First();
    }

    private string PlaneLabel(double v)
    {
        var key = Kind switch { ViewKind.Plan => "plane.level", ViewKind.Elevation => "plane.frameY", _ => "plane.frameX" };
        var text = _l.Format(key, Clean(v).ToString("0.00", _l.Culture));
        // Com nome: "Cobertura (+8,00)" nas plantas, "Eixo B (Y = 6,00)" nas elevações e cortes.
        if (Kind == ViewKind.Plan && ReferenceGenerator.LevelAt(_document, v) is { } level)
            return $"{level} ({(v >= 0 ? "+" : "")}{Clean(v).ToString("0.00", _l.Culture)})";
        var axis = _document.GridAxes.FirstOrDefault(a => Kind == ViewKind.Elevation
            ? Math.Abs(a.StartY - a.EndY) < 1e-6 && Math.Abs(a.StartY - v) < 1e-3
            : Math.Abs(a.StartX - a.EndX) < 1e-6 && Math.Abs(a.StartX - v) < 1e-3);
        return axis is null ? text : _l.Format("plane.axis", axis.Name, text);
    }

    /// <summary>Vista fechada: o que é comum a todas as vistas deixa de avisá-la, senão ela fica na memória e se refaz a cada mudança.</summary>
    public void Detach()
    {
        if (Results is not null)
            Results.PropertyChanged -= OnResultsChanged;
        Display.PropertyChanged -= OnDisplayChanged;
        Interaction.PropertyChanged -= OnInteractionChanged;
    }

    private void OnResultsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ResultsDisplay.Overlay) or nameof(ResultsDisplay.WindMap))
            Invalidate();
        if (e.PropertyName is nameof(ResultsDisplay.IsActive) or nameof(ResultsDisplay.DesignView))
        {
            OnPropertyChanged(nameof(ShowResultsBar));
            Invalidate();
        }
    }

    private void OnDisplayChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ViewDisplaySettings.ActiveCaseKey) or nameof(ViewDisplaySettings.HiddenKinds))
            SetDocument(_document, refit: false);
        else
            Invalidate();
    }

    private void Refresh()
    {
        var name = _l["view." + Kind.ToString().ToLowerInvariant()];
        Title = _customTitle ?? (Number > 1 ? $"{name} {Number.ToString(CultureInfo.InvariantCulture)}" : name);
        EmptyText = _l["view.empty"];
        EmptyHint = _l["view.empty.hint"];
        var selected = SelectedPlane?.Value;
        RebuildPlanes();
        if (selected is null && Kind == ViewKind.Plan && Planes.Count > 0)
            SelectedPlane = Planes[0];
        HoverText = Describe(Hover);
        RefreshPrompt();
    }
}
