using Reacao.Catalogs.Profiles;
using Xunit;

namespace Reacao.Catalogs.Tests;

/// <summary>
/// Raio mínimo principal de todas as cantoneiras dos catálogos (item 10 da lista do coordenador, 25/12): a esbeltez da
/// NBR 8800 (5.3.7) e da NBR 14762 (9.7.4) usa o raio em torno do eixo principal de menor inércia, que na cantoneira não é
/// um eixo da seção. O catálogo guarda só as cotas e as propriedades saem do contorno, com o produto de inércia; a conta
/// do raio principal é conferida contra a AISC, Steel Construction Manual, 16ª ed., Tabela 1-7 (<see cref="AiscAngleTests"/>).
/// Aqui só se garante que nenhuma cantoneira fica com o menor raio dos eixos da seção no lugar do principal.
/// </summary>
public class AngleMinRadiusTests
{
    [Fact]
    public void Toda_cantoneira_do_catalogo_tem_o_raio_principal_menor_que_o_dos_eixos()
    {
        var angles = ProfileCatalogs.All.SelectMany(c => c.Profiles)
            .Where(p => p.Shape is ProfileShape.Angle or ProfileShape.ColdFormedAngle or ProfileShape.ColdFormedLippedAngle).ToList();
        Assert.True(angles.Count > 400, $"{angles.Count} cantoneiras");
        Assert.All(angles, p =>
        {
            var s = p.Properties;
            var axes = Math.Sqrt(Math.Min(s.Ix, s.Iy) / s.Area);
            // Na de abas iguais, r_min = r_v fica perto de 0,63 r_x; na desigual, abaixo do menor dos dois.
            Assert.True(s.Rmin < 0.99 * axes, $"{p.Designation}: r_min {s.Rmin * 1e3:0.00} mm, eixos {axes * 1e3:0.00} mm");
        });
    }
}
