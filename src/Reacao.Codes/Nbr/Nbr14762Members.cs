using Reacao.Codes.Trail;
using static Reacao.Codes.Nbr.Nbr8800Compression;

namespace Reacao.Codes.Nbr;

/// <summary>Seção para o k_ℓ da Tabela 12 (flexão em relação ao eixo de maior inércia).</summary>
public enum FlexuralLocalCase
{
    /// <summary>Caso a: U simples e Z simples.</summary>
    PlainChannelOrZ,

    /// <summary>Caso b: U enrijecido e Z enrijecido.</summary>
    LippedChannelOrZ,

    /// <summary>Caso c: tubular retangular com solda de costura contínua.</summary>
    WeldedTube,
}

/// <summary>Seção para o momento crítico elástico de 9.8.2.2.</summary>
public enum LateralBucklingShape
{
    /// <summary>Duplamente simétrica ou monossimétrica fletida no eixo de simetria: M_e = C_b·r0·√(N_ey·N_ez).</summary>
    Symmetric,

    /// <summary>Z ponto-simétrica com carga no plano da alma: M_e = 0,5·C_b·r0·√(N_ey·N_ez).</summary>
    PointSymmetricZ,

    /// <summary>Seção fechada (caixão): M_e = C_b·√(N_ey·G·J).</summary>
    Closed,
}

/// <summary>Resultado da flexão de perfil formado a frio.</summary>
public sealed record ColdFormedFlexureResult(double Resistance, string Governing, CalcStep Trail);

/// <summary>
/// Perfis formados a frio pela NBR 14762:2010 além da compressão: tração (9.6), flexão pelo método da seção efetiva
/// (9.8.2.1 a 9.8.2.3), cortante (9.8.3), interação (9.8.4), momento de inércia efetivo (9.8.5), barras compostas em I
/// (9.8.6) e flexão composta (9.9). M_ℓ e M_dist podem vir das Tabelas 12 e 14 ou de faixas finitas
/// (<see cref="Stability.FiniteStrip.BendingMoments"/>). Unidades: kN e m.
/// </summary>
public static class Nbr14762Members
{
    /// <summary>
    /// Tração (9.6.2): escoamento da seção bruta (γ = 1,10), ruptura fora da ligação (γ = 1,35) e ruptura na ligação com
    /// C_t (γ = 1,65).
    /// </summary>
    public static CalcStep Tension(double area, double netAreaOutside, double netAreaConnection, double ct, SteelGrade steel, double? force = null)
    {
        Nbr8800.Positive(area, netAreaOutside, netAreaConnection, ct, steel.Fy, steel.Fu);
        var a = area * steel.Fy / 1.10;
        var b = netAreaOutside * steel.Fu / 1.35;
        var c = ct * netAreaConnection * steel.Fu / 1.65;
        var r = Math.Min(a, Math.Min(b, c));
        return new CalcStep
        {
            Id = "nbr14762.tracao",
            Title = "Força axial de tração resistente de cálculo (perfil formado a frio)",
            Formula = "N_t,Rd = min(A·f_y/1,10; A_n0·f_u/1,35; C_t·A_n·f_u/1,65)",
            Symbols = [S("escoamento", a, "kN", "seção bruta"), S("ruptura fora", b, "kN", "seção líquida fora da ligação"), S("ruptura na ligação", c, "kN", "C_t·A_n"), S("C_t", ct, "", "9.6.2"),
                S("A", area, "m²", "área bruta"), S("A_n0", netAreaOutside, "m²", "área líquida fora da ligação"), S("A_n", netAreaConnection, "m²", "área líquida na ligação"), S("f_y", steel.Fy, "kN/m²", "escoamento"), S("f_u", steel.Fu, "kN/m²", "ruptura"),
                .. force is { } nt ? new[] { S("N_t,Sd", nt, "kN", "força axial de tração de cálculo") } : []],
            Value = r,
            Unit = "kN",
            Norm = Nbr14762.Ref("9.6.2"),
            Verdict = force is { } n ? Nbr8800.Verdict(n, r) : null,
        };
    }

    /// <summary>Área líquida na ligação (9.6.2): 0,9·(A − n_f·d_f·t + Σ t·s²/(4g)).</summary>
    public static double NetArea(double area, int holes, double holeWidth, double thickness, params (double S, double G)[] diagonals) =>
        0.9 * (area - holes * holeWidth * thickness + diagonals.Sum(d => thickness * d.S * d.S / (4 * d.G)));

