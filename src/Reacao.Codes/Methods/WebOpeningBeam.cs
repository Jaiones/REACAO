using Reacao.Codes.Nbr;
using Reacao.Codes.Trail;

namespace Reacao.Codes.Methods;

/// <summary>Abertura na alma de viga I: retangular (comprimento × altura) ou circular (diâmetro nas duas), com o reforço (kN e m).</summary>
/// <param name="Length">Comprimento ao longo da viga, a_o.</param>
/// <param name="Height">Altura, h_o.</param>
/// <param name="Eccentricity">Centro da abertura em relação ao centro da viga, e, positivo para cima (o sinal só pesa na viga mista: o perfil é simétrico).</param>
/// <param name="Circular">Abertura circular.</param>
/// <param name="BarWidth">Largura de cada barra chata de reforço, para fora da alma; 0 = sem reforço.</param>
/// <param name="BarThickness">Espessura de cada barra.</param>
/// <param name="BarExtension">Quanto a barra passa de cada borda da abertura.</param>
/// <param name="BothSides">Barras dos dois lados da alma.</param>
public sealed record WebOpeningGeometry(double Length, double Height, double Eccentricity, bool Circular, double BarWidth = 0, double BarThickness = 0, double BarExtension = 0, bool BothSides = true)
{
    /// <summary>Área do reforço acima, e a mesma abaixo, da abertura.</summary>
    public double BarArea => (BothSides ? 2 : 1) * BarWidth * BarThickness;
}

/// <summary>Laje da viga mista sobre a abertura, em momento positivo (kN e m), com as resistências já multiplicadas por γ_a1, que divide o total.</summary>
/// <param name="Width">Largura efetiva, b_ef.</param>
/// <param name="Thickness">Espessura do concreto comprimido, t_c.</param>
/// <param name="FormHeight">Altura da fôrma ou da pré-laje, h_F.</param>
/// <param name="Stress">Tensão do bloco de compressão do concreto.</param>
/// <param name="ShearStress">Tensão da laje na cortante pura do tê de cima (0,0919·√f_ck, com f_ck em kN/cm², na eq. 4-33).</param>
/// <param name="StudForce">Resistência de um conector.</param>
/// <param name="Studs">Conectores entre a borda de maior momento da abertura e o momento nulo.</param>
/// <param name="StudSpacing">Distância entre conectores ao longo da viga.</param>
public sealed record WebOpeningSlab(double Width, double Thickness, double FormHeight, double Stress, double ShearStress, double StudForce, int Studs, double StudSpacing);

/// <summary>Resistências nominais da seção com a abertura (sem γ_a1) e as razões de aspecto dos tês.</summary>
public sealed record WebOpeningCapacity(double Moment, double Shear, double TopTee, double BottomTee, double MaxShear, double TopAspect, double BottomAspect)
{
    /// <summary>Viga mista: força no concreto nas bordas de maior e de menor momento, C_h e C_l, e a distância delas à face de cima do perfil.</summary>
    public (double High, double Low, double HighArm, double LowArm) Concrete { get; init; }
}

/// <summary>
/// Abertura isolada na alma de viga de aço I ou mista, com ou sem reforço, pelo procedimento de Darwin (AISC Design Guide 2) como
/// está adaptado à NBR 8800 por Veríssimo (1996), caps. 4 e 5: momento e cortante resistentes da seção com a abertura,
/// interação cúbica entre eles, limites contra a flambagem da alma e flambagem do tê comprimido. É o procedimento que o
/// Anexo F da NBR 8800:2024 (F.5) indica fora da dispensa de F.3.
/// </summary>
public static class WebOpeningBeam
{
    // Folga para a solda entre a borda da abertura e a barra de reforço (Veríssimo, C.1.6).
    private const double WeldGap = 0.007;

