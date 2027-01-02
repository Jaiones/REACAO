using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dock.Model.Mvvm.Controls;
using Reacao.App.Localization;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Scene;
using Reacao.Editor.Underlays;
using Reacao.Interop.Ifc;

namespace Reacao.App.ViewModels.Panes;

/// <summary>Plano (nível) onde a máscara fica: rótulo e cota.</summary>
public sealed record UnderlayPlane(string Label, double Elevation);

/// <summary>Camada do desenho na máscara: mostrar ou esconder.</summary>
public sealed partial class UnderlayLayerRow : ObservableObject
{
    private readonly UnderlayRow _row;

    public UnderlayLayerRow(UnderlayRow row, string name, bool visible)
    {
        _row = row;
        Name = name;
        _visible = visible;
    }

    public string Name { get; }

    [ObservableProperty]
    private bool _visible;

    partial void OnVisibleChanged(bool value) => _row.LayerChanged(Name, value);
}

/// <summary>Uma máscara DWG na lista: visível, nível, escala, origem, medir para escalar e mover.</summary>
public sealed partial class UnderlayRow : ObservableObject
{
    private readonly UnderlaysViewModel _owner;
    private bool _loading;

    public UnderlayRow(UnderlaysViewModel owner, Underlay underlay)
    {
        _owner = owner;
        _underlay = underlay;
        Sync();
    }

    [ObservableProperty]
    private Underlay _underlay;

    [ObservableProperty]
    private bool _visible = true;

    [ObservableProperty]
    private string _scaleText = "";

    [ObservableProperty]
    private string _elevationText = "";

    [ObservableProperty]
    private UnderlayPlane? _plane;

    [ObservableProperty]
    private string _placement = "";

    /// <summary>Distância medida no desenho, na escala atual (texto), depois dos dois cliques de "Medir".</summary>
    [ObservableProperty]
    private string _measuredText = "";

    [ObservableProperty]
    private bool _hasMeasure;

    /// <summary>Medida real digitada (m).</summary>
    [ObservableProperty]
    private string _realLength = "";

    internal (Vec3 A, Vec3 B)? Measure { get; set; }

    public string Name => Underlay.Drawing.Name;

    /// <summary>O desenho não foi achado (a máscara fica no arquivo, sem linhas, até o desenho voltar).</summary>
    public string? Missing { get; internal set; }

    public bool IsMissing => Missing is not null;

    public string Info => _owner.L.Format("underlays.info", Underlay.Drawing.Segments.Count, Underlay.Drawing.Texts.Count, Underlay.Drawing.Layers.Count,
        Underlay.Drawing.MetersPerUnit is { } u ? _owner.L.Format("underlays.unit", u.ToString("0.####", _owner.L.Culture)) : _owner.L["underlays.unit.none"]);

    public IReadOnlyList<UnderlayPlane> Planes => _owner.Planes;

    /// <summary>Camadas do desenho, cada uma com a caixa de mostrar ou esconder.</summary>
    public IReadOnlyList<UnderlayLayerRow> Layers { get; private set; } = [];

    internal void LayerChanged(string layer, bool visible) => Set(Underlay.WithLayer(layer, visible));

    [RelayCommand]
    private void ShowAllLayers() => Set(Underlay with { HiddenLayers = new HashSet<string>(StringComparer.OrdinalIgnoreCase) });

    [RelayCommand]
    private void HideAllLayers() => Set(Underlay with { HiddenLayers = new HashSet<string>(Underlay.Drawing.Layers, StringComparer.OrdinalIgnoreCase) });

    internal void PlanesChanged()
    {
        OnPropertyChanged(nameof(Planes));
        Sync();
    }

    internal void Sync()
    {
        _loading = true;
        var c = _owner.L.Culture;
        Visible = Underlay.Visible;
        ScaleText = Underlay.Scale.ToString("0.######", c);
        ElevationText = Underlay.Origin.Z.ToString("0.###", c);
        Plane = _owner.Planes.FirstOrDefault(p => Math.Abs(p.Elevation - Underlay.Origin.Z) < 1e-6);
        Layers = Underlay.Drawing.Layers.Select(n => new UnderlayLayerRow(this, n, !Underlay.HiddenLayers.Contains(n))).ToList();
        OnPropertyChanged(nameof(Layers));
        Placement = _owner.L.Format("underlays.placement", Underlay.Base.X.ToString("0.##", c), Underlay.Base.Y.ToString("0.##", c),
            Underlay.Origin.X.ToString("0.###", c), Underlay.Origin.Y.ToString("0.###", c));
        _loading = false;
    }

    /// <summary>Muda a máscara no documento (um passo do desfazer); a lista se refaz pelo documento.</summary>
    internal void Set(Underlay u) => _owner.Replace(this, u);

    /// <summary>Recebe a máscara do documento.</summary>
    internal void Load(Underlay u, string? missing)
    {
        Underlay = u;
        Missing = missing is null ? null : _owner.L.Format("underlays.error.missing", missing);
        OnPropertyChanged(nameof(Missing));
        OnPropertyChanged(nameof(IsMissing));
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(Info));
        Sync();
    }

    partial void OnVisibleChanged(bool value)
    {
        if (!_loading)
            Set(Underlay with { Visible = value });
    }

    partial void OnScaleTextChanged(string value)
    {
        if (!_loading && double.TryParse(value.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var s) && s > 0 && double.IsFinite(s))
            Set(Underlay with { Scale = s });
    }

    partial void OnElevationTextChanged(string value)
    {
        if (!_loading && double.TryParse(value.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var z) && double.IsFinite(z))
            Set(Underlay.AtElevation(z));
    }

    partial void OnPlaneChanged(UnderlayPlane? value)
    {
        if (!_loading && value is not null)
            Set(Underlay.AtElevation(value.Elevation));
    }

    /// <summary>Medir para escalar, como no CYPE 3D: dois cliques sobre o desenho e depois a medida real.</summary>
    [RelayCommand]
    private void StartMeasure() => _owner.Start(this, ToolMode.UnderlayMeasure);

    /// <summary>Mover: clique um ponto do desenho e depois o ponto do modelo onde ele deve ficar.</summary>
    [RelayCommand]
    private void StartMove() => _owner.Start(this, ToolMode.UnderlayMove);

    [RelayCommand]
    private void ApplyMeasure()
    {
        if (Measure is not { } m || !double.TryParse(RealLength.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var meters) || !(meters > 0))
        {
            _owner.Error = _owner.L["underlays.error.length"];
            return;
        }

        _owner.Error = "";
        Measure = null;
        HasMeasure = false;
        RealLength = "";
        Set(Underlay.Measured(m.A, m.B, meters));
    }

    [RelayCommand]
    private void Remove() => _owner.Remove(this);
}

