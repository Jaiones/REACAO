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

            // Cada correção vira uma linha na faixa de mensagens; clicar seleciona os elementos que ela toca.
            var row = _s.Vm.Dock.Messages!.Rows.First(r => r.Text.Contains("#1105", StringComparison.Ordinal));
            Assert.NotEmpty(row.Entities);
            _s.Vm.ShowMessageEntities(row);
            Assert.Equal(row.Entities.Where(e => e.Kind == Reacao.Core.Diagnostics.EntityKind.Member).Select(e => e.Number).Order(), _s.Vm.Interaction.Selection.Members.Order());
        }
        finally
        {
            File.Delete(path);
        }
    }
}
