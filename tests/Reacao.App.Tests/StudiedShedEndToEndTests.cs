using Reacao.Codes.Design;
using Reacao.Codes.Memorial;
using Reacao.Editor.Document;
using Reacao.Editor.Reports;
using Xunit;

namespace Reacao.App.Tests;

// Meta da v1.0, etapas 1 a 4 só com os botões da tela, no galpão da referência de aço (IBLab: vão de 10 m, 4 módulos de 5 m,
// beiral 5 m, cumeeira 6 m): Estudar o galpão inteiro com V0 = 30 m/s, Usar a melhor opção (que já traz as ligações),
// Calcular, Propor ligações do projeto e aprovar, Gerar sapatas e montar o memorial. Nada reprovado nem "não verificado"
// em barras, ligações e fundações.
[Trait("Parte", "longos")] // máquina própria no CI (ci.yml)
public sealed class StudiedShedEndToEndTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public async Task Studied_10x20_shed_goes_to_the_memorial_with_nothing_failing_or_unchecked()
    {
        var vm = _s.Vm;
        vm.Registry.Run("file.new");
        vm.Registry.Run("model.generators");
        var g = vm.Generators!;
        g.Kind = g.Kinds.Single(k => k.Key == "shed");
        (g.ShedSpanText, g.ShedBaysText, g.ShedEaveText, g.ShedRidgeText) = ("10", "4x5", "5", "6");
        await g.StudyShedCommand.ExecuteAsync(null);
        Assert.NotEmpty(g.StudyRows);
        // Faixa de sanidade (o IBLab tem 27,4 kg/m² só de barras), não valor de referência.
        Assert.InRange(g.StudyRows[0].Option.Mass / g.StudyRows[0].Option.Area, 10, 27.4);
        g.UseStudyRowCommand.Execute(g.StudyRows[0]);
        Assert.False(g.MessageIsError, g.Message);

        await vm.RunAnalysisAsync();
        Assert.True(vm.HasResults, vm.Message);
        Assert.True(vm.Registry.Run("model.connections"));
        var c = vm.Connections!;
        await c.ProposeProjectCommand.ExecuteAsync(null);
        Assert.Equal("", c.Error);
        c.ApproveProjectCommand.Execute(null);
        // Cada apoio com a sua base de pilar.
        var d = vm.Session.Document;
        Assert.Equal(d.Supports.Count, d.Connections.Count(x => x is Reacao.Core.Model.ColumnBaseConnection));

        await vm.RunAnalysisAsync();
        Assert.True(vm.Registry.Run("model.foundations"));
        var f = vm.Foundations!;
        f.Soil = "150";
        f.GenerateFootingsCommand.Execute(null);
        Assert.Equal("", f.Error);
        d = vm.Session.Document;
        Assert.Equal(d.Supports.Count, d.Foundations.Count);

        await vm.RunAnalysisAsync();
        var memorial = ProjectMemorial.Build(ModelBridge.ToModel(d), vm.LastResults, ApostilaLevel.Technical);
        foreach (var group in new[] { ProjectMemorial.SteelGroup, ProjectMemorial.ConnectionGroup, ProjectMemorial.FoundationGroup })
            Assert.Contains(memorial.Elements, e => e.Group == group);
        var bad = memorial.Elements.Where(e => e.Status != CheckStatus.Ok)
            .Select(e => $"{e.Group}: {e.Name} {e.Status} {e.Governing?.Title} {e.Governing?.Utilization:0.00} {string.Join(",", e.Notes.Select(n => n.Id))}").ToList();
        Assert.True(bad.Count == 0, string.Join(" · ", bad));
    }
}