/// <summary>
/// Desenhos das máscaras lidos uma vez (por caminho e data do arquivo). Acha o desenho também na pasta do projeto,
/// quando o projeto mudou de computador ou de pasta.
/// </summary>
public sealed class UnderlayLibrary
{
    private readonly Dictionary<string, (DateTime Stamp, DwgDrawing Drawing)> _cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, IfcPlan> _plans = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, IfcPlanRevision> _revisions = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, IfcPlan> _previous = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Planta da leitura anterior deste IFC (revisão do arquiteto); nulo sem revisão.</summary>
    public IfcPlan? PreviousPlan(string path) => _previous.GetValueOrDefault(Path.GetFullPath(path));

    /// <summary>Pasta do projeto aberto (para achar o desenho ao lado dele).</summary>
    public Func<string?> ProjectFolder { get; init; } = () => null;

    /// <summary>Onde o desenho está: no caminho gravado ou ao lado do projeto; nulo se não estiver em nenhum.</summary>
    private string? Find(string path) => File.Exists(path) ? path
        : ProjectFolder() is { } dir && File.Exists(Path.Combine(dir, Path.GetFileName(path))) ? Path.Combine(dir, Path.GetFileName(path))
        : null;

    /// <summary>Lê (ou devolve do cache) o desenho; sem arquivo, um desenho vazio e a mensagem.</summary>
    public DwgDrawing Load(string path, out string? missing)
    {
        missing = null;
        var found = Find(path);
        if (found is null)
        {
            missing = path;
            return new DwgDrawing(Path.GetFileName(path), [], null);
        }

        var stamp = File.GetLastWriteTimeUtc(found);
        if (_cache.TryGetValue(found, out var c) && c.Stamp == stamp)
            return c.Drawing;
        var drawing = Path.GetExtension(found).Equals(".ifc", StringComparison.OrdinalIgnoreCase) ? Ifc(found) : DwgDrawing.Read(found);
        _cache[found] = (stamp, drawing);
        // Ler um IFC grande deixa gigabytes já soltos que o coletor não devolve ao Windows sozinho (111 MB: 3,2 GB em uso
        // para 0,5 GB vivos), e o cálculo começava com a memória da máquina no limite.
        if (new FileInfo(found).Length > LargeFile)
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
        return drawing;
    }

    private const long LargeFile = 20_000_000;

    /// <summary>Avisos da leitura do IFC (elementos sem corte, sem pavimento etc.); vazio para DWG, DXF e PDF.</summary>
    public IReadOnlyList<string> Warnings(string path) =>
        Plan(path)?.Warnings ?? [];

    /// <summary>Planta do IFC de arquitetura já lido por <see cref="Load"/>; nulo para DWG, DXF e PDF.</summary>
    public IfcPlan? Plan(string path) => _plans.GetValueOrDefault(Path.GetFullPath(Find(path) ?? path));

    /// <summary>Pavimentos do IFC de arquitetura já lido por <see cref="Load"/>; vazio para DWG, DXF e PDF.</summary>
    public IReadOnlyList<IfcPlanStorey> Storeys(string path) =>
        Plan(path)?.Storeys ?? [];

    /// <summary>
    /// Pavimentos dos IFC do projeto (máscaras do documento) e dos <paramref name="opened"/> só para ler os níveis, na cota
    /// do modelo: se a máscara do pavimento foi levada a outra cota, vale a da máscara. Repetidos (mesmo nome e cota, em
    /// arquivos de disciplinas diferentes) saem uma vez; arquivo que não abre fica de fora.
    /// </summary>
    public IReadOnlyList<IfcPlanStorey> IfcLevels(ModelDocument d, IEnumerable<string> opened)
    {
        var list = new List<IfcPlanStorey>();
        foreach (var path in d.Underlays.Select(u => u.Path).Concat(opened).Where(IsIfc).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            IReadOnlyList<string> layers;
            try
            {
                layers = Load(path, out _).Layers;
            }
            catch (Exception)
            {
                continue; // o painel Máscaras já diz que o arquivo não abre
            }

            var storeys = Storeys(path);
            var masks = d.Underlays.Where(u => u.Path.Equals(path, StringComparison.OrdinalIgnoreCase)).ToList();
            var shifts = new Dictionary<IfcPlanStorey, double>();
            foreach (var mask in masks)
            {
                var hidden = (mask.HiddenLayers ?? []).ToHashSet(StringComparer.OrdinalIgnoreCase);
                var shown = storeys.Where(s => layers.Any(l => l.StartsWith(IfcPlan.Layer(s.Name, ""), StringComparison.Ordinal)
                    && !l.EndsWith(IfcPlan.AxesLayer, StringComparison.Ordinal) && !hidden.Contains(l))).ToList();
                if (shown is [var only])
                    shifts.TryAdd(only, mask.Origin[2] - only.Elevation);
            }

            // Pavimento sem máscara própria acompanha as outras quando todas subiram ou desceram o mesmo tanto.
            var common = shifts.Count > 0 && shifts.Values.Max() - shifts.Values.Min() < 1e-6 ? shifts.Values.First() : 0;
            list.AddRange(storeys.Select(s => s with { Elevation = Math.Round(s.Elevation + shifts.GetValueOrDefault(s, common), 6) }));
        }

        return list.Distinct().OrderBy(s => s.Elevation).ToList();
    }