    /// <summary>Por que o procedimento não vale para a abertura (limites de geometria de 5.1 e 5.2); vazio quando vale.</summary>
    /// <param name="momentShearRatio">M_Sd/(V_Sd·d) no centro da abertura, para o reforço de um lado só.</param>
    /// <param name="aspectLimit">Teto de a_o/h_o + 6·h_o/d: 5,6 no aço (e na mista não escorada, que é só aço na concretagem) e 6,0 na mista escorada.</param>
    public static IReadOnlyList<string> OutOfRange(ISection s, SteelGrade steel, WebOpeningGeometry o, double momentShearRatio = 0, double aspectLimit = 5.6)
    {
        ArgumentNullException.ThrowIfNull(s);
        ArgumentNullException.ThrowIfNull(steel);
        ArgumentNullException.ThrowIfNull(o);
        var root = Math.Sqrt(steel.E / steel.Fy);
        var web = (s.D - 2 * s.Tf) / s.Tw;
        var (top, bottom) = Tees(s, o);
        var tee = Math.Min(top, bottom);
        var aspect = o.Length / o.Height;
        var bars = o.BarArea > 0;
        List<string> why = [];
        void Need(bool ok, string text)
        {
            if (!ok)
                why.Add(text);
        }

        Need(web <= 3.02 * root, "alma com h/t_w acima de 3,02·√(E/f_y)");
        Need(s.Bf / (2 * s.Tf) <= 0.38 * root, "mesa com b_f/(2·t_f) acima de 0,38·√(E/f_y)");
        Need(o.Height <= 0.7 * s.D + 1e-9, "abertura mais alta que 0,7·d");
        Need(tee >= 0.15 * s.D - 1e-9 && tee > s.Tf, "tê com menos de 0,15·d de altura");
        if (tee <= s.Tf)
            return why;
        Need(Equivalent(o).A / tee <= 12, "tê com a_o/s acima de 12");
        Need(aspect <= (web <= 2.44 * root ? 3.0 : 2.2), "abertura comprida demais para a alma (a_o/h_o)");
        Need(aspect + 6 * o.Height / s.D <= aspectLimit + 1e-9, $"a_o/h_o + 6·h_o/d acima de {(aspectLimit > 5.6 ? "6,0" : "5,6")}");
        if (bars)
        {
            Need(o.BarWidth / o.BarThickness <= 0.38 * root, "barra de reforço com b_r/t_r acima de 0,38·√(E/f_y)");
            Need(WeldGap + o.BarThickness < tee - s.Tf, "barra de reforço não cabe no tê");
            Need(o.BarExtension >= Math.Max(o.Length / 4, o.BarArea * Math.Sqrt(3) / (2 * s.Tw)) - 1e-9, "barra de reforço passa menos que a_o/4 ou √3·A_r/(2·t_w) da borda");
            if (!o.BothSides)
                Need(o.BarArea <= s.Bf * s.Tf / 3 && aspect <= 2.5 && Math.Max(top, bottom) / s.Tw <= 0.81 * root && momentShearRatio <= 20, "reforço de um lado só fora dos limites (A_r, a_o/h_o, s/t_w ou M/(V·d))");
        }

        return why;
    }

