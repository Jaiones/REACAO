using Reacao.Codes.Trail;
using static Reacao.Codes.Nbr.Nbr8800Compression;

namespace Reacao.Codes.Nbr;

/// <summary>Seção da terça para a Tabela F.1 da NBR 14762.</summary>
public enum PurlinShape
{
    /// <summary>U enrijecido.</summary>
    Channel,

    /// <summary>Z enrijecido.</summary>
    Z,
}

/// <summary>
/// Casos especiais da NBR 14762:2010: shear lag (9.4), terças com painel na mesa tracionada (Anexo F) e vigas mistas
/// de perfis formados a frio (Anexo G). Unidades: kN e m.
/// </summary>
public static class Nbr14762Special
{
    private static readonly double[] LagRatio = { 6, 8, 10, 12, 14, 16, 18, 20, 25, 30 };
    private static readonly double[] LagFactor = { 0.55, 0.67, 0.73, 0.78, 0.82, 0.86, 0.89, 0.91, 0.96, 1.00 };

    /// <summary>
    /// Fator de redução da largura das mesas por shear lag (9.4, Tabela 7), com interpolação linear em L/b_f0; 1,0 a
    /// partir de 30. Vale para vigas com forças concentradas espaçadas de mais de 2·b_f0. Abaixo de 6, recusa.
    /// </summary>
    public static double ShearLagFactor(double span, double referenceWidth)
    {
        Nbr8800.Positive(span, referenceWidth);
        var r = span / referenceWidth;
        if (r >= 30) return 1.0;
        if (r < 6) throw new ArgumentOutOfRangeException(nameof(span), "L/b_f0 abaixo de 6: fora da Tabela 7.");
        var i = Array.FindLastIndex(LagRatio, x => x <= r);
        return LagFactor[i] + (LagFactor[i + 1] - LagFactor[i]) * (r - LagRatio[i]) / (LagRatio[i + 1] - LagRatio[i]);
    }

    /// <summary>
    /// Terça com a mesa tracionada presa a telha de aço e a comprimida livre (Anexo F): M_Rd = R·W_ef·f_y/1,10, com R da
    /// Tabela F.1, nas condições geométricas de F.1 (b) a (e), (g) e (m); as demais (painel, conectores, traspasse,
    /// apoios) ficam com o projeto e aparecem na trilha.
    /// </summary>
    /// <param name="web">b_w nominal (m).</param>
    /// <param name="flange">b_f nominal (m).</param>
    /// <param name="flangeFlat">Largura plana da mesa (m).</param>
    /// <param name="t">Espessura (m).</param>
    /// <param name="effectiveModulus">W_ef de 9.8.2.1 (m³).</param>
    /// <param name="shape">U ou Z enrijecido.</param>
    /// <param name="continuous">Viga contínua por traspasse (com vãos adjacentes até 1,2 entre si).</param>
    /// <param name="span">Vão (m).</param>
    /// <param name="steel">Aço.</param>
    /// <param name="moment">M_Sd (kN·m), de sucção.</param>
    public static CalcStep PurlinWithPanel(double web, double flange, double flangeFlat, double t, double effectiveModulus, PurlinShape shape, bool continuous, double span, SteelGrade steel, double? moment = null)
    {
        Nbr8800.Positive(web, flange, flangeFlat, t, effectiveModulus, span);
        var problems = new List<string>();
        if (web > 0.292 + 1e-9) problems.Add("b_w > 292 mm");
        if (web / t < 60 || web / t > 170) problems.Add("b_w/t fora de 60 a 170");
        if (web / flange < 2.8 || web / flange > 4.5) problems.Add("b_w/b_f fora de 2,8 a 4,5");
        if (flangeFlat / t < 16 || flangeFlat / t > 43) problems.Add("b/t da mesa fora de 16 a 43");
        if (span >= 10) problems.Add("vão de 10 m ou mais");
        if (steel.Fy > 410e3) problems.Add("f_y acima de 410 MPa");
        if (problems.Count > 0)
            throw new NotSupportedException("Fora das condições do Anexo F (F.1): " + string.Join("; ", problems) + ". Use ensaios ou modelos semi-empíricos (F.2).");

        var mm = web * 1000;
        var r = continuous ? (shape == PurlinShape.Channel ? 0.60 : 0.70)
            : mm <= 165 ? 0.70 : mm <= 216 ? 0.65 : shape == PurlinShape.Z ? 0.50 : 0.40;
        var mrd = r * effectiveModulus * steel.Fy / 1.10;
        return new CalcStep
        {
            Id = "nbr14762.terca",
            Title = "Terça com painel na mesa tracionada (sucção)",
            Formula = "M_Rd = R·W_ef·f_y/1,10",
            Symbols = new[] { S("R", r, "", continuous ? "contínua" : "biapoiada"), S("W_ef", effectiveModulus, "m³", "9.8.2.1") },
            Value = mrd,
            Unit = "kN·m",
            Norm = Nbr14762.Ref("F.1", "Tabela F.1"),
            Verdict = moment is { } m ? Nbr8800.Verdict(m, mrd) : null,
            Comment = "Confirmar no projeto: painel de aço com 0,45 mm e nervuras de 25 mm a até 300 mm; parafusos auto-atarraxantes de 5,5 mm ou rebites de 4,75 mm a até 300 mm; traspasse de 1,5·b_w nas contínuas; mesas travadas nos apoios. Não vale em balanços nem entre o ponto de inflexão e o apoio (F.4).",
        };
    }

