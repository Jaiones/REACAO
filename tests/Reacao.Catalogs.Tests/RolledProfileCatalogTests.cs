using Reacao.Catalogs.Profiles;
using static Reacao.Catalogs.Tests.Check;

namespace Reacao.Catalogs.Tests;

/// <summary>
/// Catálogo Gerdau de perfis W e HP. Fonte: Gerdau, Perfis Estruturais Gerdau — Tabela de Bitolas,
/// revisão 11/2018 (ABNT NBR 15980:2011 e ASTM A6/A6M).
/// </summary>
public class RolledProfileCatalogTests
{
    private static RolledProfileCatalog Catalog => RolledProfileCatalog.Gerdau;

    [Fact]
    public void Catalogo_tem_as_107_bitolas_da_tabela()
    {
        Assert.Equal(107, Catalog.Profiles.Count);
        Assert.Equal(107, Catalog.Profiles.Select(p => p.Designation).Distinct().Count());
        Assert.Equal(99, Catalog.BySeries("W").Count());
        Assert.Equal(8, Catalog.BySeries("hp").Count());
        Assert.Equal("W 150 x 13,0", Catalog.Profiles[0].Designation);
        Assert.Contains("11/2018", Catalog.Source);
    }

    [Fact]
    public void Valores_tabelados_do_W_310_x_38_7()
    {
        // Linha "W 310 x 38,7" da tabela de bitolas.
        var p = Catalog.Find("W 310 x 38,7");

        Assert.Equal(38.7, p.MassPerMeter);
        Assert.Equal(310, p.D);
        Assert.Equal(165, p.Bf);
        Assert.Equal(5.8, p.Tw);
        Assert.Equal(9.7, p.Tf);
        Assert.Equal(49.7, p.AreaCm2);
        Assert.Equal(8581, p.IxCm4);
        Assert.Equal(727, p.IyCm4);
        Assert.Equal(615.4, p.ZxCm3);
        Assert.Equal("W 12 x 26", p.ImperialDesignation);
        Assert.False(p.IsHShape);
        Assert.Equal(10, p.FilletRadius);

        // Conversão para metros.
        Near(49.7e-4, p.Properties.Area);
        Near(8581e-8, p.Properties.Ix);
        Near(727e-8, p.Properties.Iy);
        Near(0.310, p.Properties.Height);
    }

    [Theory]
    [InlineData("W 310 x 38,7")]
    [InlineData("w310x38.7")]
    [InlineData("W 310 X 38,7")]
    [InlineData("  W310 × 38,70 ")]
    public void Busca_tolera_variacoes_de_escrita(string text)
    {
        Assert.Same(Catalog.Find("W 310 x 38,7"), Catalog.Find(text));
    }

    [Fact]
    public void Busca_de_perfil_H_e_de_perfil_inexistente()
    {
        Assert.True(Catalog.Find("HP 310 x 125,0 (H)").IsHShape);
        Assert.Same(Catalog.Find("HP 310 x 125"), Catalog.Find("HP 310x125,0 (H)"));
        Assert.False(Catalog.TryFind("W 999 x 1", out _));
        Assert.False(Catalog.TryFind("", out _));
        Assert.Throws<KeyNotFoundException>(() => Catalog.Find("IPE 200"));
    }

    [Fact]
    public void Geometria_calculada_confere_com_os_valores_tabelados_em_todas_as_bitolas()
    {
        // A seção I paramétrica (mesas paralelas e raio de concordância) reproduz a tabela do
        // fabricante. As tolerâncias cobrem o arredondamento da tabela; isso valida ao mesmo
        // tempo as fórmulas e a transcrição dos 107 perfis.
        foreach (var p in Catalog.Profiles)
        {
            var tab = p.Properties;
            var calc = p.ToShape().Properties;

            Rel(tab.Area, calc.Area, 0.003, p, "A");
            Rel(tab.Ix, calc.Ix, 0.001, p, "Ix");
            Rel(tab.Iy, calc.Iy, 0.006, p, "Iy");
            Rel(tab.Wx, calc.Wx, 0.001, p, "Wx");
            Rel(tab.Wy, calc.Wy, 0.003, p, "Wy");
            Rel(tab.Zx, calc.Zx, 0.001, p, "Zx");
            Rel(tab.Zy, calc.Zy, 0.003, p, "Zy");
            Rel(tab.J, calc.J, 0.005, p, "It");   // El Darwish e Johnston (1965)
            Rel(tab.Cw!.Value, calc.Cw!.Value, 0.008, p, "Cw");
        }
    }

    [Fact]
    public void Colunas_derivadas_da_tabela_sao_coerentes()
    {
        foreach (var p in Catalog.Profiles)
        {
            Rel(p.RxCm, Math.Sqrt(p.IxCm4 / p.AreaCm2), 0.003, p, "rx");
            Rel(p.RyCm, Math.Sqrt(p.IyCm4 / p.AreaCm2), 0.006, p, "ry");
            Rel(p.WxCm3, p.IxCm4 / (p.D / 20), 0.003, p, "Wx");
            // A massa nominal da designação difere um pouco de A·7850 kg/m³.
            Rel(p.MassPerMeter, p.AreaCm2 * 0.785, 0.035, p, "massa");
            Assert.InRange(p.D - 2 * p.Tf - p.H, -1.0, 1.0); // h arredondado ao mm
            Assert.Contains(p.FilletRadius, new[] { 10.0, 12.0, 16.0, 17.0 });
            Assert.True(p.Series is "W" or "HP");
        }
    }

    private static void Rel(double expected, double actual, double tol, RolledIProfile p, string what) =>
        Assert.True(Math.Abs(actual / expected - 1) <= tol,
            $"{p.Designation}, {what}: tabelado {expected}, calculado {actual} (tolerância {tol:P1}).");
}
