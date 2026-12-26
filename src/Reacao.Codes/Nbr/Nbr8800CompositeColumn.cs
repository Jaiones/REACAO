using Reacao.Codes.Trail;

namespace Reacao.Codes.Nbr;

/// <summary>
/// Tubo de aço preenchido com concreto, sem armadura (NBR 8800:2024, Anexo M). <see cref="Height"/> (b_1) é a dimensão
/// perpendicular ao eixo x; no tubo circular b_1 = b_2 = D.
/// </summary>
/// <param name="Circular">Tubo circular (b_1 = b_2 = D).</param>
/// <param name="Height">b_1 (m).</param>
/// <param name="Width">b_2 (m).</param>
/// <param name="T">Espessura da parede (m).</param>
/// <param name="CornerRadius">Raio externo dos cantos do tubo retangular (m).</param>
/// <param name="Area">A_a (m²).</param>
/// <param name="Ix">I_a,x (m⁴).</param>
/// <param name="Iy">I_a,y (m⁴).</param>
/// <param name="Zx">Z_a,x (m³).</param>
/// <param name="Zy">Z_a,y (m³).</param>
/// <param name="Fck">f_ck do concreto (kN/m²).</param>
/// <param name="Ec">E_c do concreto (kN/m²).</param>
public sealed record FilledTube(bool Circular, double Height, double Width, double T, double CornerRadius,
    double Area, double Ix, double Iy, double Zx, double Zy, double Fck, double Ec);

/// <summary>Barra longitudinal da armadura do pilar misto: posição a partir do centro da seção (m) e área (m²).</summary>
/// <param name="X">Coordenada na direção da largura b_c (das mesas).</param>
/// <param name="Y">Coordenada na direção da altura h_c (da alma).</param>
public readonly record struct RebarBar(double X, double Y, double Area);

/// <summary>
/// Perfil I totalmente revestido com concreto armado (NBR 8800:2024, Anexo M, Figura M.1-a). O eixo x é o de maior
/// inércia do perfil; <see cref="Hc"/> é a dimensão do concreto paralela à alma e <see cref="Bc"/> a paralela às mesas.
/// </summary>
/// <param name="D">Altura do perfil d (m).</param>
/// <param name="Bf">Largura das mesas b_f (m).</param>
/// <param name="Tf">Espessura das mesas t_f (m).</param>
/// <param name="Tw">Espessura da alma t_w (m).</param>
/// <param name="Area">A_a (m²).</param>
/// <param name="Ix">I_a,x (m⁴).</param>
/// <param name="Iy">I_a,y (m⁴).</param>
/// <param name="Zx">Z_a,x (m³).</param>
/// <param name="Zy">Z_a,y (m³).</param>
/// <param name="Hc">h_c (m).</param>
/// <param name="Bc">b_c (m).</param>
/// <param name="Bars">Armadura longitudinal.</param>
/// <param name="Fck">f_ck do concreto (kN/m²).</param>
/// <param name="Ec">E_c do concreto (kN/m²).</param>
/// <param name="Fys">f_ys da armadura (kN/m²).</param>
/// <param name="Es">E_s da armadura (kN/m²).</param>
public sealed record EncasedI(double D, double Bf, double Tf, double Tw, double Area, double Ix, double Iy, double Zx, double Zy,
    double Hc, double Bc, IReadOnlyList<RebarBar> Bars, double Fck, double Ec, double Fys, double Es);

/// <summary>Pilar misto de tubo preenchido pelo método simplificado do Anexo M (M.3, M.4, M.5.2 e M.5.5).</summary>
public static class Nbr8800CompositeColumn
{
    /// <summary>α de f_cd1 (M.4): 0,95 no tubo circular, 0,85 no retangular; η_c = 1 no tubo preenchido.</summary>
    public static double Alpha(FilledTube c) => c.Circular ? 0.95 : 0.85;

    /// <summary>Área de concreto dentro do tubo (m²).</summary>
    public static double ConcreteArea(FilledTube c)
    {
        var (h, b, ri) = Inner(c);
        return c.Circular ? Math.PI * h * h / 4 : h * b - (4 - Math.PI) * ri * ri;
    }

