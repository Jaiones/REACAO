namespace Reacao.Codes.Concrete.Slabs;

/// <summary>Punção em pilar interno. Tensões em kN/m², áreas em m² (Asw por contorno).</summary>
/// <param name="TauSdC">τSd no contorno C (face do pilar, perímetro u0).</param>
/// <param name="TauRd2">Resistência à compressão diagonal no contorno C (19.5.3.1).</param>
/// <param name="TauSdC1">τSd no contorno C', a 2d da face.</param>
/// <param name="TauRd1">Resistência em C' sem armadura de punção (19.5.3.2).</param>
/// <param name="AswRequired">Armadura de punção por contorno (área de um contorno completo paralelo a C') para τRd3 = τSd; 0 se τSd ≤ τRd1.</param>
public sealed record PunchingResult(double TauSdC, double TauRd2, double TauSdC1, double TauRd1, double AswRequired)
{
    /// <summary>τSd ≤ τRd2 em C: a laje não esmaga junto ao pilar (vale com ou sem armadura de punção).</summary>
    public bool CrushingOk => TauSdC <= TauRd2;

    /// <summary>τSd &gt; τRd1 em C': precisa de armadura de punção, estendida até um contorno C'' que dispense.</summary>
    public bool NeedsReinforcement => AswRequired > 0;
}

/// <summary>
/// Punção de lajes pela ABNT NBR 6118:2023 (19.5) em pilar interno retangular ou circular: tensões solicitantes nos
/// contornos C e C' com e sem momento transferido (19.5.2.1 e 19.5.2.2, K da Tabela 19.2 interpolado), resistências
/// τRd2, τRd1 e τRd3 (19.5.3.1 a 19.5.3.3, com ke ≤ 2 da edição 2023), fywd dos conectores e estribos (19.5.3.3 com
/// 19.4.2) e a armadura contra colapso progressivo (19.5.4). Unidades kN e m.
/// Pilares de borda e de canto em <see cref="Edge"/> e <see cref="Corner"/>.
/// Capitel em <see cref="InteriorWithCapital"/>.
/// Aberturas próximas em <see cref="InteriorWithOpenings"/>.
/// </summary>
public static partial class Punching
{
    private static readonly (double Ratio, double K)[] Table192 = [(0.5, 0.45), (1.0, 0.60), (2.0, 0.70), (3.0, 0.80)];

    /// <summary>K da Tabela 19.2 pela razão C1/C2, interpolado e limitado às pontas da tabela. Pilar circular: 0,6.</summary>
    public static double K(double c1OverC2)
    {
        if (c1OverC2 <= Table192[0].Ratio) return Table192[0].K;
        for (var i = 1; i < Table192.Length; i++)
            if (c1OverC2 <= Table192[i].Ratio)
            {
                var (r0, k0) = Table192[i - 1];
                var (r1, k1) = Table192[i];
                return k0 + (k1 - k0) * (c1OverC2 - r0) / (r1 - r0);
            }
        return Table192[^1].K;
    }

    /// <summary>Perímetro de um contorno a <paramref name="distance"/> da face de pilar retangular: 2·(c1 + c2) + 2π·distância.</summary>
    public static double Perimeter(double c1, double c2, double distance) => 2 * (c1 + c2) + 2 * Math.PI * distance;

    /// <summary>Wp do contorno C' de pilar retangular: C1²/2 + C1·C2 + 4·C2·d + 16·d² + 2π·d·C1 (19.5.2.2). d = 0 dá o do contorno C.</summary>
    public static double Wp(double c1, double c2, double d) => c1 * c1 / 2 + c1 * c2 + 4 * c2 * d + 16 * d * d + 2 * Math.PI * d * c1;

    /// <summary>Coeficiente de escala ke = 1 + √(20/d), d em cm, limitado a 2 (19.5.3.2). Aqui d em m.</summary>
    public static double Ke(double d) => Math.Min(1 + Math.Sqrt(0.20 / d), 2);

    /// <summary>
    /// σcp = (σcp,x + σcp,y)/2 ≤ 3,5 MPa, desprezado se uma das direções não passar de 1 MPa (19.5.3.2). Compressão
    /// positiva, kN/m².
    /// </summary>
    public static double SigmaCp(double sigmaX, double sigmaY) =>
        sigmaX <= 1000 || sigmaY <= 1000 ? 0 : Math.Min((sigmaX + sigmaY) / 2, 3500);

    /// <summary>τRd2 = 0,27·αv·fcd, αv = 1 − fck/250; +20 % em pilar interno com vãos que não diferem mais de 50 % e sem aberturas (19.5.3.1).</summary>
    public static double TauRd2(ConcreteDesignParameters concrete, bool multiaxial = false) =>
        (multiaxial ? 1.2 : 1.0) * 0.27 * (1 - concrete.FckMPa / 250) * concrete.Fcd;

    /// <summary>τRd1 = 0,13·ke·(100·ρ·fck)^(1/3) + 0,10·σcp, ρ = √(ρx·ρy) ≤ 0,02, fck em MPa (19.5.3.2).</summary>
    public static double TauRd1(double d, double rhoX, double rhoY, ConcreteDesignParameters concrete, double sigmaCp = 0) =>
        1000 * 0.13 * Ke(d) * Concrete(rhoX, rhoY, concrete) + 0.10 * sigmaCp;

