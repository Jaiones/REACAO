using Reacao.Codes.Trail;
using static Reacao.Codes.Nbr.Nbr8800Compression;
using static Reacao.Codes.Nbr.Nbr8800Flexure;

namespace Reacao.Codes.Nbr;

/// <summary>
/// Perfil I soldado monossimétrico (simétrico em relação ao plano médio da alma), fletido em relação a x com a mesa
/// <c>c</c> comprimida. Propriedades calculadas pelas chapas (m).
/// </summary>
public sealed record MonoISection(double D, double Bfc, double Tfc, double Bft, double Tft, double Tw, bool Welded = true)
{
    /// <summary>Altura da alma entre as faces internas das mesas.</summary>
    public double H => D - Tfc - Tft;

    /// <summary>Área.</summary>
    public double Area => Bfc * Tfc + Bft * Tft + H * Tw;

    /// <summary>Centro geométrico a partir da face externa da mesa tracionada.</summary>
    public double Centroid => (Bft * Tft * Tft / 2 + H * Tw * (Tft + H / 2) + Bfc * Tfc * (D - Tfc / 2)) / Area;

    /// <summary>Inércia em relação a x.</summary>
    public double Ix =>
        Bft * Math.Pow(Tft, 3) / 12 + Bft * Tft * Math.Pow(Centroid - Tft / 2, 2)
        + Tw * Math.Pow(H, 3) / 12 + H * Tw * Math.Pow(Tft + H / 2 - Centroid, 2)
        + Bfc * Math.Pow(Tfc, 3) / 12 + Bfc * Tfc * Math.Pow(D - Tfc / 2 - Centroid, 2);

    /// <summary>Inércia em relação ao eixo no plano médio da alma.</summary>
    public double Iy => (Tfc * Math.Pow(Bfc, 3) + Tft * Math.Pow(Bft, 3) + H * Math.Pow(Tw, 3)) / 12;

    /// <summary>Constante de torção pela soma de b·t³/3.</summary>
    public double J => (Bfc * Math.Pow(Tfc, 3) + Bft * Math.Pow(Tft, 3) + H * Math.Pow(Tw, 3)) / 3;

    /// <summary>Módulo elástico do lado comprimido.</summary>
    public double Wc => Ix / (D - Centroid);

    /// <summary>Módulo elástico do lado tracionado.</summary>
    public double Wt => Ix / Centroid;

    /// <summary>α_y = I_yc/I_y (D.2.8-i).</summary>
    public double AlphaY => Tfc * Math.Pow(Bfc, 3) / 12 / Iy;

    /// <summary>h_c: duas vezes a distância do centro geométrico à face interna da mesa comprimida.</summary>
    public double Hc => 2 * (D - Tfc - Centroid);

    /// <summary>Linha neutra plástica a partir da face externa da mesa tracionada.</summary>
    public double PlasticAxis
    {
        get
        {
            var half = Area / 2;
            var tension = Bft * Tft;
            if (tension >= half) return half / Bft;
            if (tension + H * Tw >= half) return Tft + (half - tension) / Tw;
            return D - (half / Bfc);
        }
    }

    /// <summary>Módulo plástico.</summary>
    public double Zx
    {
        get
        {
            var yp = PlasticAxis;
            return Strip(0, Tft, Bft, yp) + Strip(Tft, Tft + H, Tw, yp) + Strip(D - Tfc, D, Bfc, yp);

            static double Strip(double y0, double y1, double b, double axis) => Nbr8800FlexureShapes.StripMoment(y0, y1, b, axis);
        }
    }

    /// <summary>h_p: duas vezes a distância da linha neutra plástica à face interna da mesa comprimida.</summary>
    public double Hp => 2 * Math.Max(0, D - Tfc - PlasticAxis);

    /// <summary>Raio de giração do T formado pela mesa comprimida e a parte comprimida da alma (regime elástico).</summary>
    public double RyTc
    {
        get
        {
            var web = Hc / 2;
            return Math.Sqrt((Tfc * Math.Pow(Bfc, 3) + web * Math.Pow(Tw, 3)) / 12 / (Bfc * Tfc + web * Tw));
        }
    }

    /// <summary>C_w de D.2.8-b).</summary>
    public double Cw
    {
        get
        {
            var top = Tfc * Math.Pow(Bfc, 3);
            var bottom = Tft * Math.Pow(Bft, 3);
            return Math.Pow(D - (Tfc + Tft) / 2, 2) / 12 * top * bottom / (top + bottom);
        }
    }
}

/// <summary>Seção T de chapas (mesa em cima, alma para baixo) fletida em relação a x (m).</summary>
public sealed record TeeSection(double D, double Bf, double Tf, double Tw)
{
    /// <summary>Altura da alma abaixo da mesa.</summary>
    public double Stem => D - Tf;

    /// <summary>Área.</summary>
    public double Area => Bf * Tf + Stem * Tw;

    /// <summary>Centro geométrico a partir da face externa da mesa.</summary>
    public double Centroid => (Bf * Tf * Tf / 2 + Stem * Tw * (Tf + Stem / 2)) / Area;

    /// <summary>Inércia em relação a x.</summary>
    public double Ix => Bf * Math.Pow(Tf, 3) / 12 + Bf * Tf * Math.Pow(Centroid - Tf / 2, 2) + Tw * Math.Pow(Stem, 3) / 12 + Stem * Tw * Math.Pow(Tf + Stem / 2 - Centroid, 2);

    /// <summary>Inércia em relação ao eixo da alma.</summary>
    public double Iy => (Tf * Math.Pow(Bf, 3) + Stem * Math.Pow(Tw, 3)) / 12;

    /// <summary>Constante de torção.</summary>
    public double J => (Bf * Math.Pow(Tf, 3) + Stem * Math.Pow(Tw, 3)) / 3;

    /// <summary>Módulo na face da mesa.</summary>
    public double WFlange => Ix / Centroid;

    /// <summary>Módulo na extremidade livre da alma.</summary>
    public double WStem => Ix / (D - Centroid);