    /// <summary>I_c do concreto não fissurado (m⁴), em torno de x ou de y.</summary>
    /// <remarks>shortcut: no tubo retangular os cantos arredondados do concreto não são descontados de I_c (erro de menos de 1 % nos tubos do catálogo).</remarks>
    public static double ConcreteInertia(FilledTube c, bool aboutX)
    {
        var (h, b, _) = Inner(c);
        return c.Circular ? Math.PI * Math.Pow(h, 4) / 64 : aboutX ? b * h * h * h / 12 : h * b * b * b / 12;
    }

    /// <summary>
    /// Força axial resistente de cálculo N_Rd = χ·N_pℓ,Rd (M.3.1 e M.4), com λ_0,m pela maior esbeltez dos dois eixos (M.3.2)
    /// e (EI)_e de M.3.4. Confere os limites de M.1.3 (δ, λ_0,m) e a seção compacta (M.1.4.3).
    /// </summary>
    public static CalcStep Axial(FilledTube c, SteelGrade g, double lengthX, double lengthY, double? force = null)
    {
        ArgumentNullException.ThrowIfNull(c);
        Nbr8800.Positive(c.Height, c.Width, c.T, c.Area, c.Ix, c.Iy, c.Fck, c.Ec, lengthX, lengthY);
        Compact(c, g);
        var ac = ConcreteArea(c);
        var alpha = Alpha(c);
        var fyd = g.Fy / Nbr8800.GammaA1;
        var fcd1 = alpha * c.Fck / Nbr8800.GammaC;
        var npl = c.Area * fyd + ac * fcd1;
        var npr = c.Area * g.Fy + alpha * ac * c.Fck;
        var alphaC = Math.Min(0.45 + 3 * c.Area / (ac + c.Area), 0.9);
        double Ne(bool x, double l) => Math.PI * Math.PI * (g.E * (x ? c.Ix : c.Iy) + alphaC * c.Ec * ConcreteInertia(c, x)) / (l * l);
        return AxialStep("tubo preenchido", npl, npr, c.Area * fyd / npl, Ne(true, lengthX), Ne(false, lengthY),
            "N_pℓ,Rd = A_a·f_yd + A_c·α·f_ck/γ_c",
            [S("A_a", c.Area, "m²", "tubo"), S("A_c", ac, "m²", "concreto"), S("α", alpha, "", c.Circular ? "tubo circular" : "tubo retangular")],
            "λ_0,m = √(N_p,R/N_e), N_e = π²·(E·I_a + α_c·E_c·I_c)/L², α_c = 0,45 + 3·A_a/(A_c + A_a) ≤ 0,9",
            S("α_c", alphaC, "", "tubo preenchido"), force);
    }

    /// <summary>N_Rd = χ·N_pℓ,Rd com os limites de δ (M.1.3-d) e de λ_0,m (M.1.3-e), comum às seções do anexo.</summary>
    private static CalcStep AxialStep(string kind, double npl, double npr, double delta, double nex, double ney, string plFormula,
        TrailSymbol[] plSymbols, string neFormula, TrailSymbol alphaC, double? force)
    {
        if (delta is < 0.1 or > 0.9)
            throw new NotSupportedException($"δ = {delta:0.###} fora de 0,1 a 0,9 (M.1.3-d): dimensione como pilar de {(delta < 0.1 ? "concreto (NBR 6118)" : "aço")}.");
        var lambda = Math.Sqrt(npr / Math.Min(nex, ney));
        if (lambda > 2)
            throw new NotSupportedException($"λ_0,m = {lambda:0.##} acima de 2,0 (M.1.3-e).");
        var chi = Nbr8800Compression.Chi(lambda);
        var nrd = chi * npl;
        var root = new CalcStep
        {
            Id = "nbr8800.pilarmisto.compressao",
            Title = $"Pilar misto ({kind}): compressão",
            Formula = "N_Rd = χ · N_pℓ,Rd",
            Symbols = new[] { S("χ", chi, "", "5.3.3 com λ_0,m"), S("N_pℓ,Rd", npl, "kN", "M.4") },
            Value = nrd,
            Unit = "kN",
            Norm = Nbr8800.Ref("M.3.1"),
        };
        root.Add(new CalcStep
        {
            Id = "nbr8800.pilarmisto.npl",
            Title = "Plastificação da seção",
            Formula = plFormula,
            Symbols = plSymbols.Append(S("δ", delta, "", "contribuição do aço, entre 0,1 e 0,9")).ToArray(),
            Value = npl,
            Unit = "kN",
            Norm = Nbr8800.Ref("M.4"),
        });
        root.Add(new CalcStep
        {
            Id = "nbr8800.pilarmisto.lambda",
            Title = "Esbeltez reduzida",
            Formula = neFormula,
            Symbols = new[] { S("N_p,R", npr, "kN", "com f_y e f_ck"), S("N_e,x", nex, "kN", "eixo x"), S("N_e,y", ney, "kN", "eixo y"), alphaC },
            Value = lambda,
            Norm = Nbr8800.Ref("M.3.2"),
        });
        if (force is { } n)
            root.Verdict = new TrailVerdict(n <= nrd, n / nrd);
        return root;
    }

