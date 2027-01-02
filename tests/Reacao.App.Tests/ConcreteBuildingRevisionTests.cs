using Reacao.Catalogs;
using Reacao.Catalogs.Profiles;
using Reacao.Core.Model;
using Reacao.App.ViewModels;
using Reacao.Editor.Editing;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.App.Tests;

/// <summary>
/// Passeio de revisão num prédio de concreto de 4 pavimentos montado só pela tela (02/01): pé-direito, pilar movido, vão na
/// laje e troca de seção acompanham o modelo, a mensagem do vão usa o nome da laje e desfazer volta o documento de antes.
/// </summary>
public sealed class ConcreteBuildingRevisionTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    private static Section Ret(string name) => ConcreteSections.TryParse(name, out var p) ? p!.ToCoreSection() : throw new InvalidOperationException(name);

    [Fact]
    public void Revisar_predio_de_quatro_pavimentos_pela_tela()
    {
        var vm = _s.Vm;
        vm.Registry.Run("file.new");
        vm.Registry.Run("model.grid");
        (vm.AxesPane!.AxesX.Spacings, vm.AxesPane.AxesY.Spacings) = ("5 5 5", "4 4");
        Assert.True(vm.AxesPane.Apply());
        vm.Registry.Run("model.levels");
        vm.LevelsPane!.LevelsGroup.Spacings = "3 3 3 3";
        Assert.True(vm.LevelsPane.Apply());

        // Térreo: pilares, vigas em cadeia, engaste na base e 6 lajes.
        vm.Registry.Run("model.member");
        var o = vm.Tools.Options;
        o.Material = o.Materials.First(m => m.Name == "C30");
        o.PickRoleCommand.Execute(o.RoleTiles.Single(t => (MemberRole)t.Value == MemberRole.Column));
        o.Section = Ret("Ret 20×40");
        double[] xs = [0, 5, 10, 15], ys = [0, 4, 8];
        foreach (var x in xs)
            foreach (var y in ys)
                vm.Tools.Point(new Vec3(x, y, 0), WorkPlane.Horizontal(0));
        o.PickRoleCommand.Execute(o.RoleTiles.Single(t => (MemberRole)t.Value == MemberRole.Beam));
        (o.Section, o.Chain) = (Ret("Ret 15×50"), true);
        var pl = WorkPlane.Horizontal(3);
        foreach (var y in ys) { foreach (var x in xs) vm.Tools.Point(new Vec3(x, y, 3), pl); vm.Tools.Escape(); }
        foreach (var x in xs) { foreach (var y in ys) vm.Tools.Point(new Vec3(x, y, 3), pl); vm.Tools.Escape(); }
        vm.Tools.Escape();
        vm.Registry.Run("model.support");
        o.SupportType = o.SupportTypes.First(t => t.Label == "Engaste");
        vm.Tools.Pick(SelectionSet.Of(nodes: [.. vm.Session.Document.Nodes.Values.Where(n => n.Z == 0).Select(n => n.Id)]));
        vm.Registry.Run("model.slab");
        foreach (var x in new[] { 2.5, 7.5, 12.5 })
            foreach (var y in new[] { 2.0, 6.0 })
                Assert.True(vm.Tools.Point(new Vec3(x, y, 3), pl));
        vm.Interaction.Tool = ToolMode.Select;
        vm.Registry.Run("model.stories");
        vm.Stories!.PickAllCommand.Execute(null);
        vm.Stories.CopyCommand.Execute(null);
        var built = vm.Session.Document;
        Assert.Equal(116, built.Members.Count);
        Assert.Equal(24, built.Plates.Count);

        // 1) Pé-direito do térreo 3 → 3,5: os nós e as lajes de cima sobem junto.
        vm.Registry.Run("model.levels");
        vm.LevelsPane.LevelsGroup.Spacings = "3,5 3 3 3";
        Assert.True(vm.LevelsPane.Apply());
        var d = vm.Session.Document;
        Assert.Equal([0, 3.5, 6.5, 9.5, 12.5], d.Nodes.Values.Select(n => Math.Round(n.Z, 3)).Distinct().Order());
        Assert.Equal([3.5, 6.5, 9.5, 12.5], d.Plates.Values.SelectMany(p => p.Outline.Select(q => Math.Round(q.Z, 3))).Distinct().Order());

        // 2) Pilar de (5;4) 40 cm em x em todos os pavimentos: as quatro lajes de cada piso seguem o canto.
        var column = d.Nodes.Values.Where(n => Math.Abs(n.X - 5) < 1e-6 && Math.Abs(n.Y - 4) < 1e-6).Select(n => n.Id).ToList();
        Assert.Equal(5, column.Count);
        vm.Interaction.Selection = SelectionSet.Of(nodes: column);
        vm.Registry.Run("edit.move");
        vm.Tools.Point(new Vec3(5, 4, 0), WorkPlane.Horizontal(0));
        vm.Tools.Point(new Vec3(5.4, 4, 0), WorkPlane.Horizontal(0));
        vm.Interaction.Tool = ToolMode.Select;
        d = vm.Session.Document;
        Assert.Equal(16, d.Plates.Values.Count(p => p.Outline.Any(q => Math.Abs(q.X - 5.4) < 1e-6 && Math.Abs(q.Y - 4) < 1e-6)));
        Assert.DoesNotContain(d.Plates.Values, p => p.Outline.Any(q => Math.Abs(q.X - 5) < 1e-6 && Math.Abs(q.Y - 4) < 1e-6));

        // 3) Vão de escada na laje do canto do 1º piso: a mensagem diz o nome da laje (dizia "L1", o número interno).
        vm.Registry.Run("model.opening");
        var floor = WorkPlane.Horizontal(3.5);
        foreach (var (x, y) in new[] { (1.0, 1.0), (2.2, 1.0), (2.2, 3.0), (1.0, 3.0) })
            Assert.True(vm.Tools.Point(new Vec3(x, y, 3.5), floor));
        vm.Tools.Enter();
        vm.Interaction.Tool = ToolMode.Select;
        var holed = Assert.Single(vm.Session.Document.Plates.Values, p => p.Openings is { Count: > 0 });
        Assert.Equal("L101", holed.Name);
        Assert.Equal(_s.L.Format("tool.opening.done", "L101"), vm.Tools.Message);

        // 4) Viga do eixo y = 0 entre x 0 e 5 no 1º piso para 15×60.
        d = vm.Session.Document;
        var beam = d.Members.Values.First(m => m.Design?.Role == MemberRole.Beam && Math.Abs(d.Nodes[m.Start.Id].Z - 3.5) < 1e-6
            && d.Nodes[m.Start.Id].Y == 0 && d.Nodes[m.End.Id].Y == 0);
        vm.Session.History.Execute(PropertyEdits.SetMembers([beam.Id], new MemberChanges { Section = Ret("Ret 15×60") }));
        Assert.Equal("Ret 15x60", vm.Session.Document.Members[beam.Id].Section.Name);

        // Desfazer as quatro mudanças volta o prédio de antes, com os níveis; refazer traz tudo de novo.
        var revised = vm.Session.Document;
        for (var i = 0; i < 4; i++)
            vm.Registry.Run("edit.undo");
        Assert.Same(built, vm.Session.Document);
        Assert.Equal([0, 3, 6, 9, 12], vm.Session.Document.Levels.Select(l => l.Elevation));
        for (var i = 0; i < 4; i++)
            vm.Registry.Run("edit.redo");
        Assert.Same(revised, vm.Session.Document);
    }
}
