using Reacao.Catalogs;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Core.Model;
using Reacao.App.ViewModels;
using Reacao.App.ViewModels.Panes;
using Reacao.Editor.Editing;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.App.Tests;

// Meta da v1.0, etapa 1 (coordenador, 26/12 07h19): a planta real do prédio de Paiva (UFRJ Macaé, 2023), que não é malha
// regular, lançada só pela tela como faria um novato: eixos e níveis, pilares e vigas sobre os eixos, lajes (L2 e L7
// nervuradas), cargas, e o pavimento tipo copiado para os outros oito. Medidas: /mnt/project-files/v1/predio-paiva-LEIAME.md
// e o gerador da frente Concreto. Conta as ações do usuário (clique, campo, botão) para medir o caminho.
public sealed class PaivaFloorPlanFromScreenTests : IDisposable
{
    private readonly Shell _s = new();
    private int _steps;

    public void Dispose() => _s.Dispose();

    private void Step(int n = 1) => _steps += n;

    private static Section Ret(string name) => ConcreteSections.TryParse(name, out var p) ? p!.ToCoreSection() : throw new InvalidOperationException(name);

    // Vigas do pavimento tipo: pontos por onde passam (os balanços das sacadas saem de V10 e V13).
    private static readonly (string Name, (double X, double Y)[] Path, bool Main, double Wall)[] Beams =
    [
        ("V1", [(0, 16.9), (4.325, 16.9), (7.98, 16.9)], true, 7.2),
        ("V2", [(-1.36, 9.84), (0, 9.84), (1.8, 9.84), (4.715, 9.84), (7.98, 9.84), (9.34, 9.84)], true, 4.3),
        ("V8", [(-1.36, 7.06), (0, 7.06), (1.8, 7.06), (4.715, 7.06), (7.98, 7.06), (9.34, 7.06)], true, 4.3),
        ("V9", [(0, 0), (4.325, 0), (7.98, 0)], true, 7.2),
        ("V10", [(0, 0), (0, 2.9), (0, 7.06), (0, 7.57), (0, 9.05), (0, 9.33), (0, 9.84), (0, 14.0), (0, 16.9)], true, 7.2),
        ("V13", [(7.98, 0), (7.98, 2.9), (7.98, 7.06), (7.98, 7.57), (7.98, 9.33), (7.98, 9.84), (7.98, 14.0), (7.98, 16.9)], true, 7.2),
        ("V3", [(-1.36, 9.33), (0, 9.33)], false, 4.8),
        ("V4", [(7.98, 9.33), (9.34, 9.33)], false, 4.8),
        ("V5", [(0, 9.05), (1.8, 9.05)], false, 4.8),
        ("V6", [(-1.36, 7.57), (0, 7.57)], false, 4.8),
        ("V7", [(7.98, 7.57), (9.34, 7.57)], false, 4.8),
        ("V11", [(1.8, 7.06), (1.8, 9.05), (1.8, 9.84)], false, 4.8),
        ("V12", [(4.715, 7.06), (4.715, 9.84)], false, 0),
    ];

    private static readonly (double X, double Y)[] Columns =
    [
        (0, 16.9), (4.325, 16.9), (7.98, 16.9), (0, 14.0), (7.98, 14.0), (0, 9.84), (4.715, 9.84), (7.98, 9.84),
        (0, 7.06), (4.715, 7.06), (7.98, 7.06), (0, 2.9), (7.98, 2.9), (0, 0), (4.325, 0), (7.98, 0),
    ];

    // Lajes: contorno, nervurada, permanente e uso (kN/m²; sacada com o guarda-corpo como pressão de mesmo momento).
    private static readonly (string Name, double X0, double Y0, double X1, double Y1, bool Ribbed, double Dead, double Live)[] Slabs =
    [
        ("L1", -1.36, 9.84, 0, 16.9, false, 3.94, 2.5), ("L2", 0, 9.84, 7.98, 16.9, true, 2.4, 1.5),
        ("L3", 7.98, 13.84, 9.34, 16.9, false, 3.94, 2.5), ("L4", 7.98, 9.84, 9.34, 12.41, false, 3.94, 2.5),
        ("L5", 1.8, 7.06, 4.715, 9.84, false, 1.0, 3.0), ("L6", -1.36, 0, 0, 7.06, false, 3.94, 2.5),
        ("L7", 0, 0, 7.98, 7.06, true, 2.4, 1.5), ("L8", 7.98, 4.49, 9.34, 7.06, false, 3.94, 2.5),
        ("L9", 7.98, 0, 9.34, 3.06, false, 3.94, 2.5),
    ];

