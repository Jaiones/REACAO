using Reacao.Core.IO;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Codes.Tests;

/// <summary>
/// Formato 53 (ADR 0277): marca da geometria da ligação na geração. Mover um nó da ligação ou girar uma barra abre a
/// pendência; mover, girar ou espelhar a estrutura inteira, não.
/// </summary>
public class Format53Tests
{
    private static (StructuralModel Model, SteelConnection Connection) Model(Func<double, double, double, (double, double, double)> place, double roll = 0.1)
    {
        var model = new StructuralModel();
        var steel = new Material("aço", 200e6, 0.3, 77);
        var section = new Section("I", 0.006, 1e-4, 1e-5, 1e-7);
        Node N(int id, double x, double y, double z) { var (a, b, c) = place(x, y, z); return model.AddNode(id, a, b, c); }
        var (n1, n2, n3) = (N(1, 0, 0, 3), N(2, 0, 0, 0), N(3, 6, 0, 3.5));
        model.AddMember(new Member(1, n2, n1, section, steel));
        model.AddMember(new Member(2, n1, n3, section, steel) { RollAngle = roll });
        var c = new GenericConnection(1, 1, 1, 2, SupportFace.ColumnFlange, []);
        return (model, ConnectionStamp.Stamp(model, c));
    }

    [Fact]
    public void Mover_no_da_ligacao_abre_pendencia_e_mover_a_estrutura_inteira_nao()
    {
        var (model, c) = Model((x, y, z) => (x, y, z));
        Assert.Null(ConnectionStamp.Changed(model, c));

        // A ponta da viga sobe 1 m: o ângulo com o pilar muda.
        var (moved, _) = Model((x, y, z) => x == 6 ? (x, y, z + 1) : (x, y, z));
        Assert.Contains("barras 1 e 2", ConnectionStamp.Changed(moved, c));

        // A estrutura inteira deslocada, girada 90° em torno de z e espelhada em x: nada muda entre as barras.
        Assert.Null(ConnectionStamp.Changed(Model((x, y, z) => (x + 10, y - 3, z + 2)).Model, c));
        Assert.Null(ConnectionStamp.Changed(Model((x, y, z) => (-y, x, z)).Model, c));
        Assert.Null(ConnectionStamp.Changed(Model((x, y, z) => (-x, y, z)).Model, c));

        // Giro da viga em torno do eixo (montante da VT1 do galpão IBLab, 26/12).
        Assert.Contains("girou", ConnectionStamp.Changed(Model((x, y, z) => (x, y, z), 0.1 + Math.PI / 2).Model, c));

        // Ligação sem marca (arquivo antigo): nada a comparar.
        Assert.Null(ConnectionStamp.Changed(moved, c with { Generated = null }));
    }

    [Fact]
    public void Marca_vai_e_volta_no_arquivo_e_segue_a_barra_dividida()
    {
        var (model, c) = Model((x, y, z) => (x, y, z));
        model.Connections = [c];
        var back = ModelFile.FromJson(ModelFile.ToJson(model)).Connections.Single();
        Assert.Equal(c.Generated!, back.Generated!);
        Assert.Contains("\"generatedGeometry\"", ModelFile.ToJson(model), StringComparison.Ordinal);
        Assert.Equal([1, 7], c.WithMembers(id => id == 2 ? 7 : id).Generated!.Select(g => g.Member));
    }
}
