using Reacao.Editor.Results;

namespace Reacao.App.ViewModels;

// Vista 3D das tensões normais elásticas nas barras (aba Resultados), em arquivo próprio.
public sealed partial class MainWindowViewModel
{
    private bool _stressWatch;

    /// <summary>As barras estão pintadas pela tensão normal do estado escolhido.</summary>
    public bool StressView => Display.StressLegend is not null;

    /// <summary>Liga ou desliga a vista das tensões; ligada, acompanha o estado escolhido na barra de resultados.</summary>
    public void ToggleStresses()
    {
        if (StressView)
        {
            Display.StressLegend = null;
            Display.MemberColorOverride = null;
            Display.PlateColorOverride = null;
            Display.MemberHoverNotes = null;
            ResultsView.DesignView = false;
            return;
        }

        if (!_stressWatch)
        {
            _stressWatch = true;
            ResultsView.PropertyChanged += (_, e) =>
            {
                if (StressView && e.PropertyName == nameof(ResultsDisplay.SelectedState))
                    ShowStresses();
            };
        }

        ShowStresses();
    }

    private void ShowStresses()
    {
        if (ResultsView.Current is not { } state)
            return;
        var stresses = MemberStresses.Of(Reacao.Editor.Document.ModelBridge.ToModel(Session.Document), state);
        var max = stresses.Count == 0 ? 0 : stresses.Max(s => Math.Max(s.Tension, -s.Compression));
        if (!(max > 0))
        {
            Message = _l["stress.none"];
            return;
        }

        var c = _l.Culture;
        if (LoadLibrary is { } loads)
            loads.Paint = false; // uma pintura de cada vez
        Display.StressLegend = max;
        Display.MemberHoverNotes = stresses.ToDictionary(s => s.Member, s => _l.Format("stress.hover", s.Member,
            (s.Tension / 1000).ToString("0.#", c), (s.Compression / 1000).ToString("0.#", c)));
        Display.PlateColorOverride = null;
        Display.MemberColorOverride = stresses.ToDictionary(s => s.Member, s => Reacao.Editor.Scene.ColorScale.Diverging(s.Governing / max));
        ResultsView.DesignView = true; // sem deformada nem diagramas por cima das cores
        Message = _l.Format("stress.shown", state.Name, (max / 1000).ToString("0.#", c));
    }
}