    /// <summary>C_t de chapa parafusada (9.6.2-1): 2,5·d/g (uma seção), 0,5 + 1,25·d/g (dois), 0,67 + 0,83·d/g (três), 0,75 + 0,625·d/g (quatro ou mais), até 1,0.</summary>
    public static double CtBoltedPlate(int boltsInLine, double boltDiameter, double gauge)
    {
        Nbr8800.Positive(boltsInLine, boltDiameter, gauge);
        var r = boltDiameter / gauge;
        return Math.Min(1.0, boltsInLine switch { 1 => 2.5 * r, 2 => 0.5 + 1.25 * r, 3 => 0.67 + 0.83 * r, _ => 0.75 + 0.625 * r });
    }

    /// <summary>C_t de chapa com soldas longitudinais nas duas bordas (9.6.2-2): 0,75, 0,87 ou 1,0 conforme L/b.</summary>
    public static double CtWeldedPlate(double weldLength, double width)
    {
        Nbr8800.Positive(weldLength, width);
        if (weldLength < width) throw new ArgumentException("Solda longitudinal menor que a largura da chapa.");
        return weldLength < 1.5 * width ? 0.75 : weldLength < 2 * width ? 0.87 : 1.0;
    }

    /// <summary>
    /// C_t de perfil com nem todos os elementos ligados (9.6.2-3 e 4): 1 − 1,2·x/L (cantoneiras e U parafusados,
    /// cantoneiras soldadas), entre 0,4 e 0,9; ou 1 − 0,36·x/L (U soldado), entre 0,5 e 0,9. Abaixo do mínimo, a ligação
    /// não é permitida.
    /// </summary>
    public static double CtProfile(double eccentricity, double connectionLength, bool weldedChannel = false)
    {
        Nbr8800.Positive(eccentricity, connectionLength);
        var ct = weldedChannel ? 1 - 0.36 * eccentricity / connectionLength : 1 - 1.2 * eccentricity / connectionLength;
        var min = weldedChannel ? 0.5 : 0.4;
        if (ct < min) throw new ArgumentException($"C_t = {ct:0.###} abaixo de {min}: ligação não permitida (9.6.2).");
        return Math.Min(0.9, ct);
    }

    /// <summary>k_ℓ da Tabela 12 (flexão em relação ao eixo de maior inércia), η = b_f/b_w e μ = D/b_w.</summary>
    public static double LocalCoefficient(FlexuralLocalCase kind, double eta, double mu = 0.2)
    {
        switch (kind)
        {
            case FlexuralLocalCase.PlainChannelOrZ:
                Range(eta, 0.1, 1.0);
                return Math.Pow(eta, -1.843);
            case FlexuralLocalCase.WeldedTube:
                Range(eta, 0.1, 1.0);
                return 14.5 + 178 * eta - 602 * eta * eta + 649 * Math.Pow(eta, 3) - 234 * Math.Pow(eta, 4);
            default:
                Range(eta, 0.2, 1.0);
                Range(mu, 0.1, 0.3);
                var a = 81 - 730 * eta + 4261 * eta * eta - 12304 * Math.Pow(eta, 3) + 17919 * Math.Pow(eta, 4) - 12796 * Math.Pow(eta, 5) + 3574 * Math.Pow(eta, 6);
                var b = mu <= 0.2 || eta > 0.6 ? 0 : 320 - 2788 * eta + 13458 * eta * eta - 27667 * Math.Pow(eta, 3) + 19167 * Math.Pow(eta, 4);
                return a - b * (mu - 0.2);
        }

        static void Range(double x, double lo, double hi)
        {
            if (x < lo - 1e-12 || x > hi + 1e-12)
                throw new ArgumentOutOfRangeException(nameof(x), $"Fora do intervalo da Tabela 12 ({lo} a {hi}).");
        }
    }

    /// <summary>M_ℓ = k_ℓ·π²·E/(12·(1 − ν²)·(b_w/t)²)·W_c (9.8.2.1).</summary>
    public static double LocalMoment(double kl, double webWidth, double thickness, double wc, double e = 200e6) =>
        kl * Math.PI * Math.PI * e / (12 * (1 - 0.09) * Math.Pow(webWidth / thickness, 2)) * wc;

