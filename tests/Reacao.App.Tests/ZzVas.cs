using Xunit;
using Reacao.App.ViewModels.Panes;
namespace Reacao.App.Tests;
public sealed class ZzVas : IDisposable
{
    private readonly Shell s = new();
    public void Dispose() => s.Dispose();

    [Theory]
    [InlineData("mezz")][InlineData("crane")][InlineData("trnaves2")][InlineData("trgable")][InlineData("v45")][InlineData("v45pin")][InlineData("short")][InlineData("tr20")][InlineData("tr24v40")][InlineData("deck6")][InlineData("deckspan12")][InlineData("decknarrow")]
    public async Task Probe(string k)
    {
        var vm = s.Vm;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        vm.Registry.Run("file.new");
        vm.Registry.Run("model.generators");
        var g = vm.Generators!;
        var shed = !k.StartsWith("deck");
        g.Kind = g.Kinds.Single(x => x.Key == (shed ? "shed" : "space"));
        if (!shed) g.SteelDeck = true;
        switch (k)
        {
            case "mezz": g.ShedMezzanineWidthText = "6"; g.ShedMezzanineHeightText = "3"; break;
            case "crane": g.ShedCrane = true; g.ShedEaveText = "7"; g.ShedRidgeText = "8,5"; g.CraneHeightText = "5"; break;
            case "trnaves2": g.ShedTruss = true; g.ShedNavesText = "2"; break;
            case "trgable": g.ShedTruss = true; g.ShedGableEnds = true; g.ShedGablePostsText = "4"; break;
            case "v45": break;
            case "v45pin": g.Support = g.Supports[1]; break;
            case "short": g.ShedBaysText = "2x5"; g.ShedSpanText = "8"; g.ShedEaveText = "3"; g.ShedRidgeText = "3,6"; break;
            case "tr20": g.ShedTruss = true; break;
            case "tr24v40": g.ShedTruss = true; g.ShedSpanText = "24"; g.ShedRidgeText = "8"; break;
            case "deck6": g.HeightsText = "4 5x3,2"; break;
            case "deckspan12": g.SpansText = "2x12"; g.SpansYText = "3x6"; g.HeightsText = "4 3,5"; break;
            case "decknarrow": g.SpansText = "5"; g.SpansYText = "3x5"; g.HeightsText = "3,5 2x3"; break;
            case "shed12": g.ShedSpanText = "12"; g.ShedBaysText = "4x5"; g.ShedEaveText = "4,5"; g.ShedRidgeText = "5,7"; break;
            case "shed25": g.ShedSpanText = "25"; g.ShedBaysText = "6x6"; g.ShedEaveText = "8"; g.ShedRidgeText = "10,5"; break;
            case "shed30t": g.ShedTruss = true; g.ShedSpanText = "30"; g.ShedEaveText = "7"; g.ShedRidgeText = "9,5"; break;
            case "gable": g.ShedGableEnds = true; g.ShedGablePostsText = "4"; break;
            case "naves2": g.ShedNavesText = "2"; g.ShedSpanText = "15"; g.ShedRidgeText = "7,2"; break;
            case "mono10": g.ShedMonoSlope = true; g.ShedSpanText = "10"; g.ShedEaveText = "4"; g.ShedRidgeText = "5,5"; break;
            case "pinned": g.Support = g.Supports[1]; break;
            case "monot": g.ShedMonoSlope = true; g.ShedTruss = true; break;
            case "deck1": g.HeightsText = "4"; break;
            case "deck4": g.HeightsText = "4 3x3,2"; break;
            case "deckbig": g.SpansText = "3x8"; g.SpansYText = "2x8"; g.HeightsText = "4 3,5"; break;
            case "deckpin": g.Support = g.Supports[1]; break;
            case "deckirr": g.SpansText = "5 7 4"; g.SpansYText = "6 4"; g.SteelSecondariesText = "1"; g.HeightsText = "3,5 3"; break;
        }
        void Log(string t) => File.AppendAllText("/tmp/scratch/varb.txt", $"{k}: {t}\n");
        if (!g.Generate()) { Log("NÃO GEROU " + g.Summary); return; }
        if (shed) { vm.Registry.Run("loads.wind"); vm.Wind!.V0 = k.Contains("45") ? "45" : k.Contains("40") ? "40" : "30"; vm.Wind.GenerateCommand.Execute(null); }
        await vm.RunAnalysisAsync();
        var opt = new GroupOptimizeViewModel(s.L, vm.Session.Document);
        opt.Cancel();
        await opt.RunAsync(TestContext.Current.CancellationToken);
        if (opt.Accept() is { } cmd) { vm.Session.History.Execute(cmd); await vm.RunAnalysisAsync(); }
        vm.Registry.Run("model.connections");
        var c = vm.Connections!;
        await c.ProposeProjectCommand.ExecuteAsync(null);
        var un = c.ProjectUnresolved.Select(u => u.Text).ToList();
        c.ApproveProjectCommand.Execute(null);
        await vm.RunAnalysisAsync();
        await vm.OpenMemberChecksAsync();
        var bad = vm.MemberChecks!.Rows.Where(r => r.Result.Status != Reacao.Codes.Design.CheckStatus.Ok)
            .Select(r => $"{r.Section} {r.Result.Status} {r.Result.Utilization:P0}").Distinct().ToList();
        var checks = new Reacao.Editor.Results.ResultDesignForces(vm.LastResults!).ConnectionChecks();
        var cb = checks.Where(r => r.Problem is not null || r.Trail?.Verdict is not { Ok: true }).ToList();
        var secs = string.Join(", ", vm.Session.Document.Members.Values.Select(m => m.Section.Name).Distinct());
        Log($"{sw.Elapsed.TotalSeconds:0} s; barras {vm.Session.Document.Members.Count} [{secs}] reprovam {bad.Count} [{string.Join("; ", bad.Take(5))}]; ligações {checks.Count}, ruins {cb.Count}, sem tipo {un.Count}");
        foreach (var r in cb.Take(6))
            Log($"  {r.Connection.Id} {r.Connection.GetType().Name} {(r.Connection as Reacao.Core.Model.GenericConnection)?.Template} nó {r.Connection.Node} {r.Problem} {r.Trail?.Verdict?.Utilization:0.00} "
                + string.Join(";", (r.Trail?.All() ?? []).Where(t => t.Verdict is { Ok: false } && t.Steps.Count == 0).Take(3).Select(t => $"{t.Title} {t.Verdict!.Utilization:0.00}")));
        foreach (var t in un.Take(6)) Log("  SEM " + t);
    }
}
