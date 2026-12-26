using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.Editor.Tests;

// Ferramentas de desenho e edição: regras de edição e geometria elementar (translação e reflexão), sem cálculo de
// engenharia. O pórtico de teste (SampleModels.Frame) tem nós 1 (0;0;0), 2 (0;0;3), 3 (5;0;3) e 4 (5;0;0).

public class DrawEditsTests
{
    private static ModelDocument Frame() => ModelBridge.FromModel(SampleModels.Frame());

    private static (double, double, double) Xyz(Node n) => (n.X, n.Y, n.Z);

    [Fact]
    public void Member_between_points_reuses_existing_nodes_and_creates_missing_ones()
    {
        var d = DrawEdits.AddMember(new Vec3(0, 0, 3), new Vec3(2.00004, 0, 6), SampleModels.W, SampleModels.Steel).Apply(Frame());
        Assert.Equal(5, d.Nodes.Count);
        var m = d.Members[4];
        Assert.Equal(2, m.Start.Id);
        Assert.Equal((2.0, 0.0, 6.0), Xyz(d.Nodes[m.End.Id])); // arredondado ao décimo de milímetro

        // Repetida (nos dois sentidos) ou de comprimento nulo: nada muda.
        var same = DrawEdits.AddMember(new Vec3(2, 0, 6), new Vec3(0, 0, 3), SampleModels.W, SampleModels.Steel).Apply(d);
        Assert.Same(d, same);
        Assert.Same(d, DrawEdits.AddMember(new Vec3(1, 1, 1), new Vec3(1, 1, 1), SampleModels.W, SampleModels.Steel).Apply(d));
    }

    [Fact]
    public void Supports_are_set_replaced_and_removed()
    {
        var d = DrawEdits.SetSupports([1, 2], SupportType.Pinned).Apply(Frame());
        Assert.Equal(SupportKind.Pinned, SceneModel.KindOf(d.Supports[1]));
        Assert.Equal(SupportKind.Pinned, SceneModel.KindOf(d.Supports[2]));
        d = DrawEdits.SetSupports([2], SupportType.RollerZ).Apply(d);
        Assert.Equal(SupportKind.Roller, SceneModel.KindOf(d.Supports[2]));
        d = DrawEdits.SetSupports([1, 2], SupportType.None).Apply(d);
        Assert.False(d.Supports.ContainsKey(1));
        Assert.True(d.Supports.ContainsKey(4));
    }

    [Fact]
    public void Loads_go_to_the_chosen_case_and_survive_the_bridge()
    {
        var doc = Frame();
        var key = doc.LoadCases[0].Key;
        var d = DrawEdits.AddNodalLoads(key, [3], 0, 0, -12).Apply(doc);
        d = DrawEdits.AddMemberLoads(key, [1, 3], LoadDirection.GlobalX, 2.5).Apply(d);
        Assert.Equal(2 + 1 + 2, d.LoadCases[0].Loads.Count);
        Assert.Same(d, DrawEdits.AddNodalLoads(key, [3], 0, 0, 0).Apply(d));
        Assert.Same(d, DrawEdits.AddMemberLoads(999, [1], LoadDirection.GlobalZ, 1).Apply(d));

        var model = ModelBridge.ToModel(d);
        Assert.Contains(model.LoadCases[0].NodalLoads, l => l.Node.Id == 3 && l.Fz == -12);
        Assert.Equal(2, model.LoadCases[0].UniformLoads.Count(l => l.Direction == LoadDirection.GlobalX));
    }

    [Fact]
    public void Move_takes_selected_nodes_and_member_ends()
    {
        var d = DrawEdits.Move(SelectionSet.Of(members: [2]), new Vec3(0, 1, 0.5)).Apply(Frame());
        Assert.Equal((0.0, 1.0, 3.5), Xyz(d.Nodes[2]));
        Assert.Equal((5.0, 1.0, 3.5), Xyz(d.Nodes[3]));
        Assert.Equal((0.0, 0.0, 0.0), Xyz(d.Nodes[1]));
    }

