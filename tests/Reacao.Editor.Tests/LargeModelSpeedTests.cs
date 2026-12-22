using Reacao.Core.Model;
using Reacao.Core.Validation;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Results;
using Reacao.Solver;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Caminhos acelerados para modelo grande: precisam dar o mesmo resultado do cálculo direto, um a um, que é a
/// referência destes testes (nenhum número novo de engenharia).
/// </summary>
public sealed class LargeModelSpeedTests
{
    /// <summary>Pórticos de 6 × 4 m a cada 5 m, com tirantes em X entre os topos e as bases, vento e peso.</summary>
    private static StructuralModel Shed(int frames, bool ties)
    {
        var m = new StructuralModel();
        for (var f = 0; f < frames; f++)
        {
            var k = 4 * f;
            m.AddNode(k + 1, 0, 5 * f, 0);
            m.AddNode(k + 2, 6, 5 * f, 0);
            m.AddNode(k + 3, 0, 5 * f, 4);
            m.AddNode(k + 4, 6, 5 * f, 4);
            m.AddMember(new Member(10 * f + 1, m.GetNode(k + 1), m.GetNode(k + 3), SampleModels.W, SampleModels.Steel));
            m.AddMember(new Member(10 * f + 2, m.GetNode(k + 2), m.GetNode(k + 4), SampleModels.W, SampleModels.Steel));
            m.AddMember(new Member(10 * f + 3, m.GetNode(k + 3), m.GetNode(k + 4), SampleModels.W, SampleModels.Steel));
            m.AddSupport(Support.Pinned(m.GetNode(k + 1)));
            m.AddSupport(Support.Fixed(m.GetNode(k + 2)));
            if (f == 0)
                continue;
            foreach (var side in new[] { 1, 2 })
            {
                m.AddMember(new Member(10 * f + 3 + side, m.GetNode(k + side + 2), m.GetNode(k + side - 2), SampleModels.W, SampleModels.Steel));
                if (!ties)
                    continue;
                m.AddMember(Tie(10 * f + 5 + side, m.GetNode(k + side), m.GetNode(k + side - 2)));
                m.AddMember(Tie(10 * f + 7 + side, m.GetNode(k + side + 2), m.GetNode(k + side - 4)));
            }
        }

        var g = new LoadCase("G", includeSelfWeight: true);
        var wx = new LoadCase("Vx");
        var wy = new LoadCase("Vy");
        for (var f = 0; f < frames; f++)
        {
            g.Add(new MemberPointLoad(m.GetMember(10 * f + 3), LoadDirection.GlobalZ, -8, 2));
            wx.Add(new MemberUniformLoad(m.GetMember(10 * f + 1), LoadDirection.GlobalX, 3));
            wy.Add(new NodalLoad(m.GetNode(4 * f + 3), Fy: 5 + f));
        }

        foreach (var c in new[] { g, wx, wy })
            m.AddLoadCase(c);
        for (var i = 0; i < 6; i++)
            m.AddCombination(new LoadCombination($"C{i}", [(g, 1.25), (i % 2 == 0 ? wx : wy, i < 3 ? 1.4 : -1.4)]));
        return m;
    }

