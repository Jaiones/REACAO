using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dock.Model.Mvvm.Controls;
using Reacao.App.Localization;
using Reacao.Editor.Document;
using Reacao.Editor.Scene;
using Reacao.Editor.Underlays;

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

    internal void Set(Underlay u)
    {
        Underlay = u;
        Sync();
        _owner.Changed();
    }

    partial void OnVisibleChanged(bool value)
    {
        if (!_loading)
            Set(Underlay with { Visible = value });
    }

    partial void OnScaleTextChanged(string value)
    {
        if (!_loading && double.TryParse(value, NumberStyles.Float, _owner.L.Culture, out var s) && s > 0 && double.IsFinite(s))
            Set(Underlay with { Scale = s });
    }

    partial void OnElevationTextChanged(string value)
    {
        if (!_loading && double.TryParse(value, NumberStyles.Float, _owner.L.Culture, out var z) && double.IsFinite(z))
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
        if (Measure is not { } m || !double.TryParse(RealLength, NumberStyles.Float, _owner.L.Culture, out var meters) || !(meters > 0))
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
/// Máscaras de lançamento em DWG/DXF (ADR 0038, revisão de 06/12), como o desenho de referência do CYPE 3D: importar,
/// escolher o nível, escalar medindo um elemento, mover a origem, ligar e desligar. Estado de tela, fora do cálculo.
/// </summary>
public sealed partial class UnderlaysViewModel : Document
{
    private readonly Func<Task<string?>> _pick;
    private readonly Action<ToolMode> _startTool;
    private readonly Action _changed;
    private readonly Func<double> _defaultElevation;
    private UnderlayRow? _target;
    private int _nextId = 1;

    public UnderlaysViewModel(Localizer l, Func<Task<string?>> pick, Action<ToolMode> startTool, Action changed, Func<double> defaultElevation)
    {
        L = l;
        _pick = pick;
        _startTool = startTool;
        _changed = changed;
        _defaultElevation = defaultElevation;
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

    public bool HasNoRows => Rows.Count == 0;

    /// <summary>Atualiza a lista de níveis quando o documento muda.</summary>
    public void Refresh(ModelDocument d)
    {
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

    /// <summary>Linhas e textos visíveis de todas as máscaras (camadas escondidas ficam de fora), no modelo.</summary>
    public UnderlayGeometry Geometry()
    {
        var parts = Rows.Where(r => r.Underlay.Visible).Select(r => r.Underlay.Geometry()).ToList();
        return new UnderlayGeometry(parts.SelectMany(p => p.Lines).ToList(), parts.SelectMany(p => p.Texts).ToList());
    }

    [RelayCommand]
    private async Task Import()
    {
        if (await _pick() is { } path)
            Import(path);
    }

    /// <summary>Lê o arquivo e acrescenta a máscara no nível padrão (o da planta ativa, ou o térreo).</summary>
    public UnderlayRow? Import(string path)
    {
        try
        {
            var drawing = DwgDrawing.Read(path);
            var row = new UnderlayRow(this, Underlay.Create(_nextId++, path, drawing, _defaultElevation()));
            Rows.Add(row);
            Error = drawing.Segments.Count == 0 ? L["underlays.error.empty"] : "";
            OnPropertyChanged(nameof(HasNoRows));
            Changed();
            return row;
        }
        catch (Exception e)
        {
            Error = L.Format("underlays.error.read", Path.GetFileName(path), e.Message);
            return null;
        }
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

    internal void Remove(UnderlayRow row)
    {
        Rows.Remove(row);
        OnPropertyChanged(nameof(HasNoRows));
        Changed();
    }

    internal void Changed() => _changed();
}
