using Reacao.Codes.Design;
using Xunit;

namespace Reacao.App.Tests;

// Galeria de geradores com os valores que ela já traz: gerar, vento de 30 m/s, calcular e verificar, sem nada reprovado.
// É a primeira coisa que alguém vê ao abrir o programa (achado do percurso de primeiro uso, 26/12: o galpão reprovava 57
// de 121 barras, com as terças a 5 vezes a flecha limite).
public sealed class GalleryDefaultsTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public async Task Shed_with_gallery_defaults_passes_every_check()
    {
        var vm = _s.Vm;
        vm.Registry.Run("file.new");
        vm.Registry.Run("model.generators");
        var g = vm.Generators!;
        g.Kind = g.Kinds.Single(k => k.Key == "shed");
        Assert.True(g.Generate(), g.Summary);

        Assert.True(vm.Registry.Run("loads.wind"));
        vm.Wind!.V0 = "30";
        vm.Wind.GenerateCommand.Execute(null);
        Assert.Equal("", vm.Wind.Error);
        await vm.RunAnalysisAsync();
        Assert.True(vm.HasResults);

        await vm.OpenMemberChecksAsync();
        var rows = vm.MemberChecks!.Rows;
        Assert.NotEmpty(rows);
        var failing = rows.Where(r => r.Result.Status != CheckStatus.Ok).Select(r => $"{r.Section} {r.Result.Status} {r.Result.Utilization:P0}").Distinct().ToList();
        Assert.True(failing.Count == 0, string.Join(" · ", failing));
    }
}
