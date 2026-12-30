using Reacao.Catalogs.Materials;
using Reacao.Codes.Trail;

namespace Reacao.Codes.Timber;

/// <summary>Classe de carregamento (ABNT NBR 7190-1:2022, 5.8.4.1, Tabela 4), pela ação variável principal da combinação.</summary>
public enum TimberLoadClass
{
    Permanent,
    Long,
    Medium,
    Short,
    Instantaneous,
}

/// <summary>Produto de madeira: define o βc da estabilidade (6.5.5) e o k_mod3 da madeira colada (6.7.4.9). As duas colunas usam os mesmos k_mod1 e k_mod2 (Tabelas 4 e 5).</summary>
public enum TimberProduct
{
    /// <summary>Madeira serrada ou roliça (βc = 0,2).</summary>
    Solid,

    /// <summary>Madeira lamelada colada (MLC, MLCC) ou laminada colada (LVL) (βc = 0,1).</summary>
    Glued,
}

/// <summary>Resistências e módulos de cálculo da madeira (kN/m²) para uma classe, um k_mod e um produto.</summary>
/// <param name="Fc0d">Compressão paralela às fibras, k_mod·f_c0,k/γ_w (6.2.6).</param>
/// <param name="Ft0d">Tração paralela: igual a f_c0,d nas classes da Tabela 2 (6.2.2), da Tabela 3 nas coníferas.</param>
/// <param name="Fmd">Flexão: igual a f_c0,d nas classes da Tabela 2 (6.3.4), da Tabela 3 nas coníferas.</param>
/// <param name="Fvd">Cisalhamento paralelo, k_mod·f_v0,k/1,8.</param>
/// <param name="E005">Módulo característico E_0,05 (5.8.7): 0,7·E_0,med na Tabela 2, da Tabela 3 nas coníferas.</param>
/// <param name="E0ef">Módulo efetivo k_mod·E_0,med, para a estabilidade lateral das vigas (5.8.7).</param>
/// <param name="Fc0k">Resistência característica à compressão, para a esbeltez relativa (6.5.4).</param>
/// <param name="Kmod">k_mod = k_mod1·k_mod2 (5.8.4), vezes k_mod3 na madeira colada (6.7.4.9).</param>
/// <param name="BetaC">βc da curva de estabilidade (6.5.5).</param>
public sealed record TimberStrengths(double Fc0d, double Ft0d, double Fmd, double Fvd, double E005, double E0ef, double Fc0k, double Kmod, double BetaC);

/// <summary>
/// ABNT NBR 7190-1:2022 (estruturas de madeira, critérios de dimensionamento): k_mod, resistências de cálculo e as
/// verificações de barra de 6.3 a 6.5. Unidades: kN e m. As fórmulas são reescritas com os símbolos da norma e o item
/// citado; o texto da norma não é reproduzido.
/// </summary>
public static class Nbr7190
{
    public const string Code = "ABNT NBR 7190-1";
    public const string Edition = "2022";

    /// <summary>γ_w para tensões normais (5.8.5).</summary>
    public const double GammaNormal = 1.4;

    /// <summary>γ_w para tensões de cisalhamento (5.8.5).</summary>
    public const double GammaShear = 1.8;

    /// <summary>k_mod3 = C_e·C_c·C_t (6.7.4.9) da MLC reta com emendas dentadas nas lamelas (C_e = 0,95) e até 38 °C.</summary>
    public const double GluedKmod3 = 0.95;

    /// <summary>Índice de esbeltez máximo de peças comprimidas (6.5.3).</summary>
    public const double MaxSlenderness = 140;

    /// <summary>Índice de esbeltez máximo de peças tracionadas (9.3): L_0 até 50 vezes a dimensão transversal, λ = 50·√12.</summary>
    public static readonly double MaxTensionSlenderness = 50 * Math.Sqrt(12);

    /// <summary>
    /// Área (m²) e espessura (m) mínimas da seção (9.2.1): peça isolada ou cada elemento de peça múltipla, principal (vigas,
    /// pilares, banzos) ou secundária.
    /// </summary>
    public static (double Area, double Thickness) MinSection(bool secondary, bool multiple) => (secondary, multiple) switch
    {
        (false, false) => (50e-4, 0.05),
        (false, true) => (35e-4, 0.025),
        (true, false) => (18e-4, 0.025),
        (true, true) => (18e-4, 0.018),
    };

    public static NormReference Ref(string item, string? table = null) => new(Code, Edition, item, table);

