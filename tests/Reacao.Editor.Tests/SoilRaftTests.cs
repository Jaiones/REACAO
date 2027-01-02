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
        new(1, [new(0, 0, 0), new(a, 0, 0), new(a, b, 0), new(0, b, 0)], h, C30, mesh) { LocalAxisX = new Vector3(1, 0, 0), FoundationModulus = K };

    /// <summary>Bloco de 2 × 2 m sobre o solo, com 300 kN em serviço.</summary>
    internal static StructuralModel Footing(double eccentricity = 0)
    {
        var m = new StructuralModel();
        m.SetPlate(Raft(2, 2, 1.5, 0.1) with { SoilPressure = 180 });
        var q = new LoadCase("Q");
        q.Add(new NodalLoad(m.AddNode(1, 1 + eccentricity, 1, 0), Fz: -300));
        m.AddLoadCase(q);
        m.AddCombination(new LoadCombination("ELU", [new(q, 2.0)]) { Kind = CombinationKind.UltimateNormal });
        m.AddCombination(new LoadCombination("ELS", [new(q, 1.0)]) { Kind = CombinationKind.ServiceRare });
        return m;
    }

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
        // O solo perto do pilar alivia C'. A pressão média do radier (1000/32 kN/m²) na área de C' daria 125 kN; o contorno mais perto da
        // face, com menos solo dentro, governa e deixa uma parte disso.
        Assert.All(punching, r => Assert.Equal(PunchingPosition.Interior, r.Position));
        var d = SlabChecks.Flexure(model, set).Single() is var f ? (f.D + (f.DepthY ?? f.D)) / 2 : 0;
        var mean = 1000.0 / 32 * (0.09 + 4 * 0.3 * 2 * d + Math.PI * 4 * d * d);
        Assert.All(punching, r => Assert.InRange(r.SoilRelief, 0.5 * mean, mean));
    }

    [Theory]
    [InlineData(0, 75, 1.0)]
    [InlineData(0.5, 200, 0.75)]
    public void Soil_pressure_and_contact_come_from_the_service_combination(double eccentricity, double pressure, double contact)
    {
        // Mesmo bloco rígido de 2 × 2 m: centrado, N/A; a 0,50 m, triângulo de 1,50 m. A combinação última (2·N) não entra.
        var m = Footing(eccentricity);
        var set = AnalysisRunner.Run(ModelBridge.FromModel(m), 1, TestContext.Current.CancellationToken);
        var row = Assert.Single(SlabChecks.RaftSoil(m, set));
        Assert.Equal("ELS", row.Combination);
        Assert.Equal(pressure, row.Pressure, pressure * 0.03);
        Assert.Equal(contact, row.Contact, 0.03);
        Assert.Equal(pressure <= 180, row.Ok);
        m.SetPlate(m.Plates.Single() with { SoilPressure = null });
        Assert.NotNull(Assert.Single(SlabChecks.RaftSoil(m, set)).Error);
    }

    [Fact]
    public void The_deflection_of_the_raft_leaves_out_its_settlement()
    {
        // Pressão uniforme: o radier desce 2,5 mm inteiro e não flete.
        var m = new StructuralModel();
        m.SetPlate(Raft(5, 4, 0.3, 0.5));
        var q = new LoadCase("Q");
        q.Add(new PlatePressure(1, -50));
        m.AddLoadCase(q);
        m.AddCombination(new LoadCombination("ELU", [new(q, 1.4)]) { Kind = CombinationKind.UltimateNormal });
        m.AddCombination(new LoadCombination("QP", [new(q, 1.0)]) { Kind = CombinationKind.ServiceQuasiPermanent });
        m.AddCombination(new LoadCombination("FR", [new(q, 1.0)]) { Kind = CombinationKind.ServiceFrequent });
        var set = AnalysisRunner.Run(ModelBridge.FromModel(m), 1, TestContext.Current.CancellationToken);
        var row = Assert.Single(SlabChecks.Serviceability(m, set));
        Assert.Null(row.Error);
        Assert.Equal(0, row.Deflection, 1e-6);
    }

    [Fact]
    public void The_soil_survives_the_editor_the_file_and_csv()
    {
        var m = new StructuralModel();
        m.SetPlate(Raft(5, 4, 0.3, 0.5) with { FoundationModulus = null });
        var doc = Reacao.Editor.Editing.PlateEdits.SetSoilPressure([1], 150).Apply(Reacao.Editor.Editing.PlateEdits.SetSoilModulus([1], 20_000).Apply(ModelBridge.FromModel(m)));
        foreach (var back in new[] { ModelBridge.ToModel(doc), Reacao.Core.IO.ModelFile.FromJson(Reacao.Core.IO.ModelFile.ToJson(ModelBridge.ToModel(doc))), Reacao.Core.IO.ModelCsv.Read(Reacao.Core.IO.ModelCsv.Write(ModelBridge.ToModel(doc))).Model! })
            Assert.Equal((20_000.0, 150.0), (back.Plates.Single().FoundationModulus, back.Plates.Single().SoilPressure));
        // Na laje sem solo a tensão admissível traz o coeficiente da tabela (1,5 kgf/cm² → 3,1 kgf/cm³), e o memorial diz de onde ele veio.
        var table = Reacao.Editor.Editing.PlateEdits.SetSoilPressure([1], 1.5 * 98.0665).Apply(ModelBridge.FromModel(m)).Plates[1];
        Assert.Equal(3.1 * 9806.65, table.FoundationModulus!.Value, 1.0);
        Assert.Equal("tabela pela σadm", SlabChecks.SoilModulusOrigin(table));
        Assert.StartsWith("digitado (", SlabChecks.SoilModulusOrigin(doc.Plates[1]));
        Assert.Throws<InvalidOperationException>(() => Reacao.Editor.Editing.PlateEdits.SetSoilPressure([1], 10).Apply(ModelBridge.FromModel(m)));
        var without = Reacao.Editor.Editing.PlateEdits.SetSoilModulus([1], null).Apply(doc).Plates[1];
        Assert.Equal((null, null), (without.FoundationModulus, without.SoilPressure));
    }
}
