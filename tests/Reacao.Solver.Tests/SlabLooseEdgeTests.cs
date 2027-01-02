using Reacao.Core.Model;
using Reacao.Core.Preprocessing;

namespace Reacao.Solver.Tests;

/// <summary>
/// Borda de laje desenhada na face de fora da viga (ou no alinhamento da parede), e não no eixo: mais longe que a meia
/// largura, ela não entra na viga e fica solta. O cálculo não a liga (seria um trecho rígido longo, fora da viga), mas avisa.
/// </summary>
public class SlabLooseEdgeTests
{
    [Theory]
    [InlineData(0.30, true)]  // borda 30 cm fora do eixo de uma viga de 20 cm: solta, com nota
    [InlineData(0.05, false)] // borda dentro da meia largura: ligada à viga por trecho rígido, sem nota
    [InlineData(0.00, false)] // borda no eixo
    [InlineData(1.00, false)] // longe demais para ser a borda da viga
    public void Loose_slab_edge_beside_a_beam_is_reported(double gap, bool expected)
    {
        var c = new Material("C30", 26072e3, 25, 26072e3 / 2.4) { Kind = MaterialKind.CastInPlaceConcrete };
        var beam = new Section("V 20x50", 0.1, 0.2 * 0.125 / 12, 0.5 * 0.008 / 12, 1e-3) { Bounds = new SectionBounds(-0.1, 0.1, -0.25, 0.25) };
        var model = new StructuralModel();
        var (a, b) = (model.AddNode(1, 0, 0, 3), model.AddNode(2, 6, 0, 3));
        model.AddSupport(Support.Fixed(a));
        model.AddSupport(Support.Fixed(b));
        model.AddMember(new Member(1, a, b, beam, c));
        model.SetPlate(new Plate(1, [new(0, gap, 3), new(6, gap, 3), new(6, 4, 3), new(0, 4, 3)], 0.12, c, 0.5));
        var notes = AnalysisModel.Build(model).Notes;
        Assert.Equal(expected, notes.Any(n => n.StartsWith("Borda de laje paralela à viga") && n.EndsWith("Vigas: 1.")));
    }
}