    /// <summary>Módulo plástico (o mesmo do tê da viga alveolar).</summary>
    public double Zx => Methods.CastellatedBeam.TeePlasticModulus(Bf, Tf, Tw, Stem);
}

/// <summary>Seção caixão (soldada) ou tubular retangular, duplamente simétrica, fletida em relação a x (m).</summary>
/// <param name="B">Largura externa (paralela ao eixo de flexão).</param>
/// <param name="H">Altura externa.</param>
/// <param name="Tf">Espessura das mesas.</param>
/// <param name="Tw">Espessura das almas.</param>
/// <param name="Tube">Verdadeiro para tubo (λ_r = 1,40 na FLM e larguras planas descontando os cantos).</param>
public sealed record BoxSection(double B, double H, double Tf, double Tw, bool Tube)
{
    /// <summary>Raio externo dos cantos do tubo; nulo = 1,5·t, o usual dos tubos formados.</summary>
    public double? CornerRadius { get; init; }

    /// <summary>Tubo retangular de parede t.</summary>
    public static BoxSection RectangularTube(double b, double h, double t) => new(b, h, t, t, true);

    /// <summary>
    /// Propriedades reais do tubo com os cantos arredondados (catálogo); nulo = as do retângulo de cantos vivos, que
    /// superestimam Z e I nos tubos pequenos (7 % no Z do 40 x 30 x 2,30; conferência à mão, 25/12).
    /// </summary>
    public (double Area, double Ix, double Iy, double J, double Zx)? Actual { get; init; }

    /// <summary>Área.</summary>
    public double Area => Actual?.Area ?? B * H - (B - 2 * Tw) * (H - 2 * Tf);

    /// <summary>Inércia em relação a x.</summary>
    public double Ix => Actual?.Ix ?? (B * Math.Pow(H, 3) - (B - 2 * Tw) * Math.Pow(H - 2 * Tf, 3)) / 12;

    /// <summary>Inércia em relação a y.</summary>
    public double Iy => Actual?.Iy ?? (H * Math.Pow(B, 3) - (H - 2 * Tf) * Math.Pow(B - 2 * Tw, 3)) / 12;

    /// <summary>Constante de torção de seção fechada de parede fina: 4·A0²/∮(ds/t).</summary>
    public double J
    {
        get
        {
            if (Actual is { } actual)
                return actual.J;
            var (b0, h0) = (B - Tw, H - Tf);
            return 4 * b0 * b0 * h0 * h0 / (2 * b0 / Tf + 2 * h0 / Tw);
        }
    }

    /// <summary>Módulo elástico em relação a x.</summary>
    public double W => 2 * Ix / H;

    /// <summary>Módulo plástico em relação a x.</summary>
    public double Zx => Actual?.Zx ?? (B * H * H - (B - 2 * Tw) * Math.Pow(H - 2 * Tf, 2)) / 4;

    /// <summary>b da mesa (D.2.8-h): parte plana no tubo (b − 2·raio externo), distância livre entre almas no caixão.</summary>
    public double FlangeFlat => Tube ? B - 2 * (CornerRadius ?? 1.5 * Tf) : B - 2 * Tw;

    /// <summary>h da alma (D.2.7): parte plana no tubo, distância entre faces internas das mesas no caixão.</summary>
    public double WebFlat => Tube ? H - 2 * (CornerRadius ?? 1.5 * Tw) : H - 2 * Tf;
}

