using Reacao.Codes.Trail;
using static Reacao.Codes.Nbr.Nbr8800Compression;

namespace Reacao.Codes.Nbr;

/// <summary>Base de pilar de perfil I ou H com placa e chumbadores (6.7, Figura 21). Comprimentos em m, tensões em kN/m².</summary>
/// <param name="Depth">d, altura do perfil.</param>
/// <param name="FlangeWidth">b_f.</param>
/// <param name="WebThickness">t_w.</param>
/// <param name="Type">1 (chumbadores externos) ou 2 (chumbadores internos).</param>
/// <param name="Anchors">n_b (4 a 8 na base tipo 1; 4 na tipo 2).</param>
/// <param name="AnchorDiameter">d_b.</param>
/// <param name="A1">a_1 (Tabela 18 e Figura 21).</param>
/// <param name="A2">a_2.</param>
/// <param name="AnchorArm">a, da linha de chumbadores mais externa ao eixo da placa (Figuras 21 a 23).</param>
/// <param name="PlateThickness">t_p.</param>
/// <param name="Plate">Aço da placa.</param>
/// <param name="Anchor">Aço do chumbador (ASTM A36: 250 e 400 MPa, 6.7.1.5-c).</param>
/// <param name="Fck">f_ck do bloco.</param>
/// <param name="ConcreteAreaRatio">A_2/A_1 de 6.6.5 (1 a 4).</param>
public sealed record ColumnBase(
    double Depth, double FlangeWidth, double WebThickness, int Type, int Anchors, double AnchorDiameter,
    double A1, double A2, double AnchorArm, double PlateThickness, SteelGrade Plate, SteelGrade Anchor,
    double Fck, double ConcreteAreaRatio = 1)
{
    /// <summary>ℓ_x = d + 4·a_1 (6.7.2.1).</summary>
    public double Lx => Depth + 4 * A1;

    /// <summary>ℓ_y = (0,5·n_b − 1)·a_2 + 2·a_1 (6.7.2.1).</summary>
    public double Ly => (0.5 * Anchors - 1) * A2 + 2 * A1;
}

/// <summary>Resultado da base de pilar.</summary>
/// <param name="Case">Caso da Figura 22 ou 23 (C1, C2, C3, T1, T2, T3).</param>
/// <param name="MinPlateThickness">t_p,min.</param>
/// <param name="MinAnchorDiameter">d_b,min (0 quando não há tração nos chumbadores).</param>
/// <param name="AnchorTension">F_t,Sd por chumbador.</param>
/// <param name="BearingStress">σ_c,Sd (ou σ_c,Rd nos casos C3 e T3).</param>
/// <param name="ShearResistance">V_Rd por atrito (0 sem compressão no concreto; ver 6.7.2.3).</param>
/// <param name="Ok">Todas as condições de 6.7.1.5 atendidas.</param>
/// <param name="Trail">Trilha.</param>
public sealed record ColumnBaseResult(string Case, double MinPlateThickness, double MinAnchorDiameter, double AnchorTension, double BearingStress, double ShearResistance, bool Ok, CalcStep Trail);

/// <summary>
/// Bases de pilares pela NBR 8800:2024 (6.7): placa de base retangular soldada a perfil I ou H, com chumbadores,
/// sob força axial, momento no eixo de maior inércia e força cortante, casos C1 a C3 e T1 a T3 (6.7.2.2), placa de
/// cisalhamento (6.7.2.4) e arruelas soldadas à placa (6.7.2.5).
/// </summary>
public static class Nbr8800ColumnBase
{
    /// <summary>σ_c,Rd do concreto sob a placa (6.6.5): 0,85·f_ck/γ_c·√(A_2/A_1) ≤ 1,7·f_ck/γ_c.</summary>
    public static double BearingStrength(double fck, double areaRatio) =>
        Math.Min(0.85 * fck / Nbr8800.GammaC * Math.Sqrt(areaRatio), 1.7 * fck / Nbr8800.GammaC);

