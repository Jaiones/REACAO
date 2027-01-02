using Reacao.Core.Model;
using Reacao.Editor.Reports;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Leitura do memorial do Superleste (02/01/2027): 12 pares de lajes com o mesmo nome (pano dividido no lançamento) davam
/// linhas iguais nas tabelas, e a coluna do momento frequente da nervurada misturava kN·m por nervura com kN·m/m da
/// região maciça, com sinal sem explicação. Sem conta nova: só o rótulo.
/// </summary>
public sealed class MemorialSlabNamesTests
{
    private static readonly Material C30 = new("C30", 27e6, 0.2, 27e6 / 2.4) { Kind = MaterialKind.CastInPlaceConcrete, Fck = 30_000 };

    [Fact]
    public void Laje_com_nome_repetido_leva_o_id()
    {
        var m = new StructuralModel();
        Plate P(int id, string? name, double x) => new(id, [new(x, 0, 3), new(x + 4, 0, 3), new(x + 4, 4, 3), new(x, 4, 3)], 0.12, C30, 0.5) { Name = name };
        m.SetPlate(P(1, "salão T", 0));
        m.SetPlate(P(2, "salão T", 4));
        m.SetPlate(P(3, "adm T", 8));
        m.SetPlate(P(4, null, 12));

        Assert.Equal("salão T (L1)", SlabChecks.NameOf(m, m.Plates.First(p => p.Id == 1)));
        Assert.Equal("salão T (L2)", SlabChecks.NameOf(m, m.Plates.First(p => p.Id == 2)));
        Assert.Equal("adm T", SlabChecks.NameOf(m, m.Plates.First(p => p.Id == 3)));
        Assert.Equal("", SlabChecks.NameOf(m, m.Plates.First(p => p.Id == 4)));
    }

    [Fact]
    public void Momento_frequente_da_nervurada_diz_onde_esta_a_fissura()
    {
        var row = new SlabServiceRow(1, "salão T", 6.6, 0.0086, 1, 1.32, 0.0038, 0.0264, 15.37, -94.8, 0.0125, 0.00013, 0.0003, null)
        {
            CrackAt = "região maciça, face de cima, por m",
        };
        Assert.Equal("15,37 / 94,8 (região maciça, face de cima, por m)", ProjectMemorial.RibbedMoments(row));
        Assert.Equal("15,37 / 8,02", ProjectMemorial.RibbedMoments(row with { MaFrequent = 8.02, CrackAt = null }));
    }
}
