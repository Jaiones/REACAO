using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.Editor.Tests;

// Classificação para o painel Projeto e o desenho das ligações (sem cálculo novo).

public class ClassificationTests
{
    private static ModelDocument Frame(EndConnection beamStart, EndConnection beamEnd)
    {
        var d = ModelBridge.FromModel(SampleModels.Frame());
        var beam = d.Members[2];
        return d with { Members = d.Members.SetItem(2, beam.With(connectionAtStart: beamStart, connectionAtEnd: beamEnd)) };
    }

    [Fact]
    public void Joint_kind_follows_the_bending_stiffness()
    {
        Assert.Equal(JointKind.Rigid, Classification.Of(EndConnection.Rigid));
        Assert.Equal(JointKind.Pinned, Classification.Of(EndConnection.Pinned));
        Assert.Equal(JointKind.SemiRigid, Classification.Of(new EndConnection(My: 1e4, Mz: 1e4)));
        Assert.Equal(JointKind.SemiRigid, Classification.Of(new EndConnection(My: 0)));
    }

    [Fact]
    public void Nodes_are_grouped_by_the_connections_that_reach_them()
    {
        var d = Frame(EndConnection.Pinned, new EndConnection(My: 5e3, Mz: 5e3));
        Assert.Equal(NodeGroup.Rigid, Classification.JointGroup(d, 1));
        Assert.Equal(NodeGroup.Pinned, Classification.JointGroup(d, 2));
        Assert.Equal(NodeGroup.SemiRigid, Classification.JointGroup(d, 3));
        Assert.Equal([1, 4], Classification.Nodes(d, NodeGroup.Supported));

        var loose = d with { Nodes = d.Nodes.Add(9, new Node(9, 10, 10, 0)) };
        Assert.Equal([9], Classification.Nodes(loose, NodeGroup.Free));
    }

    [Fact]
    public void Supports_are_named_by_their_restraints()
    {
        var n = new Node(1, 0, 0, 0);
        Assert.Equal(SupportType.Fixed, Classification.SupportKind(Support.Fixed(n)));
        Assert.Equal(SupportType.Pinned, Classification.SupportKind(Support.Pinned(n)));
        Assert.Equal(SupportType.RollerZ, Classification.SupportKind(Support.RollerZ(n)));
        Assert.Equal(SupportType.RollerY, Classification.SupportKind(new Support(n, [true, false, true, false, false, false])));
        Assert.Null(Classification.SupportKind(new Support(n, [true, true, false, false, false, false], [0, 0, 5000, 0, 0, 0])));
    }

    [Fact]
    public void Axis_and_level_select_what_lies_on_them()
    {
        var d = ModelBridge.FromModel(SampleModels.Frame());
        // Eixo A ao longo de x = 0 (em planta): os nós 1 e 2 e a barra 1 (pilar).
        var a = Classification.OnAxis(d, new GridAxis("A", 0, -5, 0, 5));
        Assert.Equal([1, 2], a.Nodes.OrderBy(x => x));
        Assert.Equal([1], a.Members);
        // Nível +3,00: nós 2 e 3 e a viga.
        var top = Classification.OnLevel(d, new Level("Cobertura", 3));
        Assert.Equal([2, 3], top.Nodes.OrderBy(x => x));
        Assert.Equal([2], top.Members);
    }

    [Fact]
    public void Support_edits_cover_the_presets_and_custom_springs()
    {
        var h = new DocumentHistory(ModelBridge.FromModel(SampleModels.Frame()));
        h.Execute(DrawEdits.SetSupports([1], SupportType.FixedSlidingX));
        Assert.Equal(SupportType.FixedSlidingX, Classification.SupportKind(h.Current.Supports[1]));

        h.Execute(DrawEdits.SetSupportsCustom([4], [true, true, false, false, false, false], [0, 0, 12000, 0, 0, 0]));
        var s = h.Current.Supports[4];
        Assert.Equal(12000, s.Springs[2]);
        Assert.False(s.Fixes[2]);

        h.Execute(DrawEdits.SetSupportsCustom([4], [false, false, false, false, false, false], [0, 0, 0, 0, 0, 0]));
        Assert.False(h.Current.Supports.ContainsKey(4));
    }

    [Fact]
    public void Frame_draws_one_joint_symbol_on_each_node()
    {
        var d = Frame(EndConnection.Pinned, EndConnection.Rigid);
        var scene = SceneModel.Build(d);
        var cam = new Camera();
        cam.SetOrientation(ViewOrientation.Front);
        cam.Fit(scene.Bounds, 800, 600);
        var f = FrameBuilder.Build(scene, cam, 800, 600);
        // Tela de 07/12: o símbolo fica em cima do nó; rotulado vence engastado quando as barras do nó diferem.
        Assert.Equal(4, f.Joints.Count);
        Assert.Equal(JointKind.Pinned, f.Joints.Single(j => j.NodeId == 2).Kind);
        Assert.Equal(JointKind.Rigid, f.Joints.Single(j => j.NodeId == 3).Kind);
        Assert.Equal(f.Nodes.Single(n => n.Id == 2).P, f.Joints.Single(j => j.NodeId == 2).P);

        var off = FrameBuilder.Build(scene, cam, 800, 600, new DisplayOptions { ShowJoints = false });
        Assert.Empty(off.Joints);
    }
}