    /// <summary>
    /// M_pℓ,Rd = f_yd·(Z_a − Z_an) + 0,5·f_cd1·(Z_c − Z_cn) (M.5.5.1, M.5.5.4, sem armadura). No tubo circular, as
    /// expressões do retangular com b_1 = b_2 = D e r = D/2 − t, como a norma permite.
    /// </summary>
    public static double PlasticMoment(FilledTube c, SteelGrade g, bool aboutX)
    {
        var (b1, b2) = aboutX ? (c.Height, c.Width) : (c.Width, c.Height);
        var t = c.T;
        var r = c.Circular ? c.Height / 2 - t : Inner(c).Ri;
        var fyd = g.Fy / Nbr8800.GammaA1;
        var fcd1 = Alpha(c) * c.Fck / Nbr8800.GammaC;
        var ac = ConcreteArea(c);
        var hn = ac * fcd1 / (2 * b2 * fcd1 + 4 * t * (2 * fyd - fcd1));
        var zc = (b2 - 2 * t) * Math.Pow(b1 - 2 * t, 2) / 4 - 2.0 / 3 * r * r * r - r * r * (4 - Math.PI) * (b1 / 2 - t - r);
        var zcn = (b2 - 2 * t) * hn * hn;
        var zan = b2 * hn * hn - zcn;
        return fyd * ((aboutX ? c.Zx : c.Zy) - zan) + 0.5 * fcd1 * (zc - zcn);
    }

    /// <summary>
    /// Modelo de cálculo I (M.5.2): interação de 5.5.1.2 com N_Rd de M.3 e M_Rd = M_pℓ,Rd (seção compacta). Quando
    /// λ_0,m passa de λ_0,lim (M.3.3), soma ao momento de cada eixo M_cc = N_Sd·e_cc da retração e fluência, com
    /// m = 0,27/(N_e/N_Sd − 0,45) e M_Sd/N_Sd no lugar de M_Sg/N_Sg.
    /// </summary>
    public static CalcStep Interaction(FilledTube c, SteelGrade g, double lengthX, double lengthY, double force, double momentX, double momentY)
    {
        var ea = g.E * c.Area + c.Ec * ConcreteArea(c);
        return InteractionStep("tubo preenchido", Axial(c, g, lengthX, lengthY), ea, 0.27, PlasticMoment(c, g, true), PlasticMoment(c, g, false),
            lengthX, lengthY, force, momentX, momentY);
    }

    /// <summary>Teto do expoente m de M.3.3 (e^20 ≈ 5·10⁸): só alcançado com N perto ou acima de N_e/0,45.</summary>
    private const double MaxCreepExponent = 20;

