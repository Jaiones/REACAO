using Reacao.Codes.Trail;
using static Reacao.Codes.Nbr.Nbr8800Compression;

namespace Reacao.Codes.Nbr;

/// <summary>Arranjo das ligações de barra composta comprimida de perfis formados a frio (9.7.5).</summary>
public enum ColdFormedBuiltUpKind
{
    /// <summary>Presilhas (chapas separadoras): cada perfil abaixo da metade da esbeltez máxima do conjunto.</summary>
    Spacers,

    /// <summary>Travejamento em treliça: cada perfil abaixo da esbeltez máxima do conjunto e o travejamento abaixo de 140.</summary>
    Lacing,
}

/// <summary>Barra composta de perfis formados a frio.</summary>
/// <param name="Kind">Presilhas ou travejamento em treliça.</param>
/// <param name="Spacing">Distância entre presilhas ou nós do travejamento (m).</param>
/// <param name="ComponentMinRadius">Raio de giração mínimo de um perfil componente (m).</param>
/// <param name="LacingSlenderness">Esbeltez das barras do travejamento (só para treliça).</param>
public sealed record ColdFormedBuiltUp(ColdFormedBuiltUpKind Kind, double Spacing, double ComponentMinRadius, double? LacingSlenderness = null);

/// <summary>Seções da Tabela 9 da NBR 14762 (k_ℓ da seção completa na compressão centrada).</summary>
public enum LocalBucklingCase
{
    /// <summary>Caso a: U simples e Z simples.</summary>
    PlainChannelOrZ,

    /// <summary>Caso b: U enrijecido, Z enrijecido e cartola.</summary>
    LippedChannelZOrHat,

    /// <summary>Caso c: seção rack.</summary>
    Rack,

    /// <summary>Caso d: tubular retangular com solda de costura contínua.</summary>
    WeldedTube,
}

/// <summary>
/// Dados do método da seção efetiva (9.7.2-b): k_ℓ da seção completa (Tabela 9 ou 10, ou análise de estabilidade) e a
/// largura e a espessura da alma, b_w e t.
/// </summary>
public sealed record EffectiveSectionData(double LocalCoefficient, double WebWidth, double Thickness);

/// <summary>Resultado da compressão pela NBR 14762.</summary>
public sealed record ColdFormedCompressionResult(double Ne, string Mode, double Lambda0, double Chi, double EffectiveArea, double Resistance, bool SlendernessOk, bool? BuiltUpOk, CalcStep Trail);

/// <summary>
/// Perfis formados a frio pela ABNT NBR 14762:2010: compressão centrada com flambagem global (9.7.2), área efetiva pelo
/// método da largura efetiva (9.2.2.1, com σ = χ·fy) ou da seção efetiva (9.7.2-b), flambagem distorcional (9.7.3),
/// limite de esbeltez (9.7.4), barras compostas (9.7.5) e tração (9.6.3). Os comprimentos são os efetivos K·L.
/// Unidades: kN e m.
/// </summary>
public static class Nbr14762
{
    /// <summary>Código da norma.</summary>
    public const string Code = "ABNT NBR 14762";

    /// <summary>Edição.</summary>
    public const string Edition = "2010";

    /// <summary>γ da compressão e da tração no escoamento (9.7.2 e 9.6.2).</summary>
    public const double Gamma = 1.20;

    /// <summary>Limite de KL/r das barras comprimidas (9.7.4).</summary>
    public const double CompressionLimit = 200;

    /// <summary>Limite recomendado de L/r das barras tracionadas, também por perfil componente (9.6.3).</summary>
    public const double TensionLimit = 300;

    /// <summary>Limite da esbeltez das barras do travejamento em treliça (9.7.5-b).</summary>
    public const double LacingLimit = 140;

    /// <summary>Referência a um item.</summary>
    public static NormReference Ref(string item, string? table = null) => new(Code, Edition, item, table);