/// <summary>
/// Flexão das demais seções do Anexo D da NBR 8800:2024: perfil I monossimétrico (Tabela D.1 e D.2.8-b), perfis I e U
/// em relação ao eixo de menor inércia (D.2.8-c e d), seção T (D.2.3), dupla cantoneira em T (D.2.4), seções sólidas
/// (D.2.5 e Tabela D.1), tubos circulares (D.2.6) e tubos retangulares e caixões (D.2.7). O perfil U em relação a x usa
/// <see cref="Nbr8800Flexure.Resistance"/> com <see cref="ISection.Channel"/>. Unidades: kN e m.
/// </summary>
public static class Nbr8800FlexureShapes
{
    /// <summary>Perfil I monossimétrico fletido em relação a x (Tabela D.1, D.2.8-b, i e j).</summary>
    /// <param name="s">Perfil.</param>
    /// <param name="g">Aço.</param>
    /// <param name="unbracedLength">L_b (m); 0 sem FLT.</param>
    /// <param name="cb">C_b.</param>
    /// <param name="moment">M_Sd (kN·m).</param>
    /// <param name="stiffenerSpacing">a, só para o limite de h/t_w da alma esbelta (E.5.3-b).</param>
    /// <param name="criticalMoment">M_cr de análise (D.2.8-k): a FLT segue o procedimento alternativo de D.2.1.</param>
    public static FlexureResult MonoSymmetricI(MonoISection s, SteelGrade g, double unbracedLength, double cb = 1.0, double? moment = null, double? stiffenerSpacing = null, double? criticalMoment = null)
    {
        ArgumentNullException.ThrowIfNull(s);
        ArgumentNullException.ThrowIfNull(g);
        var alpha = s.AlphaY;
        var small = Math.Min(s.Bfc * s.Tfc, s.Bft * s.Tft);
        var large = Math.Max(s.Bfc * s.Tfc, s.Bft * s.Tft);
        if (alpha < 0.1 || alpha > 0.9 || small + s.H * s.Tw <= large)
            throw new NotSupportedException($"Fora dos limites de D.2.8-i): α_y = {alpha:0.###} (0,1 a 0,9) e menor mesa mais alma acima da maior mesa.");

        var fy = g.Fy;
        var e = g.E;
        var sr = ResidualStressRatio * fy;
        var mpl = s.Zx * fy;
        var mr = Math.Min((fy - sr) * s.Wc, fy * s.Wt);
        var wMin = Math.Min(s.Wc, s.Wt);
        var root = Root("Momento fletor resistente de cálculo, perfil I monossimétrico", "Tabela D.1");
        if (s.Hc / s.Tw > 5.70 * g.RootEOverFy)
        {
            if (!s.Welded)
                throw new NotSupportedException("Alma esbelta: o Anexo E vale só para perfil soldado (E.5.2).");
            return SlenderWeb(s.H, s.Hc, s.Tw, s.Wc, s.Wt, s.Bfc, s.Tfc, g, unbracedLength, cb, moment, stiffenerSpacing, root);
        }

        var states = new List<FlexureLimitState>();

        if (criticalMoment is { } mcrAnalysis)
        {
            states.Add(FltByChi(mpl, mcrAnalysis, root));
        }
        else if (unbracedLength > 0)
        {
            var beta1 = Math.Min((fy - sr) * s.Wc, fy * s.Wt) / (e * s.J);
            var beta3 = 0.45 * (s.D - (s.Tfc + s.Tft) / 2) * (2 * alpha - 1);
            var beta2 = 5.2 * beta1 * beta3 / cb + 1;
            var lb = unbracedLength;
            var lr = 1.38 * cb * Math.Sqrt(s.Iy * s.J) / (s.RyTc * s.J * beta1) * Math.Sqrt(beta2 + Math.Sqrt(beta2 * beta2 + 27 * s.Cw * beta1 * beta1 / (cb * cb * s.Iy)));
            var mcr = cb * Math.PI * Math.PI * e * s.Iy / (lb * lb) * (beta3 + Math.Sqrt(beta3 * beta3 + s.Cw / s.Iy * (1 + 0.039 * s.J * lb * lb / s.Cw)));
            states.Add(State("FLT", lb / s.RyTc, 1.76 * g.RootEOverFy, lr, mpl, mr, mcr, "D.2.8-b)", root, "Flambagem lateral com torção",
                "λ = L_b / r_yTc; λ_r e M_cr de D.2.8-b)", S("β1", beta1, "1/m", "D.2.8-b"), S("β2", beta2, "", "D.2.8-b"), S("β3", beta3, "m", "D.2.8-b"), S("α_y", alpha, "", "I_yc/I_y"), S("C_b", cb, "", "fator de modificação")));
        }

        var kc = Kc(s.H, s.Tw);
        var lf = s.Bfc / (2 * s.Tfc);
        states.Add(s.Welded
            ? State("FLM", lf, 0.38 * g.RootEOverFy, 0.95 * Math.Sqrt(e / ((fy - sr) / kc)), mpl, mr, 0.90 * e * kc * s.Wc / (lf * lf), "D.2.8-f)", root, "Flambagem local da mesa comprimida", "λ = b_fc/(2·t_fc), soldado com k_c")
            : State("FLM", lf, 0.38 * g.RootEOverFy, 0.83 * Math.Sqrt(e / (fy - sr)), mpl, mr, 0.69 * e * s.Wc / (lf * lf), "D.2.8-f)", root, "Flambagem local da mesa comprimida", "λ = b_fc/(2·t_fc), laminado"));

        var lw = s.Hc / s.Tw;
        var lrw = 5.70 * g.RootEOverFy;
        var my = fy * wMin;
        var lpw = Math.Min(lrw, s.Hc / s.Hp * g.RootEOverFy / Math.Pow(0.54 * mpl / my - 0.09, 2));
        states.Add(State("FLA", lw, lpw, lrw, mpl, my, double.NaN, "Tabela D.1", root, "Flambagem local da alma", "λ = h_c/t_w; λ_p = (h_c/h_p)·√(E/f_y)/(0,54·M_pl/M_r − 0,09)² ≤ λ_r"));

        return Finish(root, states, 1.5 * wMin * fy / Nbr8800.GammaA1, moment);
    }

    /// <summary>
    /// Perfis I, H e U fletidos em relação ao eixo de menor inércia (Tabela D.1, D.2.8-c e d). No I e no H só a FLM das
    /// mesas; no U, a FLM quando as pontas das mesas ficam comprimidas e a FLA quando a alma fica comprimida.
    /// </summary>
    /// <param name="s">Perfil (no U, <see cref="ISection.Channel"/> verdadeiro).</param>
    /// <param name="g">Aço.</param>
    /// <param name="webCompressed">Só no U: verdadeiro quando o momento comprime a alma.</param>
    /// <param name="moment">M_Sd (kN·m).</param>
    public static FlexureResult MinorAxis(ISection s, SteelGrade g, bool webCompressed = false, double? moment = null)
    {
        ArgumentNullException.ThrowIfNull(s);
        var fy = g.Fy;
        var sr = ResidualStressRatio * fy;
        var root = Root("Momento fletor resistente de cálculo em relação ao eixo de menor inércia", "Tabela D.1");
        var states = new List<FlexureLimitState>();
        double wy, zy, xMax;
        if (s.Channel)
        {
            // Chapas: alma de altura d e espessura t_w junto a x = 0; mesas de b_f − t_w além dela.
            var flange = 2 * (s.Bf - s.Tw) * s.Tf;
            var web = s.D * s.Tw;
            var xc = (web * s.Tw / 2 + flange * (s.Tw + (s.Bf - s.Tw) / 2)) / (web + flange);
            xMax = Math.Max(xc, s.Bf - xc);
            wy = s.Iy / xMax;
            var half = (web + flange) / 2;
            var xp = web >= half ? half / s.D : s.Tw + (half - web) / (2 * s.Tf);
            zy = PlasticAboutY(s, xp);
            if (webCompressed)
            {
                var plate = new PlateElement("alma", s.H, s.Tw, PlateGroup.AA2);
                var (hef, _) = EffectiveWidth(plate, 1.0, g);
                var removed = (s.H - hef) * s.Tw;
                var area = web + flange - removed;
                var xcEf = ((web + flange) * xc - removed * s.Tw / 2) / area;
                var iEf = s.Iy + (web + flange) * Math.Pow(xc - xcEf, 2) - (removed * s.Tw * s.Tw / 12 + removed * Math.Pow(s.Tw / 2 - xcEf, 2));
                var wef = iEf / Math.Max(xcEf, s.Bf - xcEf);
                var lw = s.H / s.Tw;
                states.Add(State("FLA", lw, 1.12 * g.RootEOverFy, 1.40 * g.RootEOverFy, zy * fy, fy * wef, wef * wef / wy * fy, "D.2.8-c) e d)", root,
                    "Flambagem local da alma comprimida (U)", "λ = h/t_w; M_r = f_y·W_ef; M_cr = W_ef²/W·f_y", S("W_ef", wef, "m³", "com h_ef de 5.3.4.2, χ = 1")));
            }
        }
        else
        {
            xMax = s.Bf / 2;
            wy = s.Iy / xMax;
            zy = s.Tf * s.Bf * s.Bf / 2 + (s.D - 2 * s.Tf) * s.Tw * s.Tw / 4;
        }

        if (!(s.Channel && webCompressed))
        {
            var lf = s.Channel ? s.Bf / s.Tf : s.Bf / (2 * s.Tf);
            var kc = Kc(s.H, s.Tw);
            var mr = (fy - sr) * wy;
            states.Add(s.Welded
                ? State("FLM", lf, 0.38 * g.RootEOverFy, 0.95 * Math.Sqrt(g.E / ((fy - sr) / kc)), zy * fy, mr, 0.90 * g.E * kc * wy / (lf * lf), "D.2.8-f)", root, "Flambagem local das mesas", "λ = b/t, soldado com k_c")
                : State("FLM", lf, 0.38 * g.RootEOverFy, 0.83 * Math.Sqrt(g.E / (fy - sr)), zy * fy, mr, 0.69 * g.E * wy / (lf * lf), "D.2.8-f)", root, "Flambagem local das mesas", "λ = b/t, laminado"));
        }

        return Finish(root, states, 1.5 * wy * fy / Nbr8800.GammaA1, moment);
    }

