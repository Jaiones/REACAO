using Reacao.App.ViewModels.Panes;
using Reacao.Core.Model;
using Reacao.Editor.Editing;
using Xunit;

namespace Reacao.App.Tests;

/// <summary>Janela Tipo de barra (item 3 da segunda avaliação de 03/12, ADR 0030).</summary>
public sealed class MemberDesignWorkflowTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    private MemberDesignViewModel W => _s.Vm.MemberDesign!;

    private static DesignText F(IEnumerable<DesignText> list, string label) => list.Single(f => f.Label.StartsWith(label, StringComparison.Ordinal));

    [Fact]
    public async Task Tie_type_makes_the_member_tension_only_in_the_analysis_with_one_undo()
    {
        // Lote C de 05/12 (ADR 0037): o tirante do CYPE 3D só trabalha tracionado também no cálculo.
        await _s.Vm.OpenExampleAsync();
        var diagonals = _s.Vm.Session.Document.Members.Values.Where(m => m.Behavior == MemberBehavior.Truss).Select(m => m.Id).ToList();
        Assert.NotEmpty(diagonals);
        // Começam como treliça comum e genéricas (no exemplo já são tirantes).
        _s.Vm.Session.History.Execute(MemberKinds.Set(diagonals, MemberKind.Truss));
        _s.Vm.Session.History.Execute(MemberDesignEdits.Set(diagonals.ToDictionary(id => id,
            id => (MemberDesign.Default, new SectionPlacement()))));
        _s.Vm.Interaction.Selection = SelectionSet.Of(members: diagonals);
        _s.Vm.Dock.Properties.ShowMemberDesignCommand.Execute(null);
        W.PickRoleCommand.Execute(W.RoleCards.Single(c => c.Role.Value == MemberRole.Tie));
        W.SelectedTab = 0;
        Assert.True(W.ApplyChanges());
        var d = _s.Vm.Session.Document;
        Assert.All(diagonals, id => Assert.Equal((MemberRole.Tie, MemberKind.Bracing),
            (d.Members[id].Design!.Role, MemberKinds.KindOf(d.Members[id]))));

        _s.Vm.Registry.Run("edit.undo");
        Assert.All(diagonals, id => Assert.Equal(MemberKind.Truss, MemberKinds.KindOf(_s.Vm.Session.Document.Members[id])));
    }

    [Fact]
    public async Task Only_changed_fields_are_applied_to_the_selection_with_undo_and_file()
    {
        await _s.Vm.OpenExampleAsync();
        var ids = _s.Vm.Session.Document.Members.Keys.Take(2).ToList();
        _s.Vm.Interaction.Selection = SelectionSet.Of(members: [ids[0]]);
        _s.Vm.Dock.Properties.ShowMemberDesignCommand.Execute(null);
        Assert.Equal($"Barra {ids[0]} · {_s.Vm.Session.Document.Members[ids[0]].Section.Name}", W.Header);

        // Primeira barra: K = 0,7 e flecha L/250. O Aplicar vale só para a aba aberta (item 8 de 05/12): a flecha
        // digitada continua esperando, mesmo com a janela refeita pelo modelo novo.
        F(W.Buckling, "Ky").Text = "0,7";
        F(W.Deflection, "Total: L").Text = "250";
        W.SelectedTab = 1;
        Assert.True(W.ApplyChanges());
        var d0 = _s.Vm.Session.Document.Members[ids[0]].Design!;
        Assert.Equal(0.7, d0.BucklingY!.Factor!.Value);
        Assert.Null(d0.Deflection);
        Assert.Equal("250", F(W.Deflection, "Total: L").Text);
        W.SelectedTab = 3;
        Assert.True(W.ApplyChanges());
        d0 = _s.Vm.Session.Document.Members[ids[0]].Design!;
        Assert.Equal((0.7, 250.0), (d0.BucklingY!.Factor!.Value, d0.Deflection!.Total!.Ratio!.Value));

        // As duas juntas: Ky aparece como "vários"; mudar só o tipo mantém o K da primeira.
        _s.Vm.Interaction.Selection = SelectionSet.Of(members: ids);
        Assert.Equal("2 barras selecionadas", W.Header);
        Assert.Equal("vários", F(W.Buckling, "Ky").Placeholder);
        Assert.Equal(MemberRole.Generic, W.Role!.Value); // as duas são genéricas
        W.PickRoleCommand.Execute(W.RoleCards.Single(c => c.Role.Value == MemberRole.Column));
        Assert.True(W.RoleCards.Single(c => c.Role.Value == MemberRole.Column).IsSelected);
        W.SelectedTab = 0;
        Assert.True(W.ApplyChanges());
        var d = _s.Vm.Session.Document;
        Assert.All(ids, id => Assert.Equal(MemberRole.Column, d.Members[id].Design!.Role));
        Assert.Equal(0.7, d.Members[ids[0]].Design!.BucklingY!.Factor);
        Assert.Null(d.Members[ids[1]].Design!.BucklingY);

        // Valor inválido e regra do núcleo: nada é gravado.
        W.SelectedTab = 2;
        F(W.Lateral, "Lb da mesa superior").Text = "abc";
        Assert.False(W.ApplyChanges());
        Assert.StartsWith("Número inválido", W.Error, StringComparison.Ordinal);
        F(W.Lateral, "Lb da mesa superior").Text = "2";
        F(W.Lateral, "ou travamentos da superior").Text = "1";
        Assert.False(W.ApplyChanges());
        Assert.Contains("informe o Lb ou as posições", W.Error);

        // Disposição: ponto 8 (topo) e considerar no cálculo.
        F(W.Lateral, "Lb da mesa superior").Text = "";
        W.PickPointCommand.Execute(W.Tiles.Single(t => t.Label == "8"));
        W.Flags[3].Value = true;
        W.SelectedTab = 4;
        Assert.True(W.ApplyChanges());
        Assert.All(ids, id => Assert.Equal(InsertionPoint.TopCenter, _s.Vm.Session.Document.Members[id].Placement!.Point));

        // Desfazer e gravar/reabrir.
        _s.Vm.Registry.Run("edit.undo");
        Assert.Null(_s.Vm.Session.Document.Members[ids[0]].Placement);
        var path = Path.Combine(Path.GetDirectoryName(_s.Store.Path)!, "tipo-barra.reacao");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        _s.Vm.Session.Save(path);
        _s.Vm.Session.New();
        _s.Vm.Session.Open(path);
        Assert.Equal(MemberRole.Column, _s.Vm.Session.Document.Members[ids[1]].Design!.Role);
        Assert.Equal(0.7, _s.Vm.Session.Document.Members[ids[0]].Design!.BucklingY!.Factor);
    }

    private async Task<int[]> OpenOn(int count)
    {
        await _s.Vm.OpenExampleAsync();
        var ids = _s.Vm.Session.Document.Members.Values.Where(m => m.Section.Name.StartsWith("W 410", StringComparison.Ordinal))
            .Take(count).Select(m => m.Id).ToArray();
        _s.Vm.Interaction.Selection = SelectionSet.Of(members: ids);
        _s.Vm.OpenMemberDesign();
        return ids;
    }

    [Fact]
    public async Task Ribbon_arrow_opens_the_window_on_each_tab()
    {
        await OpenOn(1);
        var menu = _s.Vm.Ribbon.Tabs.Single(t => t.Tab == Reacao.App.Commands.RibbonTab.Model).Groups.SelectMany(g => g.Items)
            .Single(b => b.Id == "model.memberDesign").MenuItems;
        Assert.Equal(["Verificação", "Flambagem", "Flambagem lateral", "Flecha limite", "Disposição da seção"], menu.Select(m => m.Label));
        menu[4].Run.Execute(null);
        Assert.Equal(4, W.SelectedTab);
        menu[1].Run.Execute(null);
        Assert.Equal(1, W.SelectedTab);
    }

    [Fact]
    public async Task Roll_buttons_set_the_roll_angle_with_the_placement_in_one_undo_step()
    {
        var ids = await OpenOn(2);
        W.SelectedTab = 4;
        Assert.True(W.IsRollStanding);
        Assert.NotNull(W.Outline); // W 410 do catálogo: o desenho do perfil nos botões e na posição

        W.PickRollCommand.Execute("1");
        W.Point = InsertionPoint.TopCenter;
        Assert.True(W.ApplyChanges());
        var d = _s.Vm.Session.Document;
        Assert.All(ids, id => Assert.Equal(Math.PI / 2, d.Members[id].RollAngle, 12));
        Assert.All(ids, id => Assert.Equal(InsertionPoint.TopCenter, d.Members[id].Placement!.Point));
        Assert.True(W.IsRollLying);

        W.PickRollCommand.Execute("2");
        W.RollText = "trinta";
        Assert.False(W.ApplyChanges());
        W.RollText = "30";
        Assert.Equal(Math.PI / 6, W.RollRadians, 12);
        Assert.True(W.ApplyChanges());
        Assert.Equal(Math.PI / 6, _s.Vm.Session.Document.Members[ids[0]].RollAngle, 12);

        _s.Vm.Undo();
        _s.Vm.Undo();
        Assert.All(ids, id => Assert.Equal(0, _s.Vm.Session.Document.Members[id].RollAngle));
        Assert.All(ids, id => Assert.Null(_s.Vm.Session.Document.Members[id].Placement));
    }

    [Fact]
    public async Task Offsets_same_at_both_ends_or_different_in_local_and_global_axes()
    {
        var ids = await OpenOn(1);
        W.SelectedTab = 4;
        Assert.True(W.SameLocal);
        Assert.True(W.SameGlobal);
        W.Offsets[0].Text = "-100"; // y local
        W.GlobalOffsets[2].Text = "150"; // Z global
        Assert.True(W.ApplyChanges());
        var p = _s.Vm.Session.Document.Members[ids[0]].Placement!;
        Assert.Equal(-0.1, p.LocalOffsetAtStart.Y, 9);
        Assert.Equal(-0.1, p.LocalOffsetAtEnd.Y, 9);
        Assert.Equal(0.15, p.GlobalOffsetAtStart.Z, 9);
        Assert.Equal(0.15, p.GlobalOffsetAtEnd.Z, 9);

        // Diferentes em cada ponta: o fim fica com o seu campo.
        Assert.True(W.SameGlobal);
        W.SameGlobal = false;
        W.GlobalOffsets[5].Text = "50";
        Assert.True(W.ApplyChanges());
        p = _s.Vm.Session.Document.Members[ids[0]].Placement!;
        Assert.Equal(0.15, p.GlobalOffsetAtStart.Z, 9);
        Assert.Equal(0.05, p.GlobalOffsetAtEnd.Z, 9);
        Assert.False(W.SameGlobal); // relido do modelo: pontas diferentes
    }

    [Fact]
    public async Task Buckling_presets_fill_k_and_clear_the_length()
    {
        await OpenOn(1);
        F(W.Buckling, "ou comprimento Lfl,y").Text = "3";
        W.PickBucklingYCommand.Execute(W.BucklingPresets[0]);
        Assert.Equal("0,5", F(W.Buckling, "Ky").Text);
        Assert.Equal("", F(W.Buckling, "ou comprimento Lfl,y").Text);
        W.PickBucklingZCommand.Execute(W.BucklingPresets[3]);
        Assert.Equal("2", F(W.Buckling, "Kz").Text);
        Assert.Equal((0.5, 2.0), (W.Sketch.Ky, W.Sketch.Kz));
        Assert.Equal(6, W.RoleCards.Count);
        Assert.All(W.RoleCards, c => Assert.False(string.IsNullOrWhiteSpace(c.Text)));
    }

    [Fact]
    public async Task Sketch_follows_the_typed_values()
    {
        await OpenOn(1);
        Assert.Equal(1, W.Sketch.Ky);
        F(W.Buckling, "Ky").Text = "0,5";
        F(W.Buckling, "ou comprimento Lfl,z").Text = (W.Length * 2).ToString(System.Globalization.CultureInfo.InvariantCulture);
        F(W.Lateral, "ou travamentos da superior").Text = "1; 2";
        F(W.Deflection, "Total: L").Text = "300";
        var k = W.Sketch;
        Assert.Equal((0.5, 2.0), (k.Ky, Math.Round(k.Kz, 9)));
        Assert.Equal([1.0, 2.0], k.TopBraces);
        Assert.Equal(300, k.Ratio);
    }
}