    /// <summary>Força axial de compressão resistente de cálculo.</summary>
    /// <param name="section">Seção bruta; elementos AA (grupos 1 e 2) usam k = 4,0 e AL usam k = 0,43.</param>
    /// <param name="effectiveLengths">Comprimentos efetivos de flambagem KxLx, KyLy e KzLz.</param>
    /// <param name="steel">Aço.</param>
    /// <param name="builtUp">Dados da barra composta, se houver.</param>
    /// <param name="axialForce">NSd (kN), para a conclusão.</param>
    /// <param name="mse">Quando informado, A_ef pelo método da seção efetiva (9.7.2-b) no lugar do MLE.</param>
    public static ColdFormedCompressionResult Compression(CompressionSection section, UnbracedLengths effectiveLengths, SteelGrade steel, ColdFormedBuiltUp? builtUp = null, double? axialForce = null, EffectiveSectionData? mse = null)
    {
        ArgumentNullException.ThrowIfNull(section);
        ArgumentNullException.ThrowIfNull(effectiveLengths);
        ArgumentNullException.ThrowIfNull(steel);
        var l = effectiveLengths;
        Nbr8800.Positive(section.Area, section.Ix, section.Iy, l.Lx, l.Ly, l.Lz, steel.Fy);
        var root = new CalcStep
        {
            Id = "nbr14762.compressao",
            Title = "Força axial de compressão resistente de cálculo (perfil formado a frio)",
            Formula = "N_c,Rd = χ · A_ef · f_y / γ",
            Unit = "kN",
            Norm = Ref("9.7.2"),
        };

        var nex = Euler(steel.E, section.Ix, l.Lx);
        var ney = Euler(steel.E, section.Iy, l.Ly);
        var nez = Torsional(section, steel, l.Lz);
        (double, string)[] candidates = section.Symmetry switch
        {
            SectionSymmetry.Double => new[] { (nex, "flexão em x"), (ney, "flexão em y"), (nez, "torção") },
            SectionSymmetry.MonoY => new[] { (nex, "flexão em x"), (FlexuralTorsional(ney, nez, section.Y0, section.R0), "flexo-torção") },
            SectionSymmetry.MonoX => new[] { (ney, "flexão em y"), (FlexuralTorsional(nex, nez, section.X0, section.R0), "flexo-torção") },
            _ => new[] { (Cubic(nex, ney, nez, section.X0 / section.R0, section.Y0 / section.R0), "flexo-torção (seção assimétrica)") },
        };
        var (ne, mode) = candidates.MinBy(c => c.Item1);
        root.Add(new CalcStep
        {
            Id = "nbr14762.compressao.ne",
            Title = $"Força axial de flambagem global elástica: governa {mode}",
            Formula = "N_e = menor entre π²EI/(KL)², N_ez e a flexo-torção",
            Symbols = new[] { S("N_ex", nex, "kN", "flexão em x"), S("N_ey", ney, "kN", "flexão em y"), S("N_ez", nez, "kN", "torção"), S("K_xL_x", l.Lx, "m", "comprimento efetivo"), S("K_yL_y", l.Ly, "m", "comprimento efetivo"), S("K_zL_z", l.Lz, "m", "comprimento efetivo") },
            Value = ne,
            Unit = "kN",
            Norm = Ref(section.Symmetry switch { SectionSymmetry.Double => "9.7.2.1", SectionSymmetry.None => "9.7.2.3", _ => "9.7.2.2" }),
        });

        var lambda0 = Math.Sqrt(section.Area * steel.Fy / ne);
        var chi = Chi(lambda0);
        root.Add(new CalcStep
        {
            Id = "nbr14762.compressao.chi",
            Title = "Fator de redução da flambagem global",
            Formula = lambda0 <= 1.5 ? "χ = 0,658^(λ0²), λ0 = √(A·f_y/N_e)" : "χ = 0,877 / λ0², λ0 = √(A·f_y/N_e)",
            Symbols = new[] { S("λ0", lambda0, "", "índice de esbeltez reduzido"), S("A", section.Area, "m²", "área bruta"), S("f_y", steel.Fy, "kN/m²", "escoamento"), S("N_e", ne, "kN", "força de flambagem global elástica") },
            Value = chi,
            Norm = Ref("9.7.2"),
        });

        var aef = mse is null ? EffectiveArea(section, chi * steel.Fy, steel, root) : EffectiveSectionArea(section.Area, chi, steel, mse, root);
        var resistance = chi * aef * steel.Fy / Gamma;
        root.Symbols = new[] { S("χ", chi, "", "fator de redução"), S("A_ef", aef, "m²", "área efetiva (MLE)"), S("f_y", steel.Fy, "kN/m²", "escoamento"), S("γ", Gamma, "", "coeficiente de ponderação") };
        root.Value = resistance;
        root.Verdict = axialForce is { } n ? Nbr8800.Verdict(n, resistance) : null;
        if (axialForce is { } nc)
            root.Symbols = [.. root.Symbols, S("N_c,Sd", nc, "kN", "força axial de compressão de cálculo")];

        var overall = Math.Max(l.Lx / section.Rx, l.Ly / section.Ry);
        var slendernessOk = overall <= CompressionLimit;
        root.Add(new CalcStep
        {
            Id = "nbr14762.compressao.esbeltez",
            Title = "Limitação de esbeltez",
            Formula = "KL/r ≤ 200",
            Value = overall,
            Norm = Ref("9.7.4"),
            Verdict = new TrailVerdict(slendernessOk, overall / CompressionLimit),
        });

        bool? builtUpOk = null;
        if (builtUp is not null)
            builtUpOk = BuiltUp(builtUp, overall, root);

        return new ColdFormedCompressionResult(ne, mode, lambda0, chi, aef, resistance, slendernessOk, builtUpOk, root);
    }