    /// <summary>Modelo de cálculo I (M.5.2) com o M_cc de M.3.3; <paramref name="creep"/> é o numerador de m (0,27 ou 1,08).</summary>
    private static CalcStep InteractionStep(string kind, CalcStep axial, double ea, double creep, double mrx, double mry,
        double lengthX, double lengthY, double force, double momentX, double momentY)
    {
        var lambda = axial.Find("nbr8800.pilarmisto.lambda")!;
        var npr = lambda.Symbols[0].Value;
        var limit = 90 / Math.PI * Math.Sqrt(npr / ea);
        // Com N ≥ N_e/0,45 o expoente de M.3.3 troca de sinal e o M_cc caía (achado do sorteio): a barra já passou da
        // flambagem elástica (N_Rd < N_e), então o expoente fica no teto, finito e crescente com N.
        double Creep(double m, double ne, double l) =>
            lambda.Value <= limit || force <= 0 ? 0
                : force * (Math.Abs(m) / force + l / 300) * (Math.Exp(ne / force > 0.45 ? Math.Min(creep / (ne / force - 0.45), MaxCreepExponent) : MaxCreepExponent) - 1);
        var cx = Creep(momentX, lambda.Symbols[1].Value, lengthX);
        var cy = Creep(momentY, lambda.Symbols[2].Value, lengthY);
        // O L/300 de e_cc é imperfeição: como em M.5.3.2, entra num eixo só, o mais desfavorável.
        var (mccx, mccy) = cx / mrx >= cy / mry ? (cx, 0.0) : (0.0, cy);
        var step = Nbr8800Combined.Interaction(force, axial.Value, Math.Abs(momentX) + mccx, mrx, Math.Abs(momentY) + mccy, mry);
        step.Id = "nbr8800.pilarmisto.interacao";
        step.Title = $"Pilar misto ({kind}): flexo-compressão, modelo de cálculo I";
        step.Norm = Nbr8800.Ref("M.5.2");
        if (mccx + mccy > 0)
            step.Comment = $"λ_0,m = {lambda.Value:0.###} > λ_0,lim = {limit:0.###}: momentos com M_cc da retração e fluência (M.3.3), {mccx:0.##} kN·m em x e {mccy:0.##} kN·m em y.";
        step.Add(axial);
        return step;
    }

    /// <summary>A_c do I revestido: b_c·h_c menos o perfil e a armadura (m²).</summary>
    public static double ConcreteArea(EncasedI c) => c.Bc * c.Hc - c.Area - c.Bars.Sum(b => b.Area);

    /// <summary>
    /// Força axial resistente do I totalmente revestido (M.3.1, M.4 com A_s·f_sd e η_c = (40/f_ck)^(1/3) ≤ 1, M.3.4 com
    /// α_c = 0,25 + 3·(A_a + A_s)/A ≤ 0,7), com os limites de M.1.3 (b, d, e, f, g, h).
    /// </summary>
    public static CalcStep Axial(EncasedI c, SteelGrade g, double lengthX, double lengthY, double? force = null)
    {
        ArgumentNullException.ThrowIfNull(c);
        Nbr8800.Positive(c.D, c.Bf, c.Tf, c.Tw, c.Area, c.Ix, c.Iy, c.Hc, c.Bc, c.Fck, c.Ec, c.Fys, c.Es, lengthX, lengthY);
        Limits(c);
        var (ac, aS) = (ConcreteArea(c), c.Bars.Sum(b => b.Area));
        var eta = Eta(c);
        var fyd = g.Fy / Nbr8800.GammaA1;
        var fcd1 = 0.85 * eta * c.Fck / Nbr8800.GammaC;
        var fsd = c.Fys / Nbr8800.GammaS;
        var npl = c.Area * fyd + ac * fcd1 + aS * fsd;
        var npr = c.Area * g.Fy + 0.85 * eta * ac * c.Fck + aS * c.Fys;
        var alphaC = Math.Min(0.25 + 3 * (c.Area + aS) / (c.Bc * c.Hc), 0.7);
        double Ne(bool x, double l) => Math.PI * Math.PI * (g.E * (x ? c.Ix : c.Iy) + alphaC * c.Ec * ConcreteInertia(c, x) + c.Es * BarInertia(c, x)) / (l * l);
        return AxialStep("I revestido", npl, npr, c.Area * fyd / npl, Ne(true, lengthX), Ne(false, lengthY),
            "N_pℓ,Rd = A_a·f_yd + A_c·0,85·η_c·f_ck/γ_c + A_s·f_ys/γ_s",
            [S("A_a", c.Area, "m²", "perfil"), S("A_c", ac, "m²", "concreto"), S("A_s", aS, "m²", "armadura"), S("η_c", eta, "", "(40/f_ck)^(1/3) ≤ 1")],
            "λ_0,m = √(N_p,R/N_e), N_e = π²·(E·I_a + α_c·E_c·I_c + E_s·I_s)/L², α_c = 0,25 + 3·(A_a + A_s)/(A_c + A_a + A_s) ≤ 0,7",
            S("α_c", alphaC, "", "seção totalmente revestida"), force);
    }

