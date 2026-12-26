using Reacao.Codes.Design;
using Xunit;

namespace Reacao.App.Tests;

// Verificação em planilha: cada barra de aço sai com a mesma situação da faixa de verificação (coordenador, 26/12).
public sealed class ChecksExportScreenTests : IDisposable
{
    private readonly Shell _s = new();
    private readonly FakeDialogs _d = new();

    public ChecksExportScreenTests() => _s.Vm.Files = _d;

    public void Dispose() => _s.Dispose();

    [Fact]
    public async Task Exported_situation_matches_the_check_screen()
    {
        _s.Vm.Session.OpenJson(Examples.Read("galpao-mezanino.reacao"));
        _s.Vm.RunAnalysisNow();
        await _s.Vm.OpenMemberChecksAsync();
        var path = Path.Combine(Path.GetTempPath(), $"verificacao-{Guid.NewGuid():N}.csv");
        _d.SavePaths.Enqueue(path);
        try
        {
            Assert.Equal(path, await _s.Vm.ExportChecksAsync());
            var rows = (await File.ReadAllLinesAsync(path, TestContext.Current.CancellationToken)).Skip(1).Select(l => l.Split(';')).ToList();
            var checks = _s.Vm.MemberChecks!;
            Assert.NotEmpty(checks.Rows);
            foreach (var r in checks.Rows)
            {
                var row = rows.Single(c => c[1] == $"Barra {r.Member}" || c[1].StartsWith($"Barra {r.Member} (", StringComparison.Ordinal));
                var expected = r.Result.Pending().Count > 0 ? "atende com pendência" : r.Result.Status switch
                {
                    Reacao.Codes.Design.CheckStatus.Ok => "atende",
                    Reacao.Codes.Design.CheckStatus.Fails => "não atende",
                    _ => "não verificado",
                };
                Assert.Equal(expected, row[8]);
            }
        }
        finally
        {
            File.Delete(path);
        }
    }
}