    /// <summary>
    /// I com U de capa (viga de rolamento) fletido em torno do eixo da alma (M_z, força transversal da ponte): o I no
    /// eixo de menor inércia mais o U no seu eixo forte (alma do U deitada sobre a mesa). Estados-limite da Tabela D.1
    /// para as mesas do I (D.2.8-c) e para as abas do U, que nessa flexão são mesas de U em pé (D.2.8-f).
    /// </summary>
    /// <param name="i">Perfil I (laminado).</param>
    /// <param name="capIx">Inércia do U no seu eixo forte (m⁴).</param>
    /// <param name="capZx">Módulo plástico do U no seu eixo forte (m³).</param>
    /// <param name="capDepth">Altura d do U, aqui a largura da capa (m).</param>
    /// <param name="capFlange">Largura b_f da aba do U (m).</param>
    /// <param name="capFlangeThickness">Espessura t_f da aba do U (m).</param>
    /// <param name="g">Aço.</param>
    /// <param name="moment">M_Sd (kN·m).</param>
    public static FlexureResult CapChannelMinorAxis(ISection i, double capIx, double capZx, double capDepth, double capFlange, double capFlangeThickness, SteelGrade g, double? moment = null)
    {
        ArgumentNullException.ThrowIfNull(i);
        ArgumentNullException.ThrowIfNull(g);
        var fy = g.Fy;
        var sr = ResidualStressRatio * fy;
        var root = Root("Momento fletor resistente de cálculo em torno da alma, I com U de capa", "Tabela D.1");
        // Os eixos do I e do U coincidem na linha da alma do I (seção simétrica em relação a ela).
        var w = (i.Iy + capIx) / Math.Max(i.Bf / 2, capDepth / 2);
        var z = i.Tf * i.Bf * i.Bf / 2 + (i.D - 2 * i.Tf) * i.Tw * i.Tw / 4 + capZx;
        var mpl = z * fy;
        var mr = (fy - sr) * w;
        var lfI = i.Bf / (2 * i.Tf);
        var lfU = capFlange / capFlangeThickness;
        var states = new List<FlexureLimitState>
        {
            State("FLM", lfI, 0.38 * g.RootEOverFy, 0.83 * Math.Sqrt(g.E / (fy - sr)), mpl, mr, 0.69 * g.E * w / (lfI * lfI), "D.2.8-c)", root,
                "Flambagem local das mesas do I", "λ = b_f/(2·t_f), laminado; W e Z do I mais o U", S("W", w, "m³", "(I_y + I_x,U)/x_máx"), S("Z", z, "m³", "Z_y + Z_x,U")),
            State("FLM.U", lfU, 0.38 * g.RootEOverFy, 0.83 * Math.Sqrt(g.E / (fy - sr)), mpl, mr, 0.69 * g.E * w / (lfU * lfU), "D.2.8-f)", root,
                "Flambagem local das abas do U", "λ = b_f/t_f da aba do U, laminado"),
        };
        return Finish(root, states, 1.5 * w * fy / Nbr8800.GammaA1, moment);
    }

    /// <summary>Seção T (D.2.3), com a extremidade livre da alma comprimida ou tracionada.</summary>
    public static FlexureResult Tee(TeeSection s, SteelGrade g, double unbracedLength, bool stemTipCompressed, double? moment = null)
    {
        ArgumentNullException.ThrowIfNull(s);
        var fy = g.Fy;
        var e = g.E;
        var sr = ResidualStressRatio * fy;
        var w = Math.Min(s.WFlange, s.WStem);
        var mpl = s.Zx * fy;
        var root = Root("Momento fletor resistente de cálculo, seção T", "D.2.3");
        var states = new List<FlexureLimitState>();
        var ry = Math.Sqrt(s.Iy / s.Area);

        if (stemTipCompressed)
        {
            var lam = s.D / s.Tw;
            var ly = 0.84 * g.RootEOverFy;
            var lr = 1.52 * g.RootEOverFy;
            var nominal = lam <= ly ? fy * w : lam <= lr ? (1.43 - 0.515 * lam * Math.Sqrt(fy / e)) * fy * w : 1.52 * e * w / (lam * lam);
            states.Add(Custom("FLA", nominal, "D.2.3", root, "Flambagem local da alma (extremidade livre comprimida)", "λ = d/t_w; λ_y = 0,84·√(E/f_y); λ_r = 1,52·√(E/f_y)", S("λ", lam, "", "d/t_w")));
        }
        else
        {
            var lam = s.Bf / (2 * s.Tf);
            var mr = Math.Min((fy - sr) * s.WFlange, fy * s.WStem);
            states.Add(State("FLM", lam, 0.38 * g.RootEOverFy, 0.83 * Math.Sqrt(e / (fy - sr)), mpl, mr, 0.7 * e * s.WFlange / (lam * lam), "D.2.3", root, "Flambagem local da mesa", "λ = b_f/(2·t_f); M_cr = 0,7·E·W_xc/λ²"));
        }

        if (unbracedLength > 0)
            states.Add(TeeLateral(s.D, s.Iy, s.J, ry, w, mpl, g, unbracedLength, stemTipCompressed, doubleAngle: false, root));

        return Finish(root, states, 1.5 * w * fy / Nbr8800.GammaA1, moment);
    }

