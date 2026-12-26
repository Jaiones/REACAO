using Reacao.Codes.Trail;
using static Reacao.Codes.Nbr.Nbr8800Compression;

namespace Reacao.Codes.Nbr;

/// <summary>Resultado da tração.</summary>
/// <param name="Yield">Escoamento da seção bruta (kN).</param>
/// <param name="Rupture">Ruptura da seção líquida efetiva, ou da parte rosqueada (kN).</param>
/// <param name="Resistance">Menor dos dois (kN).</param>
/// <param name="Trail">Trilha.</param>
public sealed record TensionResult(double Yield, double Rupture, double Resistance, CalcStep Trail);

/// <summary>
/// Barras tracionadas pela NBR 8800:2024 (5.2): escoamento da seção bruta e ruptura da seção líquida efetiva
/// (5.2.2), coeficiente C_t (5.2.5), barras redondas rosqueadas (5.2.7 com 6.3.3.1) e chapas ligadas por pino
/// (5.2.6). Unidades: kN e m.
/// </summary>
public static class Nbr8800Tension
{
    /// <summary>Força axial de tração resistente de cálculo (5.2.2).</summary>
    /// <param name="grossArea">A_g.</param>
    /// <param name="netArea">A_n (5.2.4); sem furos, igual a A_g.</param>
    /// <param name="ct">C_t (5.2.5); use os métodos <c>Ct…</c>.</param>
    /// <param name="steel">Aço, com f_u.</param>
    /// <param name="force">N_t,Sd (kN), para a conclusão.</param>
    public static TensionResult Resistance(double grossArea, double netArea, double ct, SteelGrade steel, double? force = null)
    {
        ArgumentNullException.ThrowIfNull(steel);
        Nbr8800.Positive(grossArea, netArea, ct, steel.Fy, steel.Fu);
        if (netArea > grossArea || ct > 1)
            throw new ArgumentException("A_n não pode passar de A_g, nem C_t de 1.");
        var yield = grossArea * steel.Fy / Nbr8800.GammaA1;
        var ae = ct * netArea;
        var rupture = ae * steel.Fu / Nbr8800.GammaA2;
        var root = new CalcStep
        {
            Id = "nbr8800.tracao",
            Title = "Força axial de tração resistente de cálculo",
            Formula = "N_t,Rd = min(A_g · f_y / γ_a1; A_e · f_u / γ_a2), A_e = C_t · A_n",
            Value = Math.Min(yield, rupture),
            Unit = "kN",
            Norm = Nbr8800.Ref("5.2.2"),
            Verdict = force is { } n ? Nbr8800.Verdict(n, Math.Min(yield, rupture)) : null,
            Comment = yield <= rupture ? "Governa o escoamento da seção bruta." : "Governa a ruptura da seção líquida efetiva.",
        };
        if (force is { } nt)
            root.Symbols = [S("N_t,Sd", nt, "kN", "força axial de tração de cálculo")];
        root.Add(new CalcStep
        {
            Id = "nbr8800.tracao.escoamento",
            Title = "Escoamento da seção bruta",
            Formula = "N_t,Rd = A_g · f_y / γ_a1",
            Symbols = new[] { S("A_g", grossArea, "m²", "área bruta"), S("f_y", steel.Fy, "kN/m²", "escoamento"), S("γ_a1", Nbr8800.GammaA1, "", "ponderação") },
            Value = yield,
            Unit = "kN",
            Norm = Nbr8800.Ref("5.2.2-a)"),
        });
        root.Add(new CalcStep
        {
            Id = "nbr8800.tracao.ruptura",
            Title = "Ruptura da seção líquida efetiva",
            Formula = "N_t,Rd = C_t · A_n · f_u / γ_a2",
            Symbols = new[] { S("A_n", netArea, "m²", "área líquida (5.2.4)"), S("C_t", ct, "", "coeficiente de redução (5.2.5)"), S("f_u", steel.Fu, "kN/m²", "ruptura"), S("γ_a2", Nbr8800.GammaA2, "", "ponderação") },
            Value = rupture,
            Unit = "kN",
            Norm = Nbr8800.Ref("5.2.2-b) e 5.2.3"),
        });
        return new TensionResult(yield, rupture, root.Value, root);
    }

    /// <summary>Largura do furo para a área líquida (5.2.4.1-a): dimensão do furo mais 2,0 mm, ou a própria se broqueado.</summary>
    public static double HoleWidth(double holeDimension, bool drilled = false) => drilled ? holeDimension : holeDimension + 0.002;

    /// <summary>
    /// Área líquida (5.2.4.1-b e c): para cada cadeia de furos, b − n·d_h + Σ s²/(4g); vale a menor largura líquida,
    /// vezes a espessura. Em cantoneiras, g entre abas é a soma dos gabaritos menos a espessura (5.2.4.1-d).
    /// </summary>
    /// <param name="grossWidth">Largura bruta (m); na cantoneira, soma das abas menos a espessura.</param>
    /// <param name="thickness">Espessura (m).</param>
    /// <param name="holeWidth">Largura do furo (<see cref="HoleWidth"/>).</param>
    /// <param name="chains">Cadeias: número de furos e os trechos diagonais (s, g).</param>
    public static double NetArea(double grossWidth, double thickness, double holeWidth, params (int Holes, (double S, double G)[] Diagonals)[] chains)
    {
        Nbr8800.Positive(grossWidth, thickness, holeWidth);
        if (chains.Length == 0)
            return grossWidth * thickness;
        var net = chains.Min(c => grossWidth - c.Holes * holeWidth + c.Diagonals.Sum(d => d.S * d.S / (4 * d.G)));
        return Math.Min(grossWidth, net) * thickness;
    }

