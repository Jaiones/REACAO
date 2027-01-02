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

    [Theory]
    [InlineData(false)]
    [InlineData(true)] // com a ponte rolante da tela: consolos, vigas de rolamento e as posições da NBR 6120 (12 mil combinações)
    public async Task Shed_with_gallery_defaults_passes_every_check(bool crane)
    {
        var vm = _s.Vm;
        vm.Registry.Run("file.new");
        vm.Registry.Run("model.generators");
        var g = vm.Generators!;
        g.Kind = g.Kinds.Single(k => k.Key == "shed");
        g.ShedCrane = crane;
        Assert.True(g.Generate(), g.Summary);
        Assert.Equal(!g.ShedCrane, vm.Session.Document.Analysis.PDelta.Enabled); // 2ª ordem, menos com ponte (ShedGenerator)

        Assert.True(vm.Registry.Run("loads.wind"));
        vm.Wind!.V0 = "30";
        vm.Wind.GenerateCommand.Execute(null);
        Assert.Equal("", vm.Wind.Error);
        await vm.RunAnalysisAsync();
        Assert.True(vm.HasResults, string.Join(" · ", vm.LastResults.Messages.Where(m => m.Severity == Reacao.Editor.Results.MessageSeverity.Error).Select(m => m.Code + ": " + m.Text).Append(vm.Message)));

        await vm.OpenMemberChecksAsync();
        var rows = vm.MemberChecks!.Rows;
        Assert.NotEmpty(rows);
        var failing = rows.Where(r => r.Result.Status != CheckStatus.Ok).Select(r => $"{r.Section} {r.Result.Status} {r.Result.Utilization:P0} {string.Join(",", r.Result.Checks.Where(c => c.Utilization > 1).Select(c => c.Id))}").Distinct().ToList();
        Assert.True(failing.Count == 0, string.Join(" · ", failing));
    }

    [Fact]
    public async Task Mono_pitch_shed_with_gallery_defaults_passes_every_check()
    {
        var vm = _s.Vm;
        vm.Registry.Run("file.new");
        vm.Registry.Run("model.generators");
        var g = vm.Generators!;
        g.Kind = g.Kinds.Single(k => k.Key == "shed");
        g.ShedMonoSlope = true;
        Assert.Equal("9", g.ShedRidgeText); // 8,5°, como o de duas águas, dentro da Tabela 8 (5° a 30°)
        Assert.True(g.Generate(), g.Summary);
        var doc = vm.Session.Document;
        // Uma água: pilares da direita até a cumeeira, a cobertura num pano só e todas as terças giradas pela mesma inclinação.
        Assert.Equal(5, doc.LoadPanels.Count);
        Assert.Contains(doc.LoadPanels.Values, p => p.Name == "Cobertura");
        var purlins = doc.Members.Values.Where(m => m.Design?.Role == Reacao.Core.Model.MemberRole.Purlin && Math.Abs(Math.Sin(m.RollAngle)) < 0.5).ToList();
        Assert.NotEmpty(purlins);
        Assert.Single(purlins.Select(m => Math.Round(m.RollAngle, 9)).Distinct());
        Assert.True(purlins[0].RollAngle < 0);

        Assert.True(vm.Registry.Run("loads.wind"));
        vm.Wind!.V0 = "30";
        vm.Wind.GenerateCommand.Execute(null);
        Assert.Equal("", vm.Wind.Error);
        await vm.RunAnalysisAsync();
        Assert.True(vm.HasResults, string.Join(" · ", vm.LastResults.Messages.Where(m => m.Severity == Reacao.Editor.Results.MessageSeverity.Error).Select(m => m.Code + ": " + m.Text).Append(vm.Message)));

        await vm.OpenMemberChecksAsync();
        var rows = vm.MemberChecks!.Rows;
        Assert.NotEmpty(rows);
        var failing = rows.Where(r => r.Result.Status != CheckStatus.Ok).Select(r => $"{r.Section} #{r.Member} {r.Result.Utilization:P0} {string.Join(",", r.Result.Checks.Where(c => c.Utilization > 1).Select(c => c.Id + "@" + c.Combination))}").Distinct().ToList();
        Assert.True(failing.Count == 0, string.Join(" · ", failing));
    }

    [Fact]
    public async Task Twin_shed_with_gallery_defaults_passes_every_check()
    {
        var vm = _s.Vm;
        vm.Registry.Run("file.new");
        vm.Registry.Run("model.generators");
        var g = vm.Generators!;
        g.Kind = g.Kinds.Single(k => k.Key == "shed");
        g.ShedNavesText = "2";
        Assert.Equal("Redondo 22,22", g.BraceSection!.Name); // o X da fila do meio reprovava a 138 % em Redondo 15,88
        Assert.Equal("Ue 300 x 100 x 25 x 3,35", g.PurlinSection!.Name); // a terça do vale, a 111 % na de 2,65 mm e no limite na de 3,00
        Assert.True(g.Generate(), g.Summary);

        Assert.True(vm.Registry.Run("loads.wind"));
        vm.Wind!.V0 = "30";
        vm.Wind.GenerateCommand.Execute(null);
        Assert.Equal("", vm.Wind.Error);
        await vm.RunAnalysisAsync();
        Assert.True(vm.HasResults, string.Join(" · ", vm.LastResults.Messages.Where(m => m.Severity == Reacao.Editor.Results.MessageSeverity.Error).Select(m => m.Code + ": " + m.Text).Append(vm.Message)));

        await vm.OpenMemberChecksAsync();
        var rows = vm.MemberChecks!.Rows;
        Assert.NotEmpty(rows);
        var failing = rows.Where(r => r.Result.Status != CheckStatus.Ok).Select(r => $"{r.Section} #{r.Member} {r.Result.Utilization:P0} {string.Join(",", r.Result.Checks.Where(c => c.Utilization > 1).Select(c => c.Id))}").Distinct().ToList();
        Assert.True(failing.Count == 0, string.Join(" · ", failing));

        g.ShedNavesText = "1";
        Assert.Equal("Redondo 15,88", g.BraceSection!.Name);
        Assert.Equal("Ue 300 x 100 x 25 x 2,65", g.PurlinSection!.Name);
    }
}