    /// <summary>Coeficiente de atrito entre a placa e a argamassa de assentamento (6.7.2.2-a).</summary>
    public const double Friction = 0.45;

    /// <summary>
    /// Verifica a base (6.7.1.5 e 6.7.2). Força axial positiva de compressão e negativa de tração; momento em
    /// valor absoluto (só o sentido do eixo de maior inércia é previsto).
    /// </summary>
    /// <param name="b">Base.</param>
    /// <param name="axialForce">N_Sd (compressão &gt; 0, tração &lt; 0).</param>
    /// <param name="moment">M_Sd.</param>
    /// <param name="shear">V_Sd.</param>
    public static ColumnBaseResult Check(ColumnBase b, double axialForce, double moment, double shear = 0)
    {
        ArgumentNullException.ThrowIfNull(b);
        Nbr8800.Positive(b.Depth, b.FlangeWidth, b.WebThickness, b.AnchorDiameter, b.A1, b.A2, b.AnchorArm, b.PlateThickness, b.Plate.Fy, b.Anchor.Fu, b.Fck, b.ConcreteAreaRatio);
        if (b.Type is not (1 or 2) || b.Anchors < 4 || b.Anchors > 8 || (b.Type == 2 && b.Anchors != 4) || b.Anchors % 2 != 0)
            throw new ArgumentException("Base tipo 1 com 4 a 8 chumbadores (em número par) ou tipo 2 com 4 (6.7.2.1).", nameof(b));
        if (axialForce == 0)
            throw new ArgumentException("O método de 6.7 pede força axial; sem ela, a base é verificada como ligação à flexão.", nameof(axialForce));
        if (b.ConcreteAreaRatio < 1 || b.ConcreteAreaRatio > 4)
            throw new ArgumentOutOfRangeException(nameof(b), "A_2/A_1 fica entre 1 e 4 (6.6.5).");

        double lx = b.Lx, ly = b.Ly, d = b.Depth, bf = b.FlangeWidth;
        var fyd = b.Plate.Fy / Nbr8800.GammaA1;
        var fubd = b.Anchor.Fu / Nbr8800.GammaA2;
        var sigmaRd = BearingStrength(b.Fck, b.ConcreteAreaRatio);
        var tauRd = Math.Min(0.2 * b.Fck / Nbr8800.GammaC, 4e3);
        var m = (lx - 0.95 * d) / 2;
        var n = (ly - 0.80 * bf) / 2;
        var n0 = Math.Sqrt(d * bf) / 4;
        var e = Math.Abs(moment) / Math.Abs(axialForce);
        var a = b.AnchorArm;
        var root = new CalcStep { Id = "nbr8800.base", Title = "Base de pilar", Norm = Nbr8800.Ref("6.7") };
        root.Add(new CalcStep
        {
            Id = "nbr8800.base.geometria",
            Title = "Grandezas da placa",
            Formula = "ℓ_x = d + 4a_1; ℓ_y = (0,5n_b − 1)a_2 + 2a_1; m = (ℓ_x − 0,95d)/2; n = (ℓ_y − 0,80b_f)/2; n_0 = √(d·b_f)/4; e = M_Sd/N_Sd",
            Symbols = new[] { S("ℓ_x", lx, "m", ""), S("ℓ_y", ly, "m", ""), S("m", m, "m", ""), S("n", n, "m", ""), S("n_0", n0, "m", ""), S("e", e, "m", "excentricidade"), S("σ_c,Rd", sigmaRd, "kN/m²", "6.6.5"), S("τ_c,Rd", tauRd, "kN/m²", "0,2·f_ck/γ_c ≤ 4 MPa") },
            Norm = Nbr8800.Ref("6.7.2.1"),
        });

        var notes = new List<string>();
        var ok = true;
        var narrow = 0.0;
        if (ly < bf + 0.025)
        {
            ok = false;
            narrow = (bf + 0.025) / ly;
            notes.Add("ℓ_y menor que b_f + 25 mm (6.7.2.1).");
        }

        string kase;
        double tmin, dbmin = 0, ft = 0, sigma, vrd;
        double Anchor(double force) => Math.Sqrt(4 * force / (0.75 * Math.PI * fubd));

        if (axialForce > 0)
        {
            var nsd = axialForce;
            var x = 4 * d * bf / ((d + bf) * (d + bf)) * nsd / (lx * ly * sigmaRd);
            var lambda = x >= 1 ? 1 : Math.Min(1, 2 * Math.Sqrt(x) / (1 + Math.Sqrt(1 - x)));
            var limitC2 = 0.5 * (lx - nsd / (sigmaRd * ly));
            if (e < 1e-9)
            {
                kase = "C1";
                sigma = nsd / (lx * ly);
                tmin = Math.Max(Math.Max(m, n), lambda * n0) * Math.Sqrt(2 * sigma / fyd);
                vrd = Math.Min(Friction * sigma * lx * ly / Nbr8800.GammaA2, tauRd * lx * ly);
            }
            else if (e <= limitC2)
            {
                kase = "C2";
                var lc = lx - 2 * e;
                sigma = nsd / (lc * ly);
                var lmax = lc >= m ? Math.Max(Math.Max(m, n), lambda * n0) : Math.Max(Math.Sqrt(lc * (2 * m - lc)), n);
                tmin = lmax * Math.Sqrt(2 * sigma / fyd);
                vrd = Math.Min(Friction * sigma * lc * ly / Nbr8800.GammaA2, tauRd * lx * ly);
            }
            else
            {
                kase = "C3";
                if (b.Type == 2)
                    throw new ArgumentException("A base tipo 2 só admite os casos C1, C2, T1 e T2 (6.7.1.4).");
                var h = lx / 2 + a;
                var need = 2 * nsd * (e + a) / (sigmaRd * ly);
                if (h * h < need)
                    throw new ArgumentException("(ℓ_x/2 + a)² < 2·N_Sd·(e + a)/(σ_c,Rd·ℓ_y): a ligação deve ser alterada (6.7.2.2-c).");
                var lc = h - Math.Sqrt(h * h - need);
                sigma = sigmaRd;
                ft = 2 * (sigmaRd * lc * ly - nsd) / b.Anchors;
                var lmax = lc >= m ? Math.Max(Math.Max(m, n), lambda * n0) : Math.Max(Math.Sqrt(lc * (2 * m - lc)), n);
                var t1 = lmax * Math.Sqrt(2 * sigmaRd / fyd);
                var t2 = Math.Sqrt(2 * b.Anchors * ft * Math.Max(m - b.A1, 0) / (ly * fyd));
                tmin = Math.Max(t1, t2);
                dbmin = Anchor(ft);
                vrd = Math.Min(Friction * sigmaRd * lc * ly / Nbr8800.GammaA2, tauRd * lx * ly);
            }

            if (sigma > sigmaRd * (1 + 1e-12))
            {
                ok = false;
                notes.Add("σ_c,Sd > σ_c,Rd (6.7.1.5-d).");
            }
        }
        else
        {
            var tsd = -axialForce;
            sigma = 0;
            vrd = 0;
            double Plate(double force) => b.Type == 1
                ? Math.Sqrt(2 * b.Anchors * force * Math.Max(m - b.A1, 0) / (ly * fyd))
                : Math.Sqrt(b.Anchors * force * (b.A2 - b.WebThickness) / (Math.Min((0.5 * b.Anchors - 1) * b.A2 + 1.75 * (b.A2 - b.WebThickness), d) * fyd));
            if (e < 1e-9)
            {
                kase = "T1";
                ft = tsd / b.Anchors;
                tmin = Plate(ft);
            }
            else if (e <= a)
            {
                kase = "T2";
                ft = tsd / b.Anchors + Math.Abs(moment) / (a * b.Anchors);
                tmin = Plate(ft);
            }
            else
            {
                kase = "T3";
                if (b.Type == 2)
                    throw new ArgumentException("A base tipo 2 só admite os casos C1, C2, T1 e T2 (6.7.1.4).");
                var h = lx / 2 + a;
                var need = 2 * tsd * (e - a) / (sigmaRd * ly);
                if (h * h < need)
                    throw new ArgumentException("(ℓ_x/2 + a)² < 2·N_Sd·(e − a)/(σ_c,Rd·ℓ_y): a ligação deve ser alterada (6.7.2.2-f).");
                var lc = h - Math.Sqrt(h * h - need);
                sigma = sigmaRd;
                ft = 2 * (sigmaRd * lc * ly + tsd) / b.Anchors;
                var lmax = lc >= m ? Math.Max(m, n) : Math.Max(Math.Sqrt(lc * (2 * m - lc)), n);
                tmin = Math.Max(lmax * Math.Sqrt(2 * sigmaRd / fyd), Math.Sqrt(2 * b.Anchors * ft * Math.Max(m - b.A1, 0) / (ly * fyd)));
                vrd = Math.Min(Friction * sigmaRd * lc * ly / Nbr8800.GammaA2, tauRd * lx * ly);
            }

            dbmin = Anchor(ft);
        }

        if (b.PlateThickness < tmin)
        {
            ok = false;
            notes.Add("t_p < t_p,min (6.7.1.5-a; placa lisa: 6.7 não conta nervuras, que se verificam pelos elementos finitos da ligação genérica).");
        }

        if (dbmin > 0 && b.AnchorDiameter < dbmin)
        {
            ok = false;
            notes.Add("d_b < d_b,min (6.7.1.5-b).");
        }

        if (shear > vrd)
        {
            ok = false;
            notes.Add(vrd > 0 ? "V_Sd > V_Rd: use placa de cisalhamento ou arruelas soldadas (6.7.2.3)." : "Sem compressão no concreto, a força cortante vai para placa de cisalhamento ou arruelas soldadas (6.7.2.3).");
        }

        root.Add(new CalcStep
        {
            Id = "nbr8800.base.caso",
            Title = $"Caso {kase}",
            Formula = "t_p,min, d_b,min = √(4·F_t,Sd/(0,75π·f_ub/γ_a2)) e V_Rd = μ·σ·ℓ_c·ℓ_y/γ_a2 ≤ τ_c,Rd·ℓ_x·ℓ_y",
            Symbols = new[] { S("t_p,min", tmin, "m", "placa"), S("t_p", b.PlateThickness, "m", "placa adotada"), S("d_b,min", dbmin, "m", "chumbador"), S("F_t,Sd", ft, "kN", "por chumbador"), S("σ_c", sigma, "kN/m²", "contato"), S("V_Rd", vrd, "kN", "atrito"), S("V_Sd", shear, "kN", "cortante") },
            Value = tmin,
            Unit = "m",
            Norm = Nbr8800.Ref("6.7.2.2"),
            Verdict = Nbr8800.Verdict(tmin, b.PlateThickness),
        });
        // Em C3 e T3 o método impõe σ_c = σ_c,Rd na faixa comprimida, e isso não é aproveitamento.
        var contact = kase is "C1" or "C2" ? sigma / sigmaRd : 0;
        if (contact > 0)
            root.Add(new CalcStep
            {
                Id = "nbr8800.base.contato",
                Title = "Pressão de contato no concreto",
                Formula = "σ_c,Sd ≤ σ_c,Rd",
                Symbols = new[] { S("σ_c,Rd", sigmaRd, "kN/m²", "6.6.5") },
                Value = sigma,
                Unit = "kN/m²",
                Norm = Nbr8800.Ref("6.7.1.5"),
                Verdict = Nbr8800.Verdict(sigma, sigmaRd),
            });
        var slip = 0.0;
        if (shear > 0)
        {
            // Sem compressão no concreto não há razão V_Sd/V_Rd a mostrar; reprova com 1,00.
            slip = vrd > 0 ? shear / vrd : 1;
            root.Add(new CalcStep
            {
                Id = "nbr8800.base.atrito",
                Title = shear <= vrd ? "Cortante por atrito" : vrd > 0
                    ? "Cortante acima do atrito: pede placa de cisalhamento ou arruelas soldadas"
                    : "Sem compressão no concreto não há atrito: a cortante pede placa de cisalhamento ou arruelas soldadas",
                Formula = "V_Sd ≤ V_Rd = μ·σ·ℓ_c·ℓ_y/γ_a2 ≤ τ_c,Rd·ℓ_x·ℓ_y",
                Symbols = new[] { S("V_Sd", shear, "kN", "cortante") },
                Value = vrd,
                Unit = "kN",
                Norm = Nbr8800.Ref("6.7.2.3"),
                Verdict = new TrailVerdict(shear <= vrd, slip),
            });
        }

        // O aproveitamento traz também o contato no concreto e a largura mínima, para a base reprovada por eles não aparecer abaixo de 1.
        root.Verdict = new TrailVerdict(ok, Math.Max(Math.Max(tmin / b.PlateThickness, dbmin / b.AnchorDiameter), Math.Max(Math.Max(contact, slip), narrow)));
        root.Comment = notes.Count == 0 ? "Condições de 6.7.1.5 atendidas." : string.Join(" ", notes);
        return new ColumnBaseResult(kase, tmin, dbmin, ft, sigma, vrd, ok, root);
    }