    /// <summary>C_t só com soldas transversais: A_c/A_g (5.2.5-b).</summary>
    public static double CtTransverseWelds(double connectedArea, double grossArea) => Ratio(connectedArea, grossArea);

    /// <summary>
    /// C_t de seção aberta ligada só por parte dos elementos: 1 − e_c/ℓ_c, não menor que A_c/A_g (5.2.5-c).
    /// </summary>
    public static double CtOpenSection(double eccentricity, double connectionLength, double connectedArea, double grossArea)
    {
        Nbr8800.Positive(eccentricity, connectionLength);
        return Math.Clamp(Math.Max(1 - eccentricity / connectionLength, Ratio(connectedArea, grossArea)), 0, 1);
    }

    /// <summary>C_t de chapa com soldas longitudinais nas duas bordas: 3ℓ_c²/(3ℓ_c² + b²)·(1 − t/(2ℓ_c)) (5.2.5-d).</summary>
    public static double CtPlate(double weldLength, double width, double thickness)
    {
        Nbr8800.Positive(weldLength, width, thickness);
        var l2 = weldLength * weldLength;
        return 3 * l2 / (3 * l2 + width * width) * (1 - thickness / (2 * weldLength));
    }

    /// <summary>C_t de tubo com chapa de ligação: [1 + (e_c/ℓ_c)^3,2]^−10 (5.2.5-e e 5.2.5-f).</summary>
    public static double CtTube(double eccentricity, double connectionLength)
    {
        Nbr8800.Positive(eccentricity, connectionLength);
        return Math.Pow(1 + Math.Pow(eccentricity / connectionLength, 3.2), -10);
    }

    /// <summary>
    /// Barra redonda rosqueada (5.2.7): menor entre o escoamento da seção bruta e a ruptura da rosca,
    /// 0,75·A_b·f_ub/γ_a2 (6.3.2.2 e 6.3.3.1).
    /// </summary>
    public static TensionResult ThreadedRod(double diameter, SteelGrade steel, double? force = null)
    {
        Nbr8800.Positive(diameter);
        var ab = Math.PI * diameter * diameter / 4;
        var r = Resistance(ab, 0.75 * ab, 1, steel, force);
        r.Trail.Id = "nbr8800.tracao.rosqueada";
        r.Trail.Title = "Barra redonda rosqueada";
        r.Trail.Norm = Nbr8800.Ref("5.2.7 e 6.3.3.1");
        r.Trail.Comment = "A área efetiva da rosca é 0,75 da área bruta (6.3.2.2). " + r.Trail.Comment;
        return r;
    }

    /// <summary>
    /// Chapa ligada por pino (5.2.6.1): escoamento da seção bruta, ruptura por tração 2·t·b_ef·f_u/γ_a2, com
    /// b_ef = 2t + 16 mm limitado à distância real à borda, e ruptura por cisalhamento 0,60·A_sf·f_u/γ_a2,
    /// A_sf = 2t·(a + d_p/2). A pressão de contato no pino (6.6) fica com as ligações.
    /// </summary>
    /// <param name="width">Largura b da chapa.</param>
    /// <param name="thickness">t.</param>
    /// <param name="pinDiameter">d_p.</param>
    /// <param name="endDistance">a, da borda do furo à extremidade.</param>
    /// <param name="steel">Aço.</param>
    /// <param name="force">N_t,Sd (kN).</param>
    public static TensionResult PinConnectedPlate(double width, double thickness, double pinDiameter, double endDistance, SteelGrade steel, double? force = null)
    {
        Nbr8800.Positive(width, thickness, pinDiameter, endDistance, steel.Fu);
        var edge = (width - pinDiameter) / 2;
        var bef = Math.Min(2 * thickness + 0.016, edge);
        var yield = width * thickness * steel.Fy / Nbr8800.GammaA1;
        var tension = 2 * thickness * bef * steel.Fu / Nbr8800.GammaA2;
        var shear = 0.60 * 2 * thickness * (endDistance + pinDiameter / 2) * steel.Fu / Nbr8800.GammaA2;
        var rupture = Math.Min(tension, shear);
        var geometryOk = width >= 2 * bef + pinDiameter && endDistance >= 1.33 * bef;
        var resistance = Math.Min(yield, rupture);
        var root = new CalcStep
        {
            Id = "nbr8800.tracao.pino",
            Title = "Chapa ligada por pino",
            Formula = "N_t,Rd = min(A_g·f_y/γ_a1; 2·t·b_ef·f_u/γ_a2; 0,60·2t·(a + d_p/2)·f_u/γ_a2)",
            Symbols = new[] { S("b_ef", bef, "m", "2t + 16 mm, até a borda"), S("t", thickness, "m", "espessura"), S("a", endDistance, "m", "borda do furo à extremidade"), S("d_p", pinDiameter, "m", "pino") },
            Value = resistance,
            Unit = "kN",
            Norm = Nbr8800.Ref("5.2.6.1"),
            Verdict = new TrailVerdict(geometryOk && (force is not { } n || Math.Abs(n) <= resistance), force is { } f ? Math.Abs(f) / resistance : 0),
            Comment = geometryOk ? null : "Geometria fora dos requisitos de 5.2.6.1 (b ≥ 2·b_ef + d_p e a ≥ 1,33·b_ef).",
        };
        return new TensionResult(yield, rupture, resistance, root);
    }

    private static double Ratio(double part, double whole)
    {
        Nbr8800.Positive(part, whole);
        return Math.Min(1, part / whole);
    }
}
