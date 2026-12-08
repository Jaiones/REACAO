using Reacao.Codes.Trail;
using static Reacao.Codes.Nbr.Nbr8800Compression;

namespace Reacao.Codes.Nbr;

/// <summary>Ligação da mesa inferior da viga apoiada (O.2.5.2).</summary>
public enum LowerFlangeConnection
{
    /// <summary>Chapa de extremidade com altura total, solda com resistência igual ou superior à da mesa (O.2.5.2.2): rigidez infinita e deformação nula.</summary>
    EndPlate,

    /// <summary>Cantoneira (ou chapa) parafusada na mesa inferior (O.2.5.2.3): rigidez dos componentes e deformação de 3 mm.</summary>
    BoltedAngle,
}

/// <summary>Cantoneira parafusada na mesa inferior (O.2.5.2.3), unidades kN e m.</summary>
/// <param name="BoltLines">n_ℓ, linhas transversais à força, com dois parafusos por linha.</param>
/// <param name="BoltDiameter">d_b.</param>
/// <param name="BoltSpacing">s, entre parafusos na direção da força.</param>
/// <param name="AngleThickness">t_p1.</param>
/// <param name="AngleFu">f_u1 da cantoneira.</param>
/// <param name="AngleFy">f_y da cantoneira.</param>
/// <param name="BoltFu">f_ub.</param>
/// <param name="BoltResistance">F_b,Rd de um parafuso (cisalhamento e pressão de contato, 6.3.3.2 e 6.3.3.3).</param>
/// <param name="AngleLegArea">A_L, área da aba ligada ao perfil no plano perpendicular à força.</param>
public sealed record BoltedAngle(int BoltLines, double BoltDiameter, double BoltSpacing, double AngleThickness, double AngleFu, double AngleFy, double BoltFu, double BoltResistance, double AngleLegArea)
{
    /// <summary>Número de parafusos: dois por linha.</summary>
    public int Bolts => 2 * BoltLines;
}

/// <summary>Dados da ligação mista (Anexo O), unidades kN e m.</summary>
/// <param name="Steel">Perfil da viga apoiada.</param>
/// <param name="Grade">Aço do perfil (f_y até 350 MPa).</param>
/// <param name="RebarArea">A_sℓ, armadura longitudinal na largura efetiva.</param>
/// <param name="RebarFy">f_ys.</param>
/// <param name="RebarHeight">y, do topo do perfil ao centro da armadura.</param>
/// <param name="SupportWidth">h_a, largura do elemento de apoio paralela à armadura.</param>
/// <param name="SlabArea">A_c, área da mesa de concreto.</param>
/// <param name="ConcreteFck">f_ck (kN/m²), para f_ctm.</param>
/// <param name="ConcreteEc">E_c.</param>
/// <param name="Studs">n, conectores entre o momento negativo máximo e o momento nulo.</param>
/// <param name="StudStiffness">k_r de um conector (kN/m): 120 000 para Ø 22 em laje maciça; 100 000 para Ø 19 em laje maciça ou nervura paralela; 70 000 ou 50 000 para Ø 19 com um ou dois por nervura perpendicular.</param>
/// <param name="StudResistance">Q_Rd de um conector.</param>
/// <param name="AdjacentLength">L1, trecho de momento negativo junto ao nó (até 15 % do vão).</param>
/// <param name="Lower">Ligação da mesa inferior.</param>
public sealed record CompositeConnection(ISection Steel, SteelGrade Grade, double RebarArea, double RebarFy, double RebarHeight, double SupportWidth, double SlabArea, double ConcreteFck, double ConcreteEc,
    int Studs, double StudStiffness, double StudResistance, double AdjacentLength, LowerFlangeConnection Lower)
{
    /// <summary>Cantoneira parafusada, quando <see cref="Lower"/> for <see cref="LowerFlangeConnection.BoltedAngle"/>.</summary>
    public BoltedAngle? Angle { get; init; }

    /// <summary>E_s da armadura (NBR 6118).</summary>
    public double RebarE { get; init; } = 210e6;

    /// <summary>ε_su, deformação na resistência máxima da armadura isolada (CA-50 com 8 % de alongamento, NBR 7480).</summary>
    public double RebarUltimateStrain { get; init; } = 0.08;

    /// <summary>f_ctm (kN/m²); nulo = 0,3·f_ck^(2/3) da NBR 6118.</summary>
    public double? ConcreteTensile { get; init; }

    /// <summary>k_c de L.9.2.2; 1,0 é o valor conservador.</summary>
    public double Kc { get; init; } = 1.0;

    /// <summary>L, comprimento de referência da armadura envolvida pelo concreto (200 mm).</summary>
    public double ReferenceLength { get; init; } = 0.2;
}

