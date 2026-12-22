using Reacao.Catalogs.Sections;
using Xunit;

namespace Reacao.Catalogs.Tests;

/// <summary>Fibras extremas nos eixos principais e coeficiente de monossimetria βw (cantoneira e T fletidos).</summary>
public class PrincipalAxesTests
{
    // Integrais de retângulos [x1, x2] × [y1, y2] em eixos com origem no centroide (solução fechada).
    private static double Iy2(double x1, double x2, double y1, double y2) => (x2 - x1) * (Math.Pow(y2, 3) - Math.Pow(y1, 3)) / 3;
    private static double Yx2(double x1, double x2, double y1, double y2) => (Math.Pow(x2, 3) - Math.Pow(x1, 3)) / 3 * (y2 * y2 - y1 * y1) / 2;
    private static double Y3(double x1, double x2, double y1, double y2) => (x2 - x1) * (Math.Pow(y2, 4) - Math.Pow(y1, 4)) / 4;

    [Fact]
    public void Retangulo_e_cantoneira_de_abas_iguais_tem_beta_nulo()
    {
        var r = new RectangleSection(0.2, 0.4).Properties;
        Assert.Equal(0, r.BetaW);
        var e = r.PrincipalExtremes!.Value;
        Assert.Equal(0.2, e.VMax, 9);
        Assert.Equal(r.Ix / 0.2, r.W1!.Value, 9);
        Assert.Equal(0, new AngleSection(0.1, 0.008).Properties.BetaW);
    }

    [Fact]
    public void Te_de_cantos_vivos_pela_soma_dos_retangulos()
    {
        // T 200 × 150 (alma 8, mesa 12), mesa em cima. Eixo principal maior = x, v = y; centro de cisalhamento no
        // encontro da mesa com a alma (linha média da mesa).
        const double d = 0.2, bf = 0.15, tw = 0.008, tf = 0.012;
        var p = new TeeSection(d, bf, tw, tf).Properties;
        var yc = p.CentroidY;                       // do pé da alma
        var (fy1, fy2) = (d - tf - yc, d - yc);     // mesa
        var (wy1, wy2) = (-yc, d - tf - yc);        // alma
        var ix = Iy2(-bf / 2, bf / 2, fy1, fy2) + Iy2(-tw / 2, tw / 2, wy1, wy2);
        Assert.Equal(ix, p.I1, 12);
        var integral = Yx2(-bf / 2, bf / 2, fy1, fy2) + Y3(-bf / 2, bf / 2, fy1, fy2)
            + Yx2(-tw / 2, tw / 2, wy1, wy2) + Y3(-tw / 2, tw / 2, wy1, wy2);
        var v0 = p.ShearCenterY!.Value - yc;
        Assert.Equal(integral / ix - 2 * v0, p.BetaW!.Value, 9);
        Assert.True(Math.Abs(p.BetaW.Value) > 0.05); // monossimétrica: da ordem da altura
        Assert.Equal(-yc, p.PrincipalExtremes!.Value.VMin, 9);
    }

    [Fact]
    public void Cantoneira_desigual_tem_beta_e_fibras_nos_eixos_principais()
    {
        // L 150 × 90 × 10 de cantos vivos: βw ≠ 0 e muda de sinal ao trocar as abas (espelho em torno do eixo maior).
        var a = new AngleSection(0.15, 0.09, 0.01).Properties;
        var b = new AngleSection(0.09, 0.15, 0.01).Properties;
        Assert.NotEqual(0, a.BetaW!.Value);
        Assert.Equal(Math.Abs(a.BetaW.Value), Math.Abs(b.BetaW!.Value), 9);
        Assert.Equal(-a.BetaW.Value, b.BetaW.Value, 9);
        // W2 = I2 / maior |u|, menor que I2 sobre a meia-largura envolvente.
        Assert.True(a.W2 > 0 && a.W2 < a.I2 / 0.01);

        // Perfis de catálogo com raios (contorno real) também têm βw e fibras principais.
        foreach (var name in new[] { "L 8 x 6 x 1", "T 15,88 x 3,18" })
        {
            var q = Reacao.Catalogs.Profiles.ProfileCatalogs.FindAll(name)[0].Properties;
            Assert.NotNull(q.BetaW);
            Assert.NotNull(q.W1);
        }
    }
}