    /// <summary>
    /// Seção T fletida em relação ao eixo da alma (eixo de simetria). A norma não traz o caso; segue a mesa do I em
    /// relação ao eixo de menor inércia (Tabela D.1, D.2.8-f, laminado): só a FLM, sem FLT, M_pl = Z_y·f_y com
    /// Z_y = t_f·b_f²/4 + (d − t_f)·t_w²/4 e o limite 1,5·W_y·f_y.
    /// </summary>
    public static FlexureResult TeeMinorAxis(TeeSection s, SteelGrade g, bool welded = false, double? moment = null)
    {
        ArgumentNullException.ThrowIfNull(s);
        var fy = g.Fy;
        var sr = ResidualStressRatio * fy;
        var root = Root("Momento fletor resistente de cálculo, seção T em relação ao eixo da alma", "Tabela D.1");
        var states = new List<FlexureLimitState>();
        var wy = s.Iy / (s.Bf / 2);
        var zy = s.Tf * s.Bf * s.Bf / 4 + s.Stem * s.Tw * s.Tw / 4;
        var lf = s.Bf / (2 * s.Tf);
        var mr = (fy - sr) * wy;
        states.Add(welded
            ? State("FLM", lf, 0.38 * g.RootEOverFy, 0.95 * Math.Sqrt(g.E / ((fy - sr) / Nbr8800Compression.Kc(s.Stem, s.Tw))), zy * fy, mr, 0.90 * g.E * Nbr8800Compression.Kc(s.Stem, s.Tw) * wy / (lf * lf), "D.2.8-f)", root, "Flambagem local da mesa", "λ = b_f/(2·t_f), soldado com k_c")
            : State("FLM", lf, 0.38 * g.RootEOverFy, 0.83 * Math.Sqrt(g.E / (fy - sr)), zy * fy, mr, 0.69 * g.E * wy / (lf * lf), "D.2.8-f)", root, "Flambagem local da mesa", "λ = b_f/(2·t_f), laminado"));
        root.Comment = "Por analogia com a mesa do I fletido em relação ao eixo de menor inércia; a alma do T fica na linha neutra.";
        return Finish(root, states, 1.5 * wy * fy / Nbr8800.GammaA1, moment);
    }

    /// <summary>Dupla cantoneira em T (D.2.4), fletida em relação ao eixo perpendicular à alma.</summary>
    /// <param name="a">Cantoneira; a aba vertical forma a alma do T e a horizontal, a mesa.</param>
    /// <param name="gap">Espessura da chapa entre as cantoneiras.</param>
    /// <param name="g">Aço.</param>
    /// <param name="unbracedLength">L_b (m); 0 sem FLT.</param>
    /// <param name="stemTipCompressed">Verdadeiro quando a ponta das abas verticais fica comprimida.</param>
    /// <param name="moment">M_Sd (kN·m).</param>
    public static FlexureResult DoubleAngle(BuiltUpSections.Angle a, double gap, SteelGrade g, double unbracedLength, bool stemTipCompressed, double? moment = null)
    {
        ArgumentNullException.ThrowIfNull(a);
        var fy = g.Fy;
        var e = g.E;
        var tee = new TeeSection(a.VerticalLeg, 2 * a.HorizontalLeg, a.Thickness, 2 * a.Thickness);
        var section = BuiltUpSections.DoubleAngleT(a, gap);
        var w = Math.Min(tee.WFlange, tee.WStem);
        var wc = stemTipCompressed ? tee.WStem : tee.WFlange;
        var mpl = tee.Zx * fy;
        var root = Root("Momento fletor resistente de cálculo, dupla cantoneira em T", "D.2.4");
        var states = new List<FlexureLimitState>();
        var leg = stemTipCompressed ? a.VerticalLeg : a.HorizontalLeg;
        var lam = leg / a.Thickness;
        var ly = 0.54 * g.RootEOverFy;
        var lr = 0.91 * g.RootEOverFy;
        var cap = 1.5 * fy * w;
        var local = lam <= ly ? 1.5 * fy * wc : lam <= lr ? (2.43 - 1.72 * lam * Math.Sqrt(fy / e)) * fy * wc : 0.7 * e * wc / (lam * lam);
        states.Add(Custom(stemTipCompressed ? "FLA" : "FLM", Math.Min(local, cap), "D.2.4", root,
            stemTipCompressed ? "Flambagem local da aba vertical comprimida" : "Flambagem local da aba horizontal comprimida",
            "λ = b/t; λ_y = 0,54·√(E/f_y); λ_r = 0,91·√(E/f_y)", S("λ", lam, "", "b/t da aba comprimida")));

        if (unbracedLength > 0)
            states.Add(TeeLateral(a.VerticalLeg, section.Iy, section.J, section.Ry, w, mpl, g, unbracedLength, stemTipCompressed, doubleAngle: true, root));

        return Finish(root, states, cap / Nbr8800.GammaA1, moment);
    }