/// <summary>Desenho da disposição: o y local à esquerda (visto do nó inicial) e o giro no sentido do eixo x.</summary>
public sealed class PlacementSketchTests
{
    [Fact]
    public void Section_is_seen_from_the_start_node_and_rolls_about_x()
    {
        Assert.Equal((-1.0, 0.0), Views.Controls.PlacementSketch.ToSketch(1, 0, 0));
        var (x, up) = Views.Controls.PlacementSketch.ToSketch(0, 1, Math.PI / 2);
        Assert.Equal((1.0, 0.0), (Math.Round(x, 12), Math.Round(up, 12))); // z local vai para a direita com +90°
    }

    [Fact]
    public void Insertion_points_sit_on_the_section_envelope()
    {
        var outline = Reacao.Editor.Scene.ProfileOutline.FromCatalog(Reacao.Catalogs.Profiles.ProfileCatalogs.FindAll("W 410 x 46,1").First())!;
        var pts = Views.Controls.PlacementSketch.InsertionPoints(outline);
        Assert.Equal(10, pts.Count);
        var top = pts.Single(p => p.Point == InsertionPoint.TopLeft);
        var all = outline.Loops.SelectMany(l => l.Points).ToList();
        Assert.Equal(all.Max(p => p.U), top.U, 9); // esquerda = y+
        Assert.Equal(all.Max(p => p.V), top.V, 9);
        Assert.Equal((0.0, 0.0), (pts.Single(p => p.Point == InsertionPoint.Centroid).U, pts.Single(p => p.Point == InsertionPoint.Centroid).V));
    }

    [Fact]
    public void Buckled_shape_has_one_half_wave_per_effective_length()
    {
        Assert.Equal(1, Views.Controls.MemberSketch.BuckledShape(0.5, 1), 12);
        Assert.Equal(0, Views.Controls.MemberSketch.BuckledShape(0.5, 0.5), 12); // K = 0,5: nó no meio
        Assert.Equal(1, Views.Controls.MemberSketch.BuckledShape(1, 2), 12); // K = 2: ponta livre no máximo
    }

}

