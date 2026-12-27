using Reacao.Catalogs;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Core.Model;
using Reacao.App.ViewModels.Panes;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.App.Tests;

// Meta da v1.0, etapa 1 (João, 26/12): o prédio de Paiva (UFRJ Macaé, 2023; arquivo único /mnt/project-files/v1/predio-paiva.reacao)
// refeito como novato, só pela tela: gerador de prédio de concreto com a malha dos pórticos de contraventamento, nove níveis,
// C25, pilar 20 × 50, viga 20 × 60, lajes, cargas, vento, cálculo, módulo Concreto e sapatas.
[Trait("Parte", "longos")] // máquina própria no CI (ci.yml)
public sealed class PaivaBuildingFromScreenTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public async Task Paiva_building_from_new_file_to_concrete_and_footings()
    {
        var vm = _s.Vm;
        vm.Registry.Run("file.new");
        vm.Registry.Run("model.generators");
        var g = vm.Generators!;
        g.Kind = g.Kinds.Single(k => k.Key == "space");
        g.Material = g.Materials.Single(m => m.Name == "C25");
        Section Ret(string name) => ConcreteSections.TryParse(name, out var p) ? p!.ToCoreSection() : throw new InvalidOperationException(name);
        g.ColumnSection = Ret("Ret 20×50");
        g.BeamSection = Ret("Ret 20×60");
        g.SpansText = "4,325 3,655";
        g.SpansYText = "2,9 4,16 2,78 4,16 2,9";
        g.HeightsText = "2,85 8x2,8";
        g.SpaceSlabText = "0,10";
        Assert.True(g.Generate(), g.Summary + " | " + g.Message);
        var d = vm.Session.Document;
        Assert.Equal((18, 9), (d.Supports.Count, d.Plates.Count));

        var perm = d.LoadCases.First(c => c.Nature == LoadNature.Permanent);
        var live = d.LoadCases.First(c => c.Nature == LoadNature.Variable);
        vm.Interaction.Selection = SelectionSet.Empty with { Plates = [.. d.Plates.Keys] };
        foreach (var (key, q) in new[] { (perm.Key, "2"), (live.Key, "1,5") })
        {
            var f = vm.Dock.Properties.Fields.OfType<PanelLoadsField>().Single();
            f.Case = f.Cases.Single(c => c.Value == key);
            f.Magnitude = q;
            f.AddCommand.Execute(null);
            Assert.Equal("", f.Error);
        }

        vm.Interaction.Selection = SelectionSet.Empty;
        Assert.True(vm.Registry.Run("loads.wind"));
        vm.Wind!.V0 = "35";
        vm.Wind.Category = vm.Wind.Categories.Single(c => c.Value == "IV");
        vm.Wind.GenerateCommand.Execute(null);
        Assert.Equal("", vm.Wind.Error);
        await vm.RunAnalysisAsync();
        Assert.True(vm.HasResults, vm.Message);

        Assert.True(vm.Registry.Run("design.concrete"));
        await vm.LastOperation!;
        var cc = vm.ConcreteChecks!;
        Assert.Equal(9, cc.SlabRows.Count);
        Assert.DoesNotContain(cc.Rows, r => r.Result.Status == CheckStatus.Fails);
        // shortcut: vigas com momento no plano fraco saem "não verificadas" até a flexão oblíqua da viga retangular (frente
        // Concreto); apertar para nenhuma não verificada quando ela entrar.
        Assert.All(cc.Rows.Where(r => r.Result.Status == CheckStatus.NotChecked),
            r => Assert.Contains(r.Result.Notes, n => n.Message.Contains("flexão oblíqua", StringComparison.Ordinal)));

        Assert.True(vm.Registry.Run("model.foundations"));
        var fd = vm.Foundations!;
        fd.Soil = "300";
        fd.GenerateFootingsCommand.Execute(null);
        Assert.Equal("", fd.Error);
        d = vm.Session.Document;
        Assert.Equal(18, d.Foundations.Count);
        Assert.All(FoundationChecks.Run(ModelBridge.ToModel(d), vm.ResultsView.Set), c => Assert.Equal(CheckStatus.Ok, c.Result.Status));

        // Meta da v1.0: do modelo ao PDF. Gravar as sapatas não desatualiza o cálculo, e o memorial diz o mesmo que a tela.
        vm.OpenMemorial();
        var memorial = await vm.Memorial!.BuildAsync();
        Assert.True(memorial is not null, vm.Memorial.Message);
        Assert.Empty(memorial.Elements.Where(e => e.Status == CheckStatus.Fails).Select(e => e.Name));
        var red = memorial.Chapters.SelectMany(c => c.Tables.SelectMany(t => t.Failing.Select(i => $"{c.Title}: {string.Join(" | ", t.Rows[i])}"))).ToList();
        Assert.True(red.Count == 0, string.Join("\n", red));
        using var pdf = new MemoryStream();
        Reacao.App.Services.MemorialPdf.Write(memorial.ToHtml(), pdf);
        Assert.True(pdf.Length > 100_000, $"PDF de {pdf.Length} bytes");
    }
}