    /// <summary>
    /// M_pℓ,Rd = f_yd·(Z_a − Z_an) + 0,5·f_cd1·(Z_c − Z_cn) + f_sd·(Z_s − Z_sn) (M.5.5.1 e M.5.5.3), com a linha neutra na
    /// alma, na mesa ou fora do perfil, e as barras dentro de 2·h_n em A_sn.
    /// </summary>
    public static double PlasticMoment(EncasedI c, SteelGrade g, bool aboutX)
    {
        var fyd = g.Fy / Nbr8800.GammaA1;
        var fcd1 = 0.85 * Eta(c) * c.Fck / Nbr8800.GammaC;
        var fsd = c.Fys / Nbr8800.GammaS;
        var ac = ConcreteArea(c);
        double E(RebarBar b) => Math.Abs(aboutX ? b.Y : b.X);
        var (za, depth, width) = aboutX ? (c.Zx, c.Hc, c.Bc) : (c.Zy, c.Bc, c.Hc);
        var zs = c.Bars.Sum(b => b.Area * E(b));
        var zc = width * depth * depth / 4 - za - zs;
        double hn = 0, zan = 0, asn = 0;
        for (var i = 0; i < 5; i++)
        {
            var top = ac * fcd1 - asn * (2 * fsd - fcd1);
            var k = 2 * fyd - fcd1;
            // Linha neutra na alma, na mesa ou fora do perfil, nessa ordem (M.5.5.3).
            if (aboutX)
            {
                hn = top / (2 * c.Bc * fcd1 + 2 * c.Tw * k);
                zan = c.Tw * hn * hn;
                if (hn > c.D / 2 - c.Tf)
                {
                    hn = (top + (c.Bf - c.Tw) * (c.D - 2 * c.Tf) * k) / (2 * c.Bc * fcd1 + 2 * c.Bf * k);
                    zan = c.Bf * hn * hn - (c.Bf - c.Tw) * Math.Pow(c.D - 2 * c.Tf, 2) / 4;
                }

                if (hn > c.D / 2)
                    (hn, zan) = ((top - c.Area * k) / (2 * c.Bc * fcd1), za);
            }
            else
            {
                hn = top / (2 * c.Hc * fcd1 + 2 * c.D * k);
                zan = c.D * hn * hn;
                if (hn > c.Tw / 2)
                {
                    hn = (top + c.Tw * (2 * c.Tf - c.D) * k) / (2 * c.Hc * fcd1 + 4 * c.Tf * k);
                    zan = 2 * c.Tf * hn * hn + (c.D - 2 * c.Tf) * c.Tw * c.Tw / 4;
                }

                if (hn > c.Bf / 2)
                    (hn, zan) = ((top - c.Area * k) / (2 * c.Hc * fcd1), za);
            }

            var next = c.Bars.Where(b => E(b) < hn).Sum(b => b.Area);
            if (next == asn)
                break;
            asn = next;
        }

        var zsn = c.Bars.Where(b => E(b) < hn).Sum(b => b.Area * E(b));
        var zcn = width * hn * hn - zan - zsn;
        return fyd * (za - zan) + 0.5 * fcd1 * (zc - zcn) + fsd * (zs - zsn);
    }