    public static bool IsIfc(string path) => Path.GetExtension(path).Equals(".ifc", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// IFC de outra disciplina como planta cortada (m), com as camadas "pavimento · classe". Se o mesmo arquivo já foi lido
    /// nesta sessão e mudou no disco (revisão do arquiteto), a comparação com a leitura anterior vai junto.
    /// </summary>
    private DwgDrawing Ifc(string path)
    {
        var key = Path.GetFullPath(path);
        // IFC em coordenadas geográficas: o mesmo deslocamento do que já foi lido (revisão ou outra disciplina da obra), para alinhar.
        var known = _plans.TryGetValue(key, out var last) && last.Offset != default ? last.Offset : _plans.Values.Select(p => p.Offset).FirstOrDefault(o => o != default);
        var plan = IfcPlanCut.Read(File.ReadAllText(path), known == default ? null : (-known.X, -known.Y));
        if (_plans.TryGetValue(key, out var before))
            (_revisions[key], _previous[key]) = (IfcPlanRevision.Compare(before, plan), before);
        // As faces ficam só no desenho: num IFC de 111 MB (900 mil faces) a segunda cópia ocupava mais de 200 MB.
        _plans[key] = plan with { Faces = [] };
        return Drawing(path, plan, _revisions.GetValueOrDefault(key));
    }

    private static DwgDrawing Drawing(string path, IfcPlan plan, IfcPlanRevision? revision) =>
        new(Path.GetFileNameWithoutExtension(path), plan.Lines.Concat(revision?.Lines ?? [])
            .Select(l => new DwgLine(new Vec2(l.X1, l.Y1), new Vec2(l.X2, l.Y2), l.Layer, l.Color)).ToList(), 1)
        {
            Faces = [.. plan.Faces.Select(f => new DwgFace([.. f.Points.Select(p => new Vec3(p[0], p[1], p[2] - f.Floor))], f.Layer, f.Color))],
        };

    /// <summary>Opacidade das faces do IFC de fundo na vista 3D (0 a 1); só da tela, não vai para o arquivo.</summary>
    public double FaceOpacity { get; set; } = 0.25;

    /// <summary>Comparação da última leitura deste IFC com a anterior (mesmo arquivo revisado, ou <see cref="CompareWith"/>).</summary>
    public IfcPlanRevision? Revision(string path) => _revisions.GetValueOrDefault(Path.GetFullPath(path));

    /// <summary>Compara o IFC <paramref name="path"/> com a versão anterior em outro arquivo e põe as camadas da revisão no desenho dele.</summary>
    public IfcPlanRevision? CompareWith(string path, string previous)
    {
        Load(previous, out var missing);
        var (key, old) = (Path.GetFullPath(path), Path.GetFullPath(previous));
        if (missing is not null || !_plans.TryGetValue(old, out var before) || !_plans.TryGetValue(key, out var plan))
            return null;
        var revision = _revisions[key] = IfcPlanRevision.Compare(before, plan);
        _previous[key] = before;
        if (_cache.TryGetValue(path, out var c))
            _cache[path] = (c.Stamp, Drawing(path, plan, revision) with { Faces = c.Drawing.Faces });
        return revision;
    }

    /// <summary>Máscaras do documento com os desenhos; um desenho que não abre fica vazio, com a mensagem.</summary>
    public IReadOnlyList<(Underlay Underlay, string? Missing)> Of(ModelDocument d) =>
        d.Underlays.Select((m, i) =>
        {
            string? missing;
            DwgDrawing drawing;
            try
            {
                drawing = Load(m.Path, out missing);
            }
            catch (Exception e)
            {
                (drawing, missing) = (new DwgDrawing(Path.GetFileName(m.Path), [], null), m.Path + " (" + e.Message + ")");
            }

            return (Underlay.FromModel(i + 1, m, drawing), missing);
        }).ToList();

    private (IReadOnlyList<DwgDrawing> Drawings, IReadOnlyList<ModelUnderlay> Masks, double Opacity, UnderlayGeometry Geometry)? _geometry;

    /// <summary>Linhas e textos das máscaras ligadas, para as vistas. Só se refaz quando a máscara, o arquivo ou a opacidade
    /// muda: antes, qualquer edição do modelo refazia as faces todas do IFC.</summary>
    public UnderlayGeometry Geometry(ModelDocument d)
    {
        var items = Of(d);
        var drawings = items.Select(x => x.Underlay.Drawing).ToList();
        if (_geometry is { } g && ReferenceEquals(g.Masks, d.Underlays) && g.Opacity.Equals(FaceOpacity)
            && g.Drawings.SequenceEqual(drawings, ReferenceEqualityComparer.Instance))
            return g.Geometry;
        var geometry = Geometry(items);
        _geometry = (drawings, d.Underlays, FaceOpacity, geometry);
        return geometry;
    }

    private UnderlayGeometry Geometry(IReadOnlyList<(Underlay Underlay, string? Missing)> items)
    {
        var parts = items.Where(x => x.Underlay.Visible).Select(x => x.Underlay.Geometry()).ToList();
        return parts.Count == 0 ? UnderlayGeometry.Empty
            : new UnderlayGeometry(parts.SelectMany(p => p.Lines).ToList(), parts.SelectMany(p => p.Texts).ToList())
            {
                Circles = parts.SelectMany(p => p.Circles).ToList(),
                Faces = parts.SelectMany(p => p.Faces).ToList(),
                FaceOpacity = FaceOpacity,
            };
    }
}

/// <summary>
/// Máscaras de lançamento em DWG/DXF (ADR 0038, revisão de 06/12), como o desenho de referência do CYPE 3D: importar,
/// escolher o nível, escalar medindo um elemento, mover a origem, ligar e desligar. Ficam no .reacao (formato 10); cada
/// mudança é um passo do desfazer e a lista se refaz pelo documento.
/// </summary>
public sealed partial class UnderlaysViewModel : Document
{
    private readonly Func<Task<string?>> _pick;
    private readonly Action<ToolMode> _startTool;
    private readonly Func<EditCommand, bool> _execute;
    private readonly Func<double> _defaultElevation;
    private readonly UnderlayLibrary _library;
    private UnderlayRow? _target;

