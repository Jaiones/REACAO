using Reacao.Codes.Design;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.App.Tests;

public sealed class PrecastShedFromScratchTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public async Task Small_precast_shed_reaches_the_memorial()
    {
        var log = new System.Text.StringBuilder();
        var vm = _s.Vm;
        vm.Registry.Run("file.new");
        vm.Registry.Run("model.generators");
        var g = vm.Generators!;
        g.Kind = g.Kinds.Single(k => k.Key == "space");
        g.Material = g.Materials.Single(m => m.Name == "C40 pré-moldado");
        Reacao.Catalogs.Profiles.ConcreteSections.TryParse("Ret 40x40", out var col);
        Reacao.Catalogs.Profiles.ConcreteSections.TryParse("Ret 30x60", out var bm);
        g.ColumnSection = Reacao.Catalogs.CoreAdapters.ToCoreSection(col!);
        g.BeamSection = Reacao.Catalogs.CoreAdapters.ToCoreSection(bm!);
        g.SpansText = "8";
        g.SpansYText = "2x6";
        g.HeightsText = "5";
        g.SpaceSlabs = false;
        Assert.True(g.Generate(), g.Message);
        log.AppendLine(g.Message);
        var d = vm.Session.Document;
        var beams = d.Members.Values.Where(m => Math.Abs(m.Start.Z - m.End.Z) < 1e-6).Select(m => m.Id).ToList();
        foreach (var c in d.LoadCases) log.AppendLine($"{c.Name} {c.Nature} {c.Loads.Count()}");
        vm.Interaction.Selection = SelectionSet.Of(members: [.. beams]);
        log.AppendLine("registry releases " + vm.Registry.Run("model.releases"));
        log.AppendLine(string.Join(" | ", vm.Dock.Properties.Fields.Select(f => f.GetType().Name + ":" + f.Label)));
        vm.OpenMemberDesign();
        var w = vm.MemberDesign!;
        log.AppendLine($"design {w.HasNormOptions} crit {d.Members[7].Criterion?.Name}: " + string.Join(" | ", w.NormOptions.OfType<Reacao.App.ViewModels.Panes.DesignText>().Select(o => o.Label)));
        w.NormOptions.OfType<Reacao.App.ViewModels.Panes.DesignText>().Single(t => t.Label.StartsWith("Consolo: altura", StringComparison.Ordinal)).Text = "0,40";
        w.ApplyOptionsCommand.Execute(null);
        log.AppendLine("design err " + w.Error + " " + vm.Session.Document.Members[7].Criterion?.Options?.Count);
        vm.Releases!.SeatOnCorbelCommand.Execute(null);
        log.AppendLine("corbel " + vm.Releases.Error + vm.Session.Document.Members[7].OffsetAtStart);
        log.AppendLine("apply " + vm.Releases.ApplyChanges());
        d = vm.Session.Document;
        log.AppendLine("panels " + d.LoadPanels.Count + " plates " + d.Plates.Count);
        var live = d.LoadCases.First(c => c.Nature == LoadNature.Variable);
        var perm = d.LoadCases.First(c => c.Nature == LoadNature.Permanent);
        foreach (var (key, q) in new[] { (perm.Key, "1"), (live.Key, "1") })
        {
            vm.Interaction.Selection = vm.Interaction.Selection with { Members = [], Panels = [.. d.LoadPanels.Values.Where(p => p.Outline.All(v => v.Z > 4.9)).Select(p => p.Id)] };
            var f = vm.Dock.Properties.Fields.OfType<Reacao.App.ViewModels.Panes.PanelLoadsField>().Single();
            f.Case = f.Cases.Single(c => c.Value == key);
            f.Magnitude = q;
            f.AddCommand.Execute(null);
            log.AppendLine("load " + f.Error);
        }

        vm.Registry.Run("loads.wind");
        vm.Wind!.V0 = "30";
        vm.Wind.GenerateCommand.Execute(null);
        log.AppendLine("wind " + vm.Wind.Error);
        await vm.RunAnalysisAsync(secondOrder: true);
        log.AppendLine("results " + vm.HasResults + " combos " + vm.Session.Document.Combinations.Count());
        vm.Registry.Run("design.concrete");
        await vm.LastOperation;
        foreach (var r in vm.ConcreteChecks!.Rows)
        {
            log.AppendLine($"{r.Result.MemberId} {r.Section} {r.Result.Status} {r.Result.Utilization:0.00} {r.Governing} " + string.Join(";", r.Result.Checks.Select(x => $"{x.Id} {x.Utilization:0.00}")));
            if (r.Result.MemberId is 1 or 7 or 10) foreach (var n in r.Result.Notes) log.AppendLine($"    {n.Kind} {n.Id} {n.Message}");
        }

        vm.Registry.Run("model.foundations");
        vm.Foundations!.Soil = "250"; vm.Foundations.SocketEmbedment = "0,80";
        vm.Foundations.GenerateFootingsCommand.Execute(null);
        log.AppendLine("found " + vm.Foundations.Error);
        d = vm.Session.Document;
        foreach (var c in FoundationChecks.Run(ModelBridge.ToModel(d), vm.ResultsView.Set))
            log.AppendLine($"F{c.Foundation.Id} {c.Foundation.A}x{c.Foundation.B}x{c.Foundation.H} {c.Result.Status} {string.Join("; ", c.Result.Checks.Select(x => $"{x.Id} {x.Utilization:0.00}"))} {string.Join("; ", c.Result.Notes.Select(x => x.Id+":"+x.Message))}\n" + string.Join("\n", c.Result.Checks.Where(x=>x.Id.StartsWith("CALICE")).Select(x=>x.Trail.ToText())));
        await vm.RunAnalysisAsync(secondOrder: true);
        vm.OpenMemorial();
        var memorial = await vm.Memorial!.BuildAsync();
        foreach (var e in memorial!.Elements) log.AppendLine($"E {e.Name} {e.Status} {e.Checks.Select(c => c.Utilization).DefaultIfEmpty().Max():0.00}");
        foreach (var p in memorial.Opening.SelectMany(c => c.Paragraphs)) log.AppendLine("P " + p);
        File.WriteAllText("/tmp/shed.txt", log.ToString());
    }
}
