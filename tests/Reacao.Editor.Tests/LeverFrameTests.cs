using Reacao.Codes.Concrete.Foundations;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

public sealed class LeverFrameTests
{
    [Fact]
    public void Hand_frame_of_the_lever_beam_matches_the_analysis()
    {
        // Viga alavanca 25 × 40 apoiada no centro da sapata (x = 0) e no pilar interno (x = 6), balanço de 0,30 m até o eixo do pilar de
        // divisa 20 × 20 de 3 m, engastado nela e, no topo, livre só para descer; N = 300 kN no topo.
        var m = new StructuralModel();
        var c30 = new Material("C30", 27e6, 0, 27e6 / 2.4);
        var (tip, center, inner, top) = (m.AddNode(1, -0.30, 0, 0), m.AddNode(2, 0, 0, 0), m.AddNode(3, 6, 0, 0), m.AddNode(4, -0.30, 0, 3));
        m.AddSupport(new Support(tip, [true, true, false, true, false, true]));
        m.AddSupport(new Support(center, [false, true, true, true, false, true]));
        m.AddSupport(new Support(inner, [false, true, true, true, false, true]));
        m.AddSupport(new Support(top, [true, true, false, true, true, true]));
        var (lever, column) = (Rectangle(0.25, 0.40), Rectangle(0.20, 0.20));
        m.AddMember(new Member(1, tip, center, lever, c30));
        m.AddMember(new Member(2, center, inner, lever, c30));
        m.AddMember(new Member(3, tip, top, column, c30));
        var g = new LoadCase("G");
        g.Add(new NodalLoad(top, Fz: -300));
        m.AddLoadCase(g);
        m.AddCombination(new LoadCombination("ELU", [(g, 1.0)]) { Kind = CombinationKind.UltimateNormal });
        var forces = new ResultDesignForces(AnalysisRunner.Run(ModelBridge.FromModel(m), 1, TestContext.Current.CancellationToken));
        var foot = forces.ForcesAt(3, "ELU", 0)!;

        var e = c30.ElasticModulus;
        var (moment, thrust) = AssociatedFootings.LeverFrame(300, 0.30, 6.30, e * 0.25 * Math.Pow(0.40, 3) / 12, e * Math.Pow(0.20, 4) / 12, 3);
        Assert.Equal(1, Math.Max(Math.Abs(foot.My), Math.Abs(foot.Mz)) / moment, 0.02);
        Assert.Equal(1, Math.Max(Math.Abs(foot.Vy), Math.Abs(foot.Vz)) / thrust, 0.02);
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(0, 1)]
    [InlineData(0.6, -0.8)]
    public void Lever_moments_outside_the_model_match_the_frame_with_the_beam(double dx, double dy)
    {
        // Pórtico 30 × 30 de dois vãos com vigas alavanca nas duas pontas do mesmo pilar interno (5 m e 4 m), calculado com as vigas no
        // modelo (apoio no centro da sapata) e sem elas (apoio no pilar e LeverFrames): os mesmos esforços e reações.
        var whole = new ResultDesignForces(AnalysisRunner.Run(ModelBridge.FromModel(Frame(dx, dy, true)), 1, TestContext.Current.CancellationToken));
        var split = new ResultDesignForces(AnalysisRunner.Run(ModelBridge.FromModel(Frame(dx, dy, false)), 1, TestContext.Current.CancellationToken));
        foreach (var member in Enumerable.Range(1, 5))
        {
            foreach (var x in new[] { 0.0, 1.5 })
            {
                var (a, b) = (whole.ForcesAt(member, "ELU", x)!, split.ForcesAt(member, "ELU", x)!);
                foreach (var (p, q) in new[] { (a.N, b.N), (a.Vy, b.Vy), (a.Vz, b.Vz), (a.My, b.My), (a.Mz, b.Mz) })
                    Assert.Equal(p, q, 0.02);
            }
        }

        Assert.InRange(Math.Abs(split.ForcesAt(1, "ELU", 0)!.My) + Math.Abs(split.ForcesAt(1, "ELU", 0)!.Mz), 3, 60);
        var (foundation, state) = (split.Set.Model!.Foundations[0], split.Set.States.Single(s => s.Name == "ELU").State!);
        // No modelo com a viga, o apoio do centro da sapata segura o empuxo; nas cargas das fundações ele fica na viga, entre as duas bases.
        (double X, double Y, double Z) Whole(int node) => whole.Set.States.Single(s => s.Name == "ELU").State!.Reaction(node) is var q ? (q.Fx, q.Fy, q.Fz) : default;
        double Push(int i) => FoundationChecks.LeverFrame(split.Set, split.Set.Model!.Foundations[i], "ELU")!.Value.Thrust;
        // Viga 1 no sentido +d até o pilar interno, viga 2 no sentido −d.
        foreach (var (node, same, along) in new[] { (1, 7, Push(0)), (2, 8, -Push(1)), (3, 3, Push(1) - Push(0)) })
        {
            var (r, expected) = (FoundationChecks.Reaction(split.Set, state, "ELU", node), Whole(same));
            Assert.Equal(expected.X + along * dx, r.Fx, 0.02);
            Assert.Equal(expected.Y + along * dy, r.Fy, 0.02);
        }

        // Com o empuxo fora do solo, sobra na divisa a horizontal da análise mais a parcela da outra alavanca.
        Assert.True(Push(0) > 1 && Push(1) > 1);
        // A viga mudada depois do cálculo não aproveita o quadro antigo.
        Assert.Null(FoundationChecks.LeverFrame(split.Set, foundation with { LeverBeam = new(0.30, 0.60) }, "ELU"));
    }