    [Fact]
    public async Task Paiva_real_floor_plan_from_the_screen()
    {
        var vm = _s.Vm;
        vm.Registry.Run("file.new");
        Step();

        // Eixos e níveis.
        vm.Registry.Run("model.grid");
        var ax = vm.AxesPane!;
        ax.AxesX.Origin = -1.36;
        ax.AxesX.Spacings = "1,36 1,8 2,525 0,39 3,265 1,36";
        ax.AxesY.Spacings = "2,9 0,16 1,43 2,57 0,51 1,48 0,28 0,51 2,57 1,43 0,16 2,9";
        Assert.True(ax.Apply(), ax.Error);
        Step(5);
        vm.Registry.Run("model.levels");
        var lv = vm.LevelsPane!;
        lv.LevelsGroup.Spacings = "2,85 8x2,8";
        Assert.True(lv.Apply(), lv.Error);
        Step(3);
        var log = new List<string> { $"eixos {vm.Session.Document.GridAxes.Count}, níveis {string.Join(" ", vm.Session.Document.Levels.Select(l => l.Elevation))} ({_steps} ações)" };

        // Pilares e vigas do 1º piso, clicando nas interseções dos eixos.
        vm.Registry.Run("model.member");
        var o = vm.Tools.Options;
        o.Material = o.Materials.First(m => m.Name == "C25");
        o.PickRoleCommand.Execute(o.RoleTiles.Single(t => (MemberRole)t.Value == MemberRole.Column));
        o.Section = Ret("Ret 20×50");
        Step(4);
        // Com níveis no modelo, um clique na planta lança o pilar até o nível de cima (antes eram dois: pé e topo).
        var plane = WorkPlane.Horizontal(0);
        foreach (var (x, y) in Columns)
        {
            vm.Tools.Point(new Vec3(x, y, 0), plane);
            Step();
        }

        Assert.Equal(16, vm.Session.Document.Members.Values.Count(m => m.Start.Z == 0 && m.End.Z == 2.85));

        var at = _steps;
        o.PickRoleCommand.Execute(o.RoleTiles.Single(t => (MemberRole)t.Value == MemberRole.Beam));
        o.Chain = true;
        Step(2);
        var floor = WorkPlane.Horizontal(2.85);
        var main = true;
        foreach (var b in Beams)
        {
            if (b.Main != main || b.Name == "V1")
            {
                o.Section = Ret(b.Main ? "Ret 20×60" : "Ret 12×40");
                main = b.Main;
                Step();
            }

            foreach (var (x, y) in b.Path)
            {
                vm.Tools.Point(new Vec3(x, y, 2.85), floor);
                Step();
            }

            vm.Tools.Escape();
            Step();
        }

        vm.Tools.Escape();
        log.Add($"pilares e vigas: {vm.Session.Document.Members.Count} barras ({at} + {_steps - at} ações)");

        vm.Registry.Run("model.support");
        vm.Tools.Pick(SelectionSet.Of(nodes: [.. vm.Session.Document.Nodes.Values.Where(n => n.Z == 0).Select(n => n.Id)]));
        vm.Interaction.Tool = ToolMode.Select;
        Step(2);

        // Lajes.
        at = _steps;
        vm.Registry.Run("model.slab");
        o.PlateThickness = 0.10;
        Step(2);
        // As lajes fechadas por vigas (L2, L5 e L7) saem com um clique dentro do vão; as sacadas têm borda livre e vão por cantos.
        foreach (var s in Slabs.Where(x => x.Name is "L2" or "L5" or "L7"))
        {
            vm.Tools.Point(new Vec3((s.X0 + s.X1) / 2 + 0.3, (s.Y0 + s.Y1) / 2 + 0.2, 2.85), floor);
            Step();
        }

        Assert.Equal(3, vm.Session.Document.Plates.Count);
        foreach (var s in Slabs.Where(x => x.Name is not ("L2" or "L5" or "L7")))
        {
            Vec3[] corners = [new(s.X0, s.Y0, 2.85), new(s.X1, s.Y0, 2.85), new(s.X1, s.Y1, 2.85), new(s.X0, s.Y1, 2.85)];
            foreach (var c in corners.Append(corners[0]))
            {
                vm.Tools.Point(c, floor);
                Step();
            }
        }

        vm.Interaction.Tool = ToolMode.Select;
        var d = vm.Session.Document;
        log.Add($"lajes {d.Plates.Count} ({_steps - at} ações)");
        Assert.Equal(9, d.Plates.Count);
        int[] PlatesOf(Func<(string Name, double X0, double Y0, double X1, double Y1, bool Ribbed, double Dead, double Live), bool> where) =>
            [.. Slabs.Where(where).Select(x => vm.Session.Document.Plates.Values.Single(p => Math.Abs(p.Outline.Min(v => v.X) - x.X0) < 1e-6
                && Math.Abs(p.Outline.Min(v => v.Y) - x.Y0) < 1e-6 && Math.Abs(p.Outline[0].Z - 2.85) < 1e-6).Id)];

        // L2 e L7 nervuradas pelo inspetor.
        at = _steps;
        vm.Interaction.Selection = SelectionSet.Of(plates: PlatesOf(x => x.Ribbed));
        Step(2);
        var type = vm.Dock.Properties.Fields.OfType<ChoiceField>().Single(f => f.Label == _s.L["plate.slabType"]);
        type.Selected = type.Items.Single(i => i.Label == _s.L["plate.slabType.Ribbed"]);
        Step();
        log.Add($"nervuradas ({_steps - at} ações): {string.Join(", ", vm.Session.Document.Plates.Values.Select(p => p.System?.Type.ToString() ?? "-"))}");

        // Cargas nas lajes, por grupo de valor, no caso permanente e no de uso do arquivo novo.
        at = _steps;
        d = vm.Session.Document;
        var perm = d.LoadCases.First(c => c.Nature == LoadNature.Permanent).Key;
        var live = d.LoadCases.First(c => c.Nature == LoadNature.Variable).Key;
        foreach (var (key, value) in new (int, Func<(string Name, double X0, double Y0, double X1, double Y1, bool Ribbed, double Dead, double Live), double>)[] { (perm, x => x.Dead), (live, x => x.Live) })
            foreach (var group in Slabs.GroupBy(value))
            {
                vm.Interaction.Selection = SelectionSet.Of(plates: PlatesOf(x => value(x) == group.Key));
                Step(group.Count());
                var f = vm.Dock.Properties.Fields.OfType<PanelLoadsField>().Single();
                f.Case = f.Cases.Single(c => c.Value == key);
                f.Magnitude = group.Key.ToString(_s.L.Culture);
                f.AddCommand.Execute(null);
                Assert.Equal("", f.Error);
                Step(3);
            }

        log.Add($"cargas nas lajes ({_steps - at} ações)");

        // Alvenaria nas vigas: ferramenta de carga em barra, um valor por vez, clicando nos trechos.
        at = _steps;
        vm.Dock.Project.SelectedCase = vm.Dock.Project.Cases.Single(c => c.Value == perm);
        vm.Registry.Run("loads.member");
        o.WholeBeam = true; // um clique por viga, não por trecho
        Step(3);
        foreach (var group in Beams.Where(b => b.Wall > 0).GroupBy(b => b.Wall))
        {
            o.LoadValue = group.Key;
            Step();
            var ids = group.Select(b => (b.Path[0], b.Path[1])).Select(seg => vm.Session.Document.Members.Values.Single(m =>
                Math.Abs(m.Start.Z - 2.85) < 1e-6 && Math.Abs(m.End.Z - 2.85) < 1e-6
                && Near(m, seg.Item1.X, seg.Item1.Y) && Near(m, seg.Item2.X, seg.Item2.Y)).Id).ToList();
            vm.Tools.Pick(SelectionSet.Of(members: ids));
            Step(ids.Count);
        }

        vm.Interaction.Tool = ToolMode.Select;
        log.Add($"alvenaria nas vigas ({_steps - at} ações)");

        // O tipo copiado para os outros oito pavimentos.
        at = _steps;
        vm.Registry.Run("model.stories");
        var st = vm.Stories!;
        Step();
        log.Add("pavimentos: " + string.Join(" | ", st.Targets.Select(t => t.Text)) + " origem " + st.Source?.Name);
        st.PickAllCommand.Execute(null);
        Step();

        st.CopyCommand.Execute(null);
        Step();
        d = vm.Session.Document;
        log.Add($"cópia ({_steps - at} ações): {st.Status} -> barras {d.Members.Count}, lajes {d.Plates.Count}, cargas {d.LoadCases.Sum(c => c.Loads.Count)}");

        Assert.Equal((477, 81), (d.Members.Count, d.Plates.Count)); // como o arquivo único da frente Concreto

        // Nomes como no Eberick e no arquivo da Concreto: P1… com os lances, V101… por pavimento, L101… (um clique).
        Assert.True(vm.Registry.Run("model.numberPieces"));
        Step();
        d = vm.Session.Document;
        log.Add(vm.Message);
        var p1 = d.MemberGroups.Single(g => g.Name == "P1");
        Assert.Equal(9, p1.Members.Count);
        Assert.All(p1.Members, id => Assert.Equal((0.0, 16.9), (d.Members[id].Start.X, d.Members[id].Start.Y)));
        Assert.Equal(16, d.MemberGroups.Count(g => g.Name.StartsWith('P')));
        string PieceAt(double x0, double y0, double x1, double y1, double z) => d.Pieces.Single(p => p.Members.Any(id =>
            d.Members[id] is var m && Math.Abs(m.Start.Z - z) < 1e-6 && Near(m, x0, y0) && Near(m, x1, y1))).Name;
        Assert.Equal("V101", PieceAt(0, 16.9, 4.325, 16.9, 2.85)); // V1 da fonte, no 1º piso
        Assert.Equal("V102", PieceAt(-1.36, 9.84, 0, 9.84, 2.85));
        Assert.Equal("V110", PieceAt(0, 0, 0, 2.9, 2.85)); // a primeira vertical, à esquerda
        Assert.Equal("V913", PieceAt(7.98, 0, 7.98, 2.9, 25.25));
        var v103 = d.MemberGroups.Single(g => g.Name == "V103").Members.Single(); // de um trecho só: grupo de uma barra, como na fonte
        Assert.True(Near(d.Members[v103], -1.36, 9.33) && Near(d.Members[v103], 0, 9.33));
        string SlabAt(double x0, double y0) => d.Plates.Values.Single(p => p.Outline.All(v => Math.Abs(v.Z - 2.85) < 1e-6)
            && Math.Abs(p.Outline.Min(v => v.X) - x0) < 1e-6 && Math.Abs(p.Outline.Min(v => v.Y) - y0) < 1e-6).Name!;
        Assert.Equal(("L101", "L102", "L103", "L104"), (SlabAt(-1.36, 9.84), SlabAt(0, 9.84), SlabAt(7.98, 13.84), SlabAt(7.98, 9.84))); // L1…L4 nível 1 da fonte

        // O nome fica editável no inspetor da barra.
        var v101 = d.Pieces.Single(p => p.Name == "V101").Members[0];
        vm.Interaction.Selection = SelectionSet.Of(members: [v101]);
        var name = vm.Dock.Properties.Fields.OfType<TextField>().Single(f => f.Label == _s.L["piece.name"]);
        Assert.Equal("V101", name.Text);
        name.Text = "V102";
        name.Commit();
        Assert.Equal(_s.L["piece.name.taken"], name.Error);
        name.Text = "VA-1";
        name.Commit();
        Assert.Contains(vm.Session.Document.Pieces, p => p.Name == "VA-1");
        vm.Interaction.Selection = SelectionSet.Of(members: [v103]);
        var single = vm.Dock.Properties.Fields.OfType<TextField>().Single(f => f.Label == _s.L["piece.name"]);
        single.Text = "V103A";
        single.Commit();
        Assert.Equal([v103], vm.Session.Document.MemberGroups.Single(g => g.Name == "V103A").Members); // o nome sobrevive às edições
        vm.Interaction.Selection = SelectionSet.Empty;

        await vm.RunAnalysisAsync();
        Assert.True(vm.HasResults, vm.Message);
        Assert.True(vm.Registry.Run("design.concrete"));
        await vm.LastOperation!;
        Assert.Equal(477, vm.ConcreteChecks!.Rows.Count);

        // 252 ações antes de 26/12 07h (pilar em dois cliques, laje por cantos, carga trecho por trecho, pavimento por pavimento).
        Assert.True(_steps <= 194, string.Join("\n", log) + $"\ntotal {_steps}");
    }

    private static bool Near(Member m, double x, double y) =>
        Math.Abs(m.Start.X - x) < 1e-6 && Math.Abs(m.Start.Y - y) < 1e-6 || Math.Abs(m.End.X - x) < 1e-6 && Math.Abs(m.End.Y - y) < 1e-6;
}
