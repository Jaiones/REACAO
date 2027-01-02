using Reacao.Codes.Concrete.Columns;
using Reacao.Core.Model;

namespace Reacao.Codes.Concrete.Foundations;

/// <summary>
/// Estaca vertical com força horizontal no topo, o bloco impedindo o giro dele, em solo de reação crescente com a profundidade (k = nh·z):
/// H. Matlock e L. C. Reese (1960), com T = (EI/nh)^(1/5), Mtopo = 0,93·H·T e y = 0,93·H·T³/EI na estaca longa (L ≥ 4T).
/// </summary>
public static class PileLateral
{
    /// <summary>
    /// nh (kN/m³) pela menor leitura do trecho: areia submersa de K. Terzaghi (1955), 1,5 (fofa, N até 4), 4,5 e 11 (compacta, N a partir de 19)
    /// MN/m³, em A. G. D. de Araújo (UFRN, 2013), tabela 2.2; nas demais, os limites do silte orgânico de Davisson (1970), 0,1 (N até 2) e 0,8 MN/m³, em
    /// J. C. A. Cintra (USP, 1981), tabela 4.
    /// shortcut: nas argilas médias a duras a reação é constante com a profundidade e maior; 0,8 dá momento a mais. Separar se ele governar.
    /// </summary>
    public static double SubgradeRate(SptReading reading) => reading switch
    {
        null => throw new ArgumentNullException(nameof(reading)),
        { Soil: <= SoilType.ClayeySiltySand, N: <= 4 } => 1_500,
        { Soil: <= SoilType.ClayeySiltySand, N: < 19 } => 4_500,
        { Soil: <= SoilType.ClayeySiltySand } => 11_000,
        { N: <= 2 } => 100,
        _ => 800,
    };

    /// <summary>T (m), momento no topo (kN·m) e deslocamento do topo (m; nulo na estaca curta) com a força <paramref name="h"/> (kN).</summary>
    public static (double T, double Moment, double? Displacement) Fixed(double h, double length, double stiffness, double rate)
    {
        var t = Math.Pow(stiffness / rate, 0.2);
        // Curta: o momento não passa do da estaca rígida, com a resultante do solo a 2L/3 do topo.
        return length >= 4 * t ? (t, 0.93 * h * t, 0.93 * h * t * t * t / stiffness) : (t, h * Math.Max(0.93 * t, 2 * length / 3), null);
    }

    /// <summary>
    /// Estaca da fila da frente do grupo, a mais solicitada: a parte dela na força e o fator do nh. As de trás perdem apoio do solo:
    /// fatores 0,8, 0,4 e 0,3 (1ª, 2ª e demais filas) com 3 diâmetros entre estacas e 1,0, 0,85 e 0,7 com 5 (AASHTO LRFD, 2020, Tabela 10.7.2.4-1, em Y. Wang e
    /// outros, Purdue, FHWA/IN/JTRP-2022/24, tabela 1.2), na reta entre os dois e além dela até 1. Abaixo de 3 diâmetros a tabela
    /// não vai: os valores de 3 caem com s^0,34 na frente e s^0,38 atrás, as potências das curvas de estacas lado a lado e da de trás (G. Kouretzis,
    /// "Fundamentals of Foundation Engineering and their Applications", 2ª ed., Universidade de Newcastle, 6.28, eq. 6.157 e 6.162). Com o topo todo andando junto, H é proporcional a nh^0,6.
    /// shortcut: filas pela posição na direção da força, mesmo desencontradas, e a menor distância entre estacas em todas (a favor da segurança).
    /// </summary>
    public static (double Share, double Multiplier) Front(IReadOnlyList<(double X, double Y)> piles, double diameter, double ha, double hb)
    {
        ArgumentNullException.ThrowIfNull(piles);
        var h = Math.Sqrt(ha * ha + hb * hb);
        if (piles.Count < 2 || !(h > 0))
            return (1.0 / piles.Count, 1);
        var nearest = piles.SelectMany((p, i) => piles.Skip(i + 1).Select(q => Math.Sqrt((p.X - q.X) * (p.X - q.X) + (p.Y - q.Y) * (p.Y - q.Y)))).Min();
        var s = Math.Max(nearest / diameter, 3) - 3;
        var close = Math.Clamp(nearest / diameter, 1, 3) / 3;
        double[] rows = [Math.Min(0.8 + 0.1 * s, 1) * Math.Pow(close, 0.34), Math.Min(0.4 + 0.225 * s, 1) * Math.Pow(close, 0.38), Math.Min(0.3 + 0.2 * s, 1) * Math.Pow(close, 0.38)];
        var (row, last, sum) = (0, double.NaN, 0.0);
        foreach (var at in piles.Select(p => (p.X * ha + p.Y * hb) / h).OrderDescending())
        {
            if (last - at > diameter / 2)
                row++;
            if (!(last - at <= diameter / 2))
                last = at;
            sum += Math.Pow(rows[Math.Min(row, 2)], 0.6);
        }

        return (Math.Pow(rows[0], 0.6) / sum, rows[0]);
    }

    /// <summary>
    /// Menor armadura longitudinal (m², em oito barras a <paramref name="edge"/> da face) que resiste aos pares (Nd, Md), entre a mínima e a máxima;
    /// infinito se nem a máxima resiste.
    /// </summary>
    public static double Steel(double diameter, double edge, ConcreteDesignParameters concrete, IReadOnlyList<(double N, double M)> forces, double min, double max)
    {
        bool Resists(double area)
        {
            var section = RectangularColumnSection.Circular(diameter, [.. Enumerable.Range(0, 8).Select(i => (i + 0.5) * Math.PI / 4)
                .Select(a => new ReinforcingBar((diameter / 2 - edge) * Math.Cos(a), (diameter / 2 - edge) * Math.Sin(a), area / 8))], concrete);
            return forces.All(f => section.Utilization(f.N, f.M, 0) <= 1);
        }

        if (Resists(min))
            return min;
        if (!Resists(max))
            return double.PositiveInfinity;
        for (var i = 0; i < 20; i++)
        {
            var mid = (min + max) / 2;
            (min, max) = Resists(mid) ? (min, mid) : (mid, max);
        }

        return max;
    }
}