    [Fact]
    public void Copy_brings_supports_and_loads_and_merges_coincident_nodes()
    {
        // Copia o pórtico inteiro 6 m em Y: 4 nós, 3 barras, 2 apoios e as cargas (nodal no nó 2 e uniforme na barra 2).
        var all = SelectionSet.All(Frame());
        var d = DrawEdits.Copy(all, new Vec3(0, 6, 0)).Apply(Frame());
        Assert.Equal(8, d.Nodes.Count);
        Assert.Equal(6, d.Members.Count);
        Assert.Equal(4, d.Supports.Count);
        Assert.Equal(4, d.LoadCases[0].Loads.Count);
        Assert.Contains(d.Nodes.Values, n => Xyz(n) == (5.0, 6.0, 3.0));
        ModelBridge.ToModel(d); // continua consistente

        // Copiar a viga sobre ela mesma (vetor nulo) não cria nada.
        var none = DrawEdits.Copy(SelectionSet.Of(members: [2]), Vec3.Zero).Apply(Frame());
        Assert.Equal(4, none.Nodes.Count);
        Assert.Equal(3, none.Members.Count);

        // Onde já existe barra entre os nós de destino, no sentido contrário, a cópia não a repete.
        var there = DrawEdits.AddMember(new Vec3(5, 6, 3), new Vec3(0, 6, 3), Frame().Members[2].Section, Frame().Members[2].Material).Apply(Frame());
        Assert.Equal(4, DrawEdits.Copy(SelectionSet.Of(members: [2]), new Vec3(0, 6, 0)).Apply(there).Members.Count);
    }

    [Fact]
    public void Array_makes_n_copies_sharing_the_nodes_in_between()
    {
        // Coluna 1 (de z = 0 a 3) repetida 3 vezes a cada 3 m em Z: vira uma prumada de 4 trechos.
        var d = DrawEdits.Array(SelectionSet.Of(members: [1]), new Vec3(0, 0, 3), 3).Apply(Frame());
        Assert.Equal(3 + 3, d.Members.Count);
        Assert.Equal(4 + 3, d.Nodes.Count); // reaproveita o nó 2 (z = 3) e cria z = 6, 9 e 12
        Assert.Contains(d.Nodes.Values, n => Xyz(n) == (0.0, 0.0, 12.0));
    }

    [Fact]
    public void Mirror_reflects_across_the_plane_and_keeps_the_original()
    {
        // Espelha a coluna da esquerda pelo plano x = 10: aparece uma coluna em x = 20.
        var d = DrawEdits.Mirror(SelectionSet.Of(members: [1]), new Vec3(10, 0, 0), Vec3.UnitX).Apply(Frame());
        Assert.Equal(4, d.Members.Count);
        var m = d.Members[4];
        Assert.Equal((20.0, 0.0, 0.0), Xyz(d.Nodes[m.Start.Id]));
        Assert.Equal((20.0, 0.0, 3.0), Xyz(d.Nodes[m.End.Id]));
        Assert.True(d.Supports.ContainsKey(m.Start.Id)); // o engaste vem junto
    }

    [Fact]
    public void Copied_member_keeps_its_attributes()
    {
        var doc = Frame();
        var pinned = doc.Members[2].With() is var b ? new Member(b.Id, b.Start, b.End, b.Section, b.Material) { ConnectionAtStart = EndConnection.Pinned, RollAngle = 0.3 } : null;
        doc = doc with { Members = doc.Members.SetItem(2, pinned!) };
        var d = DrawEdits.Copy(SelectionSet.Of(members: [2]), new Vec3(0, 0, 3)).Apply(doc);
        var copy = d.Members[4];
        Assert.Equal(EndConnection.Pinned, copy.ConnectionAtStart);
        Assert.Equal(0.3, copy.RollAngle);
    }

    [Fact]
    public void Scene_shows_the_loads_of_the_requested_case()
    {
        var doc = Frame();
        var key = doc.LoadCases[0].Key;
        var none = SceneModel.Build(doc);
        Assert.Empty(none.NodalLoads);
        var s = SceneModel.Build(doc, loadCaseKey: key);
        Assert.Equal(new Vec3(5, 0, 0), s.NodalLoads.Single().Force);
        var beam = s.MemberLoads.Single();
        Assert.Equal(Vec3.UnitZ, beam.Direction);
        Assert.Equal(-10, beam.StartValue);

        var cam = new Camera();
        cam.SetOrientation(ViewOrientation.Front);
        cam.Fit(s.Bounds, 800, 600);
        var frame = FrameBuilder.Build(s, cam, 800, 600, new DisplayOptions { ShowLoads = true });
        Assert.Equal(1 + 7, frame.Arrows.Count);
        // A carga de −10 kN/m em Z aponta para baixo na tela (y cresce para baixo).
        Assert.All(frame.Arrows.Where(a => !a.IsNodal), a => Assert.True(a.Head.Y > a.Tail.Y));
        // A nodal de +5 kN em X aponta para a direita.
        var nodal = frame.Arrows.Single(a => a.IsNodal);
        Assert.True(nodal.Head.X > nodal.Tail.X);
        Assert.Contains(frame.LoadLabels, l => l.IsNodal && l.Value == 5);
        Assert.Empty(FrameBuilder.Build(s, cam, 800, 600).Arrows);
    }

