using Reacao.Core.IO;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests;

/// <summary>Formato 66 (ADR 0289): perna do filete do pilar na placa de base. Ida e volta, omissão dos 6 mm e recusa.</summary>
public class Format66Tests
{
    private static StructuralModel Model(double leg)
    {
        var m = new StructuralModel();
        m.AddMember(new Member(1, m.AddNode(1, 0, 0, 0), m.AddNode(2, 0, 0, 4), new Section("P", 0.01, 1e-5, 1e-5, 2e-5), new Material("aço", 200e6, 0.3, 77)));
        m.Connections = [new ColumnBaseConnection(1, 1, 1, 1, 4, 0.025, 0.05, 0.2, 0.025, "ASTM A36", "ASTM A36", 25e3) { WeldLeg = leg }];
        return m;
    }

    [Fact]
    public void A_perna_vai_e_volta_e_os_6_mm_ficam_de_fora()
    {
        var json = ModelFile.ToJson(Model(0.010));
        Assert.Contains("\"weldLeg\": 0.01", json);
        Assert.Equal(0.010, ((ColumnBaseConnection)ModelFile.FromJson(json).Connections[0]).WeldLeg);

        var old = ModelFile.ToJson(Model(0.006));
        Assert.DoesNotContain("weldLeg", old);
        Assert.Equal(0.006, ((ColumnBaseConnection)ModelFile.FromJson(old).Connections[0]).WeldLeg);
    }

    [Fact]
    public void Perna_nao_positiva_e_recusada() => Assert.Throws<ArgumentException>(() => Model(0));
}
