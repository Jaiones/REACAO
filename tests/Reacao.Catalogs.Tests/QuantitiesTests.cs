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

    [Fact]
    public void Pecas_iguais_peca_em_cadeia_taxa_por_area_em_planta()
    {
        // Quadro 6 × 4 m em planta (área 24 m²) com quatro pilares de 3 m, quatro vigas e uma diagonal em planta, que
        // fica dentro do contorno. A viga de 6 m da frente é uma peça de duas barras de 3 m.
        var model = new StructuralModel();
        var steel = SteelGrades.A572Grade50.ToCoreMaterial();
        var bar = ProfileCatalogs.FindAll("Chata 12,70 x 2,50").First().ToCoreSection();
        var b = model.AddNode(1, 0, 0, 0); var c = model.AddNode(2, 6, 0, 0); var d = model.AddNode(3, 6, 4, 0); var e = model.AddNode(4, 0, 4, 0);
        var bt = model.AddNode(5, 0, 0, 3); var mid = model.AddNode(6, 3, 0, 3); var ct = model.AddNode(7, 6, 0, 3); var dt = model.AddNode(8, 6, 4, 3); var et = model.AddNode(9, 0, 4, 3);
        var id = 1;
        foreach (var (bot, top) in new[] { (b, bt), (c, ct), (d, dt), (e, et) })
            model.AddMember(new Member(id++, bot, top, bar, steel));
        model.AddMember(new Member(5, bt, mid, bar, steel));
        model.AddMember(new Member(6, mid, ct, bar, steel));
        model.AddMember(new Member(7, ct, dt, bar, steel));
        model.AddMember(new Member(8, dt, et, bar, steel));
        model.AddMember(new Member(9, et, bt, bar, steel));

        var pieces = Quantities.Quantities.Pieces(model.Members, [[5, 6]]);
        const double kgPerM = 7850 * 0.0127 * 0.0025;
        Assert.Equal([(6.0, 2), (4.0, 2), (3.0, 4)], pieces.Select(p => (p.Length, p.Count)));
        Near(kgPerM * 6 * 2, pieces[0].Mass, 1e-9);
        Near(kgPerM * 3 * 4, pieces[2].Mass, 1e-9);

        // Sem a peça, as duas barras de 3 m entram como peças soltas.
        Assert.Equal(6, Quantities.Quantities.Pieces(model.Members).Single(p => p.Length == 3.0).Count);

        Near(24, Quantities.Quantities.PlanArea(model.Members), 1e-12);
        Near(kgPerM * (4 * 3 + 6 + 4 + 6 + 4), Quantities.Quantities.SteelMass(model.Members), 1e-9);
        Assert.Equal(0, Quantities.Quantities.PlanArea(model.Members.Where(m => m.Id <= 1)));
    }
}