    [Fact]
    public void Trial_lever_height_gives_the_forces_of_a_new_analysis()
    {
        var model = Frame(1, 0, false);
        var forces = new ResultDesignForces(AnalysisRunner.Run(ModelBridge.FromModel(model), 1, TestContext.Current.CancellationToken));
        var trial = forces.WithLeverHeight(1, 0.80)!;
        model.Foundations = [model.Foundations[0] with { LeverBeam = new(0.25, 0.80) }, model.Foundations[1]];
        var again = new ResultDesignForces(AnalysisRunner.Run(ModelBridge.FromModel(model), 1, TestContext.Current.CancellationToken));
        foreach (var member in Enumerable.Range(1, 5))
        {
            var (a, b) = (again.Stations(member, "ELU")[0], trial.Stations(member, "ELU")[0]);
            foreach (var (p, q) in new[] { (a.N, b.N), (a.Vz, b.Vz), (a.Vy, b.Vy), (a.My, b.My), (a.Mz, b.Mz) })
                Assert.Equal(p, q, 6);
        }

        Assert.True(Math.Abs(forces.Stations(1, "ELU")[0].My) + Math.Abs(forces.Stations(1, "ELU")[0].Mz) > 1.05 * (Math.Abs(trial.Stations(1, "ELU")[0].My) + Math.Abs(trial.Stations(1, "ELU")[0].Mz)));
        Assert.Null(forces.WithLeverHeight(9, 0.80));
    }

    // Pilares 1, 2 (divisa) e 3 (interno) com os topos 4, 5 e 6, vigas 4 (1–interno) e 5 (2–interno); sapatas centradas em 7 e 8.
    private static StructuralModel Frame(double dx, double dy, bool levers)
    {
        var m = new StructuralModel();
        var ecs = Reacao.Catalogs.Materials.Concrete.FromFck(30).SecantModulus;
        var c30 = new Material("C30", ecs, 0, ecs / 2.4) { Kind = MaterialKind.CastInPlaceConcrete };
        Node At(int id, double s, double z) => m.AddNode(id, s * dx, s * dy, z);
        var (n1, n2, n3) = (At(1, -5, 0), At(2, 4, 0), At(3, 0, 0));
        var (t1, t2, t3) = (At(4, -5, 3), At(5, 4, 3), At(6, 0, 3));
        Node[] tops = [t1, t2, t3];
        var bar = Rectangle(0.30, 0.30);
        foreach (var (id, a, b) in new[] { (1, n1, t1), (2, n2, t2), (3, n3, t3), (4, t1, t3), (5, t2, t3) })
            m.AddMember(new Member(id, a, b, bar, c30));
        m.AddSupport(Support.Pinned(n3));
        // Travado fora do plano.
        m.AddSupport(new Support(t3, [false, true, false, false, false, false]) { Axes = new[,] { { dx, dy, 0 }, { -dy, dx, 0 }, { 0, 0, 1 } } });
        double[] offsets = [0.40, -0.35];
        Node[] edges = [n1, n2];
        for (var i = 0; i < 2; i++)
        {
            if (!levers)
            {
                m.AddSupport(Support.Pinned(edges[i]));
                continue;
            }

            var center = At(7 + i, (i == 0 ? -5 : 4) + offsets[i], 0);
            m.AddSupport(Support.Pinned(center));
            m.AddMember(new Member(6 + 2 * i, edges[i], center, Rectangle(0.25, 0.50), c30));
            m.AddMember(new Member(7 + 2 * i, center, n3, Rectangle(0.25, 0.50), c30));
        }

        if (!levers)
            m.Foundations = [.. Enumerable.Range(0, 2).Select(i => new Foundation(i + 1, FoundationKind.EdgeFooting, [new(i + 1, 0.3, 0.3)], 1.2, 1.2, 0.5, 0.05, 30000)
            {
                LeverNode = 3, LeverBeam = new(0.25, 0.50), OffsetX = offsets[i] * dx, OffsetY = offsets[i] * dy, SoilPressure = 200,
            })];
        var g = new LoadCase("G");
        for (var i = 0; i < 3; i++)
            g.Add(new NodalLoad(tops[i], 5 * dx, 5 * dy, -200 - 100 * i));
        m.AddLoadCase(g);
        m.AddCombination(new LoadCombination("ELU", [(g, 1.4)]) { Kind = CombinationKind.UltimateNormal });
        return m;
    }

    private static Section Rectangle(double b, double h) => new($"{b}x{h}", b * h, b * h * h * h / 12, h * b * b * b / 12, 0.2 * b * b * b * h);
}