    /// <summary>
    /// Momento de flambagem lateral com torção elástico (9.8.2.2) com K·L = L e a carga no centro de torção.
    /// </summary>
    public static double ElasticLateralMoment(CompressionSection s, double ly, double lz, SteelGrade steel, LateralBucklingShape shape, double cb = 1.0)
    {
        ArgumentNullException.ThrowIfNull(s);
        var ney = Euler(steel.E, s.Iy, ly);
        if (shape == LateralBucklingShape.Closed)
            return cb * Math.Sqrt(ney * steel.G * s.J);
        var nez = Torsional(s, steel, lz);
        return (shape == LateralBucklingShape.PointSymmetricZ ? 0.5 : 1.0) * cb * s.R0 * Math.Sqrt(ney * nez);
    }

    /// <summary>
    /// Momento de flambagem lateral com torção elástico da seção monossimétrica fletida em torno do eixo perpendicular ao
    /// de simetria (9.8.2.2 e Anexo E, E.2): M_e = C_s·N_ex·[j + C_s·√(j² + r0²·N_ez/N_ex)]/C_m, com K·L = L. Aqui o eixo de
    /// simetria é o y de <paramref name="s"/> (<see cref="SectionSymmetry.MonoY"/>), então N_ex do anexo usa s.Iy.
    /// </summary>
    /// <param name="j">Parâmetro j de E.2.1 (m).</param>
    /// <param name="compressionOnShearCenterSide">C_s = +1 quando o momento comprime o lado do centro de torção.</param>
    /// <param name="cm">C_m = 0,6 − 0,4·M1/M2; 1,0 (o maior valor) fica a favor da segurança.</param>
    public static double MonosymmetricLateralMoment(CompressionSection s, double ly, double lz, SteelGrade steel, double j, bool compressionOnShearCenterSide, double cm = 1.0)
    {
        ArgumentNullException.ThrowIfNull(s);
        var nex = Euler(steel.E, s.Iy, ly);
        var nez = Torsional(s, steel, lz);
        var cs = compressionOnShearCenterSide ? 1.0 : -1.0;
        return cs * nex * (j + cs * Math.Sqrt(j * j + s.R0 * s.R0 * nez / nex)) / cm;
    }

    /// <summary>
    /// Parâmetro j do U simples (c_m = 0) e do U enrijecido (Anexo E, E.2.1 com β_w, β_f e β_ℓ de E.2.1.1 e E.2.1.2 a e b),
    /// pela linha média: a_m alma, b_m mesa, c_m enrijecedor, t espessura e I_y a inércia em torno do eixo perpendicular ao
    /// de simetria (o eixo paralelo à alma).
    /// </summary>
    public static double ChannelJ(double am, double bm, double cm, double t, double iy)
    {
        Nbr8800.Positive(am, bm, t, iy);
        var xm = bm * (bm + 2 * cm) / (am + 2 * bm + 2 * cm);
        var x0 = bm * (3 * am * am * bm + cm * (6 * am * am - 8 * cm * cm))
            / (am * am * am + 6 * am * am * bm + cm * (8 * cm * cm - 12 * am * cm + 6 * am * am)) + xm;
        var d = bm - xm;
        var betaW = -(t * xm * am * am * am / 12 + t * Math.Pow(xm, 3) * am);
        var betaF = t / 2 * (Math.Pow(d, 4) - Math.Pow(xm, 4)) + t * am * am / 4 * (d * d - xm * xm);
        var betaL = cm == 0 ? 0 : 2 * cm * t * Math.Pow(d, 3) + 2.0 / 3 * t * d * (Math.Pow(am / 2, 3) - Math.Pow(am / 2 - cm, 3));
        return (betaW + betaF + betaL) / (2 * iy) + x0;
    }