    private static Member Tie(int id, Node a, Node b) =>
        new(id, a, b, new Section("Redondo 16", 2.0e-4, 3.2e-9, 3.2e-9, 6.4e-9), SampleModels.Steel, MemberBehavior.Truss) { AxialLimit = AxialLimit.TensionOnly };

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Parallel_run_keeps_the_order_and_the_numbers_of_one_by_one(bool ties, bool secondOrder)
    {
        var doc = ModelBridge.FromModel(Shed(4, ties));
        var cancel = TestContext.Current.CancellationToken;
        var set = secondOrder ? AnalysisRunner.Run(doc, 1, cancel, secondOrder: true) : AnalysisRunner.Run(doc, 1, cancel);
        var model = set.Model!;

        Assert.Equal(["G", "Vx", "Vy", "C0", "C1", "C2", "C3", "C4", "C5", ""], set.States.Select(s => s.Name));
        Assert.DoesNotContain(set.Messages, m => m.Severity == MessageSeverity.Error);
        foreach (var c in model.Combinations)
        {
            var alone = secondOrder ? PDeltaAnalysis.Run(model, LoadCase.FromCombination(c), cancel, null, model.Analysis.PDelta.Tolerance, model.Analysis.PDelta.MaxIterations)
                : ties ? CombinationAnalysis.RunAsSingleCase(model, c)
                : (IResultState)CombinationAnalysis.Run(model, [c])[0];
            var state = set.States.Single(s => s.Name == c.Name).State!;
            foreach (var n in model.Nodes)
            {
                var (a, b) = (alone.Displacement(n.Id), state.Displacement(n.Id));
                foreach (var (x, y) in new[] { (a.Ux, b.Ux), (a.Uy, b.Uy), (a.Uz, b.Uz), (a.Rx, b.Rx), (a.Ry, b.Ry), (a.Rz, b.Rz) })
                    Assert.Equal(x, y, 9);
            }

            foreach (var m in model.Members)
            {
                var (a, b) = (alone.InternalForcesAt(m.Id, m.Length / 3), state.InternalForcesAt(m.Id, m.Length / 3));
                Assert.Equal(a.N, b.N, 6);
                Assert.Equal(a.My, b.My, 6);
            }
        }
    }

    [Fact]
    public void Deflections_of_many_points_match_point_by_point()
    {
        var m = Shed(2, ties: false);
        var r = LinearStaticAnalysis.Run(m, m.LoadCases[0]);
        double[] xs = [0, 1.3, 2, 4.7, 6];
        Assert.Equal(xs.Select(x => r.DeflectionAt(3, x)), r.DeflectionsAt(3, xs));
        Assert.Throws<ArgumentOutOfRangeException>(() => r.DeflectionsAt(3, [1, 6.1]));
    }

    [Fact]
    public void Coincident_nodes_are_found_far_from_the_origin_and_in_the_order_of_the_model()
    {
        var m = Shed(3, ties: false);
        m.AddNode(50, 6, 10, 4); // sobre o nó 12
        m.AddNode(51, 0, 5, 4 + 3e-10); // sobre o nó 7
        m.AddNode(52, 0, 5, 4 - 3e-10); // sobre os nós 7 e 51
        var pairs = ModelValidator.Validate(m).Where(i => i.Code == "NOS_COINCIDENTES")
            .Select(i => string.Join("-", i.Diagnostic.Entities.Select(e => e.Number))).ToList();
        Assert.Equal(["7-51", "7-52", "12-50", "51-52"], pairs);
    }

    [Fact]
    public void Node_groups_match_the_group_of_each_node()
    {
        var d = ModelBridge.FromModel(SampleModels.Everything());
        foreach (var group in Enum.GetValues<NodeGroup>().Where(g => g != NodeGroup.Supported))
            Assert.Equal(d.Nodes.Keys.Where(id => Classification.JointGroup(d, id) == group), Classification.Nodes(d, group));
    }

    [Fact]
    public void Brace_frame_is_found_with_nodes_within_the_tolerance_across_a_cell_border()
    {
        var d = ModelBridge.FromModel(Shed(3, ties: true));
        var moved = d.Nodes[8]; // canto (6; 5; 4): sai 0,05 mm para o outro lado do limite da célula
        d = d with { Nodes = d.Nodes.SetItem(8, new Node(8, moved.X - 5e-5, moved.Y - 5e-5, moved.Z - 5e-5)) };
        var f = BracingEdits.Frame(d, d.Nodes[2], d.Nodes[8]);
        Assert.Equal((4, 6, 4), (f!.Value.B.Id, f.Value.D.Id, f.Value.Sides));
        var (open, lonely, mismatched) = BracingEdits.Review(d);
        Assert.Empty(open);
        Assert.Empty(lonely);
        Assert.Empty(mismatched);
    }
}