    /// <summary>
    /// Resistências nominais: M_m (eqs. 4-11 a 4-13; mista, plastificação da seção líquida, 4-14 a 4-16), V_m = V_mt + V_mb
    /// (eqs. 4-18 e 4-22; o tê de cima da mista, 4-27 a 4-33) com o teto de 5.1.2.1. Na mista vale o equilíbrio da eq. 4-21, com
    /// C_l·d_l subtraindo: a eq. 4-25 do texto, que o soma, não fecha com ela.
    /// </summary>
    public static WebOpeningCapacity Capacity(ISection s, SteelGrade steel, WebOpeningGeometry o, WebOpeningSlab? slab = null)
    {
        ArgumentNullException.ThrowIfNull(s);
        ArgumentNullException.ThrowIfNull(steel);
        ArgumentNullException.ThrowIfNull(o);
        var (fy, tw, h0, e, ar) = (steel.Fy, s.Tw, o.Height, Math.Abs(o.Eccentricity), o.BarArea);
        var mpl = fy * s.Zx;
        var loss = e <= ar / tw
            ? tw * (h0 * h0 / 4 + h0 * e - e * e) - ar * h0
            : (h0 * tw - 2 * ar) * (h0 / 4 + e - ar / (2 * tw));
        var mm = slab is null ? Math.Min(mpl, mpl - fy * loss)
            : Math.Min(CompositeMoment(s, fy, null, slab), CompositeMoment(s, fy, o, slab));

        var (a, h) = Equivalent(o);
        var shrink = (o.Height - h) / 2;
        var (top, bottom) = slab is null ? Tees(s, o) : Tees(s, o, signed: true);
        (double High, double Low, double HighArm, double LowArm) concrete = default;
        var slabShear = 0.0;
        if (slab is not null)
        {
            var high = Math.Min(Math.Min(slab.Stress * slab.Width * slab.Thickness, slab.Studs * slab.StudForce),
                fy * Math.Min(s.Bf * s.Tf + (top - s.Tf) * tw, s.Tf * (s.Bf - tw) + ar));
            var low = Math.Max(0, high - Math.Floor(a / slab.StudSpacing + 1e-9) * slab.StudForce);
            var half = 2 * slab.Stress * slab.Width;
            concrete = (high, low, slab.Thickness + slab.FormHeight - high / half, slab.FormHeight + low / half);
            slabShear = slab.ShearStress * 3 * (slab.Thickness + slab.FormHeight) * slab.Thickness;
        }

        // extra: o momento que o concreto leva no tê de cima, C_h·d_h − C_l·d_l.
        double Tee(double depth, double extra, double concreteShear, out double aspect)
        {
            // Na circular sem reforço a abertura equivalente é mais baixa que a real, e o tê, mais alto.
            var st = depth + shrink;
            var vpt = 0.6 * fy * tw * (st - s.Tf);
            aspect = a / (ar > 0 ? st - ar / (2 * s.Bf) : st);
            var pr = Math.Min(fy * ar, fy * tw * a / (2 * Math.Sqrt(3)));
            var secondary = (ar > 0 ? 2 * pr * (st - WeldGap - o.BarThickness / 2) : 0) + extra;
            var alpha = (Math.Sqrt(6) + secondary / (vpt * st)) / (aspect + Math.Sqrt(3));
            return alpha <= 1 ? vpt * alpha : Math.Clamp(secondary / a, vpt, vpt + concreteShear);
        }

        var vt = Tee(top, concrete.High * concrete.HighArm - concrete.Low * concrete.LowArm, slabShear, out var nuTop);
        var vb = Tee(bottom, 0, 0, out var nuBottom);
        var web = s.D - 2 * s.Tf;
        var vpl = 0.6 * fy * web * tw;
        var max = web / tw <= 2.44 * Math.Sqrt(steel.E / fy) ? 2.0 / 3 * vpl + slabShear : 0.45 * vpl;
        return new(mm, Math.Min(vt + vb, max), vt, vb, max, nuTop, nuBottom) { Concrete = concrete };
    }

    // Momento plástico positivo da seção mista (sem a alma na abertura, com o reforço): a compressão que a laje não leva fica no
    // topo do perfil. A concordância do laminado não conta, a favor da segurança.
    private static double CompositeMoment(ISection s, double fy, WebOpeningGeometry? o, WebOpeningSlab slab)
    {
        // Retângulos do aço, de cima para baixo: largura, início e fim a partir do topo do perfil.
        List<(double Width, double From, double To)> parts = [(s.Bf, 0, s.Tf), (s.Tw, s.Tf, s.D - s.Tf), (s.Bf, s.D - s.Tf, s.D)];
        if (o is not null)
        {
            var (top, bottom) = Tees(s, o, signed: true);
            parts[1] = (s.Tw, s.Tf, top);
            parts.Insert(2, (s.Tw, s.D - bottom, s.D - s.Tf));
            if (o.BarArea > 0)
            {
                var width = o.BarArea / o.BarThickness;
                parts[1] = (s.Tw, s.Tf, top - WeldGap - o.BarThickness);
                parts.Insert(2, (s.Tw + width, top - WeldGap - o.BarThickness, top - WeldGap));
                parts.Insert(3, (s.Tw, top - WeldGap, top));
                parts.Insert(4, (s.Tw, s.D - bottom, s.D - bottom + WeldGap));
                parts.Insert(5, (s.Tw + width, s.D - bottom + WeldGap, s.D - bottom + WeldGap + o.BarThickness));
                parts[6] = (s.Tw, s.D - bottom + WeldGap + o.BarThickness, s.D - s.Tf);
            }
        }

        var tension = fy * parts.Sum(p => p.Width * (p.To - p.From));
        var c = Math.Min(tension, Math.Min(slab.Studs * slab.StudForce, slab.Stress * slab.Width * slab.Thickness));
        var moment = c * (slab.FormHeight + slab.Thickness - c / (2 * slab.Stress * slab.Width));
        var compressed = (tension - c) / 2 / fy;
        foreach (var (width, from, to) in parts)
        {
            var height = Math.Min(to - from, compressed / width);
            compressed -= height * width;
            moment += fy * width * ((to - from - height) * (from + height + to) / 2 - height * (from + height / 2));
        }

        return moment;
    }