    /// <summary>Modelo de cálculo I (M.5.2) do I revestido, com m = 1,08/(N_e/N_Sd − 0,45) em M.3.3.</summary>
    public static CalcStep Interaction(EncasedI c, SteelGrade g, double lengthX, double lengthY, double force, double momentX, double momentY)
    {
        var ea = g.E * c.Area + c.Ec * ConcreteArea(c) + c.Es * c.Bars.Sum(b => b.Area);
        return InteractionStep("I revestido", Axial(c, g, lengthX, lengthY), ea, 1.08, PlasticMoment(c, g, true), PlasticMoment(c, g, false),
            lengthX, lengthY, force, momentX, momentY);
    }

    private static double Eta(EncasedI c) => Math.Min(Math.Cbrt(40e3 / c.Fck), 1);

    private static double BarInertia(EncasedI c, bool aboutX) => c.Bars.Sum(b => b.Area * (aboutX ? b.Y * b.Y : b.X * b.X));

    private static double ConcreteInertia(EncasedI c, bool aboutX) =>
        (aboutX ? c.Bc * Math.Pow(c.Hc, 3) : c.Hc * Math.Pow(c.Bc, 3)) / 12 - (aboutX ? c.Ix : c.Iy) - BarInertia(c, aboutX);

    /// <summary>Limites de aplicabilidade de M.1.3 que a seção mostra (dupla simetria da armadura fica com o usuário).</summary>
    private static void Limits(EncasedI c)
    {
        var total = c.Bc * c.Hc;
        var (cy, cx, cover) = ((c.Hc - c.D) / 2, (c.Bc - c.Bf) / 2, Math.Max(c.Bf / 6, 0.04));
        var aS = c.Bars.Sum(b => b.Area);
        string? fail =
            c.Area < 0.01 * total ? $"A_a = {c.Area / total:0.###%} da seção, abaixo de 1 % (M.1.3-b)"
            : aS < 0.004 * (total - c.Area - aS) ? $"A_s = {aS / (total - c.Area - aS):0.###%} do concreto, abaixo de 0,4 % (M.1.3-f)"
            : c.Hc / c.Bc is < 0.2 or > 5 ? $"h_c/b_c = {c.Hc / c.Bc:0.##} fora de 0,2 a 5,0 (M.1.3-g)"
            : cy < cover - 1e-9 || cx < cover - 1e-9 ? $"cobrimentos c_y = {cy * 1000:0.#} mm e c_x = {cx * 1000:0.#} mm, abaixo de {cover * 1000:0.#} mm (M.1.3-h)"
            : c.Bars.Any(b => Math.Abs(b.X) >= c.Bc / 2 || Math.Abs(b.Y) >= c.Hc / 2) ? "barra da armadura fora do concreto"
            : null;
        if (fail is not null)
            throw new NotSupportedException($"I revestido fora do método simplificado: {fail}.");
    }

    private static (double H, double B, double Ri) Inner(FilledTube c) =>
        (c.Height - 2 * c.T, c.Width - 2 * c.T, Math.Max(c.CornerRadius - c.T, 0));

    /// <summary>Seção compacta pela Tabela M.1 (força axial e momento); semicompacta e esbelta ainda não são tratadas.</summary>
    private static void Compact(FilledTube c, SteelGrade g)
    {
        var ratio = g.E / g.Fy;
        if (c.Circular ? c.Height / c.T > 0.09 * ratio : Math.Max(c.Height, c.Width) / c.T > 2.26 * Math.Sqrt(ratio))
            throw new NotSupportedException($"Tubo preenchido não compacto (Tabela M.1): {(c.Circular ? $"D/t = {c.Height / c.T:0.#} > 0,09·E/f_y" : $"b/t = {Math.Max(c.Height, c.Width) / c.T:0.#} > 2,26·√(E/f_y)")}; seções semicompactas e esbeltas ainda não são verificadas.");
    }

    private static TrailSymbol S(string name, double value, string unit, string meaning) => new(name, value, unit, meaning);
}