    /// <summary>
    /// k_ℓ da seção completa pela Tabela 9 (compressão centrada), com η = b_f/b_w entre 0,1 e 1,0, D/b_w entre 0,1 e 0,3
    /// (casos b e c) e b_s/b_w entre 0,1 e 0,4 (caso c). Fora do intervalo, recusa: use a Tabela 10 ou análise.
    /// </summary>
    public static double LocalCoefficient(LocalBucklingCase kind, double flangeOverWeb, double lipOverWeb = 0.2, double stiffenerOverWeb = 0.2)
    {
        var n = flangeOverWeb;
        bool In(double x, double lo, double hi) => x >= lo - 1e-12 && x <= hi + 1e-12;
        var ok = In(n, 0.1, 1.0) && kind switch
        {
            LocalBucklingCase.LippedChannelZOrHat => In(lipOverWeb, 0.1, 0.3),
            LocalBucklingCase.Rack => In(lipOverWeb, 0.1, 0.3) && In(stiffenerOverWeb, 0.1, 0.4),
            _ => true,
        };
        if (!ok)
            throw new ArgumentOutOfRangeException(nameof(flangeOverWeb), "Fora dos intervalos da Tabela 9: use a Tabela 10 ou análise de estabilidade.");
        return kind switch
        {
            LocalBucklingCase.PlainChannelOrZ => 4.0 + 3.4 * n + 21.8 * n * n - 174.3 * Math.Pow(n, 3) + 319.9 * Math.Pow(n, 4) - 237.6 * Math.Pow(n, 5) + 63.6 * Math.Pow(n, 6),
            LocalBucklingCase.LippedChannelZOrHat => 6.8 - 5.8 * n + 9.2 * n * n - 6.0 * Math.Pow(n, 3),
            LocalBucklingCase.Rack => 6.5 - 3.0 * n + 2.8 * n * n - 1.6 * Math.Pow(n, 3),
            _ => 6.6 - 5.8 * n + 8.6 * n * n - 5.4 * Math.Pow(n, 3),
        };
    }

    /// <summary>
    /// Área efetiva pelo método da seção efetiva (9.7.2-b): A_ef = A para λp ≤ 0,776; senão A·(1 − 0,15/λp^0,8)/λp^0,8,
    /// com λp = √(χ·A·f_y/N_ℓ) e N_ℓ = k_ℓ·π²·E/[12(1 − ν²)(b_w/t)²]·A.
    /// </summary>
    public static double EffectiveSectionArea(double area, double chi, SteelGrade steel, EffectiveSectionData mse, CalcStep? trail = null)
    {
        ArgumentNullException.ThrowIfNull(mse);
        Nbr8800.Positive(area, chi, mse.LocalCoefficient, mse.WebWidth, mse.Thickness);
        var nl = mse.LocalCoefficient * Math.PI * Math.PI * steel.E / (12 * (1 - 0.09) * Math.Pow(mse.WebWidth / mse.Thickness, 2)) * area;
        var lp = Math.Sqrt(chi * area * steel.Fy / nl);
        var factor = Math.Pow(lp, 0.8);
        var aef = lp <= 0.776 ? area : area * (1 - 0.15 / factor) / factor;
        trail?.Add(new CalcStep
        {
            Id = "nbr14762.compressao.aef",
            Title = "Área efetiva pelo método da seção efetiva",
            Formula = "A_ef = A · (1 − 0,15/λp^0,8) / λp^0,8 para λp > 0,776; λp = √(χ·A·f_y/N_ℓ)",
            Symbols = new[] { S("k_ℓ", mse.LocalCoefficient, "", "flambagem local da seção completa (Tabela 9 ou 10)"), S("N_ℓ", nl, "kN", "flambagem local elástica"), S("λp", lp, "", "esbeltez reduzida local") },
            Value = aef,
            Unit = "m²",
            Norm = Ref("9.7.2-b)", "Tabelas 9 e 10"),
        });
        return aef;
    }

