using Reacao.Codes.Trail;
using static Reacao.Codes.Nbr.Nbr8800Compression;

namespace Reacao.Codes.Nbr;

/// <summary>
/// Força cortante resistente de cálculo pela NBR 8800:2024 (5.4.3) nas seções além do I em relação a x
/// (<see cref="Nbr8800Flexure.Shear"/>): tubos retangulares e caixões, T, dupla cantoneira, eixo de menor inércia de
/// I, H e U, e tubos circulares. Unidades: kN e m.
/// </summary>
public static class Nbr8800Shear
{
    /// <summary>Procedimento de 5.4.3.1.1 com λ = h/t_w, k_v e A_w dados (V_pl = 0,60·A_w·f_y, 5.4.3.1.2).</summary>
    internal static ShearResult Generic(double lambda, double kv, double aw, SteelGrade steel, string item, string vplFormula, double? shear)
    {
        var lp = 1.10 * Math.Sqrt(kv * steel.E / steel.Fy);
        var lr = 1.37 * Math.Sqrt(kv * steel.E / steel.Fy);
        var vpl = 0.60 * aw * steel.Fy;
        var resistance = lambda <= lp ? vpl / Nbr8800.GammaA1
            : lambda <= lr ? lp / lambda * vpl / Nbr8800.GammaA1
            : 1.24 * Math.Pow(lp / lambda, 2) * vpl / Nbr8800.GammaA1;
        var step = new CalcStep
        {
            Id = "nbr8800.cortante",
            Title = "Força cortante resistente de cálculo",
            // V_pl pela A_w da tabela (a fórmula da seção fica no significado de A_w), para a conta sair do que o memorial mostra.
            Formula = (lambda <= lp ? "V_Rd = V_pl / γ_a1" : lambda <= lr ? "V_Rd = (λ_p/λ) · V_pl / γ_a1" : "V_Rd = 1,24 · (λ_p/λ)² · V_pl / γ_a1") + ", V_pl = 0,60 · A_w · f_y",
            Symbols = [S("λ", lambda, "", "h/t_w"), S("λ_p", lp, "", "1,10·√(k_v·E/f_y)"), S("λ_r", lr, "", "1,37·√(k_v·E/f_y)"), S("k_v", kv, "", "coeficiente de flambagem"),
                S("A_w", aw, "m²", "área efetiva de cisalhamento (" + vplFormula + ")"), S("f_y", steel.Fy, "kN/m²", "escoamento"), S("V_pl", vpl, "kN", "plastificação por cisalhamento"),
                S("γ_a1", Nbr8800.GammaA1, "", "coeficiente de ponderação"), .. shear is { } vsd ? new[] { S("V_Sd", vsd, "kN", "força cortante de cálculo") } : []],
            Value = resistance,
            Unit = "kN",
            Norm = Nbr8800.Ref(item),
            Verdict = shear is { } v ? Nbr8800.Verdict(v, resistance) : null,
        };
        return new ShearResult(resistance, lambda, lp, lr, step);
    }

    /// <summary>
    /// Seção sólida retangular (barra chata), que 5.4.3 não trata: por analogia com a mesa de 5.4.3.5, a seção inteira
    /// como uma chapa de altura h na direção da força e espessura t, k_v = 1,2 e A_w = h·t (a favor da segurança: as
    /// duas bordas livres têm o menor k_v da norma).
    /// </summary>
    public static ShearResult SolidRectangle(double depth, double width, SteelGrade steel, double? shear = null) =>
        Generic(depth / width, 1.2, depth * width, steel, "5.4.3.5", "V_pl = 0,60 · h·t · f_y (por analogia)", shear);

    /// <summary>Tubo retangular ou caixão (5.4.3.2): k_v = 5,0, h da alma (parte plana no tubo), A_w = 2·h·t_w.</summary>
    public static ShearResult Box(BoxSection s, SteelGrade steel, double? shear = null) =>
        Generic(s.WebFlat / s.Tw, 5.0, 2 * s.WebFlat * s.Tw, steel, "5.4.3.2", "V_pl = 0,60 · 2·h·t_w · f_y", shear);

    /// <summary>Seção T em relação ao eixo perpendicular à alma (5.4.3.3): k_v = 1,2, h = d, A_w = d·t_w, d/t_w ≤ 260.</summary>
    public static ShearResult Tee(TeeSection s, SteelGrade steel, double? shear = null) =>
        Limited(s.D / s.Tw, () => Generic(s.D / s.Tw, 1.2, s.D * s.Tw, steel, "5.4.3.3", "V_pl = 0,60 · d·t_w · f_y", shear));

    /// <summary>Seção T na direção da mesa (5.4.3.5, como uma mesa do I): k_v = 1,2, h = b_f/2, A_w = b_f·t_f.</summary>
    public static ShearResult TeeFlange(TeeSection s, SteelGrade steel, double? shear = null) =>
        Generic(s.Bf / 2 / s.Tf, 1.2, s.Bf * s.Tf, steel, "5.4.3.5", "V_pl = 0,60 · b_f·t_f · f_y", shear);

