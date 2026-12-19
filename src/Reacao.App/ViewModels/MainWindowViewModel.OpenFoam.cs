using Reacao.App.Services;
using Reacao.App.ViewModels.Panes;

namespace Reacao.App.ViewModels;

// Túnel virtual pelo OpenFOAM (F.6, ADR 0230). Arquivo próprio para não mexer nos outros trechos.
public sealed partial class MainWindowViewModel
{
    /// <summary>Ponte com o OpenFOAM (a de verdade; os testes trocam por um dublê antes de usar).</summary>
    public IOpenFoamService OpenFoamBridge { get; set; } = OpenFoamService.Instance;

    public OpenFoamViewModel? OpenFoam { get; private set; }

    public void OpenOpenFoam()
    {
        if (OpenFoam?.Owner is not Dock.Model.Core.IDock { VisibleDockables: { } open } || !open.Contains(OpenFoam))
            OpenFoam = new OpenFoamViewModel(_l, () => OpenFoamBridge, _settings.OpenFoamPath,
                path => Update(_settings with { OpenFoamPath = string.IsNullOrWhiteSpace(path) ? null : path.Trim() }),
                () => Session.FilePath, edit => Session.History.Execute(edit));
        OpenFoam.Refresh(Session.Document);
        Dock.AddDocument(OpenFoam);
    }
}