    /// <summary>
    /// Flambagem distorcional (9.7.3): N_c,Rd = χ_dist·A·f_y/γ, χ_dist = 1 para λ_dist ≤ 0,561, senão
    /// (1 − 0,25/λ_dist^1,2)/λ_dist^1,2, com λ_dist = √(A·f_y/N_dist). N_dist vem de análise de estabilidade elástica
    /// (por exemplo, o método das faixas finitas); a norma não dá expressão fechada para a compressão.
    /// </summary>
    public static CalcStep Distortional(double area, double distortionalForce, SteelGrade steel, double? axialForce = null)
    {
        Nbr8800.Positive(area, distortionalForce, steel.Fy);
        var lambda = Math.Sqrt(area * steel.Fy / distortionalForce);
        var factor = Math.Pow(lambda, 1.2);
        var chi = lambda <= 0.561 ? 1.0 : (1 - 0.25 / factor) / factor;
        var resistance = chi * area * steel.Fy / Gamma;
        return new CalcStep
        {
            Id = "nbr14762.compressao.distorcional",
            Title = "Flambagem distorcional",
            Formula = "N_c,Rd = χ_dist · A · f_y / γ; χ_dist = (1 − 0,25/λ_dist^1,2)/λ_dist^1,2 para λ_dist > 0,561",
            Symbols = new[] { S("N_dist", distortionalForce, "kN", "força de flambagem distorcional elástica (análise)"), S("λ_dist", lambda, "", "esbeltez reduzida"), S("χ_dist", chi, "", "fator de redução") },
            Value = resistance,
            Unit = "kN",
            Norm = Ref("9.7.3"),
            Verdict = axialForce is { } n ? Nbr8800.Verdict(n, resistance) : null,
        };
    }

    // Tabela 11: D/bw mínimo para dispensar a distorcional (U e Z enrijecidos). Linhas: bf/bw; colunas: bw/t.
    private static readonly double[] Table11BfBw = { 0.4, 0.6, 0.8, 1.0, 1.2, 1.4, 1.6, 1.8, 2.0 };
    private static readonly double[] Table11BwT = { 50, 100, 125, 200, 250 };
    private static readonly double[,] Table11 =
    {
        { 0.08, 0.04, 0.04, 0.03, 0.02 },
        { 0.15, 0.06, 0.06, 0.04, 0.03 },
        { 0.22, 0.10, 0.08, 0.06, 0.05 },
        { 0.27, 0.12, 0.10, 0.07, 0.06 },
        { 0.27, 0.15, 0.12, 0.07, 0.06 },
        { 0.27, 0.15, 0.12, 0.08, 0.06 },
        { 0.27, 0.15, 0.12, 0.08, 0.07 },
        { 0.27, 0.15, 0.12, 0.08, 0.07 },
        { 0.27, 0.15, 0.12, 0.08, 0.07 },
    };

    /// <summary>
    /// D/b_w mínimo da Tabela 11 para dispensar a flambagem distorcional de U e Z enrijecidos comprimidos, com
    /// interpolação linear; fora da tabela, nulo (não dispensa).
    /// </summary>
    public static double? DistortionalExemptionRatio(double flangeOverWeb, double webOverThickness)
    {
        if (flangeOverWeb < 0.4 || flangeOverWeb > 2.0 || webOverThickness < 50 || webOverThickness > 250)
            return null;
        var (i, u) = Locate(Table11BfBw, flangeOverWeb);
        var (j, v) = Locate(Table11BwT, webOverThickness);
        double At(int r, int c) => Table11[r, c];
        var low = At(i, j) + (At(i, j + 1) - At(i, j)) * v;
        var high = At(i + 1, j) + (At(i + 1, j + 1) - At(i + 1, j)) * v;
        return low + (high - low) * u;

        static (int, double) Locate(double[] axis, double x)
        {
            var k = Math.Min(axis.Length - 2, Array.FindLastIndex(axis, a => a <= x));
            return (k, (x - axis[k]) / (axis[k + 1] - axis[k]));
        }
    }

