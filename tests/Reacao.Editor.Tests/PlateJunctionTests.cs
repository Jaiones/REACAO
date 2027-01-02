using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Reacao.Editor.Session;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>Encontro de placas fora das linhas da malha: a ordem em que foram desenhadas não pode soltar uma da outra.</summary>
public sealed class PlateJunctionTests
{
    private static readonly Material C30 = new("C30", 26_838_405, 25, 26_838_405 / 2.4) { Kind = MaterialKind.CastInPlaceConcrete };

    private static Plate Wall(int id, double xa, double xb, double from, double to, double length = 6) =>
        new(id, [new(xa, 0, from), new(xb, length, from), new(xb, length, to), new(xa, 0, to)], 0.15, C30, 0.5) { Kind = PlateKind.Wall };

    // Laje de 10 × 6 m e 10 kN/m² sobre paredes em x = 0 e 10 e a do meio, de xa a xb. Devolve o que a do meio leva à base.
    private static double Middle(bool slabFirst, double xa, double xb, double top = 3, IReadOnlyList<Vector3>? outline = null)
    {
        var m = new StructuralModel();
        var slab = slabFirst ? 1 : 9;
        m.SetPlate(new Plate(slab, outline ?? [new(0, 0, 3), new(10, 0, 3), new(10, 6, 3), new(0, 6, 3)], 0.15, C30, 0.5));
        var node = 0;
        foreach (var (id, a, b, height) in new[] { (2, 0.0, 0.0, 3.0), (3, xa, xb, top), (4, 10.0, 10.0, 3.0) })
        {
            m.SetPlate(Wall(id, a, b, 0, height));
            m.AddSupport(new Support(m.AddNode(++node, a, 0, 0), [true, true, true, true, true, true]));
            m.AddSupport(new Support(m.AddNode(++node, b, 6, 0), [true, true, true, true, true, true]));
        }

        var q = new LoadCase("Q");
        q.Add(new PlatePressure(slab, -10));
        m.AddLoadCase(q);
        m.AddCombination("ELU", (q, 1.0));
        var set = AnalysisRunner.Run(ModelBridge.FromModel(m), 1, TestContext.Current.CancellationToken);
        var state = set.States.Single(s => s.Name == "ELU").State!;
        return set.Plumb!.Supports.Where(s => s.Node.X is > 0.01 and < 9.99).Sum(s => state.Reaction(s.Node.Id).Fz);
    }

    [Theory]
    [InlineData(4.0, 3.0)] // numa linha da malha
    [InlineData(3.3, 3.0)] // fora dela
    [InlineData(3.3, 5.0)] // a parede passa da laje e segue para cima
    public void The_middle_wall_carries_the_slab_drawn_before_or_after_it(double x, double top)
    {
        // Viga contínua de dois vãos a e b: R entre a soma das metades, q·(a + b)/2 por metro, e a das pontas rotuladas (equação
        // dos três momentos), q·(a + b)/2 + M/a + M/b com M = q·(a³ + b³)/(8·(a + b)). As paredes das pontas engastam em parte.
        var (a, b) = (x, 10 - x);
        var moment = 10 * (a * a * a + b * b * b) / (8 * (a + b));
        var (before, after) = (Middle(true, x, x, top), Middle(false, x, x, top));
        Assert.InRange(before, 6 * 50.0, 6 * (50 + moment / a + moment / b));
        Assert.Equal(1, after / before, 0.01);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_skewed_wall_carries_the_slab_along_its_whole_length(bool slabFirst)
    {
        // A parede de x = 3,3 a 4,7 m leva entre o que levam as retas nessas posições, com folga de 5% para o desvio.
        var straight = new[] { Middle(slabFirst, 3.3, 3.3), Middle(slabFirst, 4.0, 4.0), Middle(slabFirst, 4.7, 4.7) };
        Assert.InRange(Middle(slabFirst, 3.3, 4.7), 0.95 * straight.Min(), 1.05 * straight.Max());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_slab_meshed_in_triangles_also_rests_on_the_wall(bool slabFirst)
    {
        // Um canto chanfrado leva a malha aos triângulos.
        Vector3[] outline = [new(0, 0, 3), new(10, 0, 3), new(10, 5.3, 3), new(9.4, 6, 3), new(0, 6, 3)];
        Assert.Equal(1, Middle(slabFirst, 3.3, 3.3, 3, outline) / Middle(slabFirst, 3.3, 3.3), 0.05);
    }
}
