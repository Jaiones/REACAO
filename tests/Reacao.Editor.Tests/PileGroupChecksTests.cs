using Reacao.Codes.Memorial;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Reports;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

// Radier de 4 × 4 m com um pilar no centro e quatro estacas simétricas: cada estaca leva um quarto da carga (equilíbrio), e
// a punção é a tensão da NBR 6118:2023, 19.5, com a força que de fato atravessa cada contorno.
public sealed class PileGroupChecksTests
{
    private const double L = 4, H = 0.8, N = 1000, D = 0.3;

    internal static (StructuralModel Model, ResultSet Set) Raft(double offset, double? capacity, double load = N)
    {
        var c30 = new Material("C30", 26_838_405, 25, 26_838_405 / 2.4) { Kind = MaterialKind.CastInPlaceConcrete };
        var m = new StructuralModel();
        m.SetPlate(new Plate(1, [new(0, 0, 0), new(L, 0, 0), new(L, L, 0), new(0, L, 0)], H, c30, 0.5) { LocalAxisX = new Vector3(1, 0, 0) });
        var id = 1;
        foreach (var (sx, sy) in new[] { (-1, -1), (1, -1), (1, 1), (-1, 1) })
            m.AddNode(id++, L / 2 + sx * offset, L / 2 + sy * offset, 0);
        var section = new Section("30x30", 0.09, 6.75e-4, 6.75e-4, 1.14e-3) { Bounds = new SectionBounds(-0.15, 0.15, -0.15, 0.15) };
        var top = m.AddNode(11, L / 2, L / 2, 3);
        m.AddMember(new Member(1, m.AddNode(10, L / 2, L / 2, 0), top, section, c30) { Design = new MemberDesign { Role = MemberRole.Column } });
        var q = new LoadCase("Q");
        q.Add(new NodalLoad(top, 0, 0, -load));
        m.AddLoadCase(q);
        m.AddCombination("ELS", (q, 1.0));
        m.AddCombination("ELU", (q, 1.4));
        var d = PileGroupEdits.Set(new PileGroup(1, [1, 2, 3, 4], D, 10, 0.8) { Capacity = capacity }, 100_000, 10_000).Apply(ModelBridge.FromModel(m));
        return (ModelBridge.ToModel(d), AnalysisRunner.Run(d, 1, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void Each_pile_takes_a_quarter_and_the_column_inside_C1_relieves_the_punching()
    {
        var (m, set) = Raft(1.0, 400);
        var group = Assert.Single(SlabChecks.PileGroups(m, set));
        Assert.Equal(4, group.Piles.Count);
        Assert.All(group.Piles, p =>
        {
            Assert.Equal(N / 4, p.Max!.Value, 0);
            Assert.Equal(1.4 * N / 4, p.Design!.Value, 0);
            Assert.Equal(N / 4 / 400, p.Utilization!.Value, 6);
            Assert.True(p.Settlement > N / 4 / 100_000); // as vizinhas somam recalque ao da estaca isolada
        });
        Assert.All(group.Result.Checks, c => Assert.True(c.Ok));
        Assert.Empty(group.Result.Notes);

        // O pilar, a 1,41 m, fica dentro de C' da estaca (raio 0,15 + 2d ≈ 1,6 m) e desce mais do que ela sobe: só C trabalha.
        var trail = group.Result.Checks.Single(c => c.Id == "PUNCAO_ESTACA").Trail.Symbols.ToDictionary(s => s.Name, s => s.Value);
        Assert.Equal(1.4 * N, trail["Pd,pil"], 3);
        Assert.Equal(0, trail["τSd,C'"], 9);
        Assert.Equal(trail["Rd"] / (Math.PI * D * trail["d"]), trail["τSd,C"], 6);

        // O pilar que nasce no radier tem a força do pilar (antes saía zero), menos as quatro estacas dentro do C' dele.
        var column = Assert.Single(SlabChecks.PunchingChecks(m, set));
        Assert.Equal(1.4 * N, column.Fsd, 3);
        Assert.Equal(1.4 * N, column.PileRelief, 0);
        // As estacas estão fora do contorno C: na face do pilar passa a força inteira (antes saía zero, e o esmagamento atendia sempre).
        Assert.Equal(0, column.Result.TauSdC1, 6);
        Assert.Equal(1.4 * N / (4 * 0.30 * trail["d"]), column.Result.TauSdC, 0);

        var memorial = ProjectMemorial.Build(m, set, ApostilaLevel.Technical);
        var table = Assert.Single(memorial.Chapters.Single(c => c.Title == "Estacas em grupo").Tables);
        Assert.Equal(4, table.Rows.Count);
    }

    [Fact]
    public void Far_column_does_not_relieve_and_C1_stops_at_the_raft_edge()
    {
        var (m, set) = Raft(1.6, 200);
        var group = Assert.Single(SlabChecks.PileGroups(m, set));
        var load = group.Result.Checks.Single(c => c.Id == "ESTACAS");
        Assert.False(load.Ok); // 250 kN contra 200
        var trail = group.Result.Checks.Single(c => c.Id == "PUNCAO_ESTACA").Trail.Symbols.ToDictionary(s => s.Name, s => s.Value);
        Assert.Equal(0, trail["Pd,pil"]);
        // Canto a 0,40 m das duas bordas: R·(π/2 + 2·asen(0,40/R)).
        var r = D / 2 + 2 * trail["d"];
        Assert.Equal(r * (Math.PI / 2 + 2 * Math.Asin(0.4 / r)), trail["u1"], 2);
        Assert.Equal(trail["Rd"] / (trail["u1"] * trail["d"]), trail["τSd,C'"], 6);

        var column = Assert.Single(SlabChecks.PunchingChecks(m, set));
        Assert.Equal(0, column.PileRelief);
        Assert.True(column.Result.TauSdC1 > 0);
    }

    [Fact]
    public void Tension_fails_and_a_group_without_capacity_says_so()
    {
        var (m, set) = Raft(1.0, 400, -N);
        Assert.False(Assert.Single(SlabChecks.PileGroups(m, set)).Result.Checks.Single(c => c.Id == "ESTACAS").Ok);

        (m, set) = Raft(1.0, null);
        var group = Assert.Single(SlabChecks.PileGroups(m, set));
        Assert.Contains(group.Result.Notes, n => n.Id == "SEM_CARGA_ADMISSIVEL");
        Assert.All(group.Piles, p => Assert.Null(p.Utilization));
    }
}
