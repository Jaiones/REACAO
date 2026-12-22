using Reacao.App.ViewModels;
using Reacao.Core.Model;
using Reacao.Editor.Editing;
using Xunit;

namespace Reacao.App.Tests;

public sealed class ZzMezzTour : IDisposable
{
    private readonly Shell _s = new();
    private readonly ITestOutputHelper _o;
    public ZzMezzTour(ITestOutputHelper o) => _o = o;
    public void Dispose() => _s.Dispose();
    private void Type(string t) { _s.Vm.CoordinateText = t; _s.Vm.SubmitCoordinates(); _o.WriteLine($"  type {t}: {_s.Vm.Message} | {_s.Vm.Interaction.Prompt}"); }

    [Fact]
    public async Task Tour()
    {
        var vm = _s.Vm;
        vm.Registry.Run("file.new");
        vm.Registry.Run("model.generators");
        var g = vm.Generators!;
        g.Kind = g.Kinds.Single(k => k.Key == "space");
        (g.SpansText, g.SpansYText, g.HeightsText) = ("2x6", "2x5", "3,5");
        _o.WriteLine($"gen: {g.Summary} col={g.ColumnSection?.Name} beam={g.BeamSection?.Name}");
        Assert.True(g.Generate());
        var d = vm.Session.Document;
        _o.WriteLine($"members={d.Members.Count} panels={d.LoadPanels.Count} supports={d.Supports.Count}");
        vm.Registry.Run("model.slab");
        _o.WriteLine($"slab tool: {vm.Interaction.Prompt} t={vm.Tools.Options.PlateThickness} mat={vm.Tools.Options.PlateMaterial?.Name} mesh={vm.Tools.Options.MeshSize}");
        Type("0; 0; 3,5"); Type("12; 0; 3,5"); Type("12; 10; 3,5"); Type("0; 10; 3,5");
        vm.Tools.FinishPlate();
        _o.WriteLine($"after slab: {vm.Message} plates={vm.Session.Document.Plates.Count} shells={vm.Session.Document.Shells.Count}");
        vm.Escape();
        var project = vm.Dock.Project;
        project.SelectedCase = project.Cases.FirstOrDefault(c => c.Label.Contains("Sobrecarga")) ?? project.SelectedCase;
        vm.Registry.Run("loads.surface");
        _o.WriteLine($"surface tool: {vm.Interaction.Prompt} value={vm.Tools.Options.SurfaceLoad}");
        vm.Tools.Options.SurfaceLoad = -5;
        var slabNodes = vm.Session.Document.Nodes.Values.Where(n => Math.Abs(n.Z - 3.5) < 1e-6).Select(n => n.Id).ToList();
        vm.Tools.Pick(SelectionSet.Of(nodes: slabNodes));
        _o.WriteLine($"after surface: {vm.Message}");
        vm.Escape();
        vm.Registry.Run("analysis.verify");
        _o.WriteLine($"verify: {vm.Message}");
        foreach (var m in vm.Dock.Messages!.Rows.Where(r => !r.IsOk).Take(10)) _o.WriteLine($"  msg: {m.Severity} {m.Text}");
        var sw = System.Diagnostics.Stopwatch.StartNew();
        await vm.RunAnalysisAsync();
        _o.WriteLine($"run ({sw.Elapsed.TotalSeconds:0.0}s): {vm.Message} | results={vm.HasResults}");
        foreach (var m in vm.Dock.Messages!.Rows.Where(r => !r.IsOk).Take(10)) _o.WriteLine($"  msg: {m.Severity} {m.Text}");
        await vm.OpenMemberChecksAsync();
        var mc = vm.MemberChecks!;
        for (var t = 0; t < 300 && mc.IsBusy; t++) await Task.Delay(100, TestContext.Current.CancellationToken);
        _o.WriteLine($"steel: rows={mc.Rows.Count} msg={mc.Message}");
        foreach (var r in mc.Rows.Take(5)) _o.WriteLine($"   {r.Member} {r.Section} u={r.Utilization:0.00} {r.Governing} {r.Status}");
        vm.Registry.Run("report.memorial");
        var doc = await vm.Memorial!.BuildAsync();
        _o.WriteLine($"memorial: {(doc is null ? "null" : doc.Elements.Count + " elementos")}");
    }
}
