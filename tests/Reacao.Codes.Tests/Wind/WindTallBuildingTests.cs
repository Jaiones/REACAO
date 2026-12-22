using Reacao.Codes.Nbr;
using Reacao.Codes.Wind;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Codes.Tests.Wind;

/// <summary>
/// Edifício alto resolvido: SANTOS, R. M. P. Análise estrutural de um edifício de múltiplos pavimentos considerando a
/// ação do vento via método estático, simplificado e discreto conforme NBR 6123. TCC (Engenharia Civil), UTFPR, Campus
/// Campo Mourão, 2019, Tabela 12 (p. 72) e Tabela 14 (p. 74). Edifício de 21 pavimentos de 3,8 m (h = 79,8 m),
/// V0 = 45 m/s, S1 = S3 = 1, Categoria IV, γ = 1,2, Ca = 1,4 a 0°, área de 86,75 m² por andar (43,375 m² no último),
/// f1 = 0,27 Hz. O trabalho usa a edição de 1988, e o ξ = 1,53 dele foi lido na figura de 1988. Em 9.3.2 e na Tabela 32,
/// a fórmula de q(z), p e bm são iguais na de 2023; o teste passa o ξ do livro para comparar só o cálculo. Na Figura 23 b)
/// da 2023, com as mesmas entradas, o ξ fica perto de 3,6.
/// </summary>
public class WindTallBuildingTests
{
    private static readonly DynamicWind Wind = new(Nbr6123.Edition2023);
    private const double H = 79.8, Xi = 1.53;
    private static readonly double[] Z = Enumerable.Range(1, 21).Select(i => 3.8 * i).ToArray();

    [Fact]
    public void Modelo_continuo_simplificado_bate_com_a_tabela_12()
    {
        // q(z) em N/m², 0°, pavimentos 1 a 21.
        double[] book = { 217.53, 323.78, 415.97, 501.78, 584.00, 663.95, 742.40, 819.82, 896.52, 972.70, 1048.53, 1124.11,
            1199.53, 1274.86, 1350.15, 1425.44, 1500.76, 1576.13, 1651.59, 1727.15, 1802.81 };
        var q0 = Wind.ReferencePressure(Wind.DesignSpeed(45, 1, 1));
        for (var i = 0; i < Z.Length; i++)
            Assert.Equal(book[i], 1000 * Wind.ContinuousPressure(Z[i], H, q0, TerrainCategory.IV, 1.2, Xi), 0.0005 * book[i]);
    }

    [Fact]
    public void Modelo_discreto_bate_com_a_tabela_14()
    {
        // Forma modal (x_i, duas casas no livro), massas de 515 933 kg por andar e 446 583 kg na cobertura (Tabela 8).
        double[] x = { 0.03, 0.08, 0.14, 0.21, 0.27, 0.33, 0.39, 0.46, 0.52, 0.57, 0.63, 0.69, 0.73, 0.78, 0.83, 0.87, 0.90,
            0.93, 0.96, 0.98, 1.00 };
        double[] mean = { 23.18, 31.89, 38.43, 43.87, 48.61, 52.86, 56.75, 60.34, 63.70, 66.86, 69.86, 72.71, 75.44, 78.06,
            80.58, 83.00, 85.35, 87.62, 89.83, 91.98, 47.03 };
        double[] fluct = { 3.08, 8.68, 14.84, 21.28, 28.00, 34.44, 40.88, 47.32, 53.48, 59.64, 65.52, 71.12, 76.16, 81.20,
            85.68, 89.88, 93.52, 96.88, 99.68, 101.92, 89.92 };
        var nodes = Z.Select((z, i) => new DynamicWindNode(z, i == 20 ? 43.375 : 86.75, i == 20 ? 446583 : 515933, 1.4, x[i])).ToList();
        var r = Wind.Discrete(nodes, Wind.ReferencePressure(Wind.DesignSpeed(45, 1, 1)), TerrainCategory.IV, Xi);
        for (var i = 0; i < Z.Length; i++)
        {
            Assert.Equal(mean[i], r.Mean[i], 0.0005 * mean[i]);
            // A parcela flutuante é proporcional a x_i, que o livro dá com duas casas: folga de 0,005/x_i, mais 1%.
            Assert.Equal(fluct[i], r.Fluctuating[i], (0.005 / x[i] + 0.01) * fluct[i]);
        }
        Assert.Equal(2611.1, r.Total.Sum(), 0.005 * 2611.1);
    }
}