/// <summary>Resultado da ligação mista.</summary>
/// <param name="InitialStiffness">S_i (kN·m/rad).</param>
/// <param name="Resistance">M_Rd⁻ (kN·m).</param>
/// <param name="RotationCapacity">θ_u (rad).</param>
/// <param name="PlasticAxis">y_LNP a partir da face inferior do perfil (m).</param>
/// <param name="Ok">Condições de O.3.2 atendidas.</param>
/// <param name="Trail">Trilha.</param>
public sealed record CompositeConnectionResult(double InitialStiffness, double Resistance, double RotationCapacity, double PlasticAxis, bool Ok, CalcStep Trail);

/// <summary>Tipo de carregamento das Tabelas O.1 a O.3.</summary>
public enum RotationLoading
{
    /// <summary>Carga uniformemente distribuída ou uma carga concentrada no centro (DL e 1CL).</summary>
    UniformOrCentral,

    /// <summary>Duas cargas concentradas nos terços (2CL).</summary>
    TwoThirdPoints,
}

/// <summary>
/// Ligações mistas de vigas semicontínuas pela NBR 8800:2024, Anexo O: componentes (armadura, conectores na região
/// negativa, ligação da mesa inferior), rigidez inicial, momento resistente e capacidade de rotação, com a rotação
/// necessária das Tabelas O.1 a O.3. Unidades: kN e m.
/// </summary>
public static class Nbr8800CompositeConnection
{
    /// <summary>Calcula a ligação.</summary>
    public static CompositeConnectionResult Resistance(CompositeConnection c, double? moment = null)
    {
        ArgumentNullException.ThrowIfNull(c);
        var s = c.Steel;
        var g = c.Grade;
        Nbr8800.Positive(c.RebarArea, c.RebarFy, c.RebarHeight, c.SupportWidth, c.SlabArea, c.ConcreteFck, c.ConcreteEc, c.Studs, c.StudStiffness, c.StudResistance, c.AdjacentLength);
        if (g.Fy > 350e3 + 1e-6)
            throw new NotSupportedException("O Anexo O vale para aço do perfil com f_y até 350 MPa (O.1.3).");
        var e = g.E;
        var root = new CalcStep { Id = "nbr8800.ligacaomista", Title = "Ligação mista (viga semicontínua)", Unit = "kN·m", Norm = Nbr8800.Ref("O.3") };

        // Armadura (O.2.3).
        var es = c.RebarE;
        var ks = c.RebarArea * es / (c.SupportWidth / 2);
        var fsd = c.RebarFy / Nbr8800.GammaS;
        var fsRd = fsd * c.RebarArea;
        var fctm = c.ConcreteTensile ?? 0.3 * Math.Pow(c.ConcreteFck / 1000, 2.0 / 3.0) * 1000;
        var rho = c.RebarArea / c.SlabArea;
        var dEsr = fctm * c.Kc / (rho * es);
        var sigmaSr = fctm * c.Kc / rho * (1 + rho * es / c.ConcreteEc);
        if (sigmaSr >= c.RebarFy)
            throw new ArgumentException($"Taxa de armadura de {rho:P2} baixa demais: a tensão de fissuração ({sigmaSr / 1000:0} MPa) passa de f_ys; aumente a armadura (ver L.9.2).");
        var esy = c.RebarFy / es;
        var esmu = esy - 0.4 * dEsr + 0.8 * (1 - sigmaSr / c.RebarFy) * (c.RebarUltimateStrain - esy);
        var dus = c.ReferenceLength * esmu;
        root.Add(new CalcStep
        {
            Id = "nbr8800.ligacaomista.armadura",
            Title = "Armadura: rigidez, força resistente e capacidade de deformação",
            Formula = "k_s = A_sℓ·E_s/(h_a/2); F_s,Rd = f_sd·A_sℓ; Δ_us = L·ε_smu, ε_smu = ε_sy − β_t·Δε_sr + δ0·(1 − σ_srℓ/f_ys)·(ε_su − ε_sy)",
            Symbols = new[] { S("k_s", ks, "kN/m", "rigidez inicial"), S("F_s,Rd", fsRd, "kN", "escoamento da armadura"), S("f_ctm", fctm, "kN/m²", "tração média do concreto"), S("δ_s", rho, "", "taxa A_sℓ/A_c"), S("Δε_sr", dEsr, "", "f_ctm·k_c/(δ_s·E_s)"), S("σ_srℓ", sigmaSr, "kN/m²", "fissuração"), S("ε_smu", esmu, "", "armadura envolvida pelo concreto") },
            Value = dus,
            Unit = "m",
            Norm = Nbr8800.Ref("O.2.3"),
        });

        // Conectores na região negativa (O.2.4).
        var ds = s.D / 2 + c.RebarHeight;
        var xi = s.Ix / (ds * ds * c.RebarArea);
        var nu = Math.Sqrt((xi + 1) * c.Studs * c.StudStiffness * c.AdjacentLength * ds * ds / (e * s.Ix));
        var alpha = nu - (nu - 1) * (s.D + c.RebarHeight) / (ds * (xi + 1));
        var kcs = c.Studs * c.StudStiffness / alpha;
        var fcsRd = c.Studs * c.StudResistance;
        var qrk = StudConnector.GammaCs * c.StudResistance;
        var sA = 0.7 * qrk / c.StudStiffness;
        var fsA = kcs * sA;
        var fsB = c.RebarArea * c.RebarFy;
        var sB = 2 * sA * fsB / fsA;
        root.Add(new CalcStep
        {
            Id = "nbr8800.ligacaomista.conectores",
            Title = "Conectores na região de momento negativo",
            Formula = "k_cs = n·k_r/α; α = ν − (ν − 1)·(d + y)/(d_s·(ξ + 1)); ξ = I_a/(d_s²·A_sℓ); ν = √((ξ + 1)·n·k_r·L1·d_s²/(E·I_a)); s(B) = 2·s(A)·F_s(B)/F_s(A)",
            Symbols = new[] { S("ξ", xi, "", "rigidez relativa"), S("ν", nu, "", "parâmetro"), S("α", alpha, "", "redução"), S("k_cs", kcs, "kN/m", "rigidez dos conectores"), S("F_cs,Rd", fcsRd, "kN", "ΣQ_Rd"), S("s(B)", sB, "m", "deslizamento último") },
            Value = kcs,
            Unit = "kN/m",
            Norm = Nbr8800.Ref("O.2.4"),
        });

        // Mesa inferior (O.2.5.2).
        var fyd = g.Fy / Nbr8800.GammaA1;
        var afi = s.Bf * s.Tf;
        double ki, fiRd, dui;
        if (c.Lower == LowerFlangeConnection.EndPlate)
        {
            ki = double.PositiveInfinity;
            fiRd = 1.25 * fyd * afi;
            dui = 0;
        }
        else
        {
            var a = c.Angle ?? throw new ArgumentException("Cantoneira parafusada: informe Angle.");
            const double dm = 0.016;
            var ksb = Math.Min(1.25, a.BoltSpacing / (4 * a.BoltDiameter) + 0.375);
            var kt1 = Math.Min(2.5, 1.5 * a.AngleThickness / dm);
            var kt2 = Math.Min(2.5, 1.5 * s.Tf / dm);
            var kp1 = 24 * ksb * kt1 * a.BoltDiameter * a.AngleFu;
            var kp2 = 24 * ksb * kt2 * a.BoltDiameter * g.Fu;
            var kb = 16 * a.BoltFu * a.BoltDiameter * a.BoltDiameter / dm;
            ki = a.BoltLines / (1 / kp1 + 1 / kp2 + 1 / kb);
            fiRd = Math.Min(a.Bolts * a.BoltResistance, Math.Min(1.25 * fyd * afi, a.AngleFy / Nbr8800.GammaA1 * a.AngleLegArea));
            dui = 0.003;
        }

        root.Add(new CalcStep
        {
            Id = "nbr8800.ligacaomista.mesainferior",
            Title = c.Lower == LowerFlangeConnection.EndPlate ? "Mesa inferior: chapa de extremidade" : "Mesa inferior: cantoneira parafusada",
            Formula = c.Lower == LowerFlangeConnection.EndPlate ? "k_i = ∞; F_i,Rd = 1,25·f_yd·A_fi; Δ_ui = 0" : "k_i = n_ℓ/(1/k_p1 + 1/k_p2 + 1/k_b); F_i,Rd = min(n_b·F_b,Rd; 1,25·f_yd·A_fi; f_L,yd·A_L); Δ_ui = 3 mm",
            Symbols = new[] { S("k_i", ki, "kN/m", "rigidez"), S("Δ_ui", dui, "m", "deformação limite") },
            Value = fiRd,
            Unit = "kN",
            Norm = Nbr8800.Ref(c.Lower == LowerFlangeConnection.EndPlate ? "O.2.5.2.2" : "O.2.5.2.3"),
        });

        // Ligação completa (O.3).
        var arm = s.D + c.RebarHeight;
        var si = arm * arm / (1 / ks + 1 / kcs + (double.IsPositiveInfinity(ki) ? 0 : 1 / ki));
        var mrd = fsd * c.RebarArea * arm;
        var thetaU = (dus + dui + sB) / arm;
        var yLnp = arm * dui / (dus + dui + sB);
        var problems = new List<string>();
        if (fcsRd < fsRd) problems.Add("conectores abaixo da armadura (O.2.4.2)");
        if (fiRd < fsRd) problems.Add("mesa inferior abaixo da armadura (O.2.5.2)");
        if (s.Bf / (2 * s.Tf) > 0.38 * g.RootEOverFy) problems.Add("b_f/(2·t_f) da mesa inferior acima de 0,38·√(E/f_y)");
        var hp = 2 * Math.Max(0, yLnp - s.Tf);
        if (hp / s.Tw > 3.76 * g.RootEOverFy) problems.Add("2·(alma comprimida)/t_w acima de 3,76·√(E/f_y)");
        var ok = problems.Count == 0 && (moment is not { } m || Math.Abs(m) <= mrd);
        root.Formula = "S_i = (d + y)²/(1/k_s + 1/k_cs + 1/k_i); M_Rd⁻ = f_sd·A_sℓ·(d + y); θ_u = (Δ_us + Δ_ui + s(B))/(d + y)";
        root.Symbols = new[] { S("S_i", si, "kN·m/rad", "rigidez inicial"), S("θ_u", thetaU, "rad", "capacidade de rotação"), S("y_LNP", yLnp, "m", "LNP a partir da face inferior") };
        root.Value = mrd;
        root.Verdict = new TrailVerdict(ok, moment is { } mm ? Math.Abs(mm) / mrd : 0);
        root.Comment = (problems.Count == 0 ? "" : "Não atende: " + string.Join("; ", problems) + ". ")
            + "Verificar também a distorção junto à ligação (O.3.2-d) e a solda inferior do perfil (O.3.2-b).";
        return new CompositeConnectionResult(si, mrd, thetaU, yLnp, ok, root);
    }

