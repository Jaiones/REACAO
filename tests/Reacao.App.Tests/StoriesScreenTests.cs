using Reacao.App.ViewModels.Panes;
using Reacao.Core.Model;
using Reacao.Editor.Editing;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.App.Tests;

/// <summary>Reaproveitar pavimento pela tela: copiar o andar para cima e propagar uma mudança para os iguais.</summary>
public sealed class StoriesScreenTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public async Task Copia_o_andar_e_propaga_a_mudanca_para_os_de_planta_igual()
    {
        await _s.Vm.OpenExampleAsync();
        var vm = _s.Vm;
        var sample = vm.Session.Document.Members.Values.First();
        vm.Registry.Run("file.new");
        var h = vm.Session.History;
        Vec3[] c = [new(0, 0, 0), new(6, 0, 0), new(6, 5, 0), new(0, 5, 0)];
        foreach (var p in c)
            h.Execute(DrawEdits.AddMember(p, p + new Vec3(0, 0, 3), sample.Section, sample.Material));
        for (var i = 0; i < 4; i++)
            h.Execute(DrawEdits.AddMember(c[i] + new Vec3(0, 0, 3), c[(i + 1) % 4] + new Vec3(0, 0, 3), sample.Section, sample.Material));
        h.Execute(new EditCommand("test.levels", d => d with { Levels = [new Level("Térreo", 0), new Level("P1", 3), new Level("P2", 6), new Level("P3", 9)] }));

        vm.Registry.Run("model.stories");
        var st = vm.Stories!;
        Assert.Equal("P1", st.Source!.Name);
        Assert.Equal(["P2", "P3"], st.Targets.Select(t => t.Story.Name));
        Assert.All(st.Targets, t => Assert.False(t.Picked)); // vazios: nada marcado
        foreach (var t in st.Targets)
            t.Picked = true;
        st.CopyCommand.Execute(null);
        Assert.Equal(24, vm.Session.Document.Members.Count);
        Assert.Equal(_s.L.Format("edit.copyStory", "P1"), _s.L.Format(h.UndoCommand!.NameKey, h.UndoCommand.Args));

        // Agora os de cima têm planta igual e vêm marcados; muda uma viga do P1 e propaga.
        Assert.All(st.Targets, t => Assert.True(t.Alike && t.Picked));
        var d = vm.Session.Document;
        var beam = d.Members.Values.First(m => d.Nodes[m.Start.Id].Z == 3 && d.Nodes[m.End.Id].Z == 3);
        h.Execute(PropertyEdits.SetMembers([beam.Id], new MemberChanges { Section = beam.Section with { Name = "Trocada" } }));
        st.PropagateCommand.Execute(null);
        Assert.Equal(24, vm.Session.Document.Members.Count);
        Assert.Equal(3, vm.Session.Document.Members.Values.Count(m => m.Section.Name == "Trocada"));
        Assert.Contains("P2, P3", st.Status);
    }
}
