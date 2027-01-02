using Reacao.Codes.Design;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.App.Tests;

// Galpão de 10 × 20 m feito do zero só pela tela, como o João faria (gabarito: comparacao-memoriais/galpao-10x20.reacao,
// 25/12): gerador com terça Ue, X de barra redonda e sobrecarga da cobertura já lançada; vento; cálculo; verificação;
// ligações; sapatas em todos os apoios. Antes a cantoneira do X e o U laminado reprovavam e as sapatas eram uma por uma.
public sealed class ShedFromScratchTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public async Task Shed_10x20_goes_from_generator_to_footings_without_extra_steps()
    {
        var vm = _s.Vm;
        vm.Registry.Run("file.new");
        vm.Registry.Run("model.generators");
        var g = vm.Generators!;
        g.Kind = g.Kinds.Single(k => k.Key == "shed");
        Assert.Equal("Ue 300 x 100 x 25 x 2,65", g.PurlinSection!.Name);
        Assert.Equal("Ue 250 x 85 x 25 x 3,00", g.GirtSection!.Name);
        Assert.Equal("Redondo 15,88", g.BraceSection!.Name);
        g.ShedSpanText = "10";
        g.ShedBaysText = "4x5";
        g.ShedEaveText = "5";
        g.ShedRidgeText = "5,5";
        g.ShedSagRodsText = "1";
        g.ShedGirtsText = "3";
        g.ShedGableEnds = true;
        Assert.True(g.Generate(), g.Summary);
        Assert.EndsWith(_s.L.Format("gen.shed.roofLive", 0.25.ToString("0.##", _s.L.Culture)), g.Message, StringComparison.Ordinal);
        Assert.StartsWith(_s.L.Format("gen.shed.done", vm.Session.Document.Members.Count), g.Message, StringComparison.Ordinal);

        // Sobrecarga de 0,25 kN/m² só nos dois panos da cobertura (os oitões e as paredes ficam sem ela).
        var d = vm.Session.Document;
        var live = d.LoadCases.Single(c => c.Name == "Sobrecarga de uso").Loads.OfType<PanelLoad>().ToList();
        Assert.Equal(2, live.Count);
        Assert.All(live, l => Assert.Equal(-0.25, l.Value));
        Assert.All(live, l => Assert.Contains(d.LoadPanels[l.Panel].Outline, v => v.Z > 5.01));
        // X de barra redonda montado apertado: fora do limite de esbeltez 300 (NBR 8800, 5.2.8.1).
        Assert.All(d.Members.Values.Where(m => m.Section.Name == "Redondo 15,88" && m.Design?.Role == MemberRole.Tie),
            m => Assert.True(m.Design!.Pretensioned));

        Assert.True(vm.Registry.Run("loads.wind"));
        vm.Wind!.V0 = "30";
        vm.Wind.GenerateCommand.Execute(null);
        Assert.Equal("", vm.Wind.Error);
        await vm.RunAnalysisAsync();
        Assert.True(vm.HasResults);

        await vm.OpenMemberChecksAsync();
        var rows = vm.MemberChecks!.Rows;
        Assert.DoesNotContain(rows, r => r.Result.Status == CheckStatus.NotChecked);
        Assert.DoesNotContain(rows, r => r.Result.Status == CheckStatus.Fails);
        Assert.DoesNotContain(rows, r => r.Section.StartsWith("Redondo", StringComparison.Ordinal) && r.Result.Status == CheckStatus.Fails);

        // Gerar ligações não invalida as reações para as fundações.
        Assert.True(vm.Registry.Run("model.connections"));
        await vm.Connections!.GenerateCommand.ExecuteAsync(null);
        Assert.NotEmpty(vm.Session.Document.Connections);
        Assert.True(vm.Registry.Run("model.foundations"));
        var f = vm.Foundations!;
        f.Soil = "200";
        f.GenerateFootingsCommand.Execute(null);
        Assert.Equal("", f.Error);
        d = vm.Session.Document;
        Assert.Equal(d.Supports.Count, d.Foundations.Count);
        Assert.All(d.Foundations, x => Assert.Equal(0, Math.Round(x.A / 0.05, 6) % 1, 6));
        var checks = FoundationChecks.Run(ModelBridge.ToModel(d), vm.ResultsView.Set);
        Assert.All(checks, c => Assert.Equal(CheckStatus.Ok, c.Result.Status));
        // Escolher o apoio na estrutura abre a sapata dele já com as reações: Verificar não pede "Do modelo".
        var footing = d.Foundations[^1];
        vm.Interaction.Selection = SelectionSet.Of(nodes: [footing.Columns[0].Node]);
        Assert.Equal(footing.Id, f.SelectedSaved?.Value.Id);
        Assert.NotEmpty(f.Loads);
        f.CheckCommand.Execute(null);
        Assert.Equal("", f.Error);
        Assert.NotEmpty(f.Checks);
        f.GenerateFootingsCommand.Execute(null);
        Assert.Equal(_s.L["foundations.generate.none"], f.Error);

        // Meta da v1.0: do modelo ao PDF, com a conclusão do memorial igual à das telas. As ligações geradas depois do cálculo
        // entram nele, então calcula de novo, já em 2ª ordem.
        await vm.RunAnalysisAsync(secondOrder: true);
        vm.OpenMemorial();
        var memorial = await vm.Memorial!.BuildAsync();
        Assert.NotNull(memorial);
        var open = memorial.Elements.Where(e => e.Status is CheckStatus.Fails or CheckStatus.NotChecked).Select(e => $"{e.Name} {e.Status} {e.Checks.Select(c => c.Utilization).DefaultIfEmpty().Max():0.00}").ToList();
        Assert.True(open.Count == 0, string.Join(" · ", open.Take(20)));
        var red = memorial.Chapters.SelectMany(c => c.Tables.SelectMany(t => t.Failing.Select(i => $"{c.Title}: {string.Join(" | ", t.Rows[i])}"))).ToList();
        Assert.True(red.Count == 0, string.Join("\n", red));
        Assert.Contains(memorial.Opening.SelectMany(c => c.Paragraphs), p => p.StartsWith("Conclusão: todos os elementos verificados atendem.", StringComparison.Ordinal));
        using var pdf = new MemoryStream();
        Reacao.App.Services.MemorialPdf.Write(memorial.ToHtml(), pdf);
        Assert.True(pdf.Length > 100_000);

        vm.Registry.Run("edit.undo");
        Assert.Empty(vm.Session.Document.Foundations);
    }
}