    /// <summary>
    /// Parâmetro j da cartola (Anexo E, E.2.1 com β_w, β_f e β_ℓ de E.2.1.1 e E.2.1.2 c), pela linha média: a_m mesa entre
    /// as almas, b_m alma, c_m aba, t espessura e I_y a inércia em torno do eixo perpendicular ao de simetria.
    /// </summary>
    public static double HatJ(double am, double bm, double cm, double t, double iy)
    {
        Nbr8800.Positive(am, bm, t, iy);
        var xm = bm * (bm + 2 * cm) / (am + 2 * bm + 2 * cm);
        var x0 = bm * (3 * am * am * bm + cm * (6 * am * am - 8 * cm * cm))
            / (am * am * am + 6 * am * am * bm + cm * (8 * cm * cm + 12 * am * cm + 6 * am * am)) + xm;
        var d = bm - xm;
        var betaW = -(t * xm * am * am * am / 12 + t * Math.Pow(xm, 3) * am);
        var betaF = t / 2 * (Math.Pow(d, 4) - Math.Pow(xm, 4)) + t * am * am / 4 * (d * d - xm * xm);
        var betaL = 2 * cm * t * Math.Pow(d, 3) + 2.0 / 3 * t * d * (Math.Pow(am / 2 + cm, 3) - Math.Pow(am / 2, 3));
        return (betaW + betaF + betaL) / (2 * iy) + x0;
    }

    /// <summary>
    /// Momento fletor resistente de cálculo (9.8.2) pelo MSE: início de escoamento da seção efetiva, FLT com χ_FLT e, se
    /// houver M_dist, a distorcional. γ = 1,10.
    /// </summary>
    /// <param name="w">W da fibra que escoa primeiro (seção bruta).</param>
    /// <param name="wc">W_c da fibra comprimida (seção bruta).</param>
    /// <param name="localMoment">M_ℓ (Tabela 12 ou faixas finitas).</param>
    /// <param name="lateralMoment">M_e (nulo se contida lateralmente).</param>
    /// <param name="distortionalMoment">M_dist (nulo se dispensada pela Tabela 14 ou sem o modo).</param>
    /// <param name="steel">Aço.</param>
    /// <param name="moment">M_Sd (kN·m).</param>
    public static ColdFormedFlexureResult Flexure(double w, double wc, double localMoment, double? lateralMoment, double? distortionalMoment, SteelGrade steel, double? moment = null)
    {
        Nbr8800.Positive(w, wc, localMoment, steel.Fy);
        var fy = steel.Fy;
        var root = new CalcStep { Id = "nbr14762.flexao", Title = "Momento fletor resistente de cálculo (perfil formado a frio)", Formula = "M_Rd = menor entre 9.8.2.1, 9.8.2.2 e 9.8.2.3", Unit = "kN·m", Norm = Nbr14762.Ref("9.8.2") };
        var results = new List<(string Name, double Value)>();

        var lp = Math.Sqrt(w * fy / localMoment);
        var wef = Reduced(w, lp);
        results.Add(("escoamento da seção efetiva", wef * fy / 1.10));
        root.Add(new CalcStep
        {
            Id = "nbr14762.flexao.escoamento",
            Title = "Início de escoamento da seção efetiva (MSE)",
            Formula = "M_Rd = W_ef·f_y/1,10; W_ef = W·(1 − 0,22/λp)/λp para λp > 0,673, λp = √(W·f_y/M_ℓ)",
            Symbols = new[] { S("M_ℓ", localMoment, "kN·m", "flambagem local elástica"), S("λp", lp, "", "esbeltez local"), S("W_ef", wef, "m³", "módulo efetivo"), S("W", w, "m³", "módulo da seção bruta"), S("f_y", fy, "kN/m²", "escoamento") },
            Value = results[^1].Value,
            Unit = "kN·m",
            Norm = Nbr14762.Ref("9.8.2.1-b)"),
        });

        if (lateralMoment is { } me)
        {
            Nbr8800.Positive(me);
            var l0 = Math.Sqrt(wc * fy / me);
            var chi = l0 <= 0.6 ? 1.0 : l0 < 1.336 ? 1.11 * (1 - 0.278 * l0 * l0) : 1 / (l0 * l0);
            var lpc = Math.Sqrt(chi * wc * fy / localMoment);
            var wcef = Reduced(wc, lpc);
            results.Add(("FLT", chi * wcef * fy / 1.10));
            root.Add(new CalcStep
            {
                Id = "nbr14762.flexao.flt",
                Title = "Flambagem lateral com torção",
                Formula = "M_Rd = χ_FLT·W_c,ef·f_y/1,10; λ0 = √(W_c·f_y/M_e); W_c,ef pelo MSE com λp = √(χ_FLT·W_c·f_y/M_ℓ)",
                Symbols = new[] { S("M_e", me, "kN·m", "FLT elástica"), S("λ0", l0, "", "esbeltez"), S("χ_FLT", chi, "", "redução"), S("W_c,ef", wcef, "m³", "módulo efetivo comprimido"), S("W_c", wc, "m³", "módulo da fibra comprimida (bruta)"), S("f_y", fy, "kN/m²", "escoamento") },
                Value = results[^1].Value,
                Unit = "kN·m",
                Norm = Nbr14762.Ref("9.8.2.2"),
            });
        }

        if (distortionalMoment is { } md)
        {
            Nbr8800.Positive(md);
            var ld = Math.Sqrt(w * fy / md);
            var chi = ld <= 0.673 ? 1.0 : (1 - 0.22 / ld) / ld;
            results.Add(("distorcional", chi * w * fy / 1.10));
            root.Add(new CalcStep
            {
                Id = "nbr14762.flexao.distorcional",
                Title = "Flambagem distorcional",
                Formula = "M_Rd = χ_dist·W·f_y/1,10; χ_dist = (1 − 0,22/λ_dist)/λ_dist para λ_dist > 0,673, λ_dist = √(W·f_y/M_dist)",
                Symbols = new[] { S("M_dist", md, "kN·m", "distorcional elástica"), S("λ_dist", ld, "", "esbeltez"), S("χ_dist", chi, "", "redução"), S("W", w, "m³", "módulo da seção bruta"), S("f_y", fy, "kN/m²", "escoamento") },
                Value = results[^1].Value,
                Unit = "kN·m",
                Norm = Nbr14762.Ref("9.8.2.3"),
            });
        }

        var (name, value) = results.MinBy(r => r.Value);
        root.Value = value;
        root.Title += $": governa {name}";
        root.Verdict = moment is { } m ? Nbr8800.Verdict(m, value) : null;
        if (moment is { } ms)
            root.Symbols = [S("M_Sd", ms, "kN·m", "momento fletor de cálculo")];
        return new ColdFormedFlexureResult(value, name, root);
    }

