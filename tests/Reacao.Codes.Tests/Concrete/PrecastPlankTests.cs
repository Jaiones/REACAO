using Reacao.Catalogs;
using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Slabs;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Codes.Tests.Concrete;

/// <summary>
/// Pré-laje treliçada com capa (formato 67, ADR 0289): maciça na direção das placas e só a capa atravessando as juntas (Elliott, Precast Concrete
/// Structures, 2002, 4.5). O exemplo 4.13 (p. 106 a 108) tem placa de 5 cm e capa de 11 cm, vão de 3,50 m, barras φ 16 e cobrimento de 25 mm.
/// </summary>
public class PrecastPlankTests
{
    private static readonly SlabSystem System = new(SlabType.PrecastPlank) { Direction = new Vector3(1, 0, 0), RibSpacing = 0.60, Topping = 0.11, Product = "TR 08645" };

    private static Plate Slab(SlabSystem system, double h = 0.16) =>
        new(1, [new(0, 0, 3), new(3.5, 0, 3), new(3.5, 5, 3), new(0, 5, 3)], h, Reacao.Catalogs.Materials.Concrete.FromFck(30).ToCoreMaterial(), 0.5) { System = system };

    [Fact]
    public void Altura_util_ao_longo_das_placas_e_atravessando_as_juntas()
    {
        var along = ConcreteMemberDesigner.SlabDepths(Slab(System), 0.025, 0.016, 0.010, 0.010, 0.010);
        Assert.Equal(0.127, along.BottomX, 9); // d = 127 mm no exemplo 4.13
        Assert.Equal(0.11 - 0.005, along.BottomY, 9); // barra de obra apoiada na placa
        Assert.Equal(0.16 - 0.025 - 0.005, along.TopX, 9);
        Assert.Equal(0.11 - 0.025 - 0.015, along.TopY, 9);

        var across = ConcreteMemberDesigner.SlabDepths(Slab(System with { Direction = new Vector3(0, 1, 0) }), 0.025, 0.010, 0.016, 0.010, 0.010);
        Assert.Equal((0.105, 0.127), (Math.Round(across.BottomX, 9), Math.Round(across.BottomY, 9)));

        // Maciça: y por dentro de x nas duas faces, como sempre foi.
        var solid = ConcreteMemberDesigner.SlabDepths(Slab(System) with { System = null }, 0.025, 0.010, 0.010, 0.010, 0.010);
        Assert.Equal((0.130, 0.120, 0.130, 0.120), (Math.Round(solid.BottomX, 9), Math.Round(solid.BottomY, 9), Math.Round(solid.TopX, 9), Math.Round(solid.TopY, 9)));
    }

    [Fact]
    public void Barras_que_cruzam_as_juntas_ficam_sobre_as_placas()
    {
        var model = new StructuralModel();
        model.SetPlate(Slab(System));
        model.SlabReinforcements = [new SlabReinforcement(1) { BottomX = new SlabBars(0.010, 0.15), BottomY = new SlabBars(0.008, 0.15), TopX = new SlabBars(0.008, 0.15), TopY = new SlabBars(0.008, 0.15) }];
        var r = ConcreteMemberDesigner.SlabRebars(model, 1)!;
        var (bottom, joint) = (3 - 0.08, 3 - 0.08 + 0.05);
        Assert.Equal(bottom + r.Cover + 0.005, r.Bars.First(b => b.Mark.StartsWith("N1")).Points.Min(p => p.Z), 9);
        Assert.Equal(joint + 0.004, r.Bars.First(b => b.Mark.StartsWith("N2")).Points.Min(p => p.Z), 9);
        // A perna do negativo para na placa, que já chega pronta.
        var negatives = r.Bars.Where(b => b.Mark.StartsWith("N4")).ToList();
        Assert.NotEmpty(negatives);
        Assert.All(negatives, b => Assert.True(b.Points.Min(p => p.Z) >= joint, $"{b.Mark}: {b.Points.Min(p => p.Z)}"));
        Assert.DoesNotContain(r.Bars, b => b.Mark.StartsWith("N6")); // U na borda não cabe na placa pronta
    }

    [Fact]
    public void Escoras_com_o_peso_da_laje_inteira_em_cada_trelica()
    {
        var r = LatticeShoring.Of(Slab(System))!;
        Assert.Equal(3.5, r.Span, 9);
        Assert.Equal(25 * 0.16, r.Weight, 9);
        Assert.True(r.Lines > 0 && r.Utilization <= 1);
        // Vãos iguais e total de ao menos 4,0 kN/m² (NBR 15696): peso mais 2,0 de trabalho.
        Assert.Equal((r.Lines == 1 ? 1.25 : 1.2) * (4 + 2) * 3.5 / (r.Lines + 1), r.LineLoad, 9);
        // Treliças mais perto uma da outra dividem a carga.
        Assert.True(LatticeShoring.Of(Slab(System with { RibSpacing = 0.30 }))!.Lines <= r.Lines);
    }

    [Fact]
    public void Medidas_que_nao_fecham_sao_recusadas()
    {
        Assert.Empty(Slab(System).Validate());
        Assert.Contains("capa precisa ser mais fina", Assert.Single(Slab(System with { Topping = 0.16 }).Validate()));
        Assert.Contains("distância entre treliças", Assert.Single(Slab(System with { RibSpacing = null }).Validate()));
        Assert.Contains("direção principal", Assert.Single(Slab(System with { Direction = null }).Validate()));
        Assert.Contains("eixos das armaduras", Assert.Single(Slab(System with { Direction = new Vector3(1, 1, 0) }).Validate()));
    }

    [Fact]
    public void Vai_e_volta_no_arquivo()
    {
        var m = new StructuralModel();
        m.SetPlate(Slab(System));
        Assert.Equal(System, ModelFile.FromJson(ModelFile.ToJson(m)).Plates.Single().System);
    }
}
