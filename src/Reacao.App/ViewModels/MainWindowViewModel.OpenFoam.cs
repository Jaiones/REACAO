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
        {
            OpenFoam = new OpenFoamViewModel(_l, () => OpenFoamBridge, _settings.OpenFoamPath,
                path => Update(_settings with { OpenFoamPath = string.IsNullOrWhiteSpace(path) ? null : path.Trim() }),
                edit => Session.History.Execute(edit), ApplyWindCases);
            var vm = OpenFoam;
            Session.Changed += (_, _) => vm.Refresh(Session.Document); // o resultado de cada direção volta pelo documento
            ResultsView.WindMap = null;
            vm.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(OpenFoamViewModel.CpMap))
                    ResultsView.WindMap = vm.CpMap;
            };
        }

        OpenFoam.Refresh(Session.Document);
        Dock.AddDocument(OpenFoam);
    }
}