    /// <summary>
    /// Coeficiente de fluência ϕ da madeira serrada, roliça, MLC, MLCC e LVL (8.1, Tabela 20): 0,6 na classe de umidade 1,
    /// 0,8 nas classes 2 e 3 e 2,0 na classe 4.
    /// </summary>
    public static double Creep(int moistureClass) => moistureClass switch
    {
        1 => 0.6,
        2 or 3 => 0.8,
        4 => 2.0,
        _ => throw new ArgumentOutOfRangeException(nameof(moistureClass), moistureClass, "Classe de umidade de 1 a 4."),
    };

    /// <summary>k_mod1 da madeira serrada, roliça, MLC, MLCC e LVL (Tabela 4).</summary>
    public static double Kmod1(TimberLoadClass load) => load switch
    {
        TimberLoadClass.Permanent => 0.60,
        TimberLoadClass.Long => 0.70,
        TimberLoadClass.Medium => 0.80,
        TimberLoadClass.Short => 0.90,
        _ => 1.10,
    };

    /// <summary>k_mod2 pela classe de umidade 1 a 4 (Tabela 5). A MLCC não vale na classe 4.</summary>
    public static double Kmod2(int moistureClass) => moistureClass switch
    {
        1 => 1.00,
        2 => 0.90,
        3 => 0.80,
        4 => 0.70,
        _ => throw new ArgumentOutOfRangeException(nameof(moistureClass), "Classe de umidade de 1 a 4."),
    };

    /// <summary>
    /// f_m,k, f_t0,k e E_0,05 das coníferas (Tabela 3), em MPa; as classes da Tabela 2 (D20 a D60) usam f_c0,d e
    /// 0,7·E_0,med no lugar deles.
    /// </summary>
    private static readonly Dictionary<string, (double Fmk, double Ft0k, double E005)> Structural = new(StringComparer.OrdinalIgnoreCase)
    {
        ["C14"] = (14, 8, 4_700), ["C16"] = (16, 10, 5_400), ["C18"] = (18, 11, 6_000), ["C20"] = (20, 12, 6_400),
        ["C22"] = (22, 13, 6_700), ["C24"] = (24, 14, 7_400), ["C27"] = (27, 16, 7_700), ["C30"] = (30, 18, 8_000),
        ["C35"] = (35, 21, 8_700), ["C40"] = (40, 24, 9_400), ["C45"] = (45, 27, 10_000), ["C50"] = (50, 30, 11_000),
    };

    /// <summary>
    /// Valores de cálculo da classe (6.2.6 e 5.8.7). Na madeira colada as resistências levam também o k_mod3 de 6.7.4.9
    /// (<paramref name="kmod3"/>, ou <see cref="GluedKmod3"/> quando nulo); E_0,ef é só k_mod1·k_mod2·E_0,med (5.8.7).
    /// </summary>
    public static TimberStrengths Strengths(TimberClass timber, TimberLoadClass load, int moistureClass, TimberProduct product, double? kmod3 = null)
    {
        ArgumentNullException.ThrowIfNull(timber);
        var stiffness = Kmod1(load) * Kmod2(moistureClass);
        var kmod = product == TimberProduct.Glued ? stiffness * (kmod3 ?? GluedKmod3) : stiffness;
        var fc0d = kmod * timber.Fc0k / GammaNormal;
        var fvd = kmod * timber.Fv0k / GammaShear;
        var betaC = product == TimberProduct.Solid ? 0.2 : 0.1;
        const double MPa = 1000;
        return Structural.TryGetValue(timber.Name, out var t)
            ? new(fc0d, kmod * t.Ft0k * MPa / GammaNormal, kmod * t.Fmk * MPa / GammaNormal, fvd, t.E005 * MPa, stiffness * timber.E0Mean, timber.Fc0k, kmod, betaC)
            : new(fc0d, fc0d, fc0d, fvd, 0.7 * timber.E0Mean, stiffness * timber.E0Mean, timber.Fc0k, kmod, betaC);
    }

    /// <summary>Esbeltez relativa λ_rel = (λ/π)·√(f_c0,k/E_0,05) (6.5.4).</summary>
    public static double RelativeSlenderness(double lambda, TimberStrengths s) => lambda / Math.PI * Math.Sqrt(s.Fc0k / s.E005);