    private static double Reduced(double w, double lp) => lp <= 0.673 ? w : w * (1 - 0.22 / lp) / lp;

    // Tabela 14: D/b_w mínimo para dispensar a distorcional na flexão. Linhas b_f/b_w; colunas b_w/t = 50, 100, 125, 200, 250.
    private static readonly double[] T14BfBw = { 0.4, 0.6, 0.8, 1.0, 1.2, 1.4, 1.6, 1.8, 2.0 };
    private static readonly double[] T14BwT = { 50, 100, 125, 200, 250 };
    private static readonly double[,] Table14 =
    {
        { 0.25, 0.12, 0.10, 0.06, 0.05 }, { 0.25, 0.12, 0.10, 0.06, 0.05 }, { 0.22, 0.12, 0.09, 0.06, 0.05 },
        { 0.22, 0.11, 0.09, 0.06, 0.05 }, { 0.20, 0.11, 0.09, 0.06, 0.05 }, { 0.20, 0.10, 0.09, 0.06, 0.05 },
        { 0.20, 0.10, 0.09, 0.06, 0.05 }, { 0.19, 0.10, 0.09, 0.06, 0.05 }, { 0.19, 0.10, 0.09, 0.06, 0.05 },
    };

    /// <summary>D/b_w mínimo da Tabela 14 para dispensar a distorcional de U e Z enrijecidos na flexão; nulo fora da tabela.</summary>
    public static double? DistortionalExemptionRatio(double flangeOverWeb, double webOverThickness)
    {
        if (flangeOverWeb < 0.4 || flangeOverWeb > 2.0 || webOverThickness < 50 || webOverThickness > 250)
            return null;
        var i = Math.Min(T14BfBw.Length - 2, Array.FindLastIndex(T14BfBw, a => a <= flangeOverWeb));
        var j = Math.Min(T14BwT.Length - 2, Array.FindLastIndex(T14BwT, a => a <= webOverThickness));
        var u = (flangeOverWeb - T14BfBw[i]) / (T14BfBw[i + 1] - T14BfBw[i]);
        var v = (webOverThickness - T14BwT[j]) / (T14BwT[j + 1] - T14BwT[j]);
        var low = Table14[i, j] + (Table14[i, j + 1] - Table14[i, j]) * v;
        var high = Table14[i + 1, j] + (Table14[i + 1, j + 1] - Table14[i + 1, j]) * v;
        return low + (high - low) * u;
    }