    public UnderlaysViewModel(Localizer l, Func<Task<string?>> pick, Action<ToolMode> startTool, Func<EditCommand, bool> execute,
        Func<double> defaultElevation, UnderlayLibrary library)
    {
        L = l;
        _pick = pick;
        _startTool = startTool;
        _execute = execute;
        _defaultElevation = defaultElevation;
        _library = library;
        Id = "Underlays";
        CanClose = true;
        CanFloat = true;
        Title = l["underlays.title"];
    }

    public Localizer L { get; }

    public ObservableCollection<UnderlayRow> Rows { get; } = [];

    /// <summary>Níveis do modelo (e o térreo, se não houver) para escolher o plano da máscara.</summary>
    public IReadOnlyList<UnderlayPlane> Planes { get; private set; } = [];

    [ObservableProperty]
    private string _error = "";

    /// <summary>Redesenha as máscaras sem mudar o documento (o arquivo do desenho mudou no disco).</summary>
    public Action? Redraw { get; init; }

    /// <summary>Resumo da revisão do IFC de arquitetura (o que mudou desde a versão anterior); vazio fora disso.</summary>
    [ObservableProperty]
    private string _notice = "";

    public bool HasNoRows => Rows.Count == 0;

    /// <summary>Alguma máscara é IFC com faces 3D: mostra o controle de transparência.</summary>
    public bool HasFaces => Rows.Any(r => r.Underlay.Drawing.Faces.Count > 0);

    /// <summary>Opacidade do IFC de fundo na vista 3D, em % (0 = só as linhas da planta).</summary>
    public double FaceOpacity
    {
        get => Math.Round(_library.FaceOpacity * 100);
        set
        {
            var v = Math.Clamp(value, 0, 100) / 100;
            if (Math.Abs(v - _library.FaceOpacity) < 1e-9)
                return;
            _library.FaceOpacity = v;
            OnPropertyChanged();
            OnPropertyChanged(nameof(FaceOpacityText));
            Redraw?.Invoke();
        }
    }

    public string FaceOpacityText => L.Format("underlays.opacity.value", FaceOpacity);

    /// <summary>Refaz a lista pelas máscaras e pelos níveis do documento.</summary>
    public void Refresh(ModelDocument d)
    {
        var items = _library.Of(d);
        while (Rows.Count > items.Count)
            Rows.RemoveAt(Rows.Count - 1);
        for (var i = 0; i < items.Count; i++)
        {
            if (i < Rows.Count)
                Rows[i].Load(items[i].Underlay, items[i].Missing);
            else
            {
                var row = new UnderlayRow(this, items[i].Underlay);
                row.Load(items[i].Underlay, items[i].Missing);
                Rows.Add(row);
            }
        }

        OnPropertyChanged(nameof(HasNoRows));
        OnPropertyChanged(nameof(HasFaces));
        var c = L.Culture;
        Planes = d.Levels.Count == 0
            ? [new UnderlayPlane(L["underlays.plane.ground"], 0)]
            : d.Levels.Select(v => new UnderlayPlane($"{v.Name} ({(v.Elevation >= 0 ? "+" : "")}{v.Elevation.ToString("0.00", c)})", v.Elevation)).ToList();
        OnPropertyChanged(nameof(Planes));
        foreach (var r in Rows)
        {
            r.PlanesChanged();
        }
    }

    [RelayCommand]
    private async Task Import()
    {
        if (await _pick() is not { } path)
            return;
        // IFC com mais de um pavimento: primeiro a escolha dos pavimentos, depois a importação.
        if (Path.GetExtension(path).Equals(".ifc", StringComparison.OrdinalIgnoreCase)
            && !Rows.Any(r => Path.GetFullPath(r.Underlay.Path).Equals(Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase)))
        {
            try
            {
                _library.Load(path, out _);
            }
            catch (Exception e)
            {
                Error = L.Format("underlays.error.read", Path.GetFileName(path), e.Message);
                return;
            }

            if (_library.Storeys(path) is { Count: > 1 } storeys)
            {
                _pendingPath = path;
                PendingStoreys.Clear();
                foreach (var st in storeys)
                    PendingStoreys.Add(new StoreyChoice(st.Name, L.Format("underlays.storey", st.Name, st.Elevation)));
                OnPropertyChanged(nameof(HasPendingStoreys));
                return;
            }
        }

        Import(path);
    }

    private string? _pendingPath;

    /// <summary>Pavimentos do IFC escolhido, para marcar quais viram máscara (todos marcados de início).</summary>
    public ObservableCollection<StoreyChoice> PendingStoreys { get; } = [];

    public bool HasPendingStoreys => _pendingPath is not null;

    [RelayCommand]
    private void ConfirmStoreys()
    {
        if (_pendingPath is not { } path)
            return;
        var chosen = PendingStoreys.Where(c => c.Chosen).Select(c => c.Name).ToHashSet(StringComparer.Ordinal);
        CancelStoreys();
        if (chosen.Count == 0)
        {
            Error = L["underlays.storeys.none"];
            return;
        }

        Import(path, chosen);
    }

    [RelayCommand]
    private void CancelStoreys()
    {
        _pendingPath = null;
        PendingStoreys.Clear();
        OnPropertyChanged(nameof(HasPendingStoreys));
    }

