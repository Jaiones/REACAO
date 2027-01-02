using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Reacao.Editor.Session;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>Radier: laje desenhada sobre base de Winkler, do documento à armadura.</summary>
public sealed class SoilRaftTests
{
    private const double K = 20_000;

    private static readonly Material C30 = new("C30", 26_838_405, 25, 26_838_405 / 2.4) { Kind = MaterialKind.CastInPlaceConcrete };

    private static Plate Raft(double a, double b, double h, double mesh) =>
        new(1, [new(0, 0, 0), new(a, 0, 0), new(a, b, 0), new(0, b, 0)], h, C30, mesh) { LocalAxisX = new Vector3(1, 0, 0), SoilModulus = K };

    private static (StructuralModel Model, ResultSet Set, IResultStateView State) Solve(StructuralModel m, LoadCase load)
    {
        m.AddLoadCase(load);
        m.AddCombination("ELU", (load, 1.0));
        m = ModelBridge.ToModel(ModelBridge.FromModel(m));
        var set = AnalysisRunner.Run(ModelBridge.FromModel(m), 1, TestContext.Current.CancellationToken);
        var state = set.States.SingleOrDefault(s => s.Name == "ELU")?.State;
        Assert.True(state is not null, string.Join(" / ", set.Messages.Select(x => x.Text)));
        return (m, set, new(n => state!.Displacement(n).Uz));
    }

    private sealed record IResultStateView(Func<int, double> Uz);

    [Fact]
    public void A_free_raft_settles_q_over_k()
    {
        var m = new StructuralModel();
        m.SetPlate(Raft(5, 4, 0.3, 0.5));
        var q = new LoadCase("Q");
        q.Add(new PlatePressure(1, -50));
        var (_, set, state) = Solve(m, q);
        Assert.All(set.Plumb!.Nodes, n => Assert.Equal(-50 / K, state.Uz(n.Id), 1e-9));
    }

    [Theory]
    [InlineData(1.0)]
    [InlineData(0.5)]
    [InlineData(0.25)]
    public void The_steel_under_a_wall_follows_the_beam_on_elastic_foundation(double mesh)
    {
        // Linha de 200 kN/m no meio de um radier de 12 m. Viga longa sobre base elástica (M. Hetényi, Beams on Elastic Foundation,
        // University of Michigan Press, 1946, cap. 2): λ = (k/4D)^¼ e M(x) = P/(4λ)·e^(−λx)·(cos λx − sen λx).
        // Parede de 20 cm: o momento da armadura é o da face, x = 0,10 m.
        const double p = 200, h = 0.3;
        var m = new StructuralModel();
        m.SetPlate(Raft(12, 4, h, mesh));
        m.SetPlate(new Plate(2, [new(6, 0, 0), new(6, 4, 0), new(6, 4, 1), new(6, 0, 1)], 0.2, C30, mesh) { Kind = PlateKind.Wall });
        var q = new LoadCase("Q");
        q.Add(new PlatePressure(1, -20)); // mantém o contato inteiro, como na solução, sem dar momento
        q.Add(new PlateLineLoad(1, new(6, 0, 0), new(6, 4, 0), -p));
        var (model, set, _) = Solve(m, q);
        var row = SlabChecks.FlexureOf(model, set, model.Plates.Single(x => x.Id == 1), out var steel);
        Assert.Null(row.Error);
        var beta = Math.Pow(K / (4 * 26_838_405 * h * h * h / 12 / (1 - 0.2 * 0.2)), 0.25);
        var expected = p / (4 * beta) * Math.Exp(-beta * 0.1) * (Math.Cos(beta * 0.1) - Math.Sin(beta * 0.1));
        // No meio da largura, longe das bordas livres, o momento que as barras de baixo pedidas resistem; a borda leva um pouco mais.
        var near = set.Plumb!.Shells.Where(s => steel.ContainsKey(s.Id) && s.LocalAxes().Center is var c && Math.Abs(c.X - 6) < mesh && Math.Abs(c.Y - 2) < mesh).ToList();
        var middle = near.Average(s =>
        {
            var force = steel[s.Id].Bx * 500_000 / 1.15;
            return force * (row.D - force / (2 * 0.85 * 30_000 / 1.4));
        });
        Assert.Equal(1, middle / expected, 0.05);
        Assert.InRange(row.MdBottomX, middle, 1.2 * expected);
    }

    [Fact]
    public void The_soil_only_pushes_under_an_eccentric_column()
    {
        // Bloco rígido de 2 × 2 m com a carga a 0,50 m do centro, fora do núcleo central (B/6): o contato é um triângulo de
        // 3·(B/2 − e) = 1,50 m e a tensão na borda é 2N/(1,50·2) = 2/3·N kPa; do outro lado a base levanta.
        var m = new StructuralModel();
        m.SetPlate(Raft(2, 2, 1.5, 0.1));
        var node = m.AddNode(1, 1.5, 1, 0);
        var q = new LoadCase("Q");
        q.Add(new NodalLoad(node, Fz: -300));
        var (_, set, state) = Solve(m, q);
        double Edge(double x) => set.Plumb!.Nodes.Where(n => Math.Abs(n.X - x) < 1e-6).Average(n => state.Uz(n.Id));
        Assert.Equal(200, -Edge(2) * K, 200 * 0.03);
        Assert.True(Edge(0) > 0);
    }

    [Fact]
    public void A_building_on_the_raft_needs_no_other_support()
    {
        // Dois pilares de 4 m sobre o radier, com vento: a soma das molas horizontais do solo equilibra os 20 kN.
        var m = new StructuralModel();
        m.SetPlate(Raft(8, 4, 0.5, 0.5));
        var column = new Section("Ret 30x30", 0.09, 0.000675, 0.000675, 0.00114) { Bounds = new SectionBounds(-0.15, 0.15, -0.15, 0.15) };
        var q = new LoadCase("Q");
        foreach (var (id, x) in new[] { (1, 2.0), (2, 6.0) })
        {
            m.AddMember(new Member(id, m.AddNode(id, x, 2, 0), m.AddNode(10 + id, x, 2, 4), column, C30) { Design = new MemberDesign { Role = MemberRole.Column } });
            q.Add(new NodalLoad(m.GetNode(10 + id), 10, 0, -500));
        }

        var (model, set, _) = Solve(m, q);
        Assert.DoesNotContain(set.Messages, x => x.Severity == MessageSeverity.Error);
        var state = set.States.Single(s => s.Name == "ELU").State!;
        Assert.Equal(-20, set.Plumb!.Supports.Sum(s => state.Reaction(s.Node.Id).Fx), 1e-6);
        var punching = SlabChecks.PunchingChecks(model, set);
        Assert.Equal([1, 2], punching.Select(r => r.Column).Order());
        Assert.All(punching, r => Assert.Equal(500, Math.Abs(r.Fsd), 1.0));
    }
}