    /// <summary>Verifica a abertura com os esforços no centro dela: R = ∛[(M_Sd/M_Rd)³ + (V_Sd/V_Rd)³] ≤ 1 e, na retangular sem reforço em momento alto, o tê comprimido. Com a laje, na seção mista em momento positivo.</summary>
    public static CalcStep Check(ISection s, SteelGrade steel, WebOpeningGeometry o, OpeningForces forces, WebOpeningSlab? slab = null)
    {
        ArgumentNullException.ThrowIfNull(forces);
        var c = Capacity(s, steel, o, slab);
        var (m, v) = (Math.Abs(forces.Moment), Math.Abs(forces.Shear));
        var (mrd, vrd) = (c.Moment / Nbr8800.GammaA1, c.Shear / Nbr8800.GammaA1);
        var ratio = mrd > 0 && vrd > 0 ? Math.Cbrt(Math.Pow(m / mrd, 3) + Math.Pow(v / vrd, 3)) : double.PositiveInfinity;
        var step = new CalcStep
        {
            Id = "FURO.nbr8800",
            Title = "Furo na alma: momento e cortante na abertura",
            Formula = "∛[(M_Sd/M_Rd)³ + (V_Sd/V_Rd)³] ≤ 1, M_Rd = M_m/γ_a1, V_Rd = (V_mt + V_mb)/γ_a1",
            Symbols =
            [
                new("a_o", o.Length, "m", "comprimento da abertura"), new("h_o", o.Height, "m", "altura da abertura"), new("e", slab is null ? Math.Abs(o.Eccentricity) : o.Eccentricity, "m", slab is null ? "excentricidade" : "excentricidade, positiva para cima"),
                new("A_r", o.BarArea, "m²", "reforço acima e abaixo"), new("ν_t", c.TopAspect, "", "a_o/s do tê de cima"), new("ν_b", c.BottomAspect, "", "a_o/s do tê de baixo"),
                new("V_mt", c.TopTee, "kN", "cortante nominal do tê de cima"), new("V_mb", c.BottomTee, "kN", "cortante nominal do tê de baixo"), new("V_máx", c.MaxShear, "kN", "teto pela flambagem da alma"),
                new("M_Rd", mrd, "kN·m", "momento resistente na abertura"), new("V_Rd", vrd, "kN", "cortante resistente na abertura"), new("M_Sd", m, "kN·m", "momento no centro da abertura"), new("V_Sd", v, "kN", "cortante no centro da abertura"),
            ],
            Value = ratio,
            Norm = Nbr8800.Ref("Anexo F", "F.2"),
            Books = [new BookReference("verissimo-1996", "caps. 4 e 5"), new BookReference("darwin-dg2", "cap. 3")],
            Comment = "A flecha a mais que a abertura dá não entra na análise.",
        };
        if (slab is not null)
            step.Symbols = [.. step.Symbols, new("b_ef", slab.Width, "m", "largura efetiva da laje"), new("n", slab.Studs, "", "conectores entre a borda de maior momento da abertura e o momento nulo"),
                new("C_h", c.Concrete.High, "kN", "força no concreto na borda de maior momento"), new("C_l", c.Concrete.Low, "kN", "força no concreto na borda de menor momento"),
                new("d_h", c.Concrete.HighArm, "m", "de C_h à face de cima do perfil"), new("d_l", c.Concrete.LowArm, "m", "de C_l à face de cima do perfil")];
        // Retangular sem reforço, M_Sd/(V_Sd·d) > 20 e ν > 4: o tê comprimido como pilar de comprimento a_o (5.1.4).
        if (slab is null && !o.Circular && o.BarArea == 0 && m > 20 * v * s.D && Math.Max(c.TopAspect, c.BottomAspect) > 4)
        {
            var tee = CompressedTee(s, steel, o, m);
            ratio = Math.Max(ratio, tee.Verdict!.Utilization);
            step.Add(tee);
        }

        step.Verdict = new TrailVerdict(ratio <= 1 + 1e-9, ratio);
        return step;
    }