    /// <summary>Lê o arquivo e acrescenta a máscara no nível padrão (o da planta ativa, ou o térreo).</summary>
    public UnderlayRow? Import(string path, IReadOnlySet<string>? storeyNames = null)
    {
        try
        {
            // IFC revisado: o mesmo arquivo já é máscara (relê e compara com a leitura anterior) ou outro IFC já é (compara com ele).
            var isIfc = Path.GetExtension(path).Equals(".ifc", StringComparison.OrdinalIgnoreCase);
            var same = isIfc && Rows.Any(r => Path.GetFullPath(r.Underlay.Path).Equals(Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase));
            var previous = isIfc && !same
                ? Rows.Select(r => r.Underlay.Path).LastOrDefault(p => Path.GetExtension(p).Equals(".ifc", StringComparison.OrdinalIgnoreCase))
                : null;
            var drawing = _library.Load(path, out _);
            var revision = same ? _library.Revision(path) : previous is not null ? _library.CompareWith(path, previous) : null;
            Notice = revision is null ? "" : revision.IsEmpty ? L["underlays.revision.none"]
                : L.Format("underlays.revision", revision.Added.Count, revision.Changed.Count, revision.Removed.Count);
            if (same)
            {
                Redraw?.Invoke();
                Error = "";
                return Rows.LastOrDefault(r => Path.GetFullPath(r.Underlay.Path).Equals(Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase));
            }

            drawing = _library.Load(path, out _);
            // IFC com pavimentos: uma máscara por pavimento, na cota dele, só com as camadas dele (as sem pavimento vão na de baixo).
            var storeys = _library.Storeys(path).Where(s => drawing.Layers.Any(l => l.StartsWith(IfcPlan.Layer(s.Name, ""), StringComparison.Ordinal))).ToList();
            var all = storeys;
            if (storeyNames is not null)
                storeys = storeys.Where(s => storeyNames.Contains(s.Name)).ToList();
            var added = storeys.Count == 0
                ? [Underlay.Create(Rows.Count + 1, path, drawing, _defaultElevation()).ToModel()]
                : storeys.Select((s, i) => (Underlay.Create(Rows.Count + 1 + i, path, drawing, s.Elevation) with
                {
                    // Os eixos das paredes entram ocultos: servem ao encaixe e à proposta de estrutura, não à leitura da planta.
                    // O mobiliário também: só enche a planta e o 3D (no Duplex são 8 mil faces de 12 mil); volta pelas camadas.
                    HiddenLayers = drawing.Layers.Where(l => l.EndsWith(IfcPlan.AxesLayer, StringComparison.Ordinal)
                        || l.EndsWith(IfcPlan.Layer("", "IfcFurnishingElement"), StringComparison.Ordinal)
                        || (!l.StartsWith(IfcPlan.Layer(s.Name, ""), StringComparison.Ordinal)
                            && (i > 0 || all.Any(o => l.StartsWith(IfcPlan.Layer(o.Name, ""), StringComparison.Ordinal))))).ToHashSet(StringComparer.OrdinalIgnoreCase),
                }).ToModel()).ToList();
            if (!_execute(UnderlayEdits.AddMany(added)))
                return null;
            Error = drawing.Segments.Count == 0 ? L["underlays.error.empty"] : "";
            // Avisos da leitura do IFC (o que ficou de fora do corte) vão junto do resumo, para o usuário saber o que falta no fundo.
            if (_library.Warnings(path) is { Count: > 0 } warnings)
                Notice = (Notice + " " + L.Format("underlays.warnings", warnings.Count, string.Join(" · ", warnings.Take(5)) + (warnings.Count > 5 ? " …" : ""))).Trim();
            return Rows.LastOrDefault();
        }
        catch (Exception e)
        {
            Error = L.Format("underlays.error.read", Path.GetFileName(path), e.Message);
            return null;
        }
    }

    /// <summary>
    /// Entrega a proposta ao quadro de propostas (o mesmo do assistente), com o nome de quem propõe (propor de novo troca a
    /// pendente do mesmo nome), o pavimento e o tipo de cada operação; devolve o
    /// erro, ou nulo se entrou.
    /// </summary>
    public Func<string, IReadOnlyList<Reacao.Editor.Assistant.ProposalOperation>, string, IReadOnlyList<IReadOnlyList<string>>, string?>? Propose { get; init; }

    /// <summary>Documento aberto, para a proposta não repetir barras que já existem.</summary>
    public Func<ModelDocument>? Document { get; init; }

    /// <summary>Abre a conferência das seções (calcula, verifica e sugere a seção das peças de concreto que reprovam).</summary>
    public Action? ReviewSections { get; init; }

    /// <summary>Rodada opcional depois de aprovar a proposta: só com barras no modelo.</summary>
    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void ReviewStructure() => ReviewSections?.Invoke();

