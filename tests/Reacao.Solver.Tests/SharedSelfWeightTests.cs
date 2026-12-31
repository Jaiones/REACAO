using Reacao.Core.Model;
using Reacao.Core.Preprocessing;
using Xunit;

namespace Reacao.Solver.Tests;

/// <summary>Peso próprio do concreto comum a laje e viga: conta uma vez só. Conferência por volumes, à mão.</summary>
public class SharedSelfWeightTests
{
    private const double Gamma = 25;

    private static double Weight(MaterialKind kind, SlabSystem? system = null, double slab = 0.2, double factor = 1)
    {
        var c40 = new Material("C40", 30e6, Gamma, 30e6 / 2.4) { Kind = kind };
        var beam = new Section("100x50", 0.5, 1.0417e-2, 4.1667e-2, 2.9e-2) { Bounds = new SectionBounds(-0.5, 0.5, -0.25, 0.25) };
        var m = new StructuralModel();
        (double X, double Y)[] at = [(0, 0), (6, 0), (6, 6), (0, 6)];
        for (var i = 0; i < 4; i++)
            m.AddSupport(Support.Fixed(m.AddNode(i + 1, at[i].X, at[i].Y, 0)));
        for (var i = 0; i < 4; i++)
            m.AddMember(new Member(i + 1, m.GetNode(i + 1), m.GetNode((i + 1) % 4 + 1), beam, c40));
        m.SetPlate(new Plate(1, [new(0, 0, 0), new(6, 0, 0), new(6, 6, 0), new(0, 6, 0)], slab, c40, 1) { System = system });
        m.AddLoadCase(new LoadCase("G", includeSelfWeight: true) { SelfWeightFactor = factor });
        var a = AnalysisModel.Build(m);
        Assert.Equal(kind == MaterialKind.CastInPlaceConcrete, a.Notes.Any(n => n.Contains("contam uma vez só")));
        var r = LinearStaticAnalysis.Run(a.Model, a.Model.LoadCases[0]);
        return a.Model.Supports.Sum(s => r.Reaction(s.Node.Id).Fz);
    }

    [Fact]
    public void Slab_inside_the_edge_beams_is_weighed_once()
    {
        // Laje de 36 m² e 20 cm; 24 m de viga de 100 × 50 com a laje em meia largura dela.
        const double slab = 36 * 0.2, beams = 24 * 0.5, shared = 24 * 0.5 * 0.2;
        Assert.Equal(Gamma * (slab + beams - shared), Weight(MaterialKind.CastInPlaceConcrete), 1e-3);
        Assert.Equal(1.4 * Gamma * (slab + beams - shared), Weight(MaterialKind.CastInPlaceConcrete, factor: 1.4), 1e-3);
        // Pré-moldado: a laje não entra na viga.
        Assert.Equal(Gamma * (slab + beams), Weight(MaterialKind.PrecastConcrete), 1e-3);
    }

    [Fact]
    public void Ribbed_slab_discounts_only_the_concrete_it_has()
    {
        // h = 40 cm, capa 5, nervuras de 15 a cada 80 nas duas direções: 5 + 35·(2·15·80 − 15²)/80² = 16,89 cm de concreto por área.
        var system = new SlabSystem(SlabType.Ribbed) { TwoWay = true, RibSpacing = 0.8, RibWidth = 0.15, TotalHeight = 0.40, Topping = 0.05 };
        const double t = 0.05 + 0.35 * (2 * 0.15 * 0.8 - 0.15 * 0.15) / 0.64;
        Assert.Equal(Gamma * (36 * t + 12 - 12 * t), Weight(MaterialKind.CastInPlaceConcrete, system, 0.40), 1e-3);
    }
}
