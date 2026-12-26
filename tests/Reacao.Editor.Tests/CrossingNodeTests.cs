using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>Nó automático no cruzamento de barras ao lançar (tela de 06/12, item 2).</summary>
public sealed class CrossingNodeTests
{
    private static ModelDocument Beam() =>
        DrawEdits.AddMember(new Vec3(0, 0, 0), new Vec3(10, 0, 0), SampleModels.W, SampleModels.Steel).Apply(ModelDocument.Empty());

    private static Vec3 V(double x, double y, double z = 0) => new(x, y, z);

    [Fact]
    public void Crossing_point_only_when_inside_at_least_one_segment()
    {
        Assert.Equal(V(5, 0), DrawEdits.Crossing(V(0, 0), V(10, 0), V(5, -5), V(5, 5)));
        Assert.Equal(V(2, 0), DrawEdits.Crossing(V(0, 0), V(10, 0), V(2, 0), V(2, 5))); // T: ponta de uma no meio da outra
        Assert.Null(DrawEdits.Crossing(V(0, 0), V(10, 0), V(10, 0), V(10, 5))); // só as pontas
        Assert.Null(DrawEdits.Crossing(V(0, 0), V(10, 0), V(0, 1), V(10, 1))); // paralelas
        Assert.Null(DrawEdits.Crossing(V(0, 0), V(10, 0), V(5, -5, 1), V(5, 5, 1))); // passam a 1 m uma da outra
        Assert.Null(DrawEdits.Crossing(V(0, 0), V(10, 0), V(12, -5), V(12, 5))); // o encontro cai fora
    }

    [Fact]
    public void Crossing_members_get_a_node_and_both_split_in_one_step()
    {
        var d = DrawEdits.AddMember(V(5, -5), V(5, 5), SampleModels.W, SampleModels.Steel, nodeAtCrossings: true).Apply(Beam());
        Assert.Equal(4, d.Members.Count);
        Assert.Single(d.Nodes.Values, n => n.X == 5 && n.Y == 0);
        Assert.All(d.Members.Values, m => Assert.Equal(5, Math.Abs(m.Start.X - m.End.X) + Math.Abs(m.Start.Y - m.End.Y), 9));

        // Desligado: as barras só se cruzam.
        var off = DrawEdits.AddMember(V(5, -5), V(5, 5), SampleModels.W, SampleModels.Steel).Apply(Beam());
        Assert.Equal(2, off.Members.Count);

        // T: a ponta da barra nova cai no meio da viga.
        var t = DrawEdits.AddMember(V(2, 0), V(2, 5), SampleModels.W, SampleModels.Steel, nodeAtCrossings: true).Apply(Beam());
        Assert.Equal(3, t.Members.Count);

        // Diagonal de treliça (contravento) não divide nada.
        var truss = DrawEdits.AddMember(V(5, -5), V(5, 5), SampleModels.W, SampleModels.Steel, MemberKind.Truss, MemberRole.Brace, nodeAtCrossings: true).Apply(Beam());
        Assert.Equal(2, truss.Members.Count);
    }

    /// <summary>
    /// A barra que encosta na viga com a ponta a 0,3 mm do eixo dela se liga pela própria ponta. Antes nascia outro nó no eixo e
    /// sobrava um toco de 0,3 mm, tão rígido que o cálculo dizia "mecanismo" (galpão de uma água com pilaretes de oitão).
    /// </summary>
    [Fact]
    public void Member_end_a_hair_off_the_beam_axis_becomes_the_shared_node()
    {
        var d = DrawEdits.AddMember(V(2, 5), V(2, 0.0003), SampleModels.W, SampleModels.Steel, nodeAtCrossings: true).Apply(Beam());
        Assert.Equal(3, d.Members.Count);
        Assert.Equal(4, d.Nodes.Count);
        Assert.All(d.Members.Values, m => Assert.True(m.Length > 1));
    }
}