    /// <summary>
    /// Viga mista com perfil formado a frio (Anexo G da NBR 14762), momento positivo: processo elástico com a seção
    /// homogeneizada, sem concreto tracionado, com α_E e 3·α_E: M_Rd = min(W_tr,i·f_y/1,10; α_E·W_tr,s·0,85·f_cd).
    /// Exige alma com b_ef = b sob a tensão de escoamento do perfil isolado (λp ≤ 0,673 com ψ = −1).
    /// </summary>
    /// <param name="steel">Perfil I (ou caixão) composto por dois U, como seção I equivalente.</param>
    /// <param name="grade">Aço.</param>
    /// <param name="webFlat">Largura plana de uma alma.</param>
    /// <param name="webThickness">Espessura de uma alma.</param>
    /// <param name="slab">Laje.</param>
    /// <param name="effectiveWidth">Largura efetiva da laje (L.6.2).</param>
    /// <param name="moment">M_Sd (kN·m).</param>
    public static CalcStep CompositePositive(ISection steel, SteelGrade grade, double webFlat, double webThickness, CompositeSlab slab, double effectiveWidth, double? moment = null)
    {
        ArgumentNullException.ThrowIfNull(steel);
        ArgumentNullException.ThrowIfNull(slab);
        var lp = webFlat / webThickness / (0.95 * Math.Sqrt(Nbr14762EffectiveWidth.WebCoefficient(-1) * grade.E / grade.Fy));
        if (lp > 0.673)
            throw new NotSupportedException($"Alma com λp = {lp:0.###} > 0,673: o Anexo G da NBR 14762 exige b_ef = b na alma.");
        var fyd = grade.Fy / 1.10;
        var fcd = slab.Fck / Nbr8800.GammaC;
        var alpha = grade.E / slab.Ec;
        double Mrd(double a)
        {
            var (_, wi, ws) = Nbr8800CompositeBeam.Homogenized(steel, effectiveWidth, slab.Thickness, slab.FormHeight, a);
            return Math.Min(wi * fyd, a * ws * 0.85 * fcd);
        }

        var mrd = Math.Min(Mrd(alpha), Mrd(3 * alpha));
        return new CalcStep
        {
            Id = "nbr14762.mista.positivo",
            Title = "Viga mista com perfil formado a frio: momento positivo (processo elástico)",
            Formula = "M_Rd = min(W_tr,i·f_y/1,10; α_E·W_tr,s·0,85·f_cd), com α_E e 3·α_E",
            Symbols = new[] { S("λp,alma", lp, "", "alma com ψ = −1, até 0,673"), S("α_E", alpha, "", "E/E_c") },
            Value = mrd,
            Unit = "kN·m",
            Norm = Nbr14762.Ref("G.1-a)"),
            Verdict = moment is { } m ? Nbr8800.Verdict(m, mrd) : null,
        };
    }

    /// <summary>
    /// Momento negativo da viga mista de perfil formado a frio contando a armadura (G.1-b): exige λ_dist ≤ 0,561 do perfil
    /// em compressão uniforme (9.7.3).
    /// </summary>
    public static CalcStep NegativeDistortionalCheck(double area, double distortionalForce, SteelGrade grade)
    {
        Nbr8800.Positive(area, distortionalForce);
        var l = Math.Sqrt(area * grade.Fy / distortionalForce);
        return new CalcStep
        {
            Id = "nbr14762.mista.negativo",
            Title = "Viga mista de perfil formado a frio, momento negativo com armadura: distorcional",
            Formula = "λ_dist = √(A·f_y/N_dist) ≤ 0,561",
            Value = l,
            Norm = Nbr14762.Ref("G.1-b)"),
            Verdict = new TrailVerdict(l <= 0.561, l / 0.561),
        };
    }
}
