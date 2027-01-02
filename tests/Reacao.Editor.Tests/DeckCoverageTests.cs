using Reacao.Codes.Design;
using Reacao.Core.Model;
using Reacao.Editor.Reports;
using Xunit;

namespace Reacao.Editor.Tests;

// Leitura do memorial do prédio de aço da galeria (02/01/2027): a laje de steel deck existe só no critério da viga mista,
// e o memorial não dizia que a fôrma e a laje (NBR 8800, Anexo Q) ficaram sem verificação. A base pré-dimensionada
// aparecia verificada numa tabela e "não verificada" na lista de cobertura.
public sealed class DeckCoverageTests
{
    private static readonly Material C25 = new("C25", 25e6, 0.2, 25e6 / 2.4) { Kind = MaterialKind.CastInPlaceConcrete, Fck = 25_000 };

    private static StructuralModel Model(string formHeight)
    {
        var m = new StructuralModel();
        m.SetDesignCriterion(new DesignCriterion("Prédio · vigas secundárias", MaterialKind.Steel, new MemberDesign())
        {
            Options = new Dictionary<string, string> { [CompositeBeamKeys.SlabThickness] = "0.065", [CompositeBeamKeys.FormHeight] = formHeight },
        });
        return m;
    }

    private const string Line = "Laje mista de steel deck";

    [Fact]
    public void Viga_mista_com_forma_sem_laje_lancada_avisa()
    {
        Assert.Contains(DesignCoverage.Outside(Model("0.075"), slabsChecked: true), l => l.StartsWith(Line, StringComparison.Ordinal));
        Assert.DoesNotContain(DesignCoverage.Outside(Model("0"), slabsChecked: true), l => l.StartsWith(Line, StringComparison.Ordinal)); // laje maciça

        var withDeck = Model("0.075");
        withDeck.SetPlate(new Plate(1, [new(0, 0, 3), new(6, 0, 3), new(6, 8, 3), new(0, 8, 3)], 0.14, C25, 0.5) { System = new SlabSystem(SlabType.SteelDeck) { Direction = new Vector3(1, 0, 0), Product = "MF-50", Topping = 0.065 } });
        Assert.DoesNotContain(DesignCoverage.Outside(withDeck, slabsChecked: true), l => l.StartsWith(Line, StringComparison.Ordinal));
    }
}