    /// <summary>Força cortante resistente de cálculo de uma alma (9.8.3), k_v = 5 sem enrijecedores (ou a/h &gt; 3).</summary>
    /// <param name="bucklingCoefficient">k_v imposto (mesa com borda livre, por exemplo); nulo = o de 9.8.3.</param>
    public static CalcStep Shear(double webFlat, double thickness, SteelGrade steel, double? stiffenerSpacing = null, double? shear = null, double? bucklingCoefficient = null)
    {
        Nbr8800.Positive(webFlat, thickness);
        var h = webFlat;
        var t = thickness;
        var kv = bucklingCoefficient ?? (stiffenerSpacing is { } a && a / h <= 3 ? 5 + 5 / Math.Pow(a / h, 2) : 5.0);
        var root = Math.Sqrt(steel.E * kv / steel.Fy);
        var ratio = h / t;
        var nominal = ratio <= 1.08 * root ? 0.6 * steel.Fy * h * t
            : ratio <= 1.4 * root ? 0.65 * t * t * Math.Sqrt(kv * steel.Fy * steel.E)
            : 0.905 * steel.E * kv * t * t * t / h;
        var vrd = nominal / 1.10;
        var regime = ratio <= 1.08 * root ? "V_n = 0,6·f_y·h·t; h/t ≤ 1,08·√(E·k_v/f_y)"
            : ratio <= 1.4 * root ? "V_n = 0,65·t²·√(k_v·f_y·E); 1,08·√(E·k_v/f_y) < h/t ≤ 1,4·√(E·k_v/f_y)"
            : "V_n = 0,905·E·k_v·t³/h; h/t > 1,4·√(E·k_v/f_y)";
        return new CalcStep
        {
            Id = "nbr14762.cortante",
            Title = "Força cortante resistente de cálculo (perfil formado a frio)",
            Formula = "V_Rd = V_n/1,10; " + regime,
            Symbols = [S("V_n", nominal, "kN", "força cortante nominal"), S("h", h, "m", "altura plana da alma"), S("t", t, "m", "espessura"), S("f_y", steel.Fy, "kN/m²", "escoamento"), S("E", steel.E, "kN/m²", "módulo de elasticidade"),
                S("h/t", ratio, "", "esbeltez da alma"), S("k_v", kv, "", "coeficiente"), S("1,08·√(E·k_v/f_y)", 1.08 * root, "", "limite"), S("1,4·√(E·k_v/f_y)", 1.4 * root, "", "limite"),
                .. shear is { } vs ? new[] { S("V_Sd", vs, "kN", "força cortante de cálculo") } : []],
            Value = vrd,
            Unit = "kN",
            Norm = Nbr14762.Ref("9.8.3"),
            Verdict = shear is { } v ? Nbr8800.Verdict(v, vrd) : null,
        };
    }

    /// <summary>Perfil do Anexo D para os coeficientes de F_Rd.</summary>
    public enum CripplingSection
    {
        /// <summary>U simples (Tabela D.2, sem enrijecedor de borda).</summary>
        Channel,

        /// <summary>U enrijecido (Tabela D.2, com enrijecedor de borda).</summary>
        LippedChannel,

        /// <summary>Z simples (Tabela D.3, sem enrijecedor de borda).</summary>
        Zee,

        /// <summary>Z enrijecido (Tabela D.3, com enrijecedor de borda).</summary>
        LippedZee,

        /// <summary>Cartola (Tabela D.4), duas almas.</summary>
        Hat,
    }

