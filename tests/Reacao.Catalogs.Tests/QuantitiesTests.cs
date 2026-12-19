using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Catalogs.Quantities;
using Reacao.Core.Model;
using static Reacao.Catalogs.Tests.Check;

namespace Reacao.Catalogs.Tests;

/// <summary>
/// Quantitativos (5.3a) contra soluções fechadas: área e perímetro do retângulo (Gere, Mecânica dos Materiais,
/// apêndice D), volume do tronco de altura linear e massa pela massa específica do aço (7850 kg/m³, ABNT NBR 8800:2024,
/// item 4.6.2.9).
/// </summary>
public class QuantitiesTests
{
    [Fact]
    public void Aco_concreto_e_secao_digitada()
    {
        var model = new StructuralModel();
        var n = new[] { model.AddNode(1, 0, 0, 0), model.AddNode(2, 3, 0, 0), model.AddNode(3, 3, 4, 0), model.AddNode(4, 3, 4, 6) };
        var steel = SteelGrades.A572Grade50.ToCoreMaterial();
        var bar = ProfileCatalogs.FindAll("Chata 12,70 x 2,50").First().ToCoreSection();
        model.AddMember(new Member(1, n[0], n[1], bar, steel));
        model.AddMember(new Member(2, n[1], n[2], bar, steel));

        // Viga 20 × 40 cm crescendo até 20 × 80 cm em 6 m: tronco de 0,2 × (0,4 + 0,8) / 2 × 6 = 0,72 m³.
        var concrete = Concrete.FromFck(30).ToCoreMaterial();
        var ret = ProfileCatalogs.FindAll("Ret 20x40").Single().ToCoreSection();
        model.AddMember(new Member(3, n[2], n[3], ret, concrete) { SectionAtEnd = ProfileCatalogs.FindAll("Ret 20x80").Single().ToCoreSection() });
        model.AddMember(new Member(4, n[0], n[3], new Section("digitada", 0.01, 1e-5, 1e-5, 1e-6), steel));

        var q = Quantities.Quantities.Of(model.Members);
        Assert.Equal(3, q.Count);

        var flat = q[0];
        const double b = 0.0127, t = 0.0025;
        Assert.Equal((2, 7.0), (flat.Count, flat.Length));
        Near(b * t * 7, flat.Volume, 1e-9);
        Near(7850 * b * t * 7, flat.Mass, 1e-6);
        Near(flat.Volume * steel.UnitWeight, flat.Weight, 1e-12);
        Near(2 * (b + t) * 7, flat.PaintArea!.Value, 1e-9);
        Assert.Equal(0, flat.ConcreteVolume);

        var beam = q[1];
        Near(0.72, beam.Volume, 1e-12);
        Near(0.72, beam.ConcreteVolume, 1e-12);
        Assert.Null(beam.PaintArea); // concreto não é pintado

        Assert.Null(q[2].PaintArea); // seção digitada, sem contorno
        Near(0.01 * Math.Sqrt(9 + 16 + 36), q[2].Volume, 1e-12);
    }
}
