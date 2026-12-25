using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Sections;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Mcp.Tools;
using Xunit;

namespace Reacao.Mcp.Tests;

/// <summary>
/// Concreto pelo assistente: a leitura repete o quantitativo do Reacao.Codes, sem conta própria. Viga 20 × 50 × 6 m:
/// volume 0,2·0,5·6 = 0,6 m³ e fôrma de fundo e lados (0,2 + 2·0,5)·6 = 7,2 m² (geometria).
/// </summary>
public sealed class ConcreteToolsTests
{
    [Fact]
    public void Leitura_traz_o_quantitativo_da_viga()
    {
        var m = new StructuralModel();
        var a = m.AddNode(1, 0, 0, 0);
        var b = m.AddNode(2, 6, 0, 0);
        var beam = m.AddMember(new Member(1, a, b, new RectangleSection(0.20, 0.50).ToCoreSection(), Concrete.FromFck(30).ToCoreMaterial())
        {
            Design = new MemberDesign { Role = MemberRole.Beam },
        });
        m.AddSupport(new Support(a, [true, true, true, true, false, false]));
        m.AddSupport(new Support(b, [false, true, true, true, false, false]));
        var load = m.AddLoadCase(new LoadCase("G"));
        load.Add(new MemberUniformLoad(beam, LoadDirection.GlobalZ, -14));
        m.AddCombination("ELU", (load, 1.4));
        var dir = Path.Combine(Path.GetTempPath(), "reacao-conc-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "viga.reacao");
        ModelFile.Save(m, path);

        var report = ConcreteTools.Concrete(path);

        var row = Assert.Single(report.Barras);
        Assert.Equal((1, 0.6, 7.2), (row.Barra, row.Volume, row.Forma));
        Assert.Equal((0.6, 7.2), (report.Total!.Volume, report.Total.Forma));
        Assert.Equal(report.Total.Aco, report.Total.PorBitola.Sum(l => l.Massa), 0.5);
        Assert.Empty(report.Lajes);
        Assert.Empty(report.Puncao);
    }
}