    /// <summary>
    /// Força concentrada resistente de uma alma sem enrijecedor transversal (Anexo D), no caso de apoio de extremidade
    /// com uma mesa carregada e mesa não conectada ao apoio (o menor C das tabelas para U e Z enrijecidos):
    /// F_Rd = C·t²·f_y·sen θ·(1 − C_r·√(r_i/t))·(1 + C_c·√(c/t))·(1 − C_h·√(h/t))/γ, γ = 1,35, com θ = 90°. Fora dos
    /// limites de r_i/t, h/t, c/t e c/h da tabela lança <see cref="ArgumentOutOfRangeException"/>.
    /// </summary>
    /// <param name="webFlat">h, parte plana da alma (m).</param>
    /// <param name="bearing">c, comprimento de apoio (m); vale no mínimo 20 mm.</param>
    /// <param name="force">F_Sd por alma (kN), para a conclusão.</param>
    /// <param name="interior">Força interna (apoio interno de barra contínua, a mais de 1,5·h da ponta da barra contínua),
    /// com os coeficientes de força interna, uma mesa carregada e mesa não conectada.</param>
    public static CalcStep WebCrippling(CripplingSection section, double webFlat, double thickness, double innerRadius, double bearing, SteelGrade steel, double? force = null, bool interior = false)
    {
        Nbr8800.Positive(webFlat, thickness);
        var (c, cr, cc, ch, riMax, table) = interior ? section switch
        {
            CripplingSection.LippedChannel => (15.8, 0.23, 0.14, 0.01, 5.0, "D.2"),
            CripplingSection.Channel => (14.9, 0.32, 0.10, 0.01, 1.0, "D.2"),
            CripplingSection.LippedZee => (15.8, 0.23, 0.14, 0.01, 5.0, "D.3"),
            CripplingSection.Zee => (14.9, 0.32, 0.10, 0.01, 1.0, "D.3"),
            _ => (19.5, 0.13, 0.13, 0.04, 4.0, "D.4"),
        } : section switch
        {
            CripplingSection.LippedChannel => (4.3, 0.14, 0.35, 0.02, 5.0, "D.2"),
            CripplingSection.Channel => (4.6, 0.40, 0.60, 0.03, 2.0, "D.2"),
            CripplingSection.LippedZee => (5.7, 0.09, 0.02, 0.001, 5.0, "D.3"),
            CripplingSection.Zee => (4.6, 0.40, 0.60, 0.03, 2.0, "D.3"),
            _ => (4.0, 0.25, 0.68, 0.04, 4.0, "D.4"),
        };
        var t = thickness;
        var cl = Math.Max(bearing, 0.020);
        var (rt, ht, ct) = (innerRadius / t, webFlat / t, cl / t);
        if (rt > riMax + 1e-9 || ht > 200 + 1e-9 || ct > (section == CripplingSection.Hat ? 200 : 210) + 1e-9 || cl / webFlat > 2 + 1e-9)
            throw new ArgumentOutOfRangeException(nameof(bearing), $"Fora dos limites da Tabela {table} (r_i/t = {rt:0.##}, h/t = {ht:0.#}, c/t = {ct:0.#}, c/h = {cl / webFlat:0.##}).");
        var frd = c * t * t * steel.Fy * (1 - cr * Math.Sqrt(rt)) * (1 + cc * Math.Sqrt(ct)) * (1 - ch * Math.Sqrt(ht)) / 1.35;
        return new CalcStep
        {
            Id = "nbr14762.enrugamento",
            Title = "Força concentrada no apoio (alma sem enrijecedor)",
            Formula = "F_Rd = C·t²·f_y·sen θ·(1 − C_r·√(r_i/t))·(1 + C_c·√(c/t))·(1 − C_h·√(h/t))/1,35",
            Symbols = [S("C", c, "", "coeficiente"), S("C_r", cr, "", "raio de dobramento"), S("C_c", cc, "", "comprimento de apoio"), S("C_h", ch, "", "esbeltez da alma"),
                S("c", cl, "m", "comprimento de apoio (mínimo 20 mm)"), S("h/t", ht, "", "esbeltez da alma"), S("r_i/t", rt, "", "raio interno sobre a espessura"),
                S("θ", 90, "°", "alma perpendicular ao apoio")],
            Value = frd,
            Unit = "kN",
            Norm = Nbr14762.Ref("Anexo D", "Tabela " + table),
            Comment = interior
                ? "Apoio interno de barra contínua (força interna), uma mesa carregada, mesa não conectada ao apoio; F_Sd é a reação, soma das cortantes dos dois lados."
                : "Apoio de extremidade, uma mesa carregada, mesa não conectada ao apoio (a favor da segurança quando a mesa é parafusada).",
            Verdict = force is { } f ? Nbr8800.Verdict(f, frd) : null,
        };
    }

