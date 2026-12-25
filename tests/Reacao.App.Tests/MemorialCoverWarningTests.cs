using Reacao.App.ViewModels.Panes;
using Xunit;

namespace Reacao.App.Tests;

// Capa em branco não sai sem aviso (coordenador, 25/12 23h): a tela diz o que falta e leva a Dados do projeto.
public sealed class MemorialCoverWarningTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Blank_cover_asks_before_saving(bool fillNow)
    {
        _s.Vm.Session.OpenJson(Examples.Read("galpao-20x18.reacao"));
        _s.Vm.RunAnalysisNow();
        var model = Reacao.Editor.Document.ModelBridge.ToModel(_s.Vm.Session.Document);
        var path = Path.Combine(Path.GetTempPath(), $"memorial-{Guid.NewGuid():N}.pdf");
        string? asked = null;
        var opened = false;
        var picked = false;
        var screen = new MemorialViewModel(_s.L)
        {
            Source = () => (_s.Vm.LastResults!, model),
            AskFillCover = message => { asked = message; return Task.FromResult(fillNow); },
            OpenProjectData = () => opened = true,
            PickPdfPath = _ => { picked = true; return Task.FromResult<string?>(path); },
        };

        await screen.GeneratePdfCommand.ExecuteAsync(null);

        try
        {
            Assert.NotNull(asked);
            Assert.Contains("responsável técnico", asked, StringComparison.Ordinal);
            Assert.Equal(fillNow, opened);
            Assert.Equal(!fillNow, picked);
            Assert.Equal(!fillNow, File.Exists(path));
        }
        finally
        {
            File.Delete(path);
        }
    }
}
