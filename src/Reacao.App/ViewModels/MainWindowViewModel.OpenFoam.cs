using Reacao.App.Services;
using Reacao.App.ViewModels.Panes;

namespace Reacao.App.ViewModels;

// Túnel virtual pelo OpenFOAM (F.6, ADR 0230). Arquivo próprio para não mexer nos outros trechos.
public sealed partial class MainWindowViewModel
{
    /// <summary>Ponte com o OpenFOAM (a de verdade; os testes trocam por um dublê antes de usar).</summary>
    public IOpenFoamService OpenFoamBridge { get; set; } = OpenFoamService.Instance;

    public OpenFoamViewModel? OpenFoam { get; private set; }

    // Pasta da rodada sem projeto gravado: uma por sessão, para a tela fechada e reaberta ainda achar a rodada.
    private readonly string _unsavedTunnelFolder = System.IO.Path.Combine(OpenFoamViewModel.CaseRoot, Guid.NewGuid().ToString("N"));

    /// <summary>
    /// Pasta das rodadas do túnel: uma por arquivo de projeto (pelo caminho), para "Continuar cálculo" achar a rodada
    /// depois de fechar e abrir o programa (até a pasta sair, 12 h depois, ou a próxima rodada); sem arquivo, uma por sessão.
    /// </summary>
    public string TunnelFolder()
    {
        if (Session.FilePath is not { } path) return _unsavedTunnelFolder;
        var hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(System.IO.Path.GetFullPath(path).ToUpperInvariant()));
        return System.IO.Path.Combine(OpenFoamViewModel.CaseRoot, Convert.ToHexString(hash, 0, 8).ToLowerInvariant());
    }

    public void OpenOpenFoam()
    {
        var folder = TunnelFolder();
        // Fechada e reaberta no mesmo projeto, a tela volta como estava (direção, mapa de Cp, rodada para continuar).
        if (OpenFoam is null || OpenFoam.CaseFolder != folder)
        {
            OpenFoam = new OpenFoamViewModel(_l, () => OpenFoamBridge, _settings.OpenFoamPath,
                path => Update(_settings with { OpenFoamPath = string.IsNullOrWhiteSpace(path) ? null : path.Trim() }),
                edit => Session.History.Execute(edit), ApplyWindCases) { CaseFolder = folder };
            var vm = OpenFoam;
            Session.Changed += (_, _) =>
            {
                if (ReferenceEquals(OpenFoam, vm)) vm.Refresh(Session.Document); // o resultado de cada direção volta pelo documento
            };
            vm.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(OpenFoamViewModel.CpMap) && ReferenceEquals(OpenFoam, vm))
                    ResultsView.WindMap = vm.CpMap;
            };
        }

        OpenFoam.Refresh(Session.Document);
        ResultsView.WindMap = OpenFoam.CpMap;
        if (OpenFoam.Owner is not Dock.Model.Core.IDock { VisibleDockables: { } open } || !open.Contains(OpenFoam))
            Dock.AddDocument(OpenFoam);
    }
}