    /// <summary>
    /// Momento e cortante combinados (9.8.4): sem enrijecedores, (M/M_Rd)² + (V/V_Rd)² ≤ 1; com enrijecedores, quando
    /// M/M_Rd &gt; 0,5 e V/V_Rd &gt; 0,7, 0,6·M/M_Rd + V/V_Rd ≤ 1,3.
    /// </summary>
    public static CalcStep MomentShear(double moment, double momentResistance, double shear, double shearResistance, bool stiffened = false)
    {
        Nbr8800.Positive(momentResistance, shearResistance);
        var m = Math.Abs(moment) / momentResistance;
        var v = Math.Abs(shear) / shearResistance;
        double value;
        string formula;
        if (!stiffened)
        {
            value = m * m + v * v;
            formula = "(M_Sd/M_Rd)² + (V_Sd/V_Rd)² ≤ 1,0";
        }
        else if (m > 0.5 && v > 0.7)
        {
            value = (0.6 * m + v) / 1.3;
            formula = "0,6·M_Sd/M_Rd + V_Sd/V_Rd ≤ 1,3 (razão sobre 1,3)";
        }
        else
        {
            value = Math.Max(m, v);
            formula = "M_Sd ≤ M_Rd e V_Sd ≤ V_Rd (interação dispensada)";
        }

        return new CalcStep
        {
            Id = "nbr14762.momentocortante",
            Title = "Momento fletor e força cortante combinados",
            Formula = formula,
            Symbols = new[] { S("M_Sd/M_Rd", m, "", "flexão"), S("V_Sd/V_Rd", v, "", "cortante") },
            Value = value,
            Norm = Nbr14762.Ref("9.8.4"),
            Verdict = new TrailVerdict(value <= 1, value),
        };
    }

    /// <summary>I_ef para deslocamentos (9.8.5-b): I_g·(1 − 0,22/λpd)/λpd para λpd = √(M_n/M_ℓ) &gt; 0,673.</summary>
    public static double EffectiveInertia(double grossInertia, double serviceMoment, double localMoment)
    {
        Nbr8800.Positive(grossInertia, localMoment);
        var l = Math.Sqrt(Math.Abs(serviceMoment) / localMoment);
        return Reduced(grossInertia, l);
    }

    /// <summary>
    /// Espaçamento máximo da ligação de dois U formando um I (9.8.6): s_max = 2·g·F_Rd/(m·q) ≤ L/6, com q três vezes a
    /// carga distribuída de cálculo (ou a carga concentrada dividida pelo comprimento de atuação).
    /// </summary>
    public static double BuiltUpMaxSpacing(double gauge, double connectorResistance, double shearCenterOffset, double referenceLoad, double length)
    {
        Nbr8800.Positive(gauge, connectorResistance, shearCenterOffset, referenceLoad, length);
        return Math.Min(2 * gauge * connectorResistance / (shearCenterOffset * referenceLoad), length / 6);
    }

    /// <summary>O valor de <see cref="Combined"/>, sem montar a trilha, para achar a pior de muitas seções.</summary>
    public static double CombinedValue(double axialForce, double axialResistance, double momentX, double resistanceX, double momentY, double? resistanceY)
    {
        Nbr8800.Positive(axialResistance, resistanceX);
        if (momentY != 0 && resistanceY is not > 0)
            throw new ArgumentException("Com M_y,Sd diferente de zero, informe M_y,Rd.");
        return Math.Abs(axialForce) / axialResistance + Math.Abs(momentX) / resistanceX + (momentY == 0 ? 0 : Math.Abs(momentY) / resistanceY!.Value);
    }

    /// <summary>Flexão composta (9.9): N_Sd/N_Rd + M_x,Sd/M_x,Rd + M_y,Sd/M_y,Rd ≤ 1,0.</summary>
    public static CalcStep Combined(double axialForce, double axialResistance, double momentX, double resistanceX, double momentY = 0, double? resistanceY = null)
    {
        var value = CombinedValue(axialForce, axialResistance, momentX, resistanceX, momentY, resistanceY);
        return new CalcStep
        {
            Id = "nbr14762.flexaocomposta",
            Title = "Flexão composta (perfil formado a frio)",
            Formula = "N_Sd/N_Rd + M_x,Sd/M_x,Rd + M_y,Sd/M_y,Rd ≤ 1,0",
            Symbols = [S("N_Sd", axialForce, "kN", "força axial de cálculo"), S("N_Rd", axialResistance, "kN", "resistente"), S("M_x,Sd", momentX, "kN·m", "momento de cálculo em x"), S("M_x,Rd", resistanceX, "kN·m", "resistente em x"),
                .. momentY == 0 ? [] : new[] { S("M_y,Sd", momentY, "kN·m", "momento de cálculo em y"), S("M_y,Rd", resistanceY!.Value, "kN·m", "resistente em y") }],
            Value = value,
            Norm = Nbr14762.Ref("9.9"),
            Verdict = new TrailVerdict(value <= 1, value),
        };
    }
}
