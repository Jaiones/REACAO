using Reacao.Codes.Trail;
using static Reacao.Codes.Nbr.Nbr8800Compression;

namespace Reacao.Codes.Nbr;

/// <summary>Categorias de detalhe da Tabela H.1.</summary>
public enum FatigueCategory
{
    /// <summary>A.</summary>
    A,

    /// <summary>B.</summary>
    B,

    /// <summary>B'.</summary>
    BPrime,

    /// <summary>C.</summary>
    C,

    /// <summary>D.</summary>
    D,

    /// <summary>E.</summary>
    E,

    /// <summary>E'.</summary>
    EPrime,

    /// <summary>F (cisalhamento em soldas, equação de H.8-b).</summary>
    F,

    /// <summary>G (parafusos e barras rosqueadas tracionados, H.9-b).</summary>
    G,
}

/// <summary>
/// Fadiga pela NBR 8800:2024, Anexo H (numeração impressa H.5 a H.9): faixa admissível de variação de tensões por
/// categoria (Tabela H.1), soldas de penetração parcial e pares de filetes transversais (C' e C''), área efetiva de
/// parafusos e as dispensas de H.6.5 e H.6.6. A categoria do detalhe vem da Tabela H.1 e é escolhida pelo usuário.
/// Unidades: kN e m (as expressões da norma em MPa e mm são convertidas internamente).
/// </summary>
public static class Nbr8800Fatigue
{
    /// <summary>C_f e σ_TH (MPa) da Tabela H.1.</summary>
    public static (double Cf, double Threshold) Parameters(FatigueCategory c) => c switch
    {
        FatigueCategory.A => (250e8, 165),
        FatigueCategory.B => (120e8, 110),
        FatigueCategory.BPrime => (61e8, 83),
        FatigueCategory.C => (44e8, 69),
        FatigueCategory.D => (22e8, 48),
        FatigueCategory.E => (11e8, 31),
        FatigueCategory.EPrime => (3.9e8, 18),
        FatigueCategory.F => (160e10, 55),
        _ => (3.9e8, 48),
    };

    /// <summary>
    /// Faixa admissível σ_SR (kN/m²) para N ciclos: (329·C_f/N)^0,333 ≥ σ_TH nas categorias A a E' e G;
    /// (11·10⁴·C_f/N)^0,167 ≥ σ_TH na F.
    /// </summary>
    public static double AllowableRange(FatigueCategory c, double cycles)
    {
        Nbr8800.Positive(cycles);
        var (cf, th) = Parameters(c);
        var mpa = c == FatigueCategory.F ? Math.Pow(11e4 * cf / cycles, 0.167) : Math.Pow(329 * cf / cycles, 0.333);
        return Math.Max(mpa, th) * 1000;
    }

    /// <summary>
    /// Chapa tracionada com solda de penetração parcial (categoria C', H.8-c-2): σ_SR = R_PJP·(14,4·10¹¹/N)^0,333, com
    /// R_PJP = [1,12 − 1,01·(2a/t_p) + 1,24·(w/t_p)]/t_p^0,167 ≤ 1,0 (mm); com R_PJP = 1,0, categoria C.
    /// </summary>
    public static double PartialPenetrationRange(double cycles, double plateThickness, double unweldedRoot, double filletLeg = 0)
    {
        Nbr8800.Positive(cycles, plateThickness);
        var tp = plateThickness * 1000;
        var r = Math.Min(1.0, (1.12 - 1.01 * (unweldedRoot * 1000 / tp) + 1.24 * (filletLeg * 1000 / tp)) / Math.Pow(tp, 0.167));
        return r >= 1.0 ? AllowableRange(FatigueCategory.C, cycles) : r * Math.Pow(14.4e11 / cycles, 0.333) * 1000;
    }