    /// <summary>
    /// Proposta de pilares, vigas e lajes pelos eixos das paredes do último IFC de arquitetura importado (pavimentos com a
    /// máscara ligada). Nada entra no modelo: a proposta vai para o quadro de propostas, onde se aprova por pavimento, por tipo
    /// ou item a item.
    /// </summary>
    [RelayCommand]
    public void ProposeStructure()
    {
        var ifc = Rows.LastOrDefault(r => Path.GetExtension(r.Underlay.Path).Equals(".ifc", StringComparison.OrdinalIgnoreCase));
        if (ifc is null || Propose is null || Document is null || _library.Plan(ifc.Underlay.Path) is not { } plan)
        {
            Error = L["underlays.structure.noIfc"];
            return;
        }

        if (!(MaxSpan is >= 1 and <= 20))
        {
            Error = L["underlays.structure.span"];
            return;
        }

        var path = Path.GetFullPath(ifc.Underlay.Path);
        var shown = Rows.Where(r => r.Visible && Path.GetFullPath(r.Underlay.Path) == path)
            .SelectMany(r => plan.Storeys.Where(s => r.Underlay.Drawing.Layers.Any(l => l.StartsWith(IfcPlan.Layer(s.Name, ""), StringComparison.Ordinal)
                && !r.Underlay.HiddenLayers.Contains(l)))).Select(s => s.Name).ToHashSet();
        var preSize = !FixedSections && !SteelStructure;
        // pré-dimensionado: a viga fica embutida sobre portas e janelas (pilar a mais no meio da parede, fora dos vãos)
        FillWallTypes(path, plan, shown);
        var choice = new Reacao.Editor.Assistant.IfcStructureChoice(ColumnSection, BeamSection, StructureMaterial,
            Reacao.Editor.Assistant.IfcStructureChoice.Concrete.SlabThickness, Reacao.Editor.Assistant.IfcStructureChoice.Concrete.SlabMaterial) { ThinColumns = ThinColumns };
        // pré-dimensionado: o pilar sai de porta e janela pela meia largura dele, da primeira proposta
        IfcStructureLayout Lay(IfcPlan p) => Reacao.Editor.Assistant.IfcStructureProposal.Layout(half => IfcStructureLayout.Propose(p, maxSpan: MaxSpan,
            storeys: shown.Count > 0 ? shown : null, spanFor: preSize ? Reacao.Editor.Assistant.IfcStructureProposal.SpanFor : null,
            structural: StructuralRule(p), jambHalf: half), preSize, choice);
        var layout = Lay(plan);
        // Arquitetura revisada com estrutura já lançada: só o que mudou, sem mexer no que o usuário editou.
        var doc = Document();
        var previous = doc.Members.Count > 0 ? _library.PreviousPlan(ifc.Underlay.Path) : null;
        var sizing = new List<string>();
        var (ops, items) = previous is not null
            ? Reacao.Editor.Assistant.IfcStructureProposal.Revision(doc, Lay(previous), layout, choice, preSize, ProposeSlabs, warnings: sizing)
            : Reacao.Editor.Assistant.IfcStructureProposal.Build(doc, layout, choice, preSize, ProposeSlabs, warnings: sizing);
        if (previous is not null && ops.Count == 0)
        {
            Error = "";
            Notice = L["underlays.structure.unchanged"];
            return;
        }

        if (layout.Columns.Count == 0 || ops.Count == 0)
        {
            Error = L["underlays.structure.none"];
            return;
        }

        var tags = items.Select(i => (IReadOnlyList<string>)[i.Storey, L["underlays.structure.kind." + i.Kind]]).ToList();
        var slabCount = ProposeSlabs ? layout.Slabs.Count : 0;
        var why = preSize
            ? L.Format("underlays.structure.whyPre", layout.Columns.Count, layout.Beams.Count, slabCount, StructureMaterial, MaxSpan)
            : L.Format("underlays.structure.why", layout.Columns.Count, layout.Beams.Count, slabCount, ColumnSection, BeamSection, StructureMaterial, MaxSpan);
        // pilares em porta ou janela sem saída ficam no quadro da proposta, para o usuário decidir cada um ao aprovar
        if (layout.InOpeningsText() is { } stuck)
            why += "\n\n" + stuck;
        var error = Propose(Reacao.Editor.Assistant.IfcStructureProposal.Client, ops, why, tags);
        Error = error ?? "";
        if (error is null)
            Notice = string.Join(" ", [previous is not null
                ? L.Format("underlays.structure.revised", ops.Count(o => o is Reacao.Editor.Assistant.AddMemberOp or Reacao.Editor.Assistant.PlateOp),
                    ops.OfType<Reacao.Editor.Assistant.RemoveOp>().Sum(r => (r.Barras?.Count ?? 0) + (r.Lajes?.Count ?? 0)))
                : L.Format("underlays.structure.sent", layout.Columns.Count, layout.Beams.Count, slabCount), .. layout.Warnings, .. sizing]);
    }

    /// <summary>Material de cada tipo de parede na carga (aparece depois da primeira proposta; trocar e propor de novo).</summary>
    public ObservableCollection<WallLoadChoice> WallLoadTypes { get; } = [];

    public bool HasWallLoadTypes => WallLoadTypes.Count > 0;

    /// <summary>Revestimento por face incluído na espessura do IFC (0, 1 ou 2 cm).</summary>
    [ObservableProperty]
    private int _wallCoating = 2;

    /// <summary>Tira a área de portas e janelas do peso das paredes.</summary>
    [ObservableProperty]
    private bool _deductOpenings;

    /// <summary>
    /// Peso das paredes do último IFC (pavimentos com a máscara ligada) nas vigas e lajes que já estão no modelo, pelo quadro
    /// de propostas. O material começa pelo nome do tipo e se troca na lista.
    /// </summary>
    [RelayCommand]
    public void ProposeWallLoads()
    {
        Notice = "";
        var path = Rows.LastOrDefault(r => Path.GetExtension(r.Underlay.Path).Equals(".ifc", StringComparison.OrdinalIgnoreCase))?.Underlay.Path;
        if (path is null || Propose is null || Document is null || _library.Plan(path) is not { } plan)
        {
            Error = L["underlays.structure.noIfc"];
            return;
        }

        var full = Path.GetFullPath(path);
        var (storeys, place) = Reacao.Editor.Assistant.IfcWallLoads.Masks(plan, Rows.Where(r => Path.GetFullPath(r.Underlay.Path) == full).Select(r => r.Underlay.ToModel()));
        var walls = plan.Walls.Where(w => storeys.Contains(w.Storey)).ToList();
        var doc = Document();
        if (doc.Members.Count == 0 && doc.Plates.Count == 0)
        {
            Error = L["underlays.wallLoads.noModel"];
            return;
        }

        var kept = WallLoadTypes.ToDictionary(t => t.Key, t => t.Material);
        WallLoadTypes.Clear();
        foreach (var g in walls.GroupBy(Reacao.Editor.Assistant.IfcWallLoads.TypeOf).OrderByDescending(g => g.Count()))
        {
            var choice = new WallLoadChoice(g.Key, L.Format("underlays.walls.type", g.Key, g.Count(), string.Join(", ", g.Select(w => w.Storey).Distinct())), L["underlays.wallLoads.none"]);
            var wanted = kept.TryGetValue(g.Key, out var before) ? before?.Id : Reacao.Editor.Assistant.IfcWallLoads.Default(g.First()).Id;
            choice.Selected = choice.Options.First(o => o.Value?.Id == wanted);
            WallLoadTypes.Add(choice);
        }

        OnPropertyChanged(nameof(HasWallLoadTypes));
        var material = WallLoadTypes.ToDictionary(t => t.Key, t => t.Material);
        var (ops, levels, warnings) = Reacao.Editor.Assistant.IfcWallLoads.Build(doc, plan,
            new(w => material[Reacao.Editor.Assistant.IfcWallLoads.TypeOf(w)], WallCoating, DeductOpenings), storeys, place);
        if (ops.Count == 0)
        {
            // sem parede apoiada em nada é erro; com o modelo já carregado por estas paredes, só um recado
            var loaded = doc.LoadCases.Any(c => c.Name.Equals(Reacao.Editor.Assistant.IfcWallLoads.CaseName, StringComparison.OrdinalIgnoreCase) && c.Loads.Count > 0);
            Error = loaded ? "" : L["underlays.wallLoads.nothing"];
            Notice = string.Join(" ", [.. loaded ? [L["underlays.wallLoads.unchanged"]] : Array.Empty<string>(), .. warnings]);
            return;
        }

        var why = L.Format("underlays.wallLoads.why", string.Join("; ", WallLoadTypes.Where(t => t.Material is not null).Select(t =>
        {
            var thickness = walls.First(w => Reacao.Editor.Assistant.IfcWallLoads.TypeOf(w) == t.Key).Thickness;
            var (weight, basis) = t.Material!.Weight(thickness, WallCoating);
            return $"{t.Key}: {t.Material.Name}, {weight.ToString("0.##", L.Culture)} kN/m² ({basis})";
        })), DeductOpenings ? L["underlays.wallLoads.whyOpenings"] : L["underlays.wallLoads.whyFull"]);
        Error = Propose(Reacao.Editor.Assistant.IfcWallLoads.Client, ops, why, levels.Select(s => (IReadOnlyList<string>)[s, L["underlays.wallLoads.kind"]]).ToList()) ?? "";
        if (Error.Length == 0)
            Notice = string.Join(" ", [L.Format("underlays.wallLoads.sent", ops.Sum(o => o.Vigas.Count), ops.Sum(o => o.Lajes.Count), ops.Count), .. warnings]);
    }

