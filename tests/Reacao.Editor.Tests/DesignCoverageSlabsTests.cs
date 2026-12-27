using Reacao.Core.Model;
using Reacao.Editor.Reports;
using Xunit;

namespace Reacao.Editor.Tests;

// A tela de verificações e o memorial verificam as lajes (aba Lajes e capítulo "Lajes e punção"): não podem dizer nas
// pendências que as lajes ficaram de fora. O assistente, que não as verifica em reacao_verificacoes, continua dizendo.
public sealed class DesignCoverageSlabsTests
{
    [Fact]
    public void Slabs_line_only_where_slabs_are_not_checked()
    {
        var m = new StructuralModel();
        var c30 = new Material("C30", 3e7, 25, 1.25e7) { Kind = MaterialKind.CastInPlaceConcrete };
        m.SetPlate(new Plate(1, [new Vector3(0, 0, 3), new Vector3(4, 0, 3), new Vector3(4, 4, 3), new Vector3(0, 4, 3)], 0.12, c30, 0.5));

        Assert.Contains(DesignCoverage.Outside(m), l => l.Contains("flexão e punção", StringComparison.Ordinal));
        Assert.DoesNotContain(DesignCoverage.Outside(m, slabsChecked: true), l => l.Contains("flexão e punção", StringComparison.Ordinal));
    }
}
