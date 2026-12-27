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
    /// <summary>Fator de segurança mínimo pedido ao tombamento.</summary>
    public double MinOverturning { get; init; } = 2.0;

    /// <summary>Fator de segurança mínimo pedido ao deslizamento.</summary>
    public double MinSliding { get; init; } = 1.5;

    /// <summary>Tombamento e deslizamento com os fatores mínimos pedidos; a pressão fica com quem chama.</summary>
    public bool StabilityOk => Overturning >= MinOverturning && Sliding >= MinSliding;

    /// <summary>Fuste, ponta e talão dispensam estribos: VSd ≤ VRd1 em cada um (19.4.1); senão a espessura deve crescer.</summary>
    public bool ShearOk => StemVd <= StemVRd1 && ToeVd <= ToeVRd1 + 1e-12 && HeelVd <= HeelVRd1 + 1e-12;
}

/// <summary>
/// Muro de arrimo de concreto em balanço com empuxo ativo de Rankine (Ka = tg²(45° − φ/2), terrapleno horizontal,
/// parede lisa) e sobrecarga uniforme: empuxos ½·Ka·γ·H² a H/3 e Ka·q·H a H/2 na altura total. Estabilidade com os pesos
/// do fuste, da base e da terra sobre o talão (a sobrecarga sobre o talão não ajuda, a favor da segurança): tombamento
/// pelos momentos em torno da ponta, deslizamento pelo atrito μ·ΣV/ΣH e pressão na base com a resultante (trapézio
/// ou triângulo, como na sapata). Fuste como balanço engastado na base, γf = 1,4, flexão pelo 17.2.2.
/// Fatores mínimos de prática (ABNT NBR 11682, muros): 2,0 ao tombamento e 1,5 ao deslizamento; quem chama pode pedir outros, de 1 em diante.
/// Ponta e talão como balanços engastados nas faces do fuste, com a pressão linear da base e os
/// pesos: a ponta sob a pressão menos o peso dela; o talão sob terra, sobrecarga e peso dele menos a pressão.
/// No ELU os pesos entram majorados ou como ação favorável (γg = 1,0, ABNT NBR 8681) e a sobrecarga sobre o talão, com e
/// sem: vale o maior esforço, com a base descolada quando for o caso. A pressão na base também é a maior com e sem a
/// sobrecarga sobre o talão. Flexão pelo 17.2.2 com d = espessura − cobrimento − 5 mm. Cortante na face do fuste
/// (a favor da segurança, sem reduzir a d da face) contra o VRd1 de lajes sem estribos (19.4.1) com a armadura de flexão.
/// shortcut: a terra à frente (empuxo passivo) não entra.
/// </summary>
public static class RetainingWall
{
    public const double ConcreteUnitWeight = 25;

    public static RetainingWallResult Check(RetainingWallGeometry g, RetainingSoil soil, ConcreteDesignParameters concrete,
        double cover = 0.04, double gammaF = 1.4, double minOverturning = 2.0, double minSliding = 1.5)
    {
        if (!(minOverturning >= 1 && minSliding >= 1))
            throw new ArgumentException("Os fatores de segurança mínimos do muro devem ser pelo menos 1.");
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
        var v = stem + slab + earth;
        var mr = stem * (g.Toe + g.Stem / 2) + slab * g.Width / 2 + earth * (g.Toe + g.Stem + g.Heel / 2);

        // Base sob as ações com os coeficientes dados (peso, empuxo, sobrecarga sobre o talão): σ(x), x da ponta, e a maior.
        (Func<double, double> Sigma, double Max) Base(double weight, double thrust, double onHeel)
        {
            var (n, b) = (weight * v + onHeel * q * g.Heel, g.Width);
            var xr = (weight * mr + onHeel * q * g.Heel * (b - g.Heel / 2) - thrust * mo) / n;
            var e = b / 2 - xr;
            if (Math.Abs(e) <= b / 6)
                return (x => n / b + 12 * n * e * (b / 2 - x) / Math.Pow(b, 3), n / b * (1 + 6 * Math.Abs(e) / b));
            if (Math.Abs(e) >= b / 2)
                return (_ => 0, double.PositiveInfinity);
            var max = 2 * n / (3 * (b / 2 - Math.Abs(e)));
            return (x => Math.Max(0, max * (1 - (e > 0 ? x / (3 * xr) : (b - x) / (3 * (b - xr))))), max);
        }

        var pressure = Math.Max(Base(1, 1, 0).Max, Base(1, 1, 1).Max);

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
        // ELU: pesos majorados ou favoráveis (1,0), com e sem a sobrecarga sobre o talão; vale o maior de cada esforço.
        double toe = 0, toeVd = 0, heel = 0, heelVd = 0;
        double Larger(double one, double other) => Math.Abs(other) > Math.Abs(one) ? other : one;
        foreach (var weight in new[] { gammaF, 1.0 })
        foreach (var onHeel in new[] { 0, gammaF })
        {
            var (sigma, _) = Base(weight, gammaF, onHeel); // sem equilíbrio (o tombamento já reprova), o talão fica pendurado
            double Up(double x) => sigma(x) - weight * ConcreteUnitWeight * hb;
            double Down(double x) => weight * (gs * g.Height + ConcreteUnitWeight * hb) + onHeel * q - sigma(x);
            toe = Larger(toe, Integral(0, g.Toe, x => Up(x) * (g.Toe - x)));
            toeVd = Math.Max(toeVd, Math.Abs(Integral(0, g.Toe, Up)));
            heel = Larger(heel, Integral(back, g.Width, x => Down(x) * (x - back)));
            heelVd = Math.Max(heelVd, Math.Abs(Integral(back, g.Width, Down)));
        }

        var db = hb - cover - 0.005;
        double Slab(double moment) => moment == 0 ? 0 : RectangularBeamFlexure.DesignSingly(1, hb, db, moment, concrete).As;
        var stemVd = gammaF * (ka * gs * g.Height * g.Height / 2 + ka * q * g.Height);
        var (toeAs, heelAs) = (Slab(toe), Slab(heel));
        return new RetainingWallResult(ka, mr / mo, soil.BaseFriction * v / (pa + pq), pressure, md, steel, toe, toeAs, heel, heelAs,
            stemVd, SlabShear.VRd1(1, d, steel, concrete), toeVd, g.Toe > 0 ? SlabShear.VRd1(1, db, toeAs, concrete) : 0,
            heelVd, g.Heel > 0 ? SlabShear.VRd1(1, db, heelAs, concrete) : 0) { MinOverturning = minOverturning, MinSliding = minSliding };
    }
}
