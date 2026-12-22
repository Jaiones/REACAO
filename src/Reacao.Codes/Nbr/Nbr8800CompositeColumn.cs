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
        var delta = c.Area * fyd / npl;
        if (delta is < 0.1 or > 0.9)
            throw new NotSupportedException($"δ = {delta:0.###} fora de 0,1 a 0,9 (M.1.3-d): dimensione como pilar de {(delta < 0.1 ? "concreto (NBR 6118)" : "aço")}.");
        var npr = c.Area * g.Fy + alpha * ac * c.Fck;
        var alphaC = Math.Min(0.45 + 3 * c.Area / (ac + c.Area), 0.9);
        double Ne(bool x, double l) => Math.PI * Math.PI * (g.E * (x ? c.Ix : c.Iy) + alphaC * c.Ec * ConcreteInertia(c, x)) / (l * l);
        var (nex, ney) = (Ne(true, lengthX), Ne(false, lengthY));
        var ne = Math.Min(nex, ney);
        var lambda = Math.Sqrt(npr / ne);
        if (lambda > 2)
            throw new NotSupportedException($"λ_0,m = {lambda:0.##} acima de 2,0 (M.1.3-e).");
        var chi = Nbr8800Compression.Chi(lambda);
        var nrd = chi * npl;
        var root = new CalcStep
        {
            Id = "nbr8800.pilarmisto.compressao",
            Title = "Pilar misto (tubo preenchido): compressão",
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
            Formula = "N_pℓ,Rd = A_a·f_yd + A_c·α·f_ck/γ_c",
            Symbols = new[] { S("A_a", c.Area, "m²", "tubo"), S("A_c", ac, "m²", "concreto"), S("α", alpha, "", c.Circular ? "tubo circular" : "tubo retangular"), S("δ", delta, "", "contribuição do aço, entre 0,1 e 0,9") },
            Value = npl,
            Unit = "kN",
            Norm = Nbr8800.Ref("M.4"),
        });
        root.Add(new CalcStep
        {
            Id = "nbr8800.pilarmisto.lambda",
            Title = "Esbeltez reduzida",
            Formula = "λ_0,m = √(N_p,R/N_e), N_e = π²·(E·I_a + α_c·E_c·I_c)/L², α_c = 0,45 + 3·A_a/(A_c + A_a) ≤ 0,9",
            Symbols = new[] { S("N_p,R", npr, "kN", "com f_y e f_ck"), S("N_e,x", nex, "kN", "eixo x"), S("N_e,y", ney, "kN", "eixo y"), S("α_c", alphaC, "", "tubo preenchido") },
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
        var axial = Axial(c, g, lengthX, lengthY);
        var lambda = axial.Find("nbr8800.pilarmisto.lambda")!;
        var npr = lambda.Symbols[0].Value;
        var ea = g.E * c.Area + c.Ec * ConcreteArea(c);
        var limit = 90 / Math.PI * Math.Sqrt(npr / ea);
        double Creep(double m, double ne, double l) =>
            lambda.Value <= limit || force <= 0 ? 0 : force * (Math.Abs(m) / force + l / 300) * (Math.Exp(0.27 / (ne / force - 0.45)) - 1);
        var (mrx, mry) = (PlasticMoment(c, g, true), PlasticMoment(c, g, false));
        var cx = Creep(momentX, lambda.Symbols[1].Value, lengthX);
        var cy = Creep(momentY, lambda.Symbols[2].Value, lengthY);
        // O L/300 de e_cc é imperfeição: como em M.5.3.2, entra num eixo só, o mais desfavorável.
        var (mccx, mccy) = cx / mrx >= cy / mry ? (cx, 0.0) : (0.0, cy);
        var step = Nbr8800Combined.Interaction(force, axial.Value, Math.Abs(momentX) + mccx, mrx, Math.Abs(momentY) + mccy, mry);
        step.Id = "nbr8800.pilarmisto.interacao";
        step.Title = "Pilar misto (tubo preenchido): flexo-compressão, modelo de cálculo I";
        step.Norm = Nbr8800.Ref("M.5.2");
        if (mccx + mccy > 0)
            step.Comment = $"λ_0,m = {lambda.Value:0.###} > λ_0,lim = {limit:0.###}: momentos com M_cc da retração e fluência (M.3.3), {mccx:0.##} kN·m em x e {mccy:0.##} kN·m em y.";
        step.Add(axial);
        return step;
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