    /// <summary>
    /// Dupla cantoneira em T fletida em relação ao eixo de simetria (a alma do T). A norma não traz o caso: as abas
    /// horizontais fazem o papel da mesa do I no eixo de menor inércia (Tabela D.1, FLM com λ = b/t da aba horizontal,
    /// laminado), M_pl = Z·f_y com Z = 2·A·(a/2 + x̄) e o teto 1,5·W·f_y. Quando esse eixo é o de maior inércia da composta,
    /// soma-se a FLT pela curva da AISC 360-22 F10 com M_cr = π/L_b·√(E·I_x·G·J) (empenamento desprezado, C_b = 1).
    /// </summary>
    /// <param name="a">Cantoneira (aba horizontal = mesa do T).</param>
    /// <param name="gap">Espessura da chapa entre as cantoneiras.</param>
    /// <param name="g">Aço.</param>
    /// <param name="unbracedLength">L_b (m) para a FLT.</param>
    /// <param name="moment">M_Sd (kN·m).</param>
    public static FlexureResult DoubleAngleMinorAxis(BuiltUpSections.Angle a, double gap, SteelGrade g, double unbracedLength, double? moment = null)
    {
        ArgumentNullException.ThrowIfNull(a);
        var fy = g.Fy;
        var sr = ResidualStressRatio * fy;
        var section = BuiltUpSections.DoubleAngleT(a, gap);
        var w = section.Iy / (a.HorizontalLeg + gap / 2);
        var z = 2 * a.Area * (gap / 2 + a.Xc);
        var lam = a.HorizontalLeg / a.Thickness;
        var root = Root("Momento fletor resistente de cálculo, dupla cantoneira em T em relação ao eixo de simetria", "Tabela D.1");
        var states = new List<FlexureLimitState>
        {
            State("FLM", lam, 0.38 * g.RootEOverFy, 0.83 * Math.Sqrt(g.E / (fy - sr)), z * fy, (fy - sr) * w, 0.69 * g.E * w / (lam * lam),
                "D.2.8-f)", root, "Flambagem local da aba horizontal", "λ = b/t da aba horizontal, laminado"),
        };
        if (section.Iy > section.Ix && unbracedLength > 0)
        {
            var mcr = Math.PI / unbracedLength * Math.Sqrt(g.E * section.Ix * g.G * section.J);
            var ratio = fy * w / mcr;
            var nominal = ratio <= 1 ? Math.Min((1.92 - 1.17 * Math.Sqrt(ratio)) * fy * w, 1.5 * fy * w) : (0.92 - 0.17 / ratio) * mcr;
            states.Add(Custom("FLT", nominal, "AISC 360-22 F10", root, "Flambagem lateral com torção em torno do eixo de menor inércia",
                "M_cr = π/L_b·√(E·I_x·G·J)", S("M_cr", mcr, "kN·m", "momento crítico")));
        }

        root.Comment = "Por analogia com a mesa do I fletido em relação ao eixo de menor inércia; as abas verticais ficam na linha neutra.";
        return Finish(root, states, 1.5 * w * fy / Nbr8800.GammaA1, moment);
    }

    private static FlexureLimitState TeeLateral(double depth, double iy, double j, double ry, double w, double mpl, SteelGrade g, double lb, bool stemTipCompressed, bool doubleAngle, CalcStep root)
    {
        var fy = g.Fy;
        var e = g.E;
        var item = doubleAngle ? "D.2.4" : "D.2.3";
        var b = 2.3 * depth / lb * Math.Sqrt(iy / j);
        var mcr = 1.95 * e / lb * Math.Sqrt(iy * j) * ((stemTipCompressed ? -b : b) + Math.Sqrt(1 + b * b));
        if (!stemTipCompressed)
        {
            var lr = 1.95 * e * Math.Sqrt(iy * j) / (ry * fy * w) * Math.Sqrt(2.36 * fy / e * depth * w / j + 1);
            return State("FLT", lb / ry, 1.76 * g.RootEOverFy, lr, mpl, fy * w, mcr, item, root, "Flambagem lateral com torção (extremidade livre tracionada)",
                "λ = L_b/r_y; M_cr = 1,95·E/L_b·√(I_y·J)·(B + √(1 + B²)), B = 2,3·d/L_b·√(I_y/J)", S("B", b, "", "parâmetro"));
        }

        double nominal;
        if (!doubleAngle)
        {
            nominal = Math.Min(mcr, fy * w);
        }
        else
        {
            var ratio = fy * w / mcr;
            nominal = ratio <= 1 ? Math.Min((1.92 - 1.17 * Math.Sqrt(ratio)) * fy * w, 1.5 * fy * w) : (0.92 - 0.17 / ratio) * mcr;
        }

        return Custom("FLT", nominal, item, root, "Flambagem lateral com torção (extremidade livre comprimida)",
            "M_cr = 1,95·E/L_b·√(I_y·J)·(−B + √(1 + B²))", S("B", b, "", "parâmetro"), S("M_cr", mcr, "kN·m", "momento crítico"));
    }

    /// <summary>Seção sólida retangular (b × h, h na direção da flexão): FLT pela Tabela D.1 em x; M_pl no eixo de menor inércia (D.2.5).</summary>
    public static FlexureResult SolidRectangle(double width, double depth, SteelGrade g, double unbracedLength, double cb = 1.0, double? moment = null)
    {
        Nbr8800.Positive(width, depth);
        var fy = g.Fy;
        var area = width * depth;
        var w = width * depth * depth / 6;
        var mpl = width * depth * depth / 4 * fy;
        var root = Root("Momento fletor resistente de cálculo, seção sólida retangular", "Tabela D.1");
        var states = new List<FlexureLimitState>();
        if (depth > width && unbracedLength > 0)
        {
            var j = Math.Pow(width, 3) * depth * (1.0 / 3 - 0.21 * width / depth * (1 - Math.Pow(width / depth, 4) / 12));
            var ry = width / Math.Sqrt(12);
            var root2 = Math.Sqrt(j * area);
            var lam = unbracedLength / ry;
            var mr = fy * w;
            states.Add(State("FLT", lam, 0.13 * g.E * root2 / mpl, 2 * g.E * cb * root2 / mr, mpl, mr, 2 * g.E * cb * root2 / lam, "Tabela D.1", root,
                "Flambagem lateral com torção", "λ = L_b/r_y; λ_p = 0,13·E·√(J·A)/M_pl; λ_r = 2·E·C_b·√(J·A)/M_r; M_cr = 2·E·C_b·√(J·A)/λ", S("J", j, "m⁴", "torção de seção retangular"), S("C_b", cb, "", "fator de modificação")));
        }
        else
        {
            states.Add(Custom("Plastificação", mpl, "D.2.5", root, "Plastificação (eixo de menor inércia ou sem FLT)", "M_Rd = M_pl/γ_a1"));
        }

        return Finish(root, states, 1.5 * w * fy / Nbr8800.GammaA1, moment);
    }

