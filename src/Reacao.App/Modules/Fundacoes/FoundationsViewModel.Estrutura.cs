using CommunityToolkit.Mvvm.ComponentModel;
using Reacao.App.ViewModels.Panes;
using Reacao.Codes.Design;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Reacao.Editor.Scene;

namespace Reacao.App.Modules.Fundacoes;

/// <summary>
/// A edificação em 3D dentro da janela (pedido do João, 27/12): só os apoios respondem ao clique, pintados pela situação
/// da fundação de cada um.
/// </summary>
public sealed partial class FoundationsViewModel
{
    private const uint Atende = 0xFF2FD07A, NaoAtende = 0xFFFF6B5E, SemVerificar = 0xFFF4B63F, SemFundacao = 0xFF8A94A3;

    /// <summary>Raio do clique em volta de um apoio sem fundação, em pontos da tela.</summary>
    private const double PickRadius = 18;

    /// <summary>Vista 3D da edificação; nula fora da janela principal.</summary>
    public ViewDocumentViewModel? Structure { get; private set; }

    /// <summary>Com a janela fechada, a vista e as cores não acompanham as edições do modelo.</summary>
    public bool IsOpen { get; set; }

    /// <summary>Apoio sob o cursor: nó, fundação e situação.</summary>
    [ObservableProperty] private string _hoverNote = "";

    /// <summary>Verificação das fundações gravadas em segundo plano, para as cores (os testes esperam por ela).</summary>
    public Task StatusWork { get; private set; } = Task.CompletedTask;

    private IReadOnlyDictionary<int, FoundationCheck> _status = new Dictionary<int, FoundationCheck>();
    private Dictionary<int, (int Strip, CheckStatus Status)> _strips = []; // apoios na base de parede com sapata corrida
    private (IReadOnlyList<Foundation> Foundations, IReadOnlyList<StripFooting> Strips, WeakReference<ResultSet> Results)? _statusOf;
    private ModelDocument? _drawn;
    private int _statusRun;

