using Reacao.Codes.Memorial;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Reports;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

// Tensões da laje protendida no memorial (a conta é de SlabChecks.Prestressed, conferida em SlabChecksTests): laje de
// 4 × 2 m biapoiada com cabo reto no plano médio, a tabela sai no capítulo das lajes com o ato e a quase permanente.
public sealed class PrestressMemorialTests
{
    private const double E = 26_838_405, H = 0.16, L = 4, B = 2;

    [Fact]
    public void Prestressed_slab_stresses_go_to_the_slab_chapter()
    {
        var c30 = new Material("C30", E, 25, E / 2.4) { Kind = MaterialKind.CastInPlaceConcrete };
        var m = new StructuralModel();
        m.SetPlate(new Plate(1, [new Vector3(0, 0, 0), new Vector3(L, 0, 0), new Vector3(L, B, 0), new Vector3(0, B, 0)], H, c30, 0.5)
        {
            Name = "L1", LocalAxisX = new Vector3(1, 0, 0),
            Tendons = [new SlabTendon("C1", [new(0, 1, 0), new(L, 1, 0)], [0, 0], 1e-6, "P")
                { LongTermLosses = 0.25, Prestressing = PrestressLevel.Limited, TransferAge = 7 }],
        });
        var id = 1;
        for (var y = 0.0; y <= B + 1e-9; y += 0.5)
        {
            foreach (var x in new[] { 0.0, L })
                m.AddSupport(new Support(m.AddNode(id++, x, y, 0), [x == 0, true, true, false, false, false]));
        }

        var post = m.AddNode(100, 0, 0, -1);
        m.AddSupport(new Support(post, [true, true, true, false, false, false]));
        m.AddMember(new Member(100, post, m.GetNode(1), new Section("fio", 1e-4, 1e-10, 1e-10, 1e-10), c30));
        var g = m.AddLoadCase(new LoadCase("G", includeSelfWeight: true));
        var p = m.AddLoadCase(new LoadCase("P"));
        p.Add(new PlatePressure(1, 4));
        m.AddCombination("ELU", (g, 1.4), (p, 1.0));
        m.AddCombination(new LoadCombination("QP", [(g, 1.0), (p, 1.0)]) { Kind = CombinationKind.ServiceQuasiPermanent });
        var set = AnalysisRunner.Run(ModelBridge.FromModel(m), 1, TestContext.Current.CancellationToken);

        var rows = SlabChecks.Prestressed(m, set);
        var doc = ProjectMemorial.Build(m, set, ApostilaLevel.Technical);
        var table = Assert.Single(Assert.Single(doc.Chapters, c => c.Title == "Lajes e punção").Tables,
            t => t.Title.StartsWith("Lajes protendidas: tensões", StringComparison.Ordinal));
        Assert.Equal(rows.Count, table.Rows.Count);
        Assert.Contains(table.Rows, r => r[2] == "ato");
        Assert.Contains(table.Rows, r => r[2] == "QP");

        // Os cabos com traçado, forças e perdas: o reto sem atrito nem cravação não perde nada no ato, e o P∞ fica com 75 %.
        // A laje com cabos não aparece na tabela de concreto armado (o isostático do cabo entra nas cascas como carga).
        var tendons = Assert.Single(Assert.Single(doc.Chapters, c => c.Title == "Lajes e punção").Tables, t => t.Title.StartsWith("Lajes protendidas: cabos", StringComparison.Ordinal));
        var row = Assert.Single(tendons.Rows);
        Assert.Equal(["L1", "C1", "P", "2, 4, 0/0"], row.Take(4));
        Assert.Equal("25", row[7]);
        Assert.Equal("limitada", row[10]);
        Assert.Single(Assert.Single(Assert.Single(doc.Chapters, c => c.Title == "Lajes e punção").Tables, t => t.Title.StartsWith("Lajes protendidas: flecha", StringComparison.Ordinal)).Rows);
        Assert.Empty(SlabChecks.Flexure(m, set));
        Assert.Empty(SlabChecks.Serviceability(m, set));
    }
}
