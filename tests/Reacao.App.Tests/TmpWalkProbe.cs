using System.Diagnostics;
using Reacao.Editor.Editing;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.App.Tests;

public sealed class TmpWalkProbe : IDisposable
{
    private readonly Shell _s = new();
    public void Dispose() => _s.Dispose();
    private readonly List<string> _log = [];
    private T Time<T>(string what, Func<T> f) { var sw = Stopwatch.StartNew(); var r = f(); _log.Add($"{what}: {sw.Elapsed.TotalMilliseconds:0} ms"); return r; }
    private void Time(string what, Action f) => Time(what, () => { f(); return 0; });
    private async Task TimeA(string what, Func<Task> f) { var sw = Stopwatch.StartNew(); await f(); _log.Add($"{what}: {sw.Elapsed.TotalMilliseconds:0} ms"); }

    [Theory]
    [InlineData("beach")]
    [InlineData("galpao")]
    public async Task Walk(string name)
    {
        var path = $"/tmp/probe/{name}-copy.reacao";
        File.Copy($"/tmp/probe/{name}.reacao", path, true);
        var mem0 = GC.GetTotalMemory(true);
        await TimeA("abrir", () => _s.Vm.OpenProjectAsync(path));
        var d = _s.Vm.Session.Document;
        _log.Add($"nós {d.Nodes.Count} barras {d.Members.Count} lajes {d.Plates.Count} mem {(GC.GetTotalMemory(true) - mem0) / 1e6:0} MB");
        var v = _s.Vm.Dock.View3D;
        foreach (var gpu in new[] { true, false })
        {
            v.GpuBodies = gpu;
            Time($"3D 1º quadro gpu={gpu}", () => v.BuildFrame(1600, 900));
            var sw = Stopwatch.StartNew();
            for (var i = 0; i < 10; i++) { v.Camera.Yaw += 0.02; v.BuildFrame(1600, 900); }
            _log.Add($"3D girar gpu={gpu}: {sw.Elapsed.TotalMilliseconds / 10:0.0} ms/quadro");
        }
        var first = d.Members.Keys.First();
        Time("mover 1 barra", () => _s.Vm.Session.History.Execute(DrawEdits.Move(SelectionSet.Of(members: [first]), new Vec3(0.1, 0, 0))));
        Time("quadro depois de mover", () => v.BuildFrame(1600, 900));
        Time("desfazer", () => _s.Vm.Session.History.Undo());
        Time("quadro depois de desfazer", () => v.BuildFrame(1600, 900));
        Time("refazer", () => _s.Vm.Session.History.Redo());
        _s.Vm.Session.History.Undo();
       
        await TimeA("calcular", () => _s.Vm.RunAnalysisAsync());
       
        _log.Add($"mem depois de calcular {(GC.GetTotalMemory(true) - mem0) / 1e6:0} MB");
        Time("quadro com resultado", () => v.BuildFrame(1600, 900));
        if (name == "beach")
        {
            var model = Reacao.Editor.Document.ModelBridge.ToModel(_s.Vm.Session.Document);
            var forces = new Reacao.Editor.Results.ResultDesignForces(_s.Vm.LastResults);
            File.WriteAllText("/tmp/probe/ready", "");
            foreach (var id in new[] { 69, 70, 3 })
                Time($"DetailBeam/Column frio {id}", () => id == 3 ? (object?)Reacao.Codes.Concrete.ConcreteMemberDesigner.DetailColumn(model, id, forces) : Reacao.Codes.Concrete.ConcreteMemberDesigner.DetailBeam(model, id, forces));
            Time("RunDiameters 69 de novo", () => Reacao.Codes.Concrete.ConcreteMemberDesigner.DetailBeam(model, 69, forces));
            Time("abrir Concreto", () => _s.Vm.OpenConcreteModule());
            var c = _s.Vm.ConcreteModule!;
           
            c.TabIndex = 0;
            var cols = c.Members.Take(8).ToList();
            foreach (var m in cols) Time($"pilar {m.Id}", () => c.SelectedMember = m);
            Time("prumada", () => { c.ColumnTabIndex = 1; });
            c.ColumnTabIndex = 0;
            Time("aba vigas", () => { c.TabIndex = 1; });
            foreach (var m in c.Members.Take(8).ToList()) Time($"viga {m.Id}", () => c.SelectedMember = m);
            Time("aba lajes", () => { c.TabIndex = 2; });
            Time("abrir Fundações", () => { _s.Vm.OpenFoundations(); });
        }
        else
        {
            Time("abrir Ligações", () => { _s.Vm.Registry.Run("model.connections"); });
        }
        _log.Add($"mem fim {(GC.GetTotalMemory(true) - mem0) / 1e6:0} MB");
        File.WriteAllLines($"/tmp/probe/walk-{name}.txt", _log);
    }
}