    public void AttachStructure(ViewDocumentViewModel view)
    {
        Structure = view;
        view.NodePicker = PickNode;
        view.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ViewDocumentViewModel.Hover))
                HoverNote = view.Hover is { } h ? Describe(h.Id) : "";
        };
    }

    /// <summary>O cálculo mudou: as cores e, sem esforços na tela, as reações do nó escolhido.</summary>
    public void ResultsChanged()
    {
        if (!IsOpen)
            return;
        RefreshStatus();
        if (Loads.Count == 0 && SelectedSaved is { } s)
            Show(s.Value);
    }

    private void RefreshStructure()
    {
        if (!IsOpen || Structure is not { } view)
            return;
        if (!ReferenceEquals(_drawn, _document))
        {
            view.SetDocument(_document, refit: _drawn is null);
            _drawn = _document;
        }

        RefreshStatus();
    }

    private void RefreshStatus()
    {
        if (Structure is null)
            return;
        var set = _results();
        if (_statusOf is { } of && ReferenceEquals(of.Foundations, _document.Foundations) && ReferenceEquals(of.Strips, _document.StripFootings) && of.Results.TryGetTarget(out var seen) && ReferenceEquals(seen, set))
        {
            Paint(); // um apoio novo ou apagado muda os pontos sem mudar as verificações
            return;
        }

        _statusOf = (_document.Foundations, _document.StripFootings, new(set));
        _status = new Dictionary<int, FoundationCheck>();
        _strips = [];
        Paint();
        var run = ++_statusRun;
        if (set.Model is not null && _document.Foundations.Count + _document.StripFootings.Count > 0)
            StatusWork = CheckAllAsync(run, _document, set);
    }

    private async Task CheckAllAsync(int run, ModelDocument document, ResultSet set)
    {
        IReadOnlyList<FoundationCheck> checks;
        Dictionary<int, (int, CheckStatus)> strips;
        try
        {
            (checks, strips) = await Task.Run(() =>
            {
                var model = ModelBridge.ToModel(document);
                var results = StripFootingChecks.Run(model, set).ToDictionary(c => c.Footing.Id, c => c.Result.Status);
                return (FoundationChecks.Run(model, set), StripFootingChecks.FoundedNodes(model).ToDictionary(x => x.Key, x => (x.Value, results[x.Value])));
            });
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException)
        {
            return; // modelo que o núcleo recusa: os apoios ficam "sem verificar", e Verificar diz por quê
        }

        if (run != _statusRun)
            return;
        _status = checks.ToDictionary(c => c.Foundation.Id);
        _strips = strips;
        Paint();
    }

    private void Paint()
    {
        var colors = _document.Supports.Keys.ToDictionary(n => n, n => _strips.TryGetValue(n, out var strip) ? Color(strip.Status) : SemFundacao);
        foreach (var f in _document.Foundations)
        {
            foreach (var c in f.Columns)
                colors[c.Node] = !_status.TryGetValue(f.Id, out var check) ? SemVerificar
                    : Color(check.Result.Status);
        }

        static uint Color(CheckStatus status) => status switch { CheckStatus.Ok => Atende, CheckStatus.Fails => NaoAtende, _ => SemVerificar };

        Structure!.Display.NodeColorOverride = colors;
    }

    /// <summary>Texto do apoio na vista: nó, fundação e o maior aproveitamento.</summary>
    private string Describe(int node)
    {
        if (_document.Foundations.FirstOrDefault(f => f.Columns.Any(c => c.Node == node)) is not { } f)
            return _strips.TryGetValue(node, out var strip) ? _l.Format("foundations.hover.strip", node, strip.Strip) : _l.Format("foundations.hover.none", node);
        var what = _l.Format("foundations.headline", node, KindName(f.Kind), Size(f));
        return !_status.TryGetValue(f.Id, out var check) || check.Result.Checks.Count == 0 ? what
            : _l.Format("foundations.hover.checked", what, Ratio(check.Result.Utilization));
    }

    private string Size(Foundation f) => $"{Num(f.A)} × {Num(f.B)} × {Num(f.H)} m";

    private string Ratio(double u) => double.IsFinite(u) ? u.ToString("0.00", _l.Culture) : "∞";

    /// <summary>
    /// Apoio do ponto da tela: o pilar da fundação sob o cursor (a da frente) ou, sem fundação ali, o apoio mais perto.
    /// </summary>
    private int? PickNode(Vec2 at)
    {
        var view = Structure!;
        var (w, h) = view.Viewport;
        (Vec2 P, double Depth, bool Visible) Project(Vec3 p) => view.Camera.Project(p, w, h);
        double? Distance(int node) => _document.Nodes.TryGetValue(node, out var n) && Project(new Vec3(n.X, n.Y, n.Z)) is { Visible: true } p ? (p.P - at).Length : null;

        int? hit = null;
        var front = double.MaxValue;
        foreach (var face in view.Scene.FoundationFaces)
        {
            var pts = face.Corners.Select(Project).ToArray();
            if (pts.All(p => p.Visible) && pts.Average(p => p.Depth) is var depth && depth < front && Inside(pts, at))
                (hit, front) = (face.SolidId, depth);
        }

        if (hit is { } id && _document.Foundations.FirstOrDefault(f => f.Id == id) is { } found)
            return found.Columns.MinBy(c => Distance(c.Node) ?? double.MaxValue)!.Node;
        var near = _document.Supports.Keys.Select(n => (Node: n, D: Distance(n) ?? double.MaxValue)).Where(x => x.D <= PickRadius).ToList();
        return near.Count > 0 ? near.MinBy(x => x.D).Node : null;
    }

    // Regra par-ímpar.
    private static bool Inside((Vec2 P, double Depth, bool Visible)[] poly, Vec2 at)
    {
        var inside = false;
        for (int i = 0, j = poly.Length - 1; i < poly.Length; j = i++)
        {
            var (a, b) = (poly[i].P, poly[j].P);
            if (a.Y > at.Y != b.Y > at.Y && at.X < (b.X - a.X) * (at.Y - a.Y) / (b.Y - a.Y) + a.X)
                inside = !inside;
        }

        return inside;
    }
}
