using Reacao.Catalogs.Profiles;

namespace Reacao.Catalogs.Tests;

/// <summary>
/// Perfis de alumínio contra as tabelas da Aluminum Association (Aluminum Design Manual, Parte VI: cantoneiras, I e U
/// da AA, tubos retangulares e redondos), com os valores em Data/aluminio-aa-tabela.json (polegadas). O catálogo
/// guarda só as cotas; as propriedades saem do contorno.
/// </summary>
public class AluminumTests
{
    private const double In = 0.0254;

    [Fact]
    public void Area_e_inercias_contra_a_tabela_da_Aluminum_Association()
    {
        var table = TestData.Table("aluminio-aa-tabela.json");
        var worst = (A: 0.0, Ix: 0.0, Iy: 0.0);
        foreach (var p in ProfileCatalogs.Aluminum.Profiles)
        {
            var t = table[p.Designation];
            var q = p.Properties;
            worst = (Math.Max(worst.A, Math.Abs(q.Area / (t["A"] * In * In) - 1)),
                Math.Max(worst.Ix, Math.Abs(q.Ix / (t["Ix"] * Math.Pow(In, 4)) - 1)),
                Math.Max(worst.Iy, Math.Abs(q.Iy / (t["Iy"] * Math.Pow(In, 4)) - 1)));
        }
        // Área dentro de 1 %; inércias dentro de 3,5 %, folga dada pelos tubos pequenos, que a tabela arredonda a dois
        // algarismos (PIPE 1/8 Sched 40: 0,0011 in⁴ contra 0,00106 da fórmula do anel).
        Assert.True(worst.A < 0.01 && worst.Ix < 0.035 && worst.Iy < 0.035, $"pior erro: {worst}");
    }

    [Fact]
    public void Massa_linear_com_a_massa_especifica_do_aluminio()
    {
        var p = ProfileCatalogs.Aluminum.Profiles.First();
        Assert.Equal(530, ProfileLibrary.Embedded.Group(Fabrication.Aluminium).ProfileCount);
        Assert.Equal(p.Properties.Area * 2700, p.MassPerMeter, 9);
        Assert.Equal("EUA", ProfileCatalogs.Aluminum.Origin);
    }
}
