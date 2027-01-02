using Reacao.Codes.Design;
using Xunit;

namespace Reacao.App.Tests;

// Demais geradores da galeria com os valores que ela já traz: gerar, calcular e verificar, sem nada reprovado (o galpão e o
// prédio de aço estão em GalleryDefaultsTests e GalleryBuildingDefaultsTests). A treliça plana sozinha no modelo espacial era
// mecanismo fora do plano e não calculava. No pórtico, o pilar padrão é W 200 x 26,6 e a viga
// W 200 x 35,9: em W 310 x 32,7, sem travamento no modelo, passavam do L/r 200 no eixo fraco (105 % e 187 %).
public sealed class GalleryOtherDefaultsTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Theory]
    [InlineData("frame")]
    [InlineData("space")]
    [InlineData("truss")]
    [InlineData("tower")]
    public async Task Generator_with_gallery_defaults_passes_every_check(string kind)
    {
        var vm = _s.Vm;
        vm.Registry.Run("file.new");
        vm.Registry.Run("model.generators");
        var g = vm.Generators!;
        g.Kind = g.Kinds.Single(k => k.Key == kind);
        Assert.True(g.Generate(), g.Summary);
        if (kind == "space")
        {
            // Com o vento de 30 m/s nas fachadas: o pórtico de 26 × 10 m com o eixo forte dos pilares em X passava o
            // deslocamento entre pavimentos em 315 % com o vento em Y (o gerador agora gira os pilares para a fachada maior).
            Assert.True(vm.Registry.Run("loads.wind"));
            vm.Wind!.V0 = "30";
            vm.Wind.GenerateCommand.Execute(null);
            Assert.Equal("", vm.Wind.Error);
        }

        await vm.RunAnalysisAsync();
        Assert.True(vm.HasResults, string.Join("; ", vm.LastResults.Messages.Select(m => m.Text)));

        await vm.OpenMemberChecksAsync();
        var rows = vm.MemberChecks!.Rows;
        Assert.Equal(vm.Session.Document.Members.Count, rows.Count);
        var failing = rows.Where(r => r.Result.Status == CheckStatus.Fails).Select(r => $"{r.Section} {r.Result.Utilization:P0} {r.Governing}").Distinct().ToList();
        Assert.True(failing.Count == 0, string.Join(" · ", failing));
    }
}