    [Fact]
    public void Nodal_moment_is_drawn_as_a_double_arrow_leaving_the_node()
    {
        // Mx = −3 kN·m no nó 2: o vetor do momento aponta para −X, à esquerda na vista de frente.
        var m = SampleModels.Frame();
        var lc = new LoadCase("momento");
        lc.Add(new NodalLoad(m.GetNode(2), Mx: -3));
        m.AddLoadCase(lc);
        var doc = ModelBridge.FromModel(m);
        var s = SceneModel.Build(doc, loadCaseKey: doc.LoadCases[^1].Key);
        var moment = s.NodalLoads.Single();
        Assert.True(moment.IsMoment);
        Assert.Equal(new Vec3(-3, 0, 0), moment.Force);

        var cam = new Camera();
        cam.SetOrientation(ViewOrientation.Front);
        cam.Fit(s.Bounds, 800, 600);
        var frame = FrameBuilder.Build(s, cam, 800, 600, new DisplayOptions { ShowLoads = true });
        var arrow = frame.Arrows.Single();
        Assert.True(arrow.IsMoment);
        Assert.True(arrow.Head.X < arrow.Tail.X);
        Assert.Contains(frame.LoadLabels, l => l.IsMoment && l.Value == 3);
    }

    [Fact]
    public void Temperature_elongation_and_settlement_are_written_on_the_view()
    {
        var m = SampleModels.Frame();
        var lc = new LoadCase("impostas");
        lc.Add(new MemberTemperatureLoad(m.GetMember(2), 20, GradientZ: 10));
        lc.Add(new MemberElongation(m.GetMember(2), -0.005));
        lc.Add(new SupportDisplacement(m.GetNode(1), Uz: -0.01));
        m.AddLoadCase(lc);
        var doc = ModelBridge.FromModel(m);
        var s = SceneModel.Build(doc, loadCaseKey: doc.LoadCases[^1].Key);
        Assert.Equal(new[] { "Δℓ", "ΔT", "δz", "∇Tz" }.Order(StringComparer.Ordinal), s.Imposed.Select(i => i.Symbol).Order(StringComparer.Ordinal));
        Assert.Equal([0, 1, 2], s.Imposed.Where(i => i.MemberId == 2).Select(i => i.Row).Order());
        Assert.Equal(-5, s.Imposed.Single(i => i.Symbol == "Δℓ").Value, 9);
        Assert.Equal(-10, s.Imposed.Single(i => i.NodeId == 1).Value, 9);

        var cam = new Camera();
        cam.SetOrientation(ViewOrientation.Front);
        cam.Fit(s.Bounds, 800, 600);
        var frame = FrameBuilder.Build(s, cam, 800, 600, new DisplayOptions { ShowLoads = true });
        Assert.Equal(4, frame.LoadLabels.Count(l => l.Imposed is not null));
        Assert.Contains(frame.LoadLabels, l => l.Imposed == ("δz", "mm") && l.IsNodal);
        Assert.Empty(FrameBuilder.Build(s, cam, 800, 600, new DisplayOptions { ShowLoads = false }).LoadLabels);
    }

    [Fact]
    public void Distributed_load_that_changes_sign_draws_arrows_on_both_sides()
    {
        // Carga em Z de −10 kN/m no início a +10 kN/m no fim: para baixo numa ponta e para cima na outra.
        var m = SampleModels.Frame();
        var lc = new LoadCase("troca de sinal");
        lc.Add(new MemberDistributedLoad(m.GetMember(2), LoadDirection.GlobalZ, -10, 10));
        m.AddLoadCase(lc);
        var doc = ModelBridge.FromModel(m);
        var s = SceneModel.Build(doc, loadCaseKey: doc.LoadCases[^1].Key);
        var cam = new Camera();
        cam.SetOrientation(ViewOrientation.Front);
        cam.Fit(s.Bounds, 800, 600);
        var arrows = FrameBuilder.Build(s, cam, 800, 600, new DisplayOptions { ShowLoads = true }).Arrows;
        Assert.True(arrows[0].Head.Y > arrows[0].Tail.Y);   // −10: para baixo na tela (y cresce para baixo)
        Assert.True(arrows[^1].Head.Y < arrows[^1].Tail.Y); // +10: para cima
    }
}