    /// <summary>Seleciona e mostra a peça na vista; quem abre o painel preenche.</summary>
    public Action<IReadOnlyList<Reacao.Core.Diagnostics.EntityRef>>? SelectEntities { get; set; }

    /// <summary>Folga da conferência com a arquitetura (cm).</summary>
    [ObservableProperty]
    private decimal? _clashTolerance = (decimal)(ArchitectureInterference.DefaultTolerance * 100);

    /// <summary>Altura livre mínima sob a viga fora de parede (m).</summary>
    [ObservableProperty]
    private decimal? _clashHeadroom = (decimal)ArchitectureInterference.DefaultHeadroom;

    /// <summary>Interferências da última conferência, das portas e janelas para as saliências.</summary>
    public ObservableCollection<InterferenceRow> Clashes { get; } = [];

    [ObservableProperty]
    private string _clashSummary = "";

    /// <summary>Pilares e vigas do modelo contra as paredes, portas e janelas do último IFC (pavimentos com a máscara ligada).</summary>
    [RelayCommand]
    public void CheckArchitecture()
    {
        Clashes.Clear();
        ClashSummary = "";
        Error = "";
        var path = Rows.LastOrDefault(r => Path.GetExtension(r.Underlay.Path).Equals(".ifc", StringComparison.OrdinalIgnoreCase))?.Underlay.Path;
        if (path is null || Document is null || _library.Plan(path) is not { } plan)
        {
            Error = L["underlays.structure.noIfc"];
            return;
        }

        var doc = Document();
        if (doc.Members.Count == 0)
        {
            Error = L["underlays.clash.noModel"];
            return;
        }

        var full = Path.GetFullPath(path);
        var (storeys, place) = Reacao.Editor.Assistant.IfcWallLoads.Masks(plan, Rows.Where(r => Path.GetFullPath(r.Underlay.Path) == full).Select(r => r.Underlay.ToModel()));
        var (items, warnings) = ArchitectureInterference.Find(doc, plan, storeys, place, (double)(ClashTolerance ?? 2) / 100, (double)(ClashHeadroom ?? 0));
        string N(double v, string f = "0.##") => v.ToString(f, L.Culture);
        foreach (var i in items)
        {
            var size = i.Kind == InterferenceKind.LowBeam ? N(i.Size) : N(i.Size * 100, "0.#");
            var text = L.Format("underlays.clash." + i.Kind, i.Name, size, N(i.Opening?.Width ?? 0), N(i.Opening?.Height ?? 0), i.Storey);
            Clashes.Add(new InterferenceRow(i, text, new RelayCommand(() => SelectEntities?.Invoke([new(Reacao.Core.Diagnostics.EntityKind.Member, i.Member)]))));
        }

        ClashSummary = string.Join(" ", [items.Count == 0 ? L.Format("underlays.clash.none", string.Join(", ", storeys)) : L.Format("underlays.clash.count", items.Count), .. warnings]);
    }

    /// <summary>
    /// Tipos de parede do IFC (pelo nome do tipo, ou pela espessura) com a caixa "leva estrutura": vem marcada pela regra da
    /// frente IFC (portante, externa grossa) e o usuário troca; "Propor estrutura" de novo refaz a proposta com a escolha.
    /// </summary>
    public ObservableCollection<WallTypeChoice> WallTypes { get; } = [];

    public bool HasWallTypes => WallTypes.Count > 0;

    private string? _wallTypesOf;

    private void FillWallTypes(string path, IfcPlan plan, IReadOnlyCollection<string> shown)
    {
        var walls = plan.Walls.Where(w => shown.Count == 0 || shown.Contains(w.Storey)).ToList();
        var key = path + "|" + string.Join(",", shown.Order());
        if (_wallTypesOf == key && WallTypes.Count > 0)
            return;
        var rule = IfcStructureLayout.Structural(plan);
        var kept = WallTypes.ToDictionary(t => t.Key, t => t.Included);
        WallTypes.Clear();
        foreach (var g in walls.GroupBy(Reacao.Editor.Assistant.IfcWallLoads.TypeOf).OrderByDescending(g => g.Count()))
        {
            var byRule = g.Count(rule) * 2 >= g.Count();
            var label = L.Format("underlays.walls.type", g.Key, g.Count(), string.Join(", ", g.Select(w => w.Storey).Distinct()));
            WallTypes.Add(new WallTypeChoice(g.Key, label, byRule) { Included = kept.GetValueOrDefault(g.Key, byRule) });
        }

        _wallTypesOf = key;
        OnPropertyChanged(nameof(HasWallTypes));
    }

