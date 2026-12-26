using Reacao.Codes.Concrete.Beams;
using Reacao.Codes.Concrete.Slabs;

namespace Reacao.Codes.Concrete.Walls;

/// <summary>Muro de arrimo em balanço (perfil em L invertido ou T), por metro de muro, kN e m.</summary>
/// <param name="Height">Altura do fuste acima da base (= altura de terra contida acima da base), m.</param>
/// <param name="Stem">Espessura do fuste, m (constante).</param>
/// <param name="Toe">Ponta: base à frente do fuste, m.</param>
/// <param name="Heel">Talão: base atrás do fuste, sob a terra, m.</param>
/// <param name="BaseThickness">Espessura da base, m.</param>
public sealed record RetainingWallGeometry(double Height, double Stem, double Toe, double Heel, double BaseThickness)
{
    public double Width => Toe + Stem + Heel;

    public double TotalHeight => Height + BaseThickness;
}

/// <summary>Solo contido e de apoio. Atrito em graus; pesos em kN/m³; sobrecarga em kN/m²; tensão admissível em kPa.</summary>
public sealed record RetainingSoil(double UnitWeight, double FrictionAngle, double BaseFriction, double AllowablePressure, double Surcharge = 0);

/// <summary>Resultado do muro: fatores de segurança, pressões na base e armadura do fuste.</summary>
/// <param name="Ka">Coeficiente de empuxo ativo de Rankine.</param>
/// <param name="Overturning">Fator de segurança ao tombamento em torno da ponta.</param>
/// <param name="Sliding">Fator de segurança ao deslizamento (atrito da base, sem empuxo passivo).</param>
/// <param name="MaxPressure">Maior pressão na base, com ou sem a sobrecarga sobre o talão, kPa (∞ se a resultante sai da base).</param>
/// <param name="StemMd">Momento de cálculo no pé do fuste, kN·m/m.</param>
/// <param name="StemSteel">Armadura vertical do fuste na face da terra, m²/m.</param>
/// <param name="ToeMd">Momento de cálculo da ponta na face do fuste (traciona embaixo), kN·m/m.</param>
/// <param name="ToeSteel">Armadura inferior da ponta, m²/m.</param>
/// <param name="HeelMd">Momento de cálculo do talão na face do fuste (positivo traciona em cima), kN·m/m.</param>
/// <param name="HeelSteel">Armadura do talão na face tracionada, m²/m.</param>
/// <param name="StemVd">Força cortante de cálculo no pé do fuste, kN/m.</param>
/// <param name="StemVRd1">Resistência ao cortante sem estribos do fuste com a armadura de flexão (19.4.1), kN/m.</param>
/// <param name="ToeVd">Cortante de cálculo da ponta na face do fuste, kN/m (0 sem ponta).</param>
/// <param name="ToeVRd1">VRd1 da ponta, kN/m.</param>
/// <param name="HeelVd">Cortante de cálculo do talão na face do fuste, kN/m (0 sem talão).</param>
/// <param name="HeelVRd1">VRd1 do talão, kN/m.</param>
public sealed record RetainingWallResult(double Ka, double Overturning, double Sliding, double MaxPressure, double StemMd, double StemSteel,
    double ToeMd = 0, double ToeSteel = 0, double HeelMd = 0, double HeelSteel = 0,
    double StemVd = 0, double StemVRd1 = 0, double ToeVd = 0, double ToeVRd1 = 0, double HeelVd = 0, double HeelVRd1 = 0)
{
    /// <summary>Tombamento ≥ 2,0 e deslizamento ≥ 1,5 (prática da NBR 11682); a pressão fica com quem chama.</summary>
    public bool StabilityOk => Overturning >= 2.0 && Sliding >= 1.5;

    /// <summary>Fuste, ponta e talão dispensam estribos: VSd ≤ VRd1 em cada um (19.4.1); senão a espessura deve crescer.</summary>
    public bool ShearOk => StemVd <= StemVRd1 && ToeVd <= ToeVRd1 + 1e-12 && HeelVd <= HeelVRd1 + 1e-12;
}

/// <summary>
/// Muro de arrimo de concreto em balanço com empuxo ativo de Rankine (Ka = tg²(45° − φ/2), terrapleno horizontal,
/// parede lisa) e sobrecarga uniforme: empuxos ½·Ka·γ·H² a H/3 e Ka·q·H a H/2 na altura total. Estabilidade com os pesos
/// do fuste, da base e da terra sobre o talão (a sobrecarga sobre o talão não ajuda, a favor da segurança): tombamento
/// pelos momentos em torno da ponta, deslizamento pelo atrito μ·ΣV/ΣH e pressão na base com a resultante (trapézio
/// ou triângulo, como na sapata). Fuste como balanço engastado na base, γf = 1,4, flexão pelo 17.2.2.
/// Fatores mínimos de prática (ABNT NBR 11682, muros): 2,0 ao tombamento e 1,5 ao deslizamento; ficam no critério.
/// Ponta e talão como balanços engastados nas faces do fuste, com a pressão linear da base (a mesma da estabilidade) e
/// os pesos: a ponta sob a pressão menos o peso dela; o talão sob terra, sobrecarga e peso dele menos a pressão.
/// Momentos de serviço × γf, flexão pelo 17.2.2 com d = espessura − cobrimento − 5 mm. Cortante na face do fuste
/// (a favor da segurança, sem reduzir a d da face) contra o VRd1 de lajes sem estribos (19.4.1) com a armadura de flexão.
/// A pressão da base, a ponta e o talão saem do pior de dois casos, sem e com a sobrecarga sobre o talão: no muro de talão
/// comprido e ponta curta ela aumenta a pressão. shortcut: a terra à frente (empuxo passivo) não entra.
/// </summary>
public static class RetainingWall
{
    public const double ConcreteUnitWeight = 25;

