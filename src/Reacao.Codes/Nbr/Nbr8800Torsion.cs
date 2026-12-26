using Reacao.Codes.Trail;
using static Reacao.Codes.Nbr.Nbr8800Compression;

namespace Reacao.Codes.Nbr;

/// <summary>
/// Torção pela NBR 8800:2024 (5.5.2): momento de torção resistente de tubos circulares e retangulares (5.5.2.1),
/// interação com força axial, flexão e cortante (5.5.2.2) e verificação por tensões de seções quaisquer (5.5.2.3).
/// Unidades: kN e m.
/// </summary>
public static class Nbr8800Torsion
{
    /// <summary>
    /// Tubo circular (5.5.2.1.2): T_Rd o maior entre 1,23·W_T·E/((D/t)^(5/4)·√(L/D)) e 0,60·W_T·E/(D/t)^(3/2), ambos
    /// até 0,60·W_T·f_y, sobre γ_a1, com W_T = π·(D − t)²·t/2.
    /// </summary>
    public static CalcStep CircularTube(double diameter, double thickness, double length, SteelGrade steel, double? torque = null)
    {
        Nbr8800.Positive(diameter, thickness, length);
        var wt = Math.PI * Math.Pow(diameter - thickness, 2) * thickness / 2;
        var dt = diameter / thickness;
        var cap = 0.60 * wt * steel.Fy;
        var t1 = Math.Min(cap, 1.23 * wt * steel.E / (Math.Pow(dt, 1.25) * Math.Sqrt(length / diameter)));
        var t2 = Math.Min(cap, 0.60 * wt * steel.E / Math.Pow(dt, 1.5));
        var trd = Math.Max(t1, t2) / Nbr8800.GammaA1;
        return Step("Momento de torção resistente, tubo circular", "T_Rd = max(1,23·W_T·E/((D/t)^1,25·√(L/D)); 0,60·W_T·E/(D/t)^1,5) ≤ 0,60·W_T·f_y, sobre γ_a1",
            trd, "5.5.2.1.2", torque, S("W_T", wt, "m³", "π·(D − t)²·t/2"), S("D/t", dt, "", "esbeltez da parede"), S("L", length, "m", "comprimento da barra"));
    }

    /// <summary>
    /// Tubo retangular (5.5.2.1.3) de lados h e b e parede t, com h o maior comprimento plano: escoamento até
    /// 2,45·√(E/f_y), inelástico até 3,07·√(E/f_y) e elástico até 260; W_T = 2·(b − t)·(h − t)·t − 4,5·(4 − π)·t³.
    /// </summary>
    /// <param name="b">Lado externo b.</param>
    /// <param name="h">Lado externo h.</param>
    /// <param name="thickness">t.</param>
    /// <param name="flatLength">Maior comprimento plano dos lados (m); nulo = maior lado menos 3·t.</param>
    /// <param name="steel">Aço.</param>
    /// <param name="torque">T_Sd (kN·m).</param>
    public static CalcStep RectangularTube(double b, double h, double thickness, SteelGrade steel, double? flatLength = null, double? torque = null)
    {
        Nbr8800.Positive(b, h, thickness);
        var wt = 2 * (b - thickness) * (h - thickness) * thickness - 4.5 * (4 - Math.PI) * Math.Pow(thickness, 3);
        var ratio = (flatLength ?? Math.Max(b, h) - 3 * thickness) / thickness;
        var root = steel.RootEOverFy;
        if (ratio > 260)
            throw new NotSupportedException($"h/t = {ratio:0.#} acima de 260 (5.5.2.1.3).");
        var nominal = ratio <= 2.45 * root ? 0.60 * wt * steel.Fy
            : ratio <= 3.07 * root ? 0.60 * wt * steel.Fy * (2.45 * root) / ratio
            : 0.46 * Math.PI * Math.PI * wt * steel.E / (ratio * ratio);
        return Step("Momento de torção resistente, tubo retangular", "T_Rd = 0,60·W_T·f_y/γ_a1; ·(2,45·√(E/f_y))/(h/t) no inelástico; 0,46·π²·W_T·E/(h/t)² no elástico",
            nominal / Nbr8800.GammaA1, "5.5.2.1.3", torque, S("W_T", wt, "m³", "módulo de torção"), S("h/t", ratio, "", "esbeltez do maior lado plano"));
    }

