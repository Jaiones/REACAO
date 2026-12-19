using Xunit;

namespace Reacao.App.Tests;

// 5.4f: o comando Exportar da aba Resultados grava o CSV dos resultados (os números são conferidos nos testes do Editor).
public sealed class ResultsExportTests : IDisposable
{
    private readonly Shell _s = new();
    private readonly FakeDialogs _d = new();
    private readonly string _path = Path.Combine(Path.GetTempPath(), "reacao-export-" + Guid.NewGuid().ToString("N") + ".csv");

    public ResultsExportTests()
    {
        _s.Vm.Dialogs = _d;
        _s.Vm.Files = _d;
    }

    public void Dispose()
    {
        _s.Dispose();
        File.Delete(_path);
    }

    [Fact]
    public async Task Export_writes_the_csv_after_the_analysis()
    {
        await _s.Vm.OpenExampleAsync();
        Assert.False(_s.Vm.Registry.Get("results.export").IsEnabled);
        _s.Vm.RunAnalysisNow();
        _d.SavePaths.Enqueue(_path);
        Assert.True(_s.Vm.Registry.Run("results.export"));
        await _s.Vm.LastOperation;

        var text = await File.ReadAllTextAsync(_path, TestContext.Current.CancellationToken);
        Assert.Contains("estado;no;fx;fy;fz;mx;my;mz", text);
        Assert.Contains("estado;barra;x;n;vy;vz;t;my;mz", text);
        Assert.Contains(_path, _s.Vm.Message);
    }
}