    public static RetainingWallResult Check(RetainingWallGeometry g, RetainingSoil soil, ConcreteDesignParameters concrete,
        double cover = 0.04, double gammaF = 1.4)
    {
        if (!(g.Height > 0 && g.Stem > cover && g.Toe >= 0 && g.Heel >= 0 && g.BaseThickness > 0 && soil.UnitWeight > 0
              && soil.FrictionAngle is > 0 and < 90 && soil.BaseFriction > 0 && soil.AllowablePressure > 0 && soil.Surcharge >= 0))
            throw new ArgumentException("Exige medidas e propriedades do solo maiores que zero (φ entre 0 e 90°).");
        var ka = Math.Pow(Math.Tan((45 - soil.FrictionAngle / 2) * Math.PI / 180), 2);
        var (ht, gs, q) = (g.TotalHeight, soil.UnitWeight, soil.Surcharge);
        var (pa, pq) = (ka * gs * ht * ht / 2, ka * q * ht);
        var mo = pa * ht / 3 + pq * ht / 2;

        var stem = ConcreteUnitWeight * g.Stem * g.Height;
        var slab = ConcreteUnitWeight * g.Width * g.BaseThickness;
        var earth = gs * g.Height * g.Heel;
        var weight = stem + slab + earth;
        var mr = stem * (g.Toe + g.Stem / 2) + slab * g.Width / 2 + earth * (g.Toe + g.Stem + g.Heel / 2);

        var md = gammaF * (ka * gs * Math.Pow(g.Height, 3) / 6 + ka * q * g.Height * g.Height / 2);
        var d = g.Stem - cover - 0.005;
        var steel = RectangularBeamFlexure.DesignSingly(1, g.Stem, d, md, concrete).As;
        double Integral(double a, double bEnd, Func<double, double> f)
        {
            // Simpson: exato no trecho trapezoidal (integrando de grau 2); no triângulo com descolamento, erro desprezível.
            const int n = 400;
            var dx = (bEnd - a) / n;
            return dx <= 0 ? 0 : Enumerable.Range(0, n + 1).Sum(i => (i == 0 || i == n ? 1 : i % 2 == 1 ? 4 : 2) * f(a + i * dx)) * dx / 3;
        }

        var hb = g.BaseThickness;
        var back = g.Toe + g.Stem;

        // Base com a carga vertical v e o momento estabilizante dados: pressão linear a partir da ponta (x = 0), com
        // descolamento quando a resultante sai do núcleo, e os momentos e cortantes da ponta e do talão, de cálculo.
        (double Pressure, double Toe, double Heel, double ToeV, double HeelV) Base(double v, double resisting)
        {
            var e = g.Width / 2 - (resisting - mo) / v;
            var max = Math.Abs(e) <= g.Width / 6
                ? v / g.Width * (1 + 6 * Math.Abs(e) / g.Width)
                : Math.Abs(e) < g.Width / 2 ? 2 * v / (3 * (g.Width / 2 - Math.Abs(e))) : double.PositiveInfinity;
            var xr = g.Width / 2 - e;
            double Sigma(double x)
            {
                if (Math.Abs(e) <= g.Width / 6)
                    return v / g.Width + 12 * v * e * (g.Width / 2 - x) / Math.Pow(g.Width, 3);
                if (double.IsPositiveInfinity(max))
                    return 0;
                var (from, length) = e > 0 ? (x, 3 * xr) : (g.Width - x, 3 * (g.Width - xr));
                return Math.Max(0, max * (1 - from / length));
            }

            return (max,
                gammaF * Integral(0, g.Toe, x => (Sigma(x) - ConcreteUnitWeight * hb) * (g.Toe - x)),
                gammaF * Integral(back, g.Width, x => (gs * g.Height + q + ConcreteUnitWeight * hb - Sigma(x)) * (x - back)),
                gammaF * Math.Abs(Integral(0, g.Toe, x => Sigma(x) - ConcreteUnitWeight * hb)),
                gammaF * Math.Abs(Integral(back, g.Width, x => gs * g.Height + q + ConcreteUnitWeight * hb - Sigma(x))));
        }

        var bare = Base(weight, mr);
        var loaded = q > 0 ? Base(weight + q * g.Heel, mr + q * g.Heel * (back + g.Heel / 2)) : bare;
        static double Larger(double a, double b) => Math.Abs(b) > Math.Abs(a) ? b : a;
        var (pressure, toe, heel) = (Math.Max(bare.Pressure, loaded.Pressure), Larger(bare.Toe, loaded.Toe), Larger(bare.Heel, loaded.Heel));
        var (toeVd, heelVd) = (Math.Max(bare.ToeV, loaded.ToeV), Math.Max(bare.HeelV, loaded.HeelV));
        var db = hb - cover - 0.005;
        double Slab(double moment) => moment == 0 ? 0 : RectangularBeamFlexure.DesignSingly(1, hb, db, moment, concrete).As;
        var stemVd = gammaF * (ka * gs * g.Height * g.Height / 2 + ka * q * g.Height);
        var (toeAs, heelAs) = (Slab(toe), Slab(heel));
        return new RetainingWallResult(ka, mr / mo, soil.BaseFriction * weight / (pa + pq), pressure, md, steel, toe, toeAs, heel, heelAs,
            stemVd, SlabShear.VRd1(1, d, steel, concrete), toeVd, g.Toe > 0 ? SlabShear.VRd1(1, db, toeAs, concrete) : 0,
            heelVd, g.Heel > 0 ? SlabShear.VRd1(1, db, heelAs, concrete) : 0);
    }
}