    /// <summary>Seção sólida circular (D.2.5): M_pl/γ_a1, limitado por 5.4.2.2.</summary>
    public static FlexureResult SolidCircle(double diameter, SteelGrade g, double? moment = null)
    {
        Nbr8800.Positive(diameter);
        var root = Root("Momento fletor resistente de cálculo, seção sólida circular", "D.2.5");
        var states = new List<FlexureLimitState> { Custom("Plastificação", Math.Pow(diameter, 3) / 6 * g.Fy, "D.2.5", root, "Plastificação", "M_Rd = M_pl/γ_a1, Z = d³/6") };
        return Finish(root, states, 1.5 * Math.PI * Math.Pow(diameter, 3) / 32 * g.Fy / Nbr8800.GammaA1, moment);
    }

    /// <summary>Tubo circular (D.2.6): flambagem local da parede, com D/t até 0,45·E/f_y.</summary>
    public static FlexureResult CircularTube(double diameter, double thickness, SteelGrade g, double? moment = null)
    {
        Nbr8800.Positive(diameter, thickness);
        var fy = g.Fy;
        var e = g.E;
        var dt = diameter / thickness;
        if (dt > 0.45 * e / fy)
            throw new NotSupportedException($"D/t = {dt:0.#} acima de 0,45·E/f_y (D.2.6).");
        var inner = diameter - 2 * thickness;
        var w = Math.PI * (Math.Pow(diameter, 4) - Math.Pow(inner, 4)) / (32 * diameter);
        var z = (Math.Pow(diameter, 3) - Math.Pow(inner, 3)) / 6;
        var lp = 0.07 * e / fy;
        var lr = 0.31 * e / fy;
        var nominal = dt <= lp ? z * fy : dt <= lr ? (0.021 * e / dt + fy) * w : 0.33 * e / dt * w;
        var root = Root("Momento fletor resistente de cálculo, tubo circular", "D.2.6");
        var states = new List<FlexureLimitState>
        {
            Custom("FLP", nominal, "D.2.6", root, "Flambagem local da parede", "λ = D/t; λ_p = 0,07·E/f_y; λ_r = 0,31·E/f_y; M_cr = 0,33·E/(D/t)·W",
                S("λ", dt, "", "D/t"), S("λ_p", lp, "", "plastificação"), S("λ_r", lr, "", "início do escoamento")),
        };
        return Finish(root, states, 1.5 * w * fy / Nbr8800.GammaA1, moment);
    }