    // Tabelas O.1 a O.3 (mrad): [β_vm][f_y][carregamento][L/d_t = 15, 20, 25, 30].
    private static readonly double[] BetaAxis = { 0.85, 0.90, 0.95 };
    private static readonly double[] RatioAxis = { 15, 20, 25, 30 };
    private static readonly double[,,,] Required =
    {
        { { { 14, 18, 21, 25 }, { 19, 24, 29, 33 } }, { { 15, 23, 29, 34 }, { 22, 32, 40, 48 } } }, // 0,85: f_y 250, 350
        { { { 21, 27, 32, 38 }, { 28, 36, 43, 51 } }, { { 22, 35, 43, 50 }, { 32, 48, 60, 71 } } }, // 0,90
        { { { 28, 35, 42, 50 }, { 38, 48, 57, 67 } }, { { 29, 46, 57, 67 }, { 43, 64, 80, 95 } } }, // 0,95
    };

    /// <summary>
    /// Capacidade de rotação necessária (O.4, Tabelas O.1 a O.3) com interpolação linear em L/d_t, f_y e β_vm, em
    /// radianos; para construção escorada, 70 % dos valores. A capacidade disponível pode ser aumentada em 10 % na não
    /// escorada.
    /// </summary>
    public static double RequiredRotation(double spanOverDepth, double fy, double betaVm, RotationLoading loading, bool shored)
    {
        if (spanOverDepth < 15 || spanOverDepth > 30 || fy < 250e3 - 1e-6 || fy > 350e3 + 1e-6 || betaVm < 0.85 - 1e-9 || betaVm > 0.95 + 1e-9)
            throw new ArgumentOutOfRangeException(nameof(spanOverDepth), "Fora das Tabelas O.1 a O.3 (L/d_t de 15 a 30, f_y de 250 a 350 MPa, β_vm de 0,85 a 0,95).");
        var l = (int)loading;
        double ByRatio(int b, int f)
        {
            var i = Math.Min(2, (int)((spanOverDepth - 15) / 5));
            var u = (spanOverDepth - RatioAxis[i]) / 5;
            return Required[b, f, l, i] + (Required[b, f, l, i + 1] - Required[b, f, l, i]) * u;
        }

        double ByFy(int b) => ByRatio(b, 0) + (ByRatio(b, 1) - ByRatio(b, 0)) * (fy - 250e3) / 100e3;
        var bi = Math.Min(1, (int)((betaVm - 0.85) / 0.05 + 1e-9));
        var bu = (betaVm - BetaAxis[bi]) / 0.05;
        var mrad = ByFy(bi) + (ByFy(bi + 1) - ByFy(bi)) * bu;
        return mrad / 1000 * (shored ? 0.7 : 1.0);
    }