    /// <summary>Largura efetiva pelo MLE (9.2.2.1) para elemento uniformemente comprimido sob a tensão σ.</summary>
    public static double EffectiveWidth(PlateElement e, double sigma, SteelGrade steel)
    {
        var k = e.Stiffened ? 4.0 : 0.43;
        var lambdaP = e.Width / e.Thickness / (0.95 * Math.Sqrt(k * steel.E / sigma));
        return lambdaP <= 0.673 ? e.Width : e.Width * (1 - 0.22 / lambdaP) / lambdaP;
    }

    private static double EffectiveArea(CompressionSection s, double sigma, SteelGrade steel, CalcStep root)
    {
        var step = root.Add(new CalcStep
        {
            Id = "nbr14762.compressao.aef",
            Title = "Área efetiva pelo método da largura efetiva",
            Formula = "b_ef = b · (1 − 0,22/λp) / λp para λp > 0,673; λp = (b/t) / [0,95 · √(k·E/σ)], σ = χ·f_y",
            Unit = "m²",
            Norm = Ref("9.2.2.1", "Tabelas 5 e 6"),
        });
        var aef = s.Area;
        foreach (var e in s.Elements)
        {
            var bef = EffectiveWidth(e, sigma, steel);
            aef -= (e.Width - bef) * e.Thickness * e.Count;
            step.Add(new CalcStep
            {
                Id = "nbr14762.compressao.bef." + e.Name,
                Title = $"Largura efetiva: {e.Name}",
                Symbols = new[] { S("b", e.Width, "m", "largura plana"), S("t", e.Thickness, "m", "espessura"), S("k", e.Stiffened ? 4.0 : 0.43, "", e.Stiffened ? "AA" : "AL"), S("σ", sigma, "kN/m²", "χ·f_y") },
                Value = bef,
                Unit = "m",
                Norm = Ref("9.2.2.1", e.Stiffened ? "Tabela 5" : "Tabela 6"),
            });
        }

        step.Value = aef;
        return aef;
    }

    private static bool BuiltUp(ColdFormedBuiltUp b, double overall, CalcStep root)
    {
        Nbr8800.Positive(b.Spacing, b.ComponentMinRadius);
        var component = b.Spacing / b.ComponentMinRadius;
        var spacers = b.Kind == ColdFormedBuiltUpKind.Spacers;
        var limit = spacers ? overall / 2 : overall;
        var ok = component < limit;
        var lacingOk = spacers || (b.LacingSlenderness ?? throw new ArgumentException("Travejamento em treliça precisa da esbeltez das barras do travejamento.")) < LacingLimit;
        root.Add(new CalcStep
        {
            Id = "nbr14762.compressao.composta",
            Title = spacers ? "Barra composta com presilhas: esbeltez de cada perfil" : "Barra composta com travejamento em treliça: esbeltez de cada perfil e do travejamento",
            Formula = spacers ? "ℓ/r_min < ½ · (KL/r)max" : "ℓ/r_min < (KL/r)max; esbeltez do travejamento < 140",
            Symbols = new[] { S("ℓ", b.Spacing, "m", "distância entre ligações"), S("r_min", b.ComponentMinRadius, "m", "raio mínimo do perfil"), S("(KL/r)max", overall, "", "esbeltez máxima do conjunto") },
            Value = component,
            Norm = Ref(spacers ? "9.7.5-a)" : "9.7.5-b)"),
            Verdict = new TrailVerdict(ok && lacingOk, component / limit),
            Comment = $"Distância máxima entre ligações: {limit * b.ComponentMinRadius:0.###} m.",
        });
        return ok && lacingOk;
    }

    /// <summary>Esbeltez de barra tracionada, da barra inteira e de cada perfil componente entre ligações (9.6.3).</summary>
    public static CalcStep TensionSlenderness(double length, double radius, double? componentSpacing = null, double? componentRadius = null)
    {
        Nbr8800.Positive(length, radius);
        var value = length / radius;
        if (componentSpacing is { } s && componentRadius is { } r)
            value = Math.Max(value, s / r);
        return new CalcStep
        {
            Id = "nbr14762.tracao.esbeltez",
            Title = "Esbeltez de barra tracionada (recomendação)",
            Formula = "L/r ≤ 300, também para cada perfil componente",
            Value = value,
            Norm = Ref("9.6.3"),
            Verdict = new TrailVerdict(value <= TensionLimit, value / TensionLimit),
        };
    }
}
