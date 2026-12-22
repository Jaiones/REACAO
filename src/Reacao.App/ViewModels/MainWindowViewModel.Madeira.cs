using Reacao.App.ViewModels.Panes;

namespace Reacao.App.ViewModels;

public sealed partial class MainWindowViewModel
{
    /// <summary>Verificações das barras de madeira (NBR 7190-1), separadas das do aço e do concreto.</summary>
    public MemberChecksViewModel? TimberChecks { get; private set; }

    public void OpenTimberChecks() => Track(OpenTimberChecksAsync());

    public Task OpenTimberChecksAsync() => OpenChecksAsync(TimberChecks, () => TimberChecks = MemberChecksViewModel.Timber(_l));
}
