using Reacao.Codes.Memorial;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Reports;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

// ELU e ELS-W da laje protendida no memorial (as contas são de SlabChecks.PrestressedUltimate e PrestressedCracking,
// conferidas em SlabChecksTests): a faixa biapoiada de 4 × 2 m com dois cabos retos de 150 kN daqueles testes, sobre viga,
// com ELU e frequente. Cada faixa e face entra uma vez no memorial, com a estação de maior armadura e a de maior wk/wk,lim.
public sealed class PrestressDesignMemorialTests
{
    private const double E = 26_838_405, L = 4, B = 2;

    internal static StructuralModel Slab()
    {
        var c30 = new Material("C30", E, 25, E / 2.4) { Kind = MaterialKind.CastInPlaceConcrete };
        var m = new StructuralModel();
        m.SetPlate(new Plate(1, [new Vector3(0, 0, 0), new Vector3(L, 0, 0), new Vector3(L, B, 0), new Vector3(0, B, 0)], 0.16, c30, 0.5)
        {
            Name = "L1", LocalAxisX = new Vector3(1, 0, 0),
            Tendons = [.. new[] { 0.5, 1.5 }.Select(y => new SlabTendon($"C{y}", [new(0, y, 0), new(L, y, 0)], [-0.05, -0.05], 150, "P") { Area = 1.4e-4 })],
        });
        var id = 1;
        for (var y = 0.0; y <= B + 1e-9; y += 0.5)
        {
            foreach (var x in new[] { 0.0, L })
                m.AddSupport(new Support(m.AddNode(id++, x, y, 0), [x == 0, true, true, false, false, false]));
        }

        m.AddMember(new Member(100, m.GetNode(1), m.GetNode(3), new Section("viga", 1e-4, 1e-10, 1e-10, 1e-10), c30)
            { Design = new MemberDesign { Role = MemberRole.Beam } });
        var q = new LoadCase("Q");
        q.Add(new PlatePressure(1, -10));
        m.AddLoadCase(q);
        var p = m.AddLoadCase(new LoadCase("P"));
        m.AddCombination(new LoadCombination("ELU", [(q, 1.4), (p, 1.2)]) { Kind = CombinationKind.UltimateNormal });
        m.AddCombination(new LoadCombination("FREQ", [(q, 1.0), (p, 1.0)]) { Kind = CombinationKind.ServiceFrequent });
        return m;
    }

    [Fact]
    public void Ultimate_and_cracking_tables_take_the_governing_station_of_each_strip()
    {
        var m = Slab();
        var set = AnalysisRunner.Run(ModelBridge.FromModel(m), 1, TestContext.Current.CancellationToken);

        var all = SlabChecks.PrestressedUltimate(m, set);
        var governing = PrestressDesignSummary.Ultimate(all);
        Assert.NotEmpty(governing);
        Assert.True(governing.Count <= all.Count);
        foreach (var g in governing.Where(r => r.Ok))
        {
            var same = all.Where(r => (r.Plate, r.Direction, r.Strip, r.From, r.Top) == (g.Plate, g.Direction, g.Strip, g.From, g.Top));
            Assert.Equal(same.Max(r => r.AsPerMeter), g.AsPerMeter);
        }

        var cracking = PrestressDesignSummary.Cracking(SlabChecks.PrestressedCracking(m, set));
        Assert.NotEmpty(cracking);

        var doc = ProjectMemorial.Build(m, set, ApostilaLevel.Technical);
        var tables = Assert.Single(doc.Chapters, c => c.Title == "Lajes e punção").Tables;
        Assert.Equal(governing.Count, Assert.Single(tables, t => t.Title.StartsWith("Lajes protendidas: flexão no ELU", StringComparison.Ordinal)).Rows.Count);
        Assert.Equal(cracking.Count, Assert.Single(tables, t => t.Title.Contains("ELS-W", StringComparison.Ordinal)).Rows.Count);
    }

    // A faixa biapoiada acima, com 1,4·10 = 14 kN/m² e o cabo de 150 kN × 1,2 em parábola de flecha f: o cabo empurra para cima w = 8·P·f/L² (carga
    // equivalente; Hibbeler, cabo parabólico). VSd = (14 − w)·(L/2 − x), lida no meio das duas primeiras filas de cascas, e σcp = P/(b·h).
    [Theory]
    [InlineData(0.0)]
    [InlineData(0.05)]
    public void Prestressed_slab_shear_follows_statics_with_the_tendon_relief(double sag)
    {
        var m = Slab();
        double[] at = [.. Enumerable.Range(0, 17).Select(i => i * L / 16)];
        m.SetPlate(m.Plates.Single() with
        {
            Tendons = [.. new[] { 0.5, 1.5 }.Select(y => new SlabTendon($"C{y}", [.. at.Select(x => new Vector3(x, y, 0))], [.. at.Select(x => -4 * sag * x / L * (1 - x / L))], 150, "P") { Area = 1.4e-4 })],
        });
        var set = AnalysisRunner.Run(ModelBridge.FromModel(m), 1, TestContext.Current.CancellationToken);
        Assert.True(Reacao.Editor.Session.SafetyFixes.All.Single(f => f.Pr == 1931 && f.Redo.StartsWith("lajes protendidas", StringComparison.Ordinal)).Applies(m)); // aviso ao abrir
        var row = SlabChecks.PrestressedShear(m, set).Single(r => r.Direction == 'x');
        Assert.Equal(L / 2 - 0.25, Math.Abs(L / 2 - row.Station), 6);
        var force = 1.2 * 2 * 150 / B;
        Assert.Equal((14 - 8 * force * sag / (L * L)) * Math.Abs(L / 2 - row.Station), row.Vsd, 0.05);
        Assert.Equal(force / 0.16, row.SigmaCp, 0.01 * force / 0.16);
        Assert.Equal("LAJE", row.Strip.ToUpperInvariant());
        Assert.True(row.Ok);
        m.SetPlate(m.Plates.Single() with { Thickness = 0.14 });
        Assert.False(SlabChecks.PrestressedShear(m, set).First().Ok); // 13.2.4.1 f: 15 cm
    }
}