    /// <summary>Duas cantoneiras em T (5.4.3.4): k_v = 1,2, h = b (aba perpendicular ao eixo de flexão), A_w = 2·b·t.</summary>
    public static ShearResult DoubleAngle(BuiltUpSections.Angle a, SteelGrade steel, double? shear = null) =>
        Limited(a.VerticalLeg / a.Thickness, () => Generic(a.VerticalLeg / a.Thickness, 1.2, 2 * a.VerticalLeg * a.Thickness, steel, "5.4.3.4", "V_pl = 0,60 · 2·b·t · f_y", shear));

    /// <summary>Duas cantoneiras em T na direção das abas horizontais (5.4.3.5, como as mesas do I): k_v = 1,2, h = b, A_w = 2·b·t.</summary>
    public static ShearResult DoubleAngleFlange(BuiltUpSections.Angle a, SteelGrade steel, double? shear = null) =>
        Generic(a.HorizontalLeg / a.Thickness, 1.2, 2 * a.HorizontalLeg * a.Thickness, steel, "5.4.3.5", "V_pl = 0,60 · 2·b·t · f_y", shear);

    /// <summary>
    /// Aba de cantoneira simples na direção da própria aba, que 5.4.3 não trata: como a mesa de 5.4.3.5 e a AISC 360-22
    /// (G3, mesma conta com k_v = 1,2), h = b, t_w = t, A_w = b·t.
    /// </summary>
    public static ShearResult AngleLeg(double leg, double thickness, SteelGrade steel, double? shear = null) =>
        Generic(leg / thickness, 1.2, leg * thickness, steel, "5.4.3.5", "V_pl = 0,60 · b·t · f_y (aba, como AISC 360-22 G3)", shear);

    /// <summary>
    /// I, H e U em relação ao eixo perpendicular às mesas (5.4.3.5): k_v = 1,2, h = b_f/2 no I e no H e b_f no U,
    /// t_w = t_f, A_w = 2·b_f·t_f.
    /// </summary>
    public static ShearResult MinorAxis(ISection s, SteelGrade steel, double? shear = null)
    {
        var h = s.Channel ? s.Bf : s.Bf / 2;
        return Generic(h / s.Tf, 1.2, 2 * s.Bf * s.Tf, steel, "5.4.3.5", "V_pl = 0,60 · 2·b_f·t_f · f_y", shear);
    }

    /// <summary>
    /// Tubo circular (5.4.3.6): V_Rd = 0,5·τ_cr·A_g/γ_a1, τ_cr o maior entre 1,60·E/(√(L_v/D)·(D/t)^(5/4)) e
    /// 0,78·E/(D/t)^(3/2), ambos até 0,60·f_y.
    /// </summary>
    /// <param name="diameter">D.</param>
    /// <param name="thickness">t.</param>
    /// <param name="shearSpan">L_v, entre as seções de cortante máxima e nula.</param>
    /// <param name="steel">Aço.</param>
    /// <param name="shear">V_Sd (kN).</param>
    public static ShearResult CircularTube(double diameter, double thickness, double shearSpan, SteelGrade steel, double? shear = null)
    {
        Nbr8800.Positive(diameter, thickness, shearSpan);
        var dt = diameter / thickness;
        var cap = 0.60 * steel.Fy;
        var t1 = Math.Min(cap, 1.60 * steel.E / (Math.Sqrt(shearSpan / diameter) * Math.Pow(dt, 1.25)));
        var t2 = Math.Min(cap, 0.78 * steel.E / Math.Pow(dt, 1.5));
        var tau = Math.Max(t1, t2);
        var ag = Math.PI * (diameter * diameter - Math.Pow(diameter - 2 * thickness, 2)) / 4;
        var resistance = 0.5 * tau * ag / Nbr8800.GammaA1;
        var step = new CalcStep
        {
            Id = "nbr8800.cortante",
            Title = "Força cortante resistente de cálculo, tubo circular",
            Formula = "V_Rd = 0,5 · τ_cr · A_g / γ_a1; τ_cr = max(1,60·E/(√(L_v/D)·(D/t)^1,25); 0,78·E/(D/t)^1,5) ≤ 0,60·f_y",
            Symbols = new[] { S("D/t", dt, "", "esbeltez da parede"), S("L_v", shearSpan, "m", "cortante máxima a nula"), S("τ_cr", tau, "kN/m²", "tensão crítica"), S("A_g", ag, "m²", "área bruta") },
            Value = resistance,
            Unit = "kN",
            Norm = Nbr8800.Ref("5.4.3.6"),
            Verdict = shear is { } v ? Nbr8800.Verdict(v, resistance) : null,
        };
        return new ShearResult(resistance, dt, double.NaN, double.NaN, step);
    }

    private static ShearResult Limited(double ratio, Func<ShearResult> run) =>
        ratio > 260 ? throw new NotSupportedException($"b/t = {ratio:0.#} acima de 260 (5.4.3.3 e 5.4.3.4).") : run();
}