    /// <summary>Tubo retangular ou caixão duplamente simétrico fletido em relação a x (D.2.7 e Tabela D.1).</summary>
    /// <param name="s">Seção.</param>
    /// <param name="g">Aço.</param>
    /// <param name="unbracedLength">L_b (m); 0 sem FLT.</param>
    /// <param name="cb">C_b.</param>
    /// <param name="moment">M_Sd (kN·m).</param>
    /// <param name="stiffenerSpacing">a, só para o limite de h/t_w da alma esbelta (E.5.3-b).</param>
    public static FlexureResult Box(BoxSection s, SteelGrade g, double unbracedLength, double cb = 1.0, double? moment = null, double? stiffenerSpacing = null)
    {
        ArgumentNullException.ThrowIfNull(s);
        var fy = g.Fy;
        var e = g.E;
        var sr = ResidualStressRatio * fy;
        var mpl = s.Zx * fy;
        var my = fy * s.W;
        var root = Root(s.Tube ? "Momento fletor resistente de cálculo, tubo retangular" : "Momento fletor resistente de cálculo, seção-caixão", "D.2.7");
        var states = new List<FlexureLimitState>();
        var lw = s.WebFlat / s.Tw;
        var lrw = 5.70 * g.RootEOverFy;
        var slender = lw > lrw;
        var lf = s.FlangeFlat / s.Tf;

        if (slender)
        {
            // Anexo E: escoamento da mesa tracionada (E.6.1) e FLM de caixão (E.6.4); a FLT segue a Tabela D.1.
            var limit = stiffenerSpacing is { } a && a / s.WebFlat <= 1.5 ? 11.7 * g.RootEOverFy : 0.42 * e / fy;
            if (lw > Math.Min(260, limit))
                throw new NotSupportedException($"h/t_w = {lw:0.#} acima do limite de E.5.3-b) ({Math.Min(260, limit):0.#}).");
            var ar = Math.Min(10, 2 * s.WebFlat * s.Tw / (s.B * s.Tf));
            var kpg = Math.Min(1.0, 1 - ar / (1200 + 300 * ar) * (lw - 5.70 * g.RootEOverFy));
            root.Norm = Nbr8800.Ref("E.6.4");
            states.Add(Custom("Escoamento da mesa tracionada", fy * s.W, "E.6.1", root, "Escoamento da mesa tracionada", "M_Rd = W_xt·f_y/γ_a1"));
            var mcrE = 0.90 * kpg * e * 4.0 * s.W / (lf * lf);
            states.Add(Custom("FLM", Math.Min(mcrE, kpg * fy * s.W), "E.6.4", root, "Flambagem local da mesa comprimida (alma esbelta)",
                "M_Rd = M_cr/γ_a1 ≤ M_y/γ_a1; M_cr = 0,90·k_pg·E·k_c·W_xc/λ², k_c = 4,0; a_r = 2·h_c·t_w/A_fc",
                S("k_pg", kpg, "", "redução pela alma esbelta"), S("λ", lf, "", "b/t da mesa")));
        }

        // FLM
        if (!slender)
        {
        var lpf = 1.12 * g.RootEOverFy;
        var lrf = (s.Tube ? 1.40 : 1.49) * g.RootEOverFy;
        double flange;
        if (lf <= lpf)
        {
            flange = mpl;
        }
        else if (lf <= lrf)
        {
            flange = mpl - (mpl - my) * (3.57 * lf * Math.Sqrt(fy / e) - 4.0);
        }
        else
        {
            var plate = new PlateElement("mesa", s.FlangeFlat, s.Tf, s.Tube ? PlateGroup.AA1 : PlateGroup.AA2, TubeWall: s.Tube);
            var (bef, _) = EffectiveWidth(plate, 1.0, g);
            var removed = (s.FlangeFlat - bef) * s.Tf;
            var yTop = s.H - s.Tf / 2;
            var shift = removed * (yTop - s.H / 2) / (s.Area - removed); // a linha neutra desce
            var ief = s.Ix + s.Area * shift * shift - removed * Math.Pow(yTop - (s.H / 2 - shift), 2) - (s.FlangeFlat - bef) * Math.Pow(s.Tf, 3) / 12;
            var wef = ief / (s.H / 2 + shift);
            flange = fy * wef;
        }

        states.Add(Custom("FLM", flange, "D.2.7", root, "Flambagem local da mesa comprimida",
            "λ = b/t; λ_p = 1,12·√(E/f_y); λ_r = " + (s.Tube ? "1,40" : "1,49") + "·√(E/f_y); M = M_pl − (M_pl − f_y·W)·(3,57·λ·√(f_y/E) − 4,0); acima de λ_r, f_y·W_ef",
            S("λ", lf, "", "b/t da mesa"), S("λ_p", lpf, "", "plastificação"), S("λ_r", lrf, "", "início do escoamento")));

        // FLA
        var lpw = 2.42 * g.RootEOverFy;
        var web = lw <= lpw ? mpl : Math.Min(mpl, mpl - (mpl - my) * (0.305 * lw * Math.Sqrt(fy / e) - 0.738));
        states.Add(Custom("FLA", web, "D.2.7", root, "Flambagem local da alma", "λ = h/t_w; λ_p = 2,42·√(E/f_y); λ_r = 5,70·√(E/f_y); M = M_pl − (M_pl − f_y·W)·(0,305·λ·√(f_y/E) − 0,738) ≤ M_pl",
            S("λ", lw, "", "h/t_w"), S("λ_p", lpw, "", "plastificação"), S("λ_r", lrw, "", "início do escoamento")));
        }

        // FLT (Tabela D.1)
        if (unbracedLength > 0)
        {
            var ry = Math.Sqrt(s.Iy / s.Area);
            var root2 = Math.Sqrt(s.J * s.Area);
            var mr = (fy - sr) * s.W;
            var lam = unbracedLength / ry;
            states.Add(State("FLT", lam, 0.13 * e * root2 / mpl, 2 * e * cb * root2 / mr, mpl, mr, 2 * e * cb * root2 / lam, "Tabela D.1", root,
                "Flambagem lateral com torção", "λ = L_b/r_y; λ_p = 0,13·E·√(J·A)/M_pl; λ_r = 2·E·C_b·√(J·A)/M_r; M_cr = 2·E·C_b·√(J·A)/λ", S("C_b", cb, "", "fator de modificação")));
        }

        return Finish(root, states, 1.5 * s.W * fy / Nbr8800.GammaA1, moment);
    }

    // Σ |A·(x − x_p)| das chapas do U: alma (0..t_w, altura d) e duas mesas (t_w..b_f, espessura t_f).
    private static double PlasticAboutY(ISection s, double xp) => StripMoment(0, s.Tw, s.D, xp) + StripMoment(s.Tw, s.Bf, 2 * s.Tf, xp);

    /// <summary>∫ b·|y − eixo| dy de uma faixa de largura b entre y0 e y1 (parcela do módulo plástico).</summary>
    internal static double StripMoment(double y0, double y1, double b, double axis) =>
        axis <= y0 ? b * ((y1 - axis) * (y1 - axis) - (y0 - axis) * (y0 - axis)) / 2
        : axis >= y1 ? b * ((axis - y0) * (axis - y0) - (axis - y1) * (axis - y1)) / 2
        : b * ((axis - y0) * (axis - y0) + (y1 - axis) * (y1 - axis)) / 2;

    private static CalcStep Root(string title, string item) => new()
    {
        Id = "nbr8800.flexao",
        Title = title,
        Formula = "M_Rd = menor entre os estados-limite aplicáveis, limitado a 1,50 · W · f_y / γ_a1",
        Unit = "kN·m",
        Norm = Nbr8800.Ref(item),
    };

    private static FlexureLimitState Custom(string name, double nominal, string item, CalcStep root, string title, string formula, params TrailSymbol[] symbols)
    {
        var resistance = nominal / Nbr8800.GammaA1;
        root.Add(new CalcStep
        {
            Id = "nbr8800.flexao." + name.ToLowerInvariant(),
            Title = $"{title} ({name})",
            Formula = formula,
            Symbols = symbols,
            Value = resistance,
            Unit = "kN·m",
            Norm = Nbr8800.Ref(item),
        });
        return new FlexureLimitState(name, double.NaN, double.NaN, double.NaN, double.NaN, double.NaN, resistance, Nbr8800.Ref(item));
    }

    private static FlexureResult Finish(CalcStep root, List<FlexureLimitState> states, double cap, double? moment)
    {
        var governing = states.MinBy(st => st.Resistance)!;
        var resistance = Math.Min(governing.Resistance, cap);
        var name = resistance < governing.Resistance ? "5.4.2.2" : governing.Name;
        root.Value = resistance;
        root.Title += $": governa {(name == "5.4.2.2" ? "o limite de 5.4.2.2" : name)}";
        root.Verdict = moment is { } m ? Nbr8800.Verdict(m, resistance) : null;
        return new FlexureResult(resistance, name, states, root);
    }
}
