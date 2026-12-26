using Reacao.App.ViewModels.Panes;
using Reacao.Codes.Memorial;
using Xunit;

namespace Reacao.App.Tests;

// Memorial resumido com o técnico como anexo, à escolha (coordenador, 26/12): a caixa só aparece no resumido e o arquivo
// gravado leva o anexo depois da assinatura.
public sealed class MemorialAnnexTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Summary_carries_the_technical_report_as_annex_when_asked(bool annex)
    {
        _s.Vm.Session.OpenJson(Examples.Read("galpao-20x18.reacao"));
        _s.Vm.RunAnalysisNow();
        var model = Reacao.Editor.Document.ModelBridge.ToModel(_s.Vm.Session.Document);
        var path = Path.Combine(Path.GetTempPath(), $"memorial-{Guid.NewGuid():N}.html");
        var screen = new MemorialViewModel(_s.L)
        {
            Source = () => (_s.Vm.LastResults!, model),
            PickPath = _ => Task.FromResult<string?>(path),
        };
        Assert.False(screen.IsSummary);
        screen.Level = screen.Levels.Single(l => l.Value == ApostilaLevel.Summary);
        Assert.True(screen.IsSummary);
        screen.WithAnnex = annex;

        await screen.GenerateCommand.ExecuteAsync(null);

        try
        {
            var html = File.ReadAllText(path);
            Assert.StartsWith("<!DOCTYPE html>", html.TrimStart('\uFEFF'), StringComparison.Ordinal);
            Assert.Equal(annex, html.Contains("Anexo A — Memorial técnico completo", StringComparison.Ordinal));
        }
        finally
        {
            File.Delete(path);
        }
    }
}