    /// <summary>
    /// Placa de cisalhamento (6.7.2.4): V_Rd = σ_c,Rd·(b_v − e_n)·b_h, com σ_c,Rd de 6.6.5 e A_2/A_1 = 4;
    /// t_pv,min = √(2·V_Sd·(b_v + e_n)/(b_h·f_y/γ_a1)), não maior que a placa de base; e o momento na solda,
    /// M_Sd = ½·σ_c,Rd·b_h·(b_v² − e_n²).
    /// </summary>
    /// <param name="depth">b_v, altura da placa de cisalhamento (Figura 24).</param>
    /// <param name="width">b_h, largura.</param>
    /// <param name="grout">e_n, espessura da argamassa.</param>
    /// <param name="fck">f_ck.</param>
    /// <param name="plate">Aço da placa de cisalhamento.</param>
    /// <param name="shear">V_Sd.</param>
    /// <param name="basePlateThickness">t_p, limite superior de t_pv.</param>
    public static (ConnectionResult Shear, double MinThickness, double WeldMoment) ShearLug(double depth, double width, double grout, double fck, SteelGrade plate, double shear, double basePlateThickness)
    {
        ArgumentNullException.ThrowIfNull(plate);
        Nbr8800.Positive(depth, width, fck, plate.Fy, basePlateThickness);
        if (grout < 0 || grout >= depth)
            throw new ArgumentOutOfRangeException(nameof(grout), "e_n precisa ficar entre zero e b_v.");
        var sigma = 1.7 * fck / Nbr8800.GammaC;
        var vrd = sigma * (depth - grout) * width;
        var tmin = Math.Sqrt(2 * Math.Abs(shear) * (depth + grout) / (width * plate.Fy / Nbr8800.GammaA1));
        var msd = 0.5 * sigma * width * (depth * depth - grout * grout);
        var step = new CalcStep
        {
            Id = "nbr8800.base.placacisalhamento",
            Title = "Placa de cisalhamento",
            Formula = "V_Rd = σ_c,Rd·(b_v − e_n)·b_h; t_pv,min = √(2·V_Sd·(b_v + e_n)/(b_h·f_y/γ_a1)); M_Sd = ½·σ_c,Rd·b_h·(b_v² − e_n²)",
            Symbols = new[] { S("V_Sd", Math.Abs(shear), "kN", "cortante"), S("σ_c,Rd", sigma, "kN/m²", "6.6.5 com A_2/A_1 = 4"), S("b_v", depth, "m", "altura"), S("b_h", width, "m", "largura"), S("e_n", grout, "m", "argamassa"), S("t_pv,min", tmin, "m", "espessura mínima"), S("M_Sd", msd, "kN·m", "momento na solda") },
            Value = vrd,
            Unit = "kN",
            Norm = Nbr8800.Ref("6.7.2.4"),
            Verdict = Nbr8800.Verdict(shear, vrd),
            Comment = tmin > basePlateThickness ? "t_pv,min passa da placa de base: aumente a placa de base." : "O bloco precisa de armadura para o arrancamento do cone (NBR 6118).",
        };
        return (new ConnectionResult(vrd, step), tmin, msd);
    }

