using Reacao.Catalogs.Slabs;
using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Beams;
using Reacao.Codes.Concrete.Slabs;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests.Concrete;

/// <summary>Verificações por tipo de laje (ADR 0132) a partir do SlabSystem, conferidas contra as funções de base.</summary>
public class SlabTypeDesignTests
{
    private static readonly SlabSystem Ribbed = new(SlabType.Ribbed)
    {
        Direction = new Vector3(1, 0, 0), RibSpacing = 0.60, RibWidth = 0.10, TotalHeight = 0.25, Topping = 0.05,
    };

    [Fact]
    public void RibbedUsesTheTeeOfTheSystem()
    {
        Assert.Equal(SlabGeometry.Ribbed(0.60, 0.10, 0.05), SlabTypeDesign.Geometry(Ribbed));
        var c = new ConcreteDesignParameters(30);
        var direct = TeeBeamFlexure.Design(0.60, 0.05, 0.10, 0.25, 0.22, 0.03, 15, c);
        Assert.Equal(direct.As, SlabTypeDesign.RibFlexure(Ribbed, 0.22, 15, c).As, 12);
        Assert.Throws<ArgumentException>(() => SlabTypeDesign.Geometry(new SlabSystem(SlabType.Solid)));
    }

    [Fact]
    public void ManufacturerTableGivesTheUtilization()
    {
        // Sobrecarga 5 / 4 / 2 kN/m² em 3 / 4 / 5 m: em 4,5 m vale 3; demanda 1,5 dá 50 %; fora da tabela, nulo.
        var table = new CapacityTable("VP-12", "sobrecarga", [3, 4, 5], [5, 4, 2], "teste");
        Assert.Equal(0.5, SlabTypeDesign.TableUtilization(table, 4.5, 1.5)!.Value, 12);
        Assert.Null(SlabTypeDesign.TableUtilization(table, 5.5, 1.0));
    }

    [Fact]
    public void LatticeAndPrecastJoistWorkAsTheTeeWithTheTopping()
    {
        var c = new ConcreteDesignParameters(30);
        foreach (var type in new[] { SlabType.Lattice, SlabType.PrecastJoist })
        {
            var joist = Ribbed with { Type = type, Product = "TR 12645" };
            Assert.Equal(SlabTypeDesign.RibFlexure(Ribbed, 0.22, 15, c).As, SlabTypeDesign.RibFlexure(joist, 0.22, 15, c).As, 12);
        }

        Assert.Throws<ArgumentException>(() => SlabTypeDesign.RibFlexure(new SlabSystem(SlabType.Lattice)
            { Direction = new Vector3(1, 0, 0), Topping = 0.04, Product = "TR 8644" }, 0.10, 5, c)); // sem nervura do catálogo
    }

    [Fact]
    public void CatalogFormTakesTheNarrowestRibForStrengthAndTheMeanForWeight()
    {
        // Atex 800, 12,5 cm embaixo em toda altura: a média gravada (14 a 19 cm) dava até 42 % a mais de VRd1 (19.4.1).
        var concrete = new ConcreteDesignParameters(40);
        var form = SlabCatalog.Embedded.RibForms.Single(f => f.Designation == "Atex 800");
        foreach (var height in form.Heights)
        {
            var system = Ribbed with { Filler = form.Designation, RibSpacing = 0.80, RibWidth = height.RibMean / 1000, TotalHeight = height.Height / 1000 + 0.05, Topping = 0.05 };
            Assert.Equal(height.RibBottom / 1000, SlabTypeDesign.MinimumWidth(system)!.Value, 9);
            var d = height.Height / 1000 + 0.02;
            Assert.Equal(10 / SlabShear.VRd1(height.RibBottom / 1000, d, 4e-4, concrete), SlabTypeDesign.RibShear(system, d, 10, 4e-4, concrete).Utilization, 9);
            // Largura digitada no lugar da média da fôrma: vale a digitada.
            Assert.Equal(0.10, SlabTypeDesign.MinimumWidth(system with { RibWidth = 0.10 }));
        }

        Assert.Equal(Ribbed.RibWidth, SlabTypeDesign.MinimumWidth(Ribbed));
    }

    [Fact]
    public void RibShearUsesTheSlabRuleUpTo65CentimetresAndTheBeamRuleAbove()
    {
        var c = new ConcreteDesignParameters(30);
        var (u, mode, asw) = SlabTypeDesign.RibShear(Ribbed, 0.22, 10, 1.0e-4, c);
        Assert.Equal(RibShearCheck.AsSlab, mode);
        Assert.Null(asw);
        Assert.Equal(10 / SlabShear.VRd1(0.10, 0.22, 1.0e-4, c), u, 12);

        var wide = Ribbed with { RibSpacing = 1.20 };
        var beam = SlabTypeDesign.RibShear(wide, 0.22, 10, 1.0e-4, c);
        Assert.Equal(RibShearCheck.AsBeam, beam.Mode);
        Assert.Equal(10 / BeamShear.ModelI(0.10, 0.22, 10, c).VRd2, beam.Utilization, 12);
    }

    [Fact]
    public void WideRibsThatFailTheSlabRuleAreBeamsWithStirrups()
    {
        // NBR 6118:2023, 13.2.4.2 b: entre 65 e 90 cm, com nervura acima de 12 cm, a regra de laje é permitida, não obrigatória.
        // Sem isso, alargar a nervura de 12 para 12,5 cm reprovava a laje.
        var c = new ConcreteDesignParameters(30);
        var system = Ribbed with { RibSpacing = 0.80, RibWidth = 0.125 };
        var slab = SlabShear.VRd1(0.125, 0.22, 1.0e-4, c);
        Assert.Equal((RibShearCheck.AsSlab, null), SlabTypeDesign.RibShear(system, 0.22, 0.99 * slab, 1.0e-4, c) is var low ? (low.Mode, low.AswPerS) : default);

        var high = SlabTypeDesign.RibShear(system, 0.22, 2 * slab, 1.0e-4, c);
        var beam = BeamShear.ModelI(0.125, 0.22, 2 * slab, c);
        Assert.Equal((RibShearCheck.AsBeam, beam.AswPerS), (high.Mode, high.AswPerS));
        Assert.Equal(2 * slab / beam.VRd2, high.Utilization, 12);

        // Até 65 cm a regra é a de laje, e a nervura que não passa reprova.
        Assert.Equal(2, SlabTypeDesign.RibShear(Ribbed with { RibSpacing = 0.65, RibWidth = 0.125 }, 0.22, 2 * slab, 1.0e-4, c).Utilization, 9);
    }
}