    /// <summary>
    /// Interação de tubos com torção (5.5.2.2): com T_Sd ≤ 0,20·T_Rd a torção é desprezada e vale 5.5.1; acima,
    /// (N_Sd/N_Rd + M_Sd/M_Rd) + (V_Sd/V_Rd + T_Sd/T_Rd)² ≤ 1.
    /// </summary>
    public static CalcStep Interaction(double axialForce, double axialResistance, double moment, double momentResistance, double shear, double shearResistance, double torque, double torqueResistance)
    {
        Nbr8800.Positive(axialResistance, momentResistance, shearResistance, torqueResistance);
        var t = Math.Abs(torque) / torqueResistance;
        if (t <= 0.20)
        {
            var step = Nbr8800Combined.Interaction(axialForce, axialResistance, moment, momentResistance);
            step.Comment = "T_Sd ≤ 0,20·T_Rd: torção desprezada (5.5.2.2).";
            return step;
        }

        var value = Math.Abs(axialForce) / axialResistance + Math.Abs(moment) / momentResistance + Math.Pow(Math.Abs(shear) / shearResistance + t, 2);
        return new CalcStep
        {
            Id = "nbr8800.torcao.interacao",
            Title = "Tubo com torção, força axial, flexão e cortante: interação",
            Formula = "(N_Sd/N_Rd + M_Sd/M_Rd) + (V_Sd/V_Rd + T_Sd/T_Rd)² ≤ 1,0",
            Symbols = new[] { S("N_Sd/N_Rd", Math.Abs(axialForce) / axialResistance, "", "axial"), S("M_Sd/M_Rd", Math.Abs(moment) / momentResistance, "", "flexão"), S("V_Sd/V_Rd", Math.Abs(shear) / shearResistance, "", "cortante"), S("T_Sd/T_Rd", t, "", "torção") },
            Value = value,
            Norm = Nbr8800.Ref("5.5.2.2"),
            Verdict = new TrailVerdict(value <= 1, value),
        };
    }

    /// <summary>
    /// Seção qualquer por tensões elásticas (5.5.2.3): σ_Sd ≤ χ_σ·f_y/γ_a1 e τ_Sd ≤ 0,60·χ_τ·f_y/γ_a1, com χ da curva de
    /// 5.3.3 com λ0 = √(f_y/σ_e) e √(0,60·f_y/τ_e); sem tensão crítica informada, só o escoamento.
    /// </summary>
    /// <param name="normalStress">σ_Sd (kN/m²).</param>
    /// <param name="shearStress">τ_Sd (kN/m²).</param>
    /// <param name="steel">Aço.</param>
    /// <param name="criticalNormal">σ_e, tensão crítica normal (kN/m²).</param>
    /// <param name="criticalShear">τ_e, tensão crítica de cisalhamento (kN/m²).</param>
    public static CalcStep Stresses(double normalStress, double shearStress, SteelGrade steel, double? criticalNormal = null, double? criticalShear = null)
    {
        var ratio = StressRatio(normalStress, shearStress, steel, out var chiN, out var chiT, criticalNormal, criticalShear);
        return new CalcStep
        {
            Id = "nbr8800.torcao.tensoes",
            Title = "Verificação por tensões (seção qualquer com torção)",
            Formula = "σ_Sd ≤ χ·f_y/γ_a1; τ_Sd ≤ 0,60·χ·f_y/γ_a1",
            Symbols = new[] { S("σ_Sd", normalStress, "kN/m²", "tensão normal"), S("τ_Sd", shearStress, "kN/m²", "tensão de cisalhamento"), S("χ_σ", chiN, "", "instabilidade normal"), S("χ_τ", chiT, "", "instabilidade ao cisalhamento") },
            Value = ratio,
            Norm = Nbr8800.Ref("5.5.2.3"),
            Verdict = new TrailVerdict(ratio <= 1, ratio),
        };
    }

    /// <summary>O aproveitamento de <see cref="Stresses"/>, sem montar a trilha, para achar a pior de muitas seções.</summary>
    public static double StressRatio(double normalStress, double shearStress, SteelGrade steel) =>
        StressRatio(normalStress, shearStress, steel, out _, out _, null, null);

    private static double StressRatio(double normalStress, double shearStress, SteelGrade steel, out double chiN, out double chiT, double? criticalNormal, double? criticalShear)
    {
        chiN = criticalNormal is { } se ? Chi(Math.Sqrt(steel.Fy / se)) : 1.0;
        chiT = criticalShear is { } te ? Chi(Math.Sqrt(0.60 * steel.Fy / te)) : 1.0;
        var sigmaRd = chiN * steel.Fy / Nbr8800.GammaA1;
        var tauRd = 0.60 * chiT * steel.Fy / Nbr8800.GammaA1;
        return Math.Max(Math.Abs(normalStress) / sigmaRd, Math.Abs(shearStress) / tauRd);
    }

    private static CalcStep Step(string title, string formula, double value, string item, double? torque, params TrailSymbol[] symbols) => new()
    {
        Id = "nbr8800.torcao",
        Title = title,
        Formula = formula,
        Symbols = symbols,
        Value = value,
        Unit = "kN·m",
        Norm = Nbr8800.Ref(item),
        Verdict = torque is { } t ? Nbr8800.Verdict(t, value) : null,
    };
}