    /// <summary>
    /// τRd3 = 0,10·ke·(100·ρ·fck)^(1/3) + 0,10·σcp + 1,5·(d/sr)·Asw·fywd·sen α/(u·d) (19.5.3.3); sr ≤ 0,75·d.
    /// </summary>
    public static double TauRd3(double d, double rhoX, double rhoY, ConcreteDesignParameters concrete, double asw, double sr,
        double u, double fywd, double alphaDeg = 90, double sigmaCp = 0)
    {
        if (sr > 0.75 * d + 1e-12) throw new ArgumentOutOfRangeException(nameof(sr), sr, "sr ≤ 0,75·d (19.5.3.3).");
        return 1000 * 0.10 * Ke(d) * Concrete(rhoX, rhoY, concrete) + 0.10 * sigmaCp
            + 1.5 * d / sr * asw * fywd * Math.Sin(alphaDeg * Math.PI / 180) / (u * d);
    }

    /// <summary>
    /// fywd da armadura de punção: 300 MPa para conectores e 250 MPa para estribos até 15 cm de espessura, crescendo
    /// linear até fywd (435 MPa no CA-50) a 35 cm (19.5.3.3 e 19.4.2). kN/m².
    /// </summary>
    public static double Fywd(double slabThickness, bool studs = true, double fywdSteel = 500_000 / 1.15)
    {
        var low = studs ? 300_000 : 250_000;
        var t = Math.Clamp((slabThickness - 0.15) / 0.20, 0, 1);
        return Math.Min(low + (fywdSteel - low) * t, fywdSteel);
    }

    /// <summary>Armadura inferior que cruza as faces do pilar contra colapso progressivo: As,ccp ≥ 1,5·FSd/fyd, FSd com γf = 1,2 (19.5.4).</summary>
    public static double ProgressiveCollapseSteel(double fsd, double fyk = 500_000) => 1.5 * Math.Abs(fsd) / (fyk / 1.15);

    /// <summary>
    /// Pilar interno retangular c1 × c2 (c1 paralelo a Msd1): τSd = FSd/(u·d) + K1·MSd1/(Wp1·d) + K2·MSd2/(Wp2·d), no
    /// contorno C com u0 e no C' a 2d (19.5.2.2), e armadura de punção por contorno se τSd &gt; τRd1, com sr = 0,75·d.
    /// </summary>
    /// <param name="dx">Altura útil numa direção; d = (dx + dy)/2.</param>
    /// <param name="fsd">Força de punção, já descontada a carga na face oposta dentro do contorno.</param>
    /// <param name="msd1">Momento transferido no plano de c1.</param>
    /// <param name="msd2">Momento transferido no plano de c2 (a segunda parcela soma, como em pilares com flexão nas duas direções).</param>
    public static PunchingResult Interior(double c1, double c2, double dx, double dy, double rhoX, double rhoY, double fsd,
        ConcreteDesignParameters concrete, double msd1 = 0, double msd2 = 0, double slabThickness = 0, bool studs = true,
        bool multiaxial = false, double sigmaCp = 0)
    {
        if (!(c1 > 0 && c2 > 0 && dx > 0 && dy > 0)) throw new ArgumentException("Exige c1, c2, dx e dy maiores que zero.");
        var d = (dx + dy) / 2;
        fsd = Math.Abs(fsd);
        var (k1, k2) = (K(c1 / c2), K(c2 / c1));
        double Tau(double u, double dist) => fsd / (u * d)
            + k1 * Math.Abs(msd1) / (Wp(c1, c2, dist) * d) + k2 * Math.Abs(msd2) / (Wp(c2, c1, dist) * d);

        var u1 = Perimeter(c1, c2, 2 * d);
        var tauC = Tau(Perimeter(c1, c2, 0), 0);
        var tauC1 = Tau(u1, d);
        var tauRd1 = TauRd1(d, rhoX, rhoY, concrete, sigmaCp);
        return new PunchingResult(tauC, TauRd2(concrete, multiaxial), tauC1, tauRd1,
            RequiredAsw(tauC1, tauRd1, u1, d, rhoX, rhoY, concrete, slabThickness, studs, sigmaCp));
    }

    // Asw por contorno para τRd3 = τSd com sr = 0,75·d e armadura vertical; sem espessura informada, usa d (a favor da segurança).
    private static double RequiredAsw(double tauSd, double tauRd1, double u, double d, double rhoX, double rhoY,
        ConcreteDesignParameters concrete, double slabThickness, bool studs, double sigmaCp)
    {
        if (tauSd <= tauRd1) return 0;
        var sr = 0.75 * d;
        var concretePart = 1000 * 0.10 * Ke(d) * Concrete(rhoX, rhoY, concrete) + 0.10 * sigmaCp;
        var fywd = Fywd(slabThickness > 0 ? slabThickness : d, studs);
        return (tauSd - concretePart) * u * d * sr / (1.5 * d * fywd);
    }

    // (100·ρ·fck)^(1/3) em MPa, ρ = √(ρx·ρy) ≤ 0,02.
    private static double Concrete(double rhoX, double rhoY, ConcreteDesignParameters concrete) =>
        Math.Cbrt(100 * Math.Min(Math.Sqrt(rhoX * rhoY), 0.02) * concrete.FckMPa);
}