    /// <summary>A regra da frente IFC, trocada nos tipos que o usuário mudou.</summary>
    private Func<IfcPlanWall, bool> StructuralRule(IfcPlan plan)
    {
        var rule = IfcStructureLayout.Structural(plan);
        var changed = WallTypes.Where(t => t.Included != t.ByRule).ToDictionary(t => t.Key, t => t.Included);
        return w => changed.TryGetValue(Reacao.Editor.Assistant.IfcWallLoads.TypeOf(w), out var on) ? on : rule(w);
    }

    /// <summary>Seções e material da proposta de estrutura (a tela pode trocar antes de propor).</summary>
    [ObservableProperty]
    private string _columnSection = Reacao.Editor.Assistant.IfcStructureChoice.Concrete.Column;

    [ObservableProperty]
    private string _beamSection = Reacao.Editor.Assistant.IfcStructureChoice.Concrete.Beam;

    [ObservableProperty]
    private string _structureMaterial = Reacao.Editor.Assistant.IfcStructureChoice.Concrete.Material;

    /// <summary>Maior vão entre pilares sobre a mesma parede (m): acima dele entra pilar no meio.</summary>
    [ObservableProperty]
    private double _maxSpan = 5.0;

    /// <summary>Lajes nos panos fechados por vigas.</summary>
    [ObservableProperty]
    private bool _proposeSlabs = true;

    /// <summary>
    /// Pilar de 14 a 18 cm embutido na parede fina, com γn (NBR 6118, 13.2.3); desligado, lado mínimo de 19 cm
    /// (<see cref="Reacao.Editor.Assistant.IfcStructureChoice.ThinColumns"/>).
    /// </summary>
    [ObservableProperty]
    private bool _thinColumns = true;

    /// <summary>
    /// Seções iguais para todos (as dos campos) no lugar do pré-dimensionamento peça a peça; em aço as seções são sempre as
    /// dos campos (a troca pelo mais leve vem depois de calcular).
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowSections))]
    private bool _fixedSections;

    /// <summary>Estrutura em aço: troca seções e material de partida pelos perfis W do catálogo (a troca pelo mais leve vem depois de calcular).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowSections))]
    private bool _steelStructure;

    /// <summary>Os campos de seção só aparecem quando valem: seções fixas ou aço.</summary>
    public bool ShowSections => FixedSections || SteelStructure;

    partial void OnSteelStructureChanged(bool value)
    {
        var c = value ? Reacao.Editor.Assistant.IfcStructureChoice.Steel : Reacao.Editor.Assistant.IfcStructureChoice.Concrete;
        (ColumnSection, BeamSection, StructureMaterial) = (c.Column, c.Beam, c.Material);
    }

    internal void Start(UnderlayRow row, ToolMode tool)
    {
        _target = row;
        _startTool(tool);
    }

    /// <summary>Os dois pontos da ferramenta de medir ou de mover chegaram.</summary>
    public void PointsPicked(ToolMode tool, Vec3[] p)
    {
        if (_target is not { } row || !Rows.Contains(row))
            return;
        if (tool == ToolMode.UnderlayMeasure)
        {
            row.Measure = (p[0], p[1]);
            var d = new Vec3(p[1].X - p[0].X, p[1].Y - p[0].Y, 0).Length;
            row.MeasuredText = L.Format("underlays.measured", d.ToString("0.###", L.Culture));
            row.HasMeasure = true;
        }
        else
        {
            row.Set(row.Underlay.MovedTo(p[0], p[1]));
        }
    }

    internal void Remove(UnderlayRow row) => _execute(UnderlayEdits.Remove(Rows.IndexOf(row)));

    internal void Replace(UnderlayRow row, Underlay u) => _execute(UnderlayEdits.Replace(Rows.IndexOf(row), u.ToModel()));
}

/// <summary>Uma interferência com a arquitetura na lista; o clique mostra a peça.</summary>
public sealed record InterferenceRow(Interference Item, string Text, IRelayCommand Show);

/// <summary>Um tipo de parede do IFC na escolha de quais levam estrutura.</summary>
public sealed partial class WallTypeChoice(string key, string label, bool byRule) : ObservableObject
{
    public string Key { get; } = key;

    public string Label { get; } = label;

    /// <summary>O que a regra da frente IFC diz (a maioria das paredes do tipo).</summary>
    public bool ByRule { get; } = byRule;

    [ObservableProperty]
    private bool _included;
}

/// <summary>Um tipo de parede do IFC e o material dele na carga; sem material, a parede não vira carga.</summary>
public sealed partial class WallLoadChoice(string key, string label, string none) : ObservableObject
{
    public string Key { get; } = key;

    public string Label { get; } = label;

    public IReadOnlyList<Choice<Reacao.Editor.Assistant.WallMaterial?>> Options { get; } =
        [new(none, null), .. Reacao.Editor.Assistant.IfcWallLoads.Materials.Select(m => new Choice<Reacao.Editor.Assistant.WallMaterial?>(m.Name, m))];

    [ObservableProperty]
    private Choice<Reacao.Editor.Assistant.WallMaterial?>? _selected;

    public Reacao.Editor.Assistant.WallMaterial? Material => Selected?.Value;
}

/// <summary>Um pavimento do IFC na escolha antes de importar.</summary>
public sealed partial class StoreyChoice(string name, string label) : ObservableObject
{
    public string Name { get; } = name;

    public string Label { get; } = label;

    [ObservableProperty]
    private bool _chosen = true;
}
