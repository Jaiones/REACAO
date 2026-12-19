using System.Runtime.CompilerServices;
using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Mcp.Tools;
using Xunit;

namespace Reacao.Mcp.Tests;

/// <summary>
/// Quantitativos para o assistente. Conta fechada: duas barras de 6 m e uma de 4 m em W 460 x 52,0 de A572 Gr. 50 dão
/// 16 m, volume A·16 e peso A·16·γ; uma viga de concreto 20 × 50 cm de 5 m dá 0,5 m³ de concreto e nenhuma pintura.
/// </summary>
public sealed class QuantityToolsTests
{
    private static string Example([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "Reacao.App", "Examples", "galpao-20x18.reacao"));

    private static string Save(StructuralModel m)
    {
        var dir = Path.Combine(Path.GetTempPath(), "reacao-mcp-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "modelo.reacao");
        ModelFile.Save(m, path);
        return path;
    }

    [Fact]
    public void Linhas_e_totais_da_conta_fechada()
    {
        var steel = ProfileCatalogs.Gerdau.TryFind("W 460 x 52,0", out var p) ? p.ToCoreSection() : throw new InvalidOperationException();
        var a572 = SteelGrades.A572Grade50.ToCoreMaterial();
        var concrete = Concrete.FromFck(30).ToCoreMaterial();
        var beam = new Section("20x50", 0.2 * 0.5, 0.2 * 0.5 * 0.5 * 0.5 / 12, 0.5 * 0.2 * 0.2 * 0.2 / 12, 1e-3);
        var m = new StructuralModel();
        m.AddNode(1, 0, 0, 0);
        m.AddNode(2, 6, 0, 0);
        m.AddNode(3, 12, 0, 0);
        m.AddNode(4, 16, 0, 0);
        m.AddNode(5, 16, 5, 0);
        m.AddMember(new Member(1, m.GetNode(1), m.GetNode(2), steel, a572));
        m.AddMember(new Member(2, m.GetNode(2), m.GetNode(3), steel, a572));
        m.AddMember(new Member(3, m.GetNode(3), m.GetNode(4), steel, a572));
        m.AddMember(new Member(4, m.GetNode(4), m.GetNode(5), beam, concrete));

        var r = QuantityTools.Quantities(Save(m));

        var s = r.Linhas.Single(l => l.Secao == steel.Name);
        Assert.Equal((3, 16.0), (s.Barras, s.Comprimento));
        Assert.Equal(steel.Area * 16, s.Volume, 9);
        Assert.Equal(steel.Area * 16 * a572.UnitWeight, s.Peso, 9);
        Assert.Equal(0, s.VolumeConcreto);
        Assert.NotNull(s.Pintura);
        var c = r.Linhas.Single(l => l.Secao == "20x50");
        Assert.Equal(0.5, c.VolumeConcreto, 9);
        Assert.Null(c.Pintura);
        Assert.Equal((4, 21.0, 0.5, 1), (r.Total.Barras, r.Total.Comprimento, Math.Round(r.Total.VolumeConcreto, 9), r.Total.LinhasSemPintura));
        Assert.Equal(s.Peso + c.Peso, r.Total.Peso, 9);
        Assert.Equal(s.Pintura!.Value, r.Total.Pintura, 9);
    }

    [Fact]
    public void Galpao_de_exemplo_bate_com_o_catalogo_lido_direto_do_arquivo()
    {
        var direct = Catalogs.Quantities.Quantities.Of(ModelFile.Load(Example()).Members);

        var r = QuantityTools.Quantities(Example());

        Assert.Equal(direct.Select(l => (l.Section, l.Material, l.Count, l.Length, l.Weight, l.PaintArea)),
            r.Linhas.Select(l => (l.Secao, l.Material, l.Barras, l.Comprimento, l.Peso, l.Pintura)));
    }
}
