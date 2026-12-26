using Xunit;

namespace Reacao.App.Tests;

// Projeto gravado antes de correções contra a segurança: a abertura diz o que refazer (coordenador, 26/12).
public sealed class SafetyRedoMessageTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public async Task Opening_an_older_file_says_what_to_redo()
    {
        var path = Path.Combine(Path.GetTempPath(), $"antigo-{Guid.NewGuid():N}.reacao");
        await File.WriteAllTextAsync(path, Examples.Read("galpao-mezanino.reacao"), TestContext.Current.CancellationToken);
        try
        {
            await _s.Vm.OpenProjectAsync(path);
            Assert.Contains("antes de correções contra a segurança", _s.Vm.Message, StringComparison.Ordinal);
            Assert.Contains("#1105", _s.Vm.Message, StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
