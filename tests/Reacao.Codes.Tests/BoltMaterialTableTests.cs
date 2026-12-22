using Reacao.Codes.Nbr;

namespace Reacao.Codes.Tests;

/// <summary>
/// Materiais de parafuso conferidos com a Tabela A.3 da ABNT NBR 8800:2024 (página 130): f_yb e f_ub mínimos, em MPa.
/// O metal da solda dos modelos de ligação (f_w = 485 MPa, eletrodos 7 ou 70) é o da Tabela A.4.
/// </summary>
public class BoltMaterialTableTests
{
    public static TheoryData<string, double, double> Table => new()
    {
        { BoltMaterial.A307.Name, 0, 415 },
        { BoltMaterial.Iso46.Name, 235, 400 },
        { BoltMaterial.A325.Name, 635, 830 },
        { BoltMaterial.Iso88.Name, 640, 800 },
        { BoltMaterial.A490.Name, 895, 1040 },
        { BoltMaterial.Iso109.Name, 900, 1000 },
    };

    [Theory]
    [MemberData(nameof(Table))]
    public void Parafusos_da_Tabela_A3(string name, double fybMPa, double fubMPa)
    {
        var b = new[] { BoltMaterial.A307, BoltMaterial.Iso46, BoltMaterial.A325, BoltMaterial.Iso88, BoltMaterial.A490, BoltMaterial.Iso109 }
            .Single(x => x.Name == name);
        Assert.Equal(fybMPa * 1e3, b.Fyb);
        Assert.Equal(fubMPa * 1e3, b.Fub);
    }
}
