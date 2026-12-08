using Reacao.Catalogs.Profiles;
using Reacao.Catalogs.Sections;
using static Reacao.Catalogs.Tests.Check;

namespace Reacao.Catalogs.Tests;

/// <summary>
/// Áreas de cisalhamento pela energia de Jourawski: 5A/6 no retângulo, 9A/10 no círculo e A/2 no tubo circular fino
/// (Timoshenko e Goodier, Teoria da Elasticidade; Gere, Mecânica dos Materiais, cap. 5; citados de memória).
/// </summary>
public class ShearAreaTests
{
    [Fact]
    public void Retangulo_circulo_e_tubo_fino()
    {
        var r = new RectangleSection(0.2, 0.5).Properties;
        var (rx, ry) = ShearAreas.Of(r);
        Near(5.0 / 6 * r.Area, rx, 1e-4);
        Near(5.0 / 6 * r.Area, ry, 1e-4);

        var c = new CircleSection(0.4).Properties;
        Near(0.9 * c.Area, ShearAreas.Of(c).Y, 2e-3);

        // Tubo fino pela linha média (perfil do catálogo).
        var tube = ProfileCatalogs.All.SelectMany(k => k.Profiles).First(x => x.Shape == ProfileShape.CircularTube && x["d"] / x["t"] > 30);
        Near(0.5 * tube.Properties.Area, ShearAreas.Of(tube).Y, 0.02);
    }

    [Fact]
    public void Perfil_I_fica_perto_da_alma_e_vai_para_o_nucleo()
    {
        var w = ProfileCatalogs.FindAll("W 310 x 32,7").First();
        var (ax, ay) = ShearAreas.Of(w);
        double d = w["d"] / 1000, tw = w["tw"] / 1000, tf = w["tf"] / 1000, bf = w["bf"] / 1000;
        // Cortante vertical: entre a alma livre e a altura toda vezes tw; horizontal: 5/6 das duas mesas (parede fina).
        Assert.InRange(ay, (d - 2 * tf) * tw, d * tw * 1.1);
        Near(5.0 / 6 * 2 * bf * tf, ax, 0.02);

        var standing = w.ToCoreSection(shearDeformation: true);
        Near(ax, standing.ShearAreaY, 1e-12);
        Near(ay, standing.ShearAreaZ, 1e-12);
        var lying = w.ToCoreSection(BendingAxis.Y, shearDeformation: true);
        Near(ay, lying.ShearAreaY, 1e-12);
        Assert.Equal(0, w.ToCoreSection().ShearAreaY);
    }
}