    /// <summary>
    /// Força cortante resistente com arruelas soldadas à placa de base (6.7.2.5), somada nos chumbadores:
    /// V_Rd,i = [√((1 + α²)·F_v,Rd,i² − (0,533·F_t,Sd,i)²) − α·0,533·F_t,Sd,i]/(1 + α²) ≤ 5·d_b²·σ_c,Rd, com
    /// α = 1,45·(t_p + 0,5·t_a)/d_b·(f_ub·γ_a1)/(f_y·γ_a2).
    /// </summary>
    /// <param name="b">Base.</param>
    /// <param name="washerThickness">t_a.</param>
    /// <param name="anchorTension">F_t,Sd por chumbador (de <see cref="Check"/>).</param>
    /// <param name="anchorShearResistance">F_v,Rd do chumbador (6.3.3.2).</param>
    public static ConnectionResult WeldedWashers(ColumnBase b, double washerThickness, double anchorTension, double anchorShearResistance)
    {
        ArgumentNullException.ThrowIfNull(b);
        Nbr8800.Positive(washerThickness, anchorShearResistance);
        var sigmaRd = BearingStrength(b.Fck, b.ConcreteAreaRatio);
        var alpha = 1.45 * (b.PlateThickness + 0.5 * washerThickness) / b.AnchorDiameter * (b.Anchor.Fu * Nbr8800.GammaA1) / (b.Plate.Fy * Nbr8800.GammaA2);
        var t = 0.533 * Math.Max(anchorTension, 0);
        var a2 = 1 + alpha * alpha;
        var root = a2 * anchorShearResistance * anchorShearResistance - t * t;
        var vi = root <= 0 ? 0 : Math.Min((Math.Sqrt(root) - alpha * t) / a2, 5 * b.AnchorDiameter * b.AnchorDiameter * sigmaRd);
        vi = Math.Max(vi, 0);
        var vrd = b.Anchors * vi;
        return new ConnectionResult(vrd, new CalcStep
        {
            Id = "nbr8800.base.arruelas",
            Title = "Arruelas soldadas à placa de base",
            Formula = "V_Rd = Σ [√((1 + α²)·F_v,Rd,i² − (0,533·F_t,Sd,i)²) − α·(0,533·F_t,Sd,i)]/(1 + α²) ≤ 5·d_b²·σ_c,Rd",
            Symbols = new[] { S("α", alpha, "", "6.7.2.5"), S("F_v,Rd,i", anchorShearResistance, "kN", "chumbador"), S("F_t,Sd,i", anchorTension, "kN", "tração no chumbador"), S("V_Rd,i", vi, "kN", "por chumbador") },
            Value = vrd,
            Unit = "kN",
            Norm = Nbr8800.Ref("6.7.2.5"),
        });
    }
}
