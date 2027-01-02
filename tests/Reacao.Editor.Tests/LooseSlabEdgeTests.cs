using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

// Borda da laje que para antes da face da viga: fica sem apoio e a viga sem a carga, e o cálculo tem de dizer.
public class LooseSlabEdgeTests
{
    private static IEnumerable<ResultMessage> Check(double edge, bool clockwise = false, double neighbour = 0)
    {
        // Laje de 4 × 4 m com vigas de 20 cm em volta; a borda de y = 4 m para a edge m do eixo.
        var m = new StructuralModel();
        var concrete = new Material("C25", 25e6, 25, 10.4e6);
        var section = new Section("V", 0.1, 2.1e-3, 3.3e-4, 1e-3) { Bounds = new SectionBounds(-0.1, 0.1, -0.25, 0.25) };
        var n = new[] { m.AddNode(1, 0, 0, 3), m.AddNode(2, 4, 0, 3), m.AddNode(3, 4, 4, 3), m.AddNode(4, 0, 4, 3) };
        for (var i = 0; i < 4; i++)
            m.AddMember(new Member(i + 1, n[i], n[(i + 1) % 4], section, concrete));
        Vector3[] outline = [new(0, 0, 3), new(4, 0, 3), new(4, 4 - edge, 3), new(0, 4 - edge, 3)];
        m.SetPlate(new Plate(5, clockwise ? [.. outline.Reverse()] : outline, 0.1, concrete, 0.5));
        if (neighbour > 0)
            m.SetPlate(new Plate(6, [new(0, 4 - edge, 3), new(4, 4 - edge, 3), new(4, 4, 3), new(0, 4, 3)], 0.1, concrete, 0.5));
        return AnalysisRunner.Verify(ModelBridge.FromModel(m)).Where(x => x.Code == "BORDA_DA_LAJE_SOLTA");
    }

    [Theory]
    [InlineData(0.15, false)]
    [InlineData(0.15, true)] // Contorno desenhado no outro sentido.
    [InlineData(0.40, false)]
    public void Slab_edge_short_of_the_beam_face_is_reported(double edge, bool clockwise)
    {
        var message = Assert.Single(Check(edge, clockwise));
        Assert.Equal(MessageSeverity.Warning, message.Severity);
        Assert.Contains($"laje L5 a {edge * 100 - 10:0} cm da face da viga 3", message.Text);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(0.1, 0)] // Na face: o cálculo liga.
    [InlineData(0.6, 0)] // Vão de propósito.
    [InlineData(-0.5, 0)] // Laje que passa da viga.
    [InlineData(0.3, 1)] // Outra laje segue até a viga.
    public void Slab_edge_on_the_beam_or_far_from_it_is_not(double edge, double neighbour) => Assert.Empty(Check(edge, neighbour: neighbour));
}