    /// <summary>Coeficiente k_c da estabilidade (6.5.5): 1 até λ_rel = 0,3.</summary>
    public static double Kc(double lambdaRel, double betaC)
    {
        if (lambdaRel <= 0.3)
            return 1.0;
        var k = 0.5 * (1 + betaC * (lambdaRel - 0.3) + lambdaRel * lambdaRel);
        return 1 / (k + Math.Sqrt(k * k - lambdaRel * lambdaRel));
    }

    /// <summary>
    /// Contraventamento de peça comprimida (6.6.2): F_1d = N_d/150 em cada nó e K_br,1,mín = 2·α_m·π²·E_0,ef·I_2/L_1³, com
    /// α_m = 1 + cos(π/m) da Tabela 9.
    /// </summary>
    /// <param name="compression">N_d, ou a resultante R_cd das tensões de compressão da viga (6.6.3) (kN).</param>
    /// <param name="e0ef">E_0,ef da peça travada (kN/m²).</param>
    /// <param name="inertia">I_2 da peça travada, para a flexão no plano do contraventamento (m⁴).</param>
    /// <param name="spacing">L_1, distância entre os contraventamentos (m).</param>
    /// <param name="intervals">m, número de intervalos L_1 no comprimento da peça (2 ou mais).</param>
    public static (double Force, double Stiffness) Bracing(double compression, double e0ef, double inertia, double spacing, int intervals) =>
        (compression / 150, 2 * (1 + Math.Cos(Math.PI / intervals)) * Math.PI * Math.PI * e0ef * inertia / Math.Pow(spacing, 3));

    /// <summary>
    /// β_M da estabilidade lateral de viga retangular (6.5.6), com β_E = 4 e γ_f = 1,4 como na Tabela 8:
    /// β_M = (4/π)·(β_E/γ_f)·(h/b)^1,5/√(h/b − 0,63).
    /// </summary>
    public static double BetaM(double h, double b)
    {
        var r = h / b;
        return 4 / Math.PI * (4 / 1.4) * Math.Pow(r, 1.5) / Math.Sqrt(r - 0.63);
    }

    /// <summary>Verificação de tensão: σ_d ≤ f_d, com a trilha.</summary>
    public static CalcStep Stress(string id, string title, string formula, string item, double stress, double strength, string symbol, string strengthSymbol, params TrailSymbol[] extra)
    {
        var u = stress / strength;
        return new CalcStep
        {
            Id = id,
            Title = title,
            Formula = formula,
            Symbols = [.. extra, new(symbol, stress, "kN/m²", "tensão de cálculo"), new(strengthSymbol, strength, "kN/m²", "resistência de cálculo")],
            Value = u,
            Norm = Ref(item),
            Verdict = new TrailVerdict(u <= 1 + 1e-12, u),
        };
    }

    /// <summary>
    /// Flexão oblíqua com força normal (6.3.5 a 6.3.7 e 6.5.5): a mais rigorosa de
    /// n + σ_My/f_md + k_M·σ_Mz/f_md e n + k_M·σ_My/f_md + σ_Mz/f_md, onde n é σ_N/f (tração, linear),
    /// (σ_N/f_c0,d)² (flexocompressão) ou σ_N/(k_c·f_c0,d) (estabilidade). <paramref name="axial"/>: os símbolos do termo
    /// axial (tensão e resistência).
    /// </summary>
    public static CalcStep Combined(string id, string title, string item, double axialTerm, string axialFormula, double sMy, double sMz, double fmd, double km,
        params TrailSymbol[] axial)
    {
        var a = axialTerm + sMy / fmd + km * sMz / fmd;
        var b = axialTerm + km * sMy / fmd + sMz / fmd;
        var u = Math.Max(a, b);
        return new CalcStep
        {
            Id = id,
            Title = title,
            Formula = $"{axialFormula} + σ_My,d/f_m,d + k_M·σ_Mz,d/f_m,d ≤ 1 e {axialFormula} + k_M·σ_My,d/f_m,d + σ_Mz,d/f_m,d ≤ 1",
            Symbols =
            [
                // A tensão normal e a resistência do termo axial, para a conta sair do que está impresso.
                .. axial,
                new("σ_My,d", sMy, "kN/m²", "tensão de flexão de M_y"),
                new("σ_Mz,d", sMz, "kN/m²", "tensão de flexão de M_z"),
                new("f_m,d", fmd, "kN/m²", "resistência de cálculo à flexão"),
                new("k_M", km, "", "0,7 na seção retangular, 1,0 nas demais (6.3.5)"),
            ],
            Value = u,
            Norm = Ref(item),
            Verdict = new TrailVerdict(u <= 1 + 1e-12, u),
        };
    }
}