    /// <summary>Compara a capacidade de rotação (com +10 % na construção não escorada) com a necessária (O.4).</summary>
    public static CalcStep RotationCheck(CompositeConnectionResult r, double spanOverDepth, double betaVm, RotationLoading loading, bool shored, double fy)
    {
        ArgumentNullException.ThrowIfNull(r);
        var required = RequiredRotation(spanOverDepth, fy, betaVm, loading, shored);
        var available = r.RotationCapacity * (shored ? 1.0 : 1.10);
        return new CalcStep
        {
            Id = "nbr8800.ligacaomista.rotacao",
            Title = "Capacidade de rotação da ligação mista",
            Formula = "θ_u (·1,10 não escorada) ≥ θ_nec (Tabelas O.1 a O.3; ·0,70 escorada)",
            Symbols = new[] { S("θ_u", available, "rad", "disponível"), S("θ_nec", required, "rad", "necessária"), S("L/d_t", spanOverDepth, "", "vão sobre a altura da viga mista"), S("β_vm", betaVm, "", "coeficiente da viga") },
            Value = available,
            Unit = "rad",
            Norm = Nbr8800.Ref("O.3.3 e O.4", "Tabelas O.1 a O.3"),
            Verdict = new TrailVerdict(available >= required, required / available),
        };
    }
}
