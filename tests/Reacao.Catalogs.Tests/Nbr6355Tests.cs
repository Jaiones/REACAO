using System.Reflection;
using System.Text.Json;
using Reacao.Catalogs.Profiles;
using Reacao.Catalogs.Sections;

namespace Reacao.Catalogs.Tests;

/// <summary>
/// Séries comerciais da ABNT NBR 6355:2012 (Anexo A, Tabelas A.1 a A.8). O catálogo guarda só as
/// cotas; as propriedades calculadas são conferidas com uma amostra das tabelas da norma (um perfil
/// a cada oito de cada tabela). A conferência com as 470 linhas foi feita fora do repositório.
/// </summary>
public class Nbr6355Tests
{
    [Fact]
    public void Series_comerciais_cadastradas()
    {
        var c = ProfileCatalogs.Nbr6355;
        Assert.Equal(470, c.Profiles.Count);
        Assert.Equal(65, c.Family("L").Profiles.Count);        // Tabela A.1
        Assert.Equal(126, c.Family("U").Profiles.Count);       // Tabela A.2
        Assert.Equal(85, c.Family("Ue").Profiles.Count);       // Tabela A.3
        Assert.Equal(60, c.Family("Z90").Profiles.Count);      // Tabela A.4
        Assert.Equal(48, c.Family("Z45").Profiles.Count);      // Tabela A.5
        Assert.Equal(26, c.Family("Cr").Profiles.Count);       // Tabela A.6
        Assert.Equal(45, c.Family("Ue zincado").Profiles.Count); // Tabela A.7
        Assert.Equal(15, c.Family("Cr zincado").Profiles.Count); // Tabela A.8
        Assert.IsType<ColdFormedHatSection>(c.Find("Cr 50 x 100 x 20 x 2,00").Section);
        Assert.Equal(45, ((ColdFormedLippedZSection)c.Find("Z45 100 x 50 x 17 x 1,20").Section).LipAngleDegrees);
    }

    [Fact]
    public void Raio_interno_de_dobra_segue_o_Anexo_A()
    {
        // NBR 6355:2012, Anexo A, hipótese d): ri = tn para tn ≤ 6,3 mm e ri = 1,5 tn acima disso.
        foreach (var f in ProfileCatalogs.Nbr6355.Families.Where(f => !f.Name.Contains("zincado")))
        {
            foreach (var p in f.Profiles)
                Assert.Equal(p["t"] <= 6.3 ? p["t"] : 1.5 * p["t"], p["ri"], 6);
        }
    }

    [Fact]
    public void Propriedades_calculadas_conferem_com_as_tabelas_da_norma()
    {
        // Unidades da norma: cm², cm⁴, cm⁶ e cm. A norma calcula pelo "método linear" (material na
        // linha média), então a diferença para o contorno real cresce nos perfis pequenos e espessos.
        using var stream = Assembly.GetExecutingAssembly()
            .GetManifestResourceStream("Reacao.Catalogs.Tests.Data.abnt-nbr-6355-amostra.json")!;
        var sample = JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, JsonElement>>>(stream)!;
        Assert.True(sample.Count >= 60);

        foreach (var (designation, row) in sample)
        {
            var p = ProfileCatalogs.Nbr6355.Find(designation);
            var x = p.Properties;
            var table = row["tabela"].GetString()!;
            var angle = table == "A.1";                 // cantoneiras: até 16 mm de espessura
            var thinZinc = table == "A.8";              // cartolas zincadas muito pequenas

            Check(row, "A", x.Area * 1e4, 0.006, 0.5);
            Check(row, "Ix", x.Ix * 1e8, angle ? 0.03 : thinZinc ? 0.02 : 0.006, 1);
            Check(row, "Iy", x.Iy * 1e8, thinZinc ? 0.14 : 0.035, 1);
            Check(row, "I1", x.I1 * 1e8, angle ? 0.025 : 0.005, 1);
            Check(row, "I2", x.I2 * 1e8, angle ? 0.05 : 0.02, 1);
            Check(row, "ap", Math.Abs(x.PrincipalAngle) * 180 / Math.PI, 0.004, 1);
            Check(row, "It", x.J * 1e8, 0.04, 0.2);          // tabela com poucas casas nos valores pequenos
            Check(row, "Cw", x.Cw!.Value * 1e12, 0.0005, 20); // área setorial com cantos retos, como na norma
            Check(row, "Xg", x.CentroidX * 1e2, 0.01, 0.5);
            if (!angle) Check(row, "x0", (x.CentroidX - x.ShearCenterX!.Value) * 1e2, 0.004, 0.5);

            void Check(Dictionary<string, JsonElement> r, string key, double calc, double tol, double floor)
            {
                if (!r.TryGetValue(key, out var e) || Math.Abs(e.GetDouble()) < floor) return;
                var tab = e.GetDouble();
                Assert.True(Math.Abs(calc / tab - 1) <= tol,
                    $"{designation}, {key}: norma {tab}, calculado {calc:0.####} (tolerância {tol:P2}).");
            }
        }
    }
}