    /// <summary>
    /// Chapa tracionada ligada só por um par de filetes transversais (categoria C'', H.8-c-3):
    /// R_FIL = (0,103 + 1,24·w/t_p)/t_p^0,167 ≤ 1,0 (mm); com R_FIL = 1,0, categoria C.
    /// </summary>
    public static double FilletPairRange(double cycles, double plateThickness, double filletLeg)
    {
        Nbr8800.Positive(cycles, plateThickness, filletLeg);
        var tp = plateThickness * 1000;
        var r = Math.Min(1.0, (0.103 + 1.24 * filletLeg * 1000 / tp) / Math.Pow(tp, 0.167));
        return r >= 1.0 ? AllowableRange(FatigueCategory.C, cycles) : r * Math.Pow(14.4e11 / cycles, 0.333) * 1000;
    }

    /// <summary>Área efetiva de parafuso ou barra rosqueada (H.9-b): π/4·(d_b − 0,9382·p)², em m², com d_b e p em m.</summary>
    public static double BoltEffectiveArea(double diameter, double pitch) => Math.PI / 4 * Math.Pow(diameter - 0.9382 * pitch, 2);

    /// <summary>
    /// Verificação: dispensada com menos de 20 000 ciclos (H.6.6) ou faixa abaixo de σ_TH (H.6.5); senão Δσ ≤ σ_SR.
    /// Também confere o limite de serviço de H.6.2 (0,66·f_y normal, 0,40·f_y cisalhamento) se a tensão máxima for dada.
    /// </summary>
    /// <param name="range">Δσ, faixa de variação de tensões na combinação frequente de fadiga (kN/m²).</param>
    /// <param name="category">Categoria do detalhe.</param>
    /// <param name="cycles">N, ciclos na vida útil.</param>
    /// <param name="steel">Aço.</param>
    /// <param name="maxStress">Tensão máxima na combinação de fadiga (kN/m²), para H.6.2.</param>
    /// <param name="shear">Verdadeiro se a tensão for de cisalhamento.</param>
    public static CalcStep Check(double range, FatigueCategory category, double cycles, SteelGrade steel, double? maxStress = null, bool shear = false)
    {
        var (_, th) = Parameters(category);
        var limit = Math.Abs(maxStress ?? 0) / ((shear ? 0.40 : 0.66) * steel.Fy);
        var limitOk = limit <= 1;
        var comment = limitOk ? null : $"Tensão máxima acima do limite de H.6.2 ({(shear ? "0,40" : "0,66")}·f_y).";
        if (cycles < 20000 || Math.Abs(range) < th * 1000)
        {
            return new CalcStep
            {
                Id = "nbr8800.fadiga",
                Title = "Fadiga: verificação dispensada",
                Formula = cycles < 20000 ? "N < 20 000 ciclos" : "Δσ < σ_TH",
                Value = Math.Abs(range),
                Unit = "kN/m²",
                Norm = Nbr8800.Ref(cycles < 20000 ? "H.6.6" : "H.6.5"),
                Verdict = new TrailVerdict(limitOk, limit),
                Comment = comment,
            };
        }

        var allowable = AllowableRange(category, cycles);
        var ok = Math.Abs(range) <= allowable && limitOk;
        return new CalcStep
        {
            Id = "nbr8800.fadiga",
            Title = $"Fadiga, categoria {category.ToString().Replace("Prime", "'")}",
            Formula = category == FatigueCategory.F ? "Δσ ≤ σ_SR = (11·10⁴·C_f/N)^0,167 ≥ σ_TH" : "Δσ ≤ σ_SR = (329·C_f/N)^0,333 ≥ σ_TH",
            Symbols = new[] { S("Δσ", Math.Abs(range), "kN/m²", "faixa de variação"), S("σ_SR", allowable, "kN/m²", "faixa admissível"), S("N", cycles, "", "ciclos"), S("σ_TH", th * 1000, "kN/m²", "limite") },
            Value = Math.Abs(range),
            Unit = "kN/m²",
            Norm = Nbr8800.Ref("H.8", "Tabela H.1"),
            Verdict = new TrailVerdict(ok, Math.Max(Math.Abs(range) / allowable, limit)),
            Comment = comment,
        };
    }
}
