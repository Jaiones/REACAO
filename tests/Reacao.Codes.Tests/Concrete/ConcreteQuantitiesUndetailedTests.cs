using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Detailing;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests.Concrete;

// Memorial do prédio de Paiva (frente Testes, 26/12): "12.729 kg | 395,89 m³ | 69 kg/m³" não fechava (12.729 / 395,89 = 32),
// porque a taxa é das peças com barras e a base mostrava o volume total, com lajes sem barras.
public class ConcreteQuantitiesUndetailedTests
{
    [Fact]
    public void Rate_base_is_the_detailed_volume_and_undetailed_pieces_are_listed()
    {
        var bar = new BarMark("N1", 0.010, 10, 5.0); // 50 m de φ10 ≈ 30,8 kg
        var q = new ConcreteQuantities([new ConcreteMemberQuantity(1, MemberRole.Beam, 0.5, 4, [bar])])
        {
            Slabs = [new ConcreteElementQuantity(10, 2.0, 20, []), new ConcreteElementQuantity(11, 1.0, 10, [])],
        };

        Assert.Equal(0.5, q.DetailedVolume, 9);
        Assert.Equal(3.5, q.Volume, 9);
        Assert.Equal(q.SteelMass / 0.5, q.Rate, 6);
        var (kind, count, volume) = Assert.Single(q.Undetailed);
        Assert.Equal(("Lajes", 2, 3.0), (kind, count, Math.Round(volume, 9)));
    }
}