    /// <summary>Fator que reduz J na flambagem lateral com torção, eq. 5-21 (1 = a abertura não pesa: só conta abaixo de 0,90).</summary>
    public static double TorsionFactor(ISection s, WebOpeningGeometry o, double unbracedLength)
    {
        var area = o.Height * s.Tw - (o.BothSides ? 2 * o.BarArea : 0);
        var f = unbracedLength <= 0 ? 1 : Math.Pow(1 - Math.Min(1, o.Length / unbracedLength * Math.Max(area, 0) / (s.Tw * (s.D + 2 * s.Bf))), 2);
        return f < 0.9 ? f : 1;
    }

    /// <summary>Distância livre mínima entre duas aberturas para cada uma valer como isolada, eqs. 5-32 e 5-33 (infinita quando V_Sd chega à cortante da alma cheia); na viga mista, também a_o e 2·d (eq. 5-34).</summary>
    public static double ClearSpacing(WebOpeningGeometry a, WebOpeningGeometry b, double shearRatio, double compositeDepth = 0)
    {
        double One(WebOpeningGeometry o) => shearRatio >= 1 ? double.PositiveInfinity
            : Math.Max(o.Circular ? 1.5 * o.Height : o.Height, o.Length * shearRatio / (1 - shearRatio));
        return Math.Max(Math.Max(One(a), One(b)), compositeDepth > 0 ? Math.Max(2 * compositeDepth, Math.Max(a.Length, b.Length)) : 0);
    }

    /// <summary>Raio mínimo dos cantos da abertura retangular: 2·t_w e 16 mm (5.2.2).</summary>
    public static double MinCornerRadius(double webThickness) => Math.Max(2 * webThickness, 0.016);

    // Abertura retangular equivalente da circular para a cortante (eqs. 5-24 e 5-25).
    private static (double A, double H) Equivalent(WebOpeningGeometry o) =>
        !o.Circular ? (o.Length, o.Height) : (0.45 * o.Height, o.BarArea > 0 ? o.Height : 0.9 * o.Height);

    private static (double Top, double Bottom) Tees(ISection s, WebOpeningGeometry o, bool signed = false)
    {
        var half = (s.D - o.Height) / 2;
        var e = signed ? o.Eccentricity : Math.Abs(o.Eccentricity);
        return (half - e, half + e);
    }

    // O tê mais baixo, que dá o menor raio de giração, com a força do binário entre os dois tês.
    private static CalcStep CompressedTee(ISection s, SteelGrade steel, WebOpeningGeometry o, double moment)
    {
        var (top, bottom) = Tees(s, o);
        (double A, double Y, double I) Tee(double depth)
        {
            var stem = depth - s.Tf;
            var (af, aw) = (s.Bf * s.Tf, s.Tw * stem);
            var y = (af * s.Tf / 2 + aw * (s.Tf + stem / 2)) / (af + aw);
            return (af + aw, y, s.Bf * Math.Pow(s.Tf, 3) / 12 + af * Math.Pow(y - s.Tf / 2, 2) + s.Tw * Math.Pow(stem, 3) / 12 + aw * Math.Pow(s.Tf + stem / 2 - y, 2));
        }

        var (small, other) = (Tee(top), Tee(bottom));
        var force = moment / (s.D - small.Y - other.Y);
        var r = Math.Sqrt(small.I / small.A);
        var lambda = o.Length / r / Math.PI * Math.Sqrt(steel.Fy / steel.E);
        var chi = Nbr8800Compression.Chi(lambda);
        // Alma do tê além do limite da Tabela F.1 (s/t_w ≤ 0,74·√(E/f_y)): só a parte dentro dele conta, a favor da segurança.
        var area = small.A - s.Tw * Math.Max(0, top - 0.74 * Math.Sqrt(steel.E / steel.Fy) * s.Tw);
        var rd = chi * area * steel.Fy / Nbr8800.GammaA1;
        return new CalcStep
        {
            Id = "FURO.nbr8800.te",
            Title = "Furo na alma: tê comprimido como pilar",
            Formula = "M_Sd/z ≤ χ·A_t·f_y/γ_a1, com comprimento a_o",
            Symbols = [new("A_t", area, "m²", "área efetiva do tê"), new("r_t", r, "m", "raio de giração do tê"), new("λ_0", lambda, "", "esbeltez reduzida"), new("χ", chi, "", "fator de redução"), new("N_Sd", force, "kN", "força no tê")],
            Value = rd,
            Unit = "kN",
            Norm = Nbr8800.Ref("5.3.3"),
            Books = [new BookReference("verissimo-1996", "5.1.4")],
            Verdict = new TrailVerdict(force <= rd, force / rd),
        };
    }
}
