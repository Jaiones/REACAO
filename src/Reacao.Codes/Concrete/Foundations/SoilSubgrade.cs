using Reacao.Core.Model;

namespace Reacao.Codes.Concrete.Foundations;

/// <summary>
/// Estimativas do solo sob o radier, para começar o projeto quando não há ensaio de placa: coeficiente de reação vertical pela tensão
/// admissível e tensão admissível pelo SPT. O coeficiente não é propriedade só do solo (muda com o tamanho da base e com as camadas
/// fundas): os valores são editáveis e pedem confirmação de quem responde pela fundação.
/// </summary>
public static class SoilSubgrade
{
    public const string ModulusSource = "tabela de kv pela tensão admissível (M. C. Alexandre Junior, AltoQi, 2017, em L. C. C. Pires, UFMG, 2023, anexo V)";

    public const string SptSource = "σadm = N/50 MPa, com 5 ≤ N ≤ 20 (L. C. C. Pires, UFMG, 2023, eq. 5; J. C. A. Cintra, N. Aoki e J. H. Albiero, Fundações Diretas, 2011)";

    private const double Kgf = 98.0665; // 1 kgf/cm² em kN/m²; 1 kgf/cm³ são 100 vezes isso em kN/m³

    // Pontos de quebra da tabela (kgf/cm² e kgf/cm³): entre eles ela é linear.
    private static readonly (double Pressure, double Modulus)[] Table = [(0.25, 0.65), (0.5, 1.3), (1, 2.2), (2, 4), (4, 8)];

    /// <summary>Coeficiente de reação vertical (kN/m³) para a tensão admissível (kN/m²); nulo fora da tabela (25 a 390 kN/m²).</summary>
    public static double? Modulus(double allowable)
    {
        var p = allowable / Kgf;
        for (var i = 1; i < Table.Length; i++)
            if (p >= Table[i - 1].Pressure - 1e-9 && p <= Table[i].Pressure + 1e-9)
            {
                var ((p0, k0), (p1, k1)) = (Table[i - 1], Table[i]);
                return (k0 + (k1 - k0) * (p - p0) / (p1 - p0)) * 100 * Kgf;
            }

        return null;
    }

    /// <summary>
    /// N médio e tensão admissível (kN/m²) sob uma base de menor lado <paramref name="width"/> (m) na superfície do terreno da sondagem. Vale a
    /// menor das médias a partir de cima, de três leituras até a profundidade de duas vezes o lado: assim a camada fraca de cima não some na
    /// média com as de baixo. N acima de 20 conta 20; nulo com menos de três leituras ou N médio abaixo de 5, que pedem estudo próprio.
    /// </summary>
    public static (double N, double Allowable)? FromSpt(IReadOnlyList<SptReading> spt, double width)
    {
        ArgumentNullException.ThrowIfNull(spt);
        var deep = Math.Min(spt.Count, Math.Max(3, (int)Math.Ceiling(2 * width - 1e-9)));
        if (spt.Count < 3)
            return null;
        var n = Enumerable.Range(3, deep - 2).Min(k => spt.Take(k).Average(r => (double)r.N));
        return n < 5 ? null : (n, 20 * Math.Min(n, 20));
    }
}
