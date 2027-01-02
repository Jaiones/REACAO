using Reacao.Core.Model;
using Reacao.Core.Preprocessing;
using Xunit;

namespace Reacao.Solver.Tests;

/// <summary>
/// Carga da laje de vigota biapoiada nas vigas paralelas às vigotas. Carvalho e Figueiredo Filho, Cálculo e detalhamento de estruturas usuais
/// de concreto armado, 3. ed., cap. 2: as duas paralelas levam (42 − 17λ) % da carga, λ = largura/vão até 2.
/// </summary>
public class JoistEdgeShareTests
{
    private const double Q = 5, Span = 4;

    // Laje de 4 m (vigotas em x) × largura, com vigas 14 × 50 nos quatro lados e um apoio em cada canto.
    private static StructuralModel Slab(double width, bool weight = false, bool endBeams = true)
    {
        var model = new StructuralModel();
        var concrete = new Material("C25", 24e6, 25, 10e6);
        var section = new Section("14x50", 0.07, 0.14 * 0.125 / 12, 0.5 * 0.002744 / 12, 3.8e-4) { Bounds = new SectionBounds(-0.07, 0.07, -0.25, 0.25) };
        var n = new[] { (0.0, 0.0), (Span, 0.0), (Span, width), (0.0, width) }.Select((p, i) => model.AddNode(i + 1, p.Item1, p.Item2, 3)).ToArray();
        // 1 e 2 paralelas às vigotas; 3 e 4 nas pontas delas.
        foreach (var (id, a, b) in new[] { (1, 0, 1), (2, 3, 2), (3, 0, 3), (4, 1, 2) }.Take(endBeams ? 4 : 2))
            model.AddMember(new Member(id, n[a], n[b], section, concrete));
        foreach (var node in n)
            model.AddSupport(Support.Fixed(node));
        model.SetPlate(new Plate(1, [new(0, 0, 3), new(Span, 0, 3), new(Span, width, 3), new(0, width, 3)], 0.12, concrete, 0.25)
        {
            System = new SlabSystem(SlabType.Lattice) { Direction = new Vector3(1, 0, 0), RibSpacing = 0.5, RibWidth = 0.1, TotalHeight = 0.16, Topping = 0.04, PinnedRibs = true, Product = "TB 12M" },
        });
        var load = model.AddLoadCase(new LoadCase("q", weight));
        if (!weight)
            load.Add(new PlatePressure(1, -Q, ShellLoadDirection.GlobalZ));
        return model;
    }

    // O que cada viga entrega nos dois apoios, kN, e a soma das reações.
    private static (Func<int, double> Beam, double Total) Solve(StructuralModel model)
    {
        var analysis = AnalysisModel.Build(model);
        var result = LinearStaticAnalysis.Run(analysis.Model, analysis.Model.LoadCases[0]);
        double Beam(int id)
        {
            var pieces = analysis.MemberPieces.TryGetValue(id, out var list) ? list.OrderBy(p => p.Start).Select(p => p.MemberId).ToList() : [id];
            return Math.Abs(result.MemberEnd(pieces[0]).FzI) + Math.Abs(result.MemberEnd(pieces[^1]).FzJ);
        }

        return (Beam, analysis.Model.Supports.Sum(s => result.Reaction(s.Node.Id).Fz));
    }

    [Theory]
    [InlineData(4, 0.25)] // λ = 1
    [InlineData(8, 0.08)] // λ = 2
    public void The_parallel_beams_take_the_share_of_the_book_and_the_total_stays(double width, double share)
    {
        var (beam, total) = Solve(Slab(width));
        var load = Q * Span * width;
        Assert.Equal(load, total, load * 1e-6);
        // O que a capa já levava à borda varia com a malha, de 3 a 9 % da carga na laje quadrada: daí a folga.
        Assert.InRange((beam(1) + beam(2)) / load, share - 0.04, share + 0.04);
        Assert.InRange((beam(3) + beam(4)) / load, 1 - share - 0.04, 1 - share + 0.04);
    }

    [Fact]
    public void The_own_weight_of_the_slab_moves_too()
    {
        // Peso da laje: 25 · (0,04 + 0,10 · 0,12/0,5) = 1,6 kN/m²; na paralela, a faixa de 0,5 m menos 1/4 do entre-eixo.
        var built = AnalysisModel.Build(Slab(4, weight: true)).Model.LoadCases[0].DistributedLoads;
        Assert.Equal(-1.6 * (0.5 - 0.125), built.Min(l => l.StartValue), 9);
        Assert.Equal(0, built.Sum(l => l.StartValue * (l.EndPosition!.Value - l.StartPosition)), 9);
    }

    [Fact]
    public void Without_a_beam_at_both_ends_of_the_joists_nothing_moves() => Assert.Empty(JoistEdgeShare.Of(Slab(4, endBeams: false)));
}
