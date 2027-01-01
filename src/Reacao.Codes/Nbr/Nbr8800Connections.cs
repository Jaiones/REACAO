using Reacao.Codes.Trail;
using static Reacao.Codes.Nbr.Nbr8800Compression;

namespace Reacao.Codes.Nbr;

/// <summary>Resultado de uma verificação de ligação: a força (ou momento) resistente de cálculo e a trilha.</summary>
public sealed record ConnectionResult(double Resistance, CalcStep Trail);

/// <summary>Classificação da ligação viga-pilar pela rigidez (6.1.2).</summary>
public enum ConnectionRigidity
{
    /// <summary>Rotulada: S_i ≤ 0,5·E·I_v/L_v.</summary>
    Pinned,

    /// <summary>Semirrígida: entre os dois limites, ou rígida pela rigidez mas com K_v/K_p &lt; 0,1.</summary>
    SemiRigid,

    /// <summary>Rígida: S_i ≥ 25·E·I_v/L_v, com K_v/K_p ≥ 0,1.</summary>
    Rigid,
}

/// <summary>Solicitação numa solda de penetração (Tabela 9).</summary>
public enum GrooveStress
{
    /// <summary>Tração ou compressão paralelas ao eixo da solda: não precisa ser considerada.</summary>
    Parallel,

    /// <summary>Tração normal à seção efetiva.</summary>
    NormalTension,

    /// <summary>Compressão normal à seção efetiva.</summary>
    NormalCompression,

    /// <summary>Cisalhamento na seção efetiva.</summary>
    Shear,
}

/// <summary>Tipo de furo (Tabela 14).</summary>
public enum HoleKind
{
    /// <summary>Furo-padrão.</summary>
    Standard,

    /// <summary>Furo alargado.</summary>
    Oversized,

    /// <summary>Furo pouco alongado.</summary>
    ShortSlot,

    /// <summary>Furo muito alongado.</summary>
    LongSlot,
}

/// <summary>Dimensões de um furo (m): largura e comprimento (iguais no furo redondo).</summary>
public sealed record HoleSize(double Width, double Length);

/// <summary>Tipo de parafuso ou barra, para 6.3.3.</summary>
public enum BoltKind
{
    /// <summary>Parafuso comum (ASTM A307, ISO 4.6).</summary>
    Common,

    /// <summary>Parafuso de alta resistência (ASTM F3125 A325/F1852/A490/F2280, ISO 8.8 e 10.9).</summary>
    HighStrength,

    /// <summary>Barra redonda rosqueada.</summary>
    Rod,
}

/// <summary>Material do parafuso (Tabela A.3) ou da barra redonda rosqueada. Tensões em kN/m².</summary>
/// <param name="Name">Especificação.</param>
/// <param name="Fyb">Escoamento (0 quando a especificação não o dá).</param>
/// <param name="Fub">Ruptura.</param>
/// <param name="Kind">Comum, alta resistência ou barra.</param>
public sealed record BoltMaterial(string Name, double Fyb, double Fub, BoltKind Kind)
{
    /// <summary>ASTM A307.</summary>
    public static BoltMaterial A307 { get; } = new("ASTM A307", 0, 415e3, BoltKind.Common);

    /// <summary>ISO 4016 classe 4.6.</summary>
    public static BoltMaterial Iso46 { get; } = new("ISO 4016 classe 4.6", 235e3, 400e3, BoltKind.Common);

    /// <summary>ASTM F3125 grau A325 (e F1852).</summary>
    public static BoltMaterial A325 { get; } = new("ASTM F3125 A325", 635e3, 830e3, BoltKind.HighStrength);

    /// <summary>ISO 4016 classe 8.8.</summary>
    public static BoltMaterial Iso88 { get; } = new("ISO 4016 classe 8.8", 640e3, 800e3, BoltKind.HighStrength);

    /// <summary>ASTM F3125 grau A490 (e F2280).</summary>
    public static BoltMaterial A490 { get; } = new("ASTM F3125 A490", 895e3, 1040e3, BoltKind.HighStrength);

    /// <summary>ISO 4016 classe 10.9.</summary>
    public static BoltMaterial Iso109 { get; } = new("ISO 4016 classe 10.9", 900e3, 1000e3, BoltKind.HighStrength);

    /// <summary>Barra redonda rosqueada do aço dado (chumbador ASTM A36: f_y 250 MPa, f_u 400 MPa, 6.7.1.5-c).</summary>
    public static BoltMaterial Rod(SteelGrade steel) => new("barra redonda rosqueada", steel.Fy, steel.Fu, BoltKind.Rod);
}

/// <summary>Resultado do efeito alavanca (6.3.5).</summary>
/// <param name="RigidThickness">Espessura para placa rígida, sem efeito alavanca (6.3.5.3).</param>
/// <param name="FlexibleThickness">Espessura mínima da placa flexível com o efeito alavanca (6.3.5.4).</param>
/// <param name="Alpha">α.</param>
/// <param name="Beta">β.</param>
/// <param name="Trail">Trilha.</param>
public sealed record PryingResult(double RigidThickness, double FlexibleThickness, double Alpha, double Beta, CalcStep Trail);

/// <summary>Resultado do pino (6.4.2).</summary>
public sealed record PinResult(double Moment, double Shear, double Bearing, CalcStep Trail);

/// <summary>
/// Ligações metálicas pela NBR 8800:2024, Seção 6: rigidez (6.1.2), soldas (6.2), parafusos e barras rosqueadas (6.3),
/// pinos (6.4), elementos de ligação (6.5) e pressão de contato (6.6). Bases de pilares (6.7) estão em
/// <see cref="Nbr8800ColumnBase"/>. Unidades: kN e m.
/// </summary>
public static class Nbr8800Connections
{
    /// <summary>γ_w1 da Tabela 9 (nota h), combinações normais, especiais ou de construção.</summary>
    public const double GammaW1 = 1.25;

    /// <summary>γ_w2 da Tabela 9 (nota i), combinações normais, especiais ou de construção.</summary>
    public const double GammaW2 = 1.35;

    /// <summary>Coeficiente de atrito da superfície classe A (e C), 6.3.4.3.</summary>
    public const double FrictionClassA = 0.30;

    /// <summary>Coeficiente de atrito da superfície classe B, 6.3.4.3.</summary>
    public const double FrictionClassB = 0.50;

    /// <summary>Coeficiente de atrito da superfície galvanizada a quente, 6.3.4.3.</summary>
    public const double FrictionGalvanized = 0.20;

    // ---------- 6.1.2 Rigidez ----------

    /// <summary>
    /// Classifica a ligação viga-pilar (6.1.2.1 e 6.1.2.2): rotulada se S_i ≤ 0,5·E·I_v/L_v, rígida se
    /// S_i ≥ 25·E·I_v/L_v (desde que K_v/K_p ≥ 0,1 em cada andar, quando informado), semirrígida entre os dois.
    /// </summary>
    /// <param name="initialStiffness">S_i (kN·m/rad), rigidez a 2/3 do momento resistente.</param>
    /// <param name="elasticModulus">E.</param>
    /// <param name="beamInertia">I_v.</param>
    /// <param name="beamSpan">L_v.</param>
    /// <param name="kvOverKp">K_v/K_p do andar (6.1.2.2); sem ele, não se testa.</param>
    public static ConnectionRigidity Classify(double initialStiffness, double elasticModulus, double beamInertia, double beamSpan, double? kvOverKp = null)
    {
        Nbr8800.Positive(initialStiffness, elasticModulus, beamInertia, beamSpan);
        var k = elasticModulus * beamInertia / beamSpan;
        if (initialStiffness <= 0.5 * k)
            return ConnectionRigidity.Pinned;
        if (initialStiffness >= 25 * k && !(kvOverKp < 0.1))
            return ConnectionRigidity.Rigid;
        return ConnectionRigidity.SemiRigid;
    }

    // ---------- 6.2 Soldas ----------

    /// <summary>
    /// Garganta efetiva do filete (6.2.2.2-b): 0,707·d_w; no arco submerso, igual à perna até 10 mm e perna·0,707 +
    /// 3 mm acima disso.
    /// </summary>
    public static double FilletThroat(double leg, bool submergedArc = false)
    {
        Nbr8800.Positive(leg);
        var t = leg * Math.Sqrt(0.5);
        return !submergedArc ? t : leg <= 0.010 ? leg : t + 0.003;
    }

    /// <summary>
    /// Fator β do filete longitudinal longo (6.2.2.2-d): 1,2 − 0,002·ℓ_w/d_w entre 0,6 e 1,0; acima de 300·d_w,
    /// o comprimento efetivo fica 180·d_w. Devolve o comprimento efetivo.
    /// </summary>
    public static double FilletEffectiveLength(double length, double leg)
    {
        Nbr8800.Positive(length, leg);
        if (length > 300 * leg)
            return 180 * leg;
        return length * Math.Clamp(1.2 - 0.002 * length / leg, 0.6, 1.0);
    }

    /// <summary>Perna mínima do filete pela parte menos espessa (Tabela 11).</summary>
    public static double MinFilletLeg(double thinnerPart)
    {
        Nbr8800.Positive(thinnerPart);
        var t = thinnerPart * 1000;
        return (t <= 6.3 ? 3 : t <= 12.5 ? 5 : t <= 19 ? 6 : 8) / 1000.0;
    }

    /// <summary>Perna máxima ao longo de bordas (6.2.6.2.2): a espessura abaixo de 6,3 mm, senão a espessura − 1,5 mm.</summary>
    public static double MaxFilletLeg(double edgeThickness)
    {
        Nbr8800.Positive(edgeThickness);
        return edgeThickness < 0.0063 ? edgeThickness : edgeThickness - 0.0015;
    }

    /// <summary>Garganta efetiva mínima da solda de penetração parcial (Tabela 10).</summary>
    public static double MinPartialThroat(double thinnerPart)
    {
        Nbr8800.Positive(thinnerPart);
        var t = thinnerPart * 1000;
        double g = t <= 6.3 ? 3 : t <= 12.5 ? 5 : t <= 19 ? 6 : t <= 37.5 ? 8 : t <= 57 ? 10 : t <= 150 ? 13 : 16;
        return g / 1000;
    }

    /// <summary>
    /// Filete de solda (Tabela 9 e 6.2.5.2-a): F_w,Rd = 0,6·A_w·f_w/γ_w2·[1 + 0,5·(sen θ)^1,5]; com θ = 0 é o valor
    /// da Tabela 9. O metal-base deve atender a 6.5 (<see cref="ElementShear"/>).
    /// </summary>
    /// <param name="leg">d_w, perna.</param>
    /// <param name="length">Comprimento efetivo (6.2.2.2-c e d; <see cref="FilletEffectiveLength"/>).</param>
    /// <param name="fw">f_w do eletrodo (Tabela A.4: 415, 485 ou 550 MPa, em kN/m²).</param>
    /// <param name="angle">θ, ângulo entre a resultante e o eixo do grupo (rad), para filetes em linha ou paralelos.</param>
    /// <param name="submergedArc">Arco submerso (garganta de 6.2.2.2-b).</param>
    /// <param name="force">F_w,Sd, para a conclusão.</param>
    public static ConnectionResult FilletWeld(double leg, double length, double fw, double angle = 0, bool submergedArc = false, double? force = null)
    {
        Nbr8800.Positive(leg, length, fw);
        var throat = FilletThroat(leg, submergedArc);
        var aw = throat * length;
        var dir = 1 + 0.5 * Math.Pow(Math.Abs(Math.Sin(angle)), 1.5);
        var rd = 0.6 * aw * fw / GammaW2 * dir;
        var step = new CalcStep
        {
            Id = "nbr8800.ligacao.filete",
            Title = "Filete de solda",
            Formula = "F_w,Rd = 0,6·A_w·f_w/γ_w2 · [1 + 0,5·(sen θ)^1,5], A_w = garganta · comprimento",
            Symbols = new[] { S("d_w", leg, "m", "perna"), S("a", throat, "m", "garganta efetiva (6.2.2.2-b)"), S("ℓ", length, "m", "comprimento efetivo"), S("f_w", fw, "kN/m²", "resistência do metal da solda (Tabela A.4)"), S("θ", angle * 180 / Math.PI, "°", "ângulo da resultante com o eixo"), S("γ_w2", GammaW2, "", "ponderação (Tabela 9, nota i)") },
            Value = rd,
            Unit = "kN",
            Norm = Nbr8800.Ref(angle == 0 ? "6.2.5.1" : "6.2.5.2-a)", "Tabela 9"),
            Verdict = force is { } f ? Nbr8800.Verdict(f, rd) : null,
            Comment = "O metal-base deve atender a 6.5.",
        };
        return new ConnectionResult(rd, step);
    }

    /// <summary>
    /// Solda de penetração (Tabela 9). Penetração total: tração ou compressão normal A_MB·f_y/γ_a1, cisalhamento
    /// 0,6·A_MB·f_y/γ_a1. Penetração parcial: tração ou compressão normal min(A_MB·f_y/γ_a1; 0,6·A_w·f_w/γ_w1),
    /// cisalhamento 0,6·A_w·f_w/γ_w2 (metal-base por 6.5). Tensões paralelas ao eixo não precisam ser consideradas.
    /// </summary>
    /// <param name="complete">Penetração total.</param>
    /// <param name="stress">Solicitação.</param>
    /// <param name="length">Comprimento efetivo (6.2.2.1-b).</param>
    /// <param name="throat">Garganta efetiva (total: a menor espessura; parcial: Tabela 6).</param>
    /// <param name="baseThickness">Espessura do metal-base menos espesso, para A_MB.</param>
    /// <param name="baseSteel">Aço do metal-base (o de menor f_y da junta).</param>
    /// <param name="fw">f_w.</param>
    /// <param name="force">Solicitação de cálculo.</param>
    public static ConnectionResult GrooveWeld(bool complete, GrooveStress stress, double length, double throat, double baseThickness, SteelGrade baseSteel, double fw, double? force = null)
    {
        ArgumentNullException.ThrowIfNull(baseSteel);
        Nbr8800.Positive(length, throat, baseThickness, baseSteel.Fy, fw);
        var amb = length * baseThickness;
        var aw = length * throat;
        double rd;
        string formula;
        if (stress == GrooveStress.Parallel)
        {
            rd = double.PositiveInfinity;
            formula = "não precisa ser considerada";
        }
        else if (complete)
        {
            var shear = stress == GrooveStress.Shear;
            rd = (shear ? 0.6 : 1.0) * amb * baseSteel.Fy / Nbr8800.GammaA1;
            formula = shear ? "F_w,Rd = 0,6·A_MB·f_y/γ_a1" : "F_w,Rd = A_MB·f_y/γ_a1";
        }
        else if (stress == GrooveStress.Shear)
        {
            rd = 0.6 * aw * fw / GammaW2;
            formula = "F_w,Rd = 0,6·A_w·f_w/γ_w2 (metal-base por 6.5)";
        }
        else
        {
            rd = Math.Min(amb * baseSteel.Fy / Nbr8800.GammaA1, 0.6 * aw * fw / GammaW1);
            formula = "F_w,Rd = min(A_MB·f_y/γ_a1; 0,6·A_w·f_w/γ_w1)";
        }

        var step = new CalcStep
        {
            Id = "nbr8800.ligacao.penetracao",
            Title = complete ? "Solda de penetração total" : "Solda de penetração parcial",
            Formula = formula,
            Symbols = new[] { S("A_MB", amb, "m²", "área do metal-base"), S("A_w", aw, "m²", "área efetiva da solda"), S("f_y", baseSteel.Fy, "kN/m²", "escoamento do metal-base"), S("f_w", fw, "kN/m²", "metal da solda") },
            Value = rd,
            Unit = "kN",
            Norm = Nbr8800.Ref("6.2.5.1", "Tabela 9"),
            Verdict = force is { } f && !double.IsInfinity(rd) ? Nbr8800.Verdict(f, rd) : null,
        };
        return new ConnectionResult(rd, step);
    }

    /// <summary>
    /// Grupo de filetes com carga concêntrica, longitudinais e transversais (6.2.5.2-c):
    /// max(F_wℓ + F_wt; 0,85·F_wℓ + 1,5·F_wt), com F_wℓ e F_wt da Tabela 9 (θ = 0).
    /// </summary>
    public static ConnectionResult FilletGroupConcentric(double longitudinal, double transverse, double? force = null)
    {
        if (longitudinal < 0 || transverse < 0)
            throw new ArgumentOutOfRangeException(nameof(longitudinal), "As forças resistentes não podem ser negativas.");
        var a = longitudinal + transverse;
        var b = 0.85 * longitudinal + 1.5 * transverse;
        var rd = Math.Max(a, b);
        var step = new CalcStep
        {
            Id = "nbr8800.ligacao.filete.grupo",
            Title = "Grupo de filetes longitudinais e transversais",
            Formula = "F_w,Rd = max(F_wℓ,Rd + F_wt,Rd; 0,85·F_wℓ,Rd + 1,5·F_wt,Rd)",
            Symbols = new[] { S("F_wℓ,Rd", longitudinal, "kN", "filetes longitudinais"), S("F_wt,Rd", transverse, "kN", "filetes transversais") },
            Value = rd,
            Unit = "kN",
            Norm = Nbr8800.Ref("6.2.5.2-c)"),
            Verdict = force is { } f ? Nbr8800.Verdict(f, rd) : null,
        };
        return new ConnectionResult(rd, step);
    }

    /// <summary>Trecho reto de filete num grupo, em coordenadas do plano (m).</summary>
    public sealed record WeldSegment(double X1, double Y1, double X2, double Y2, double Leg);

    /// <summary>
    /// Grupo de filetes no plano com carga excêntrica, pelo centro instantâneo de rotação (6.2.5.2-b). A carga é
    /// paralela a y e passa a uma distância <paramref name="eccentricity"/> do centroide do grupo, medida em x.
    /// Cada trecho é dividido em elementos; o centro instantâneo sai do equilíbrio (ΣF_x = 0, ΣF_y = P), e P do
    /// equilíbrio de momentos. Devolve P, a força resistente de cálculo do grupo.
    /// </summary>
    /// <param name="segments">Trechos de filete.</param>
    /// <param name="eccentricity">Excentricidade da carga em relação ao centroide (m), maior que zero.</param>
    /// <param name="fw">f_w.</param>
    /// <param name="force">P_Sd, para a conclusão.</param>
    /// <param name="elementsPerSegment">Elementos por trecho.</param>
    public static ConnectionResult FilletGroupEccentric(IReadOnlyList<WeldSegment> segments, double eccentricity, double fw, double? force = null, int elementsPerSegment = 40)
    {
        ArgumentNullException.ThrowIfNull(segments);
        if (segments.Count == 0)
            throw new ArgumentException("O grupo precisa de pelo menos um trecho de solda.", nameof(segments));
        Nbr8800.Positive(eccentricity, fw);
        var els = Discretize(segments, elementsPerSegment);
        var total = els.Sum(e => e.Length);
        var xc = els.Sum(e => e.X * e.Length) / total;
        var yc = els.Sum(e => e.Y * e.Length) / total;
        var polar = els.Sum(e => ((e.X - xc) * (e.X - xc) + (e.Y - yc) * (e.Y - yc)) * e.Length) + els.Sum(e => e.Length * e.Length * e.Length / 12);
        var xl = xc + eccentricity;

        // Estimativa elástica do centro instantâneo: r_0 = J/(L·e) do lado oposto à carga.
        var x0 = xc - polar / (total * eccentricity);
        var y0 = yc;
        var (gx, gy, p) = IcrResidual(els, x0, y0, xl, fw);
        for (var it = 0; it < 200 && Math.Abs(gx) + Math.Abs(gy) > 1e-9 * Math.Max(p, 1e-12); it++)
        {
            var h = 1e-6 * Math.Max(Math.Sqrt(total * total + eccentricity * eccentricity), 1e-3);
            var (gxa, gya, _) = IcrResidual(els, x0 + h, y0, xl, fw);
            var (gxb, gyb, _) = IcrResidual(els, x0, y0 + h, xl, fw);
            double j11 = (gxa - gx) / h, j12 = (gxb - gx) / h, j21 = (gya - gy) / h, j22 = (gyb - gy) / h;
            var det = j11 * j22 - j12 * j21;
            if (Math.Abs(det) < 1e-300)
                break;
            var dx = (-gx * j22 + gy * j12) / det;
            var dy = (-gy * j11 + gx * j21) / det;
            var lambda = 1.0;
            for (var k = 0; k < 30; k++, lambda /= 2)
            {
                var trial = IcrResidual(els, x0 + lambda * dx, y0 + lambda * dy, xl, fw);
                if (Math.Abs(trial.Gx) + Math.Abs(trial.Gy) < Math.Abs(gx) + Math.Abs(gy) || k == 29)
                {
                    x0 += lambda * dx;
                    y0 += lambda * dy;
                    (gx, gy, p) = trial;
                    break;
                }
            }
        }

        if (Math.Abs(gx) + Math.Abs(gy) > 1e-6 * p)
            throw new InvalidOperationException("O centro instantâneo de rotação não convergiu.");

        var step = new CalcStep
        {
            Id = "nbr8800.ligacao.filete.excentrico",
            Title = "Grupo de filetes com carga excêntrica (centro instantâneo de rotação)",
            Formula = "F_wi,Rd = 0,6·f_w/γ_w2·A_wi·[1 + 0,5·(sen θ_i)^1,5]·f(p_i), f(p) = [p·(1,9 − 0,9p)]^0,3; P·r_P = Σ F_wi,Rd·r_i",
            Symbols = new[] { S("e", eccentricity, "m", "excentricidade em relação ao centroide"), S("x_0", x0 - xc, "m", "centro instantâneo, em relação ao centroide"), S("y_0", y0 - yc, "m", "centro instantâneo, em relação ao centroide"), S("f_w", fw, "kN/m²", "metal da solda"), S("n", els.Count, "", "elementos") },
            Value = p,
            Unit = "kN",
            Norm = Nbr8800.Ref("6.2.5.2-b)"),
            Verdict = force is { } f ? Nbr8800.Verdict(f, p) : null,
        };
        return new ConnectionResult(p, step);
    }

    /// <summary>Momento resistente do grupo de filetes com o centro de rotação no centroide (torção pura, 6.2.5.2-b).</summary>
    public static double FilletGroupPureMoment(IReadOnlyList<WeldSegment> segments, double fw, int elementsPerSegment = 40)
    {
        var els = Discretize(segments, elementsPerSegment);
        var total = els.Sum(e => e.Length);
        var xc = els.Sum(e => e.X * e.Length) / total;
        var yc = els.Sum(e => e.Y * e.Length) / total;
        return IcrForces(els, xc, yc, fw).Sum(r => r.R * r.Radius);
    }

    private sealed record WeldElement(double X, double Y, double Ux, double Uy, double Length, double Leg);

    private static List<WeldElement> Discretize(IReadOnlyList<WeldSegment> segments, int n)
    {
        if (n < 1)
            throw new ArgumentOutOfRangeException(nameof(n));
        var list = new List<WeldElement>();
        foreach (var s in segments)
        {
            var len = Math.Sqrt((s.X2 - s.X1) * (s.X2 - s.X1) + (s.Y2 - s.Y1) * (s.Y2 - s.Y1));
            Nbr8800.Positive(len, s.Leg);
            double ux = (s.X2 - s.X1) / len, uy = (s.Y2 - s.Y1) / len;
            for (var i = 0; i < n; i++)
            {
                var t = (i + 0.5) / n;
                list.Add(new WeldElement(s.X1 + t * (s.X2 - s.X1), s.Y1 + t * (s.Y2 - s.Y1), ux, uy, len / n, s.Leg));
            }
        }

        return list;
    }

    /// <summary>Forças nos elementos para a rotação em torno de (x0, y0), com direção anti-horária (perpendicular a r).</summary>
    private static List<(double R, double Radius, double Fx, double Fy)> IcrForces(List<WeldElement> els, double x0, double y0, double fw)
    {
        var data = els.Select(e =>
        {
            double rx = e.X - x0, ry = e.Y - y0;
            var r = Math.Max(Math.Sqrt(rx * rx + ry * ry), 1e-12);
            double vx = -ry / r, vy = rx / r;
            var cos = Math.Min(1, Math.Abs(vx * e.Ux + vy * e.Uy));
            var theta = Math.Acos(cos) * 180 / Math.PI;
            var du = Math.Min(1.087 * Math.Pow(theta + 6, -0.65) * e.Leg, 0.17 * e.Leg);
            var dm = 0.209 * Math.Pow(theta + 2, -0.32) * e.Leg;
            return (e, r, vx, vy, theta, du, dm);
        }).ToList();
        var crit = data.Min(d => d.du / d.r);
        return data.Select(d =>
        {
            var delta = crit * d.r;
            var p = delta / d.dm;
            var f = Math.Pow(Math.Max(p * (1.9 - 0.9 * p), 0), 0.3);
            var aw = d.e.Leg * Math.Sqrt(0.5) * d.e.Length;
            var rf = 0.6 * fw / GammaW2 * aw * (1 + 0.5 * Math.Pow(Math.Sin(d.theta * Math.PI / 180), 1.5)) * f;
            return (rf, d.r, rf * d.vx, rf * d.vy);
        }).ToList();
    }

    private static (double Gx, double Gy, double P) IcrResidual(List<WeldElement> els, double x0, double y0, double xl, double fw)
    {
        var forces = IcrForces(els, x0, y0, fw);
        var m = forces.Sum(f => f.R * f.Radius);
        var arm = xl - x0;
        var p = m / Math.Max(Math.Abs(arm), 1e-12);
        return (forces.Sum(f => f.Fx), forces.Sum(f => f.Fy) - p, p);
    }

    // ---------- 6.3 Parafusos ----------

    private static readonly (double D, double Std, double Over, double ShortW, double ShortL, double LongL)[] HolesMm =
    {
        (16, 18, 20, 18, 22, 40), (20, 22, 24, 22, 26, 50), (22, 24, 28, 24, 30, 55),
        (24, 27, 30, 27, 32, 60), (27, 30, 35, 30, 37, 67), (30, 33, 38, 33, 40, 75),
    };

    private static readonly (double D, double Std, double Over, double ShortW, double ShortL, double LongL)[] HolesIn =
    {
        (0.5, 9 / 16.0, 5 / 8.0, 9 / 16.0, 11 / 16.0, 1.25), (0.625, 11 / 16.0, 13 / 16.0, 11 / 16.0, 7 / 8.0, 1 + 9 / 16.0),
        (0.75, 13 / 16.0, 15 / 16.0, 13 / 16.0, 1, 1 + 7 / 8.0), (0.875, 15 / 16.0, 1 + 1 / 16.0, 15 / 16.0, 1 + 1 / 8.0, 2 + 3 / 16.0),
        (1, 1.125, 1.25, 1.125, 1 + 5 / 16.0, 2.5),
    };

    /// <summary>Folga (pol) entre a bitola e o nominal em milímetros dela: 25 mm é 1 pol (25,4) e 12,5 mm é 1/2 (12,7).</summary>
    private const double NominalInch = 0.4 / 25.4 + 1e-6;

    /// <summary>
    /// Dimensões máximas do furo (Tabela 14), para diâmetros em milímetros (16 a 30, e ≥ 36) ou em polegadas
    /// (1/2 a 1, e ≥ 1 1/8). A bitola em polegadas escrita pelo nominal em milímetros (25 mm para 1 pol, 19 para 3/4)
    /// usa a linha da polegada. Outros diâmetros não estão na tabela.
    /// </summary>
    public static HoleSize Hole(double diameter, HoleKind kind)
    {
        Nbr8800.Positive(diameter);
        var mm = diameter * 1000;
        var inch = mm / 25.4;
        (double Std, double Over, double ShortW, double ShortL, double LongL) row;
        double unit;
        var m = HolesMm.Where(r => Math.Abs(r.D - mm) < 0.05).ToArray();
        var i = HolesIn.Where(r => Math.Abs(r.D - inch) < NominalInch).ToArray();
        if (m.Length == 1)
            (row, unit) = ((m[0].Std, m[0].Over, m[0].ShortW, m[0].ShortL, m[0].LongL), 0.001);
        else if (i.Length == 1)
            (row, unit) = ((i[0].Std, i[0].Over, i[0].ShortW, i[0].ShortL, i[0].LongL), 0.0254);
        else if (mm >= 36 - 0.05)
            (row, unit) = ((mm + 3, mm + 8, mm + 3, mm + 10, 2.5 * mm), 0.001);
        else if (inch >= 1.125 - 0.002)
            (row, unit) = ((inch + 0.125, inch + 5 / 16.0, inch + 0.125, inch + 0.375, 2.5 * inch), 0.0254);
        else
            throw new ArgumentException($"O diâmetro {mm:0.##} mm não está na Tabela 14.", nameof(diameter));

        return kind switch
        {
            HoleKind.Standard => new HoleSize(row.Std * unit, row.Std * unit),
            HoleKind.Oversized => new HoleSize(row.Over * unit, row.Over * unit),
            HoleKind.ShortSlot => new HoleSize(row.ShortW * unit, row.ShortL * unit),
            _ => new HoleSize(row.ShortW * unit, row.LongL * unit),
        };
    }

    /// <summary>Distância mínima entre centros de furos (6.3.9): 2,7·d_b (de preferência 3·d_b).</summary>
    public static double MinSpacing(double diameter) => 2.7 * diameter;

    /// <summary>
    /// Espaçamento máximo entre parafusos que ligam chapa a perfil ou a outra chapa (6.3.10): min(24·t; 300 mm), ou
    /// min(14·t; 180 mm) em aço resistente à corrosão não pintado exposto à corrosão atmosférica.
    /// </summary>
    public static double MaxSpacing(double thinnerPart, bool weatheringUnpainted = false) =>
        weatheringUnpainted ? Math.Min(14 * thinnerPart, 0.180) : Math.Min(24 * thinnerPart, 0.300);

    /// <summary>Distância máxima do centro do parafuso à borda (6.3.12): min(12·t; 150 mm).</summary>
    public static double MaxEdgeDistance(double thickness) => Math.Min(12 * thickness, 0.150);

    /// <summary>
    /// Distância mínima do centro do furo à borda (6.3.11): Tabela 16 para furo-padrão, mais o acréscimo da Tabela 17
    /// para furos alargados ou alongados (só se o maior eixo do furo for perpendicular à borda).
    /// </summary>
    public static double MinEdgeDistance(double diameter, HoleKind kind = HoleKind.Standard, bool slotPerpendicularToEdge = true)
    {
        Nbr8800.Positive(diameter);
        var mm = diameter * 1000;
        var inch = mm / 25.4;
        double baseMm;
        (double D, double E)[] tableMm = { (16, 22), (20, 26), (22, 28), (24, 30), (27, 34), (30, 38) };
        (double D, double E)[] tableIn = { (0.5, 19), (0.625, 22), (0.75, 25), (0.875, 28), (1, 32), (1.125, 38), (1.25, 41) };
        var m = tableMm.Where(r => Math.Abs(r.D - mm) < 0.05).ToArray();
        var i = tableIn.Where(r => Math.Abs(r.D - inch) < NominalInch).ToArray();
        if (m.Length == 1)
            baseMm = m[0].E;
        else if (i.Length == 1)
            baseMm = i[0].E;
        else if (mm >= 36 - 0.05 || inch > 1.25)
            baseMm = 1.25 * mm;
        else
            throw new ArgumentException($"O diâmetro {mm:0.##} mm não está na Tabela 16.", nameof(diameter));

        var big = mm >= 27 - 0.05;
        var inc = kind switch
        {
            HoleKind.Standard => 0,
            HoleKind.Oversized => mm <= 22.3 ? 2 : 3,
            HoleKind.ShortSlot => slotPerpendicularToEdge ? (big ? 5 : 3) : 0,
            _ => slotPerpendicularToEdge ? 0.75 * mm : 0,
        };
        return (baseMm + inc) / 1000;
    }

    /// <summary>Área bruta do parafuso, A_b = π·d_b²/4 (6.3.2.2).</summary>
    public static double BoltArea(double diameter) => Math.PI * diameter * diameter / 4;

    /// <summary>
    /// Tração no parafuso ou barra redonda rosqueada (6.3.3.1): 0,75·A_b·f_ub/γ_a2; na barra rosqueada que não é
    /// chumbador, limitada a A_b·f_y/γ_a1.
    /// </summary>
    public static ConnectionResult BoltTension(double diameter, BoltMaterial bolt, bool anchorRod = false, double? force = null)
    {
        ArgumentNullException.ThrowIfNull(bolt);
        Nbr8800.Positive(diameter, bolt.Fub);
        var ab = BoltArea(diameter);
        var rd = 0.75 * ab * bolt.Fub / Nbr8800.GammaA2;
        var capped = bolt.Kind == BoltKind.Rod && !anchorRod && bolt.Fyb > 0;
        if (capped)
            rd = Math.Min(rd, ab * bolt.Fyb / Nbr8800.GammaA1);
        var step = new CalcStep
        {
            Id = "nbr8800.ligacao.parafuso.tracao",
            Title = "Tração no parafuso",
            Formula = capped ? "F_t,Rd = min(0,75·A_b·f_ub/γ_a2; A_b·f_y/γ_a1)" : "F_t,Rd = 0,75·A_b·f_ub/γ_a2",
            Symbols = new[] { S("d_b", diameter, "m", "diâmetro"), S("A_b", ab, "m²", "área bruta"), S("f_ub", bolt.Fub, "kN/m²", bolt.Name), S("γ_a2", Nbr8800.GammaA2, "", "ponderação") },
            Value = rd,
            Unit = "kN",
            Norm = Nbr8800.Ref("6.3.3.1 e 6.3.2.2"),
            Verdict = force is { } f ? Nbr8800.Verdict(f, rd) : null,
        };
        return new ConnectionResult(rd, step);
    }

    /// <summary>
    /// Cisalhamento no parafuso (6.3.3.2), por plano de corte vezes o número de planos: 0,45·A_b·f_ub/γ_a2 com rosca
    /// no plano (e sempre para parafusos comuns), 0,56·A_b·f_ub/γ_a2 sem rosca. Reduções: pega longa (6.3.7), chapas
    /// de enchimento de 6,3 a 19 mm (6.5.7.2-a) e ligações por contato com mais de 950 mm (6.3.8, como divisão por 1,20).
    /// </summary>
    /// <param name="diameter">d_b.</param>
    /// <param name="bolt">Material.</param>
    /// <param name="threadsInPlane">O plano de corte passa pela rosca.</param>
    /// <param name="planes">Planos de corte.</param>
    /// <param name="gripLength">Pega; não informe para parafusos de alta resistência protendidos (6.3.7).</param>
    /// <param name="fillerThickness">Soma das espessuras das chapas de enchimento (6.5.7.2).</param>
    /// <param name="jointLength">Comprimento da ligação por contato em emenda de barra tracionada (6.3.8).</param>
    /// <param name="force">F_v,Sd total no parafuso.</param>
    public static ConnectionResult BoltShear(double diameter, BoltMaterial bolt, bool threadsInPlane = true, int planes = 1, double? gripLength = null, double fillerThickness = 0, double jointLength = 0, double? force = null)
    {
        ArgumentNullException.ThrowIfNull(bolt);
        Nbr8800.Positive(diameter, bolt.Fub, planes);
        var ab = BoltArea(diameter);
        var c = threadsInPlane || bolt.Kind == BoltKind.Common ? 0.45 : 0.56;
        var rd = planes * c * ab * bolt.Fub / Nbr8800.GammaA2;
        var factor = Reductions(diameter, gripLength, fillerThickness, jointLength, out var notes);
        rd *= factor;
        var step = new CalcStep
        {
            Id = "nbr8800.ligacao.parafuso.cisalhamento",
            Title = "Cisalhamento no parafuso",
            Formula = $"F_v,Rd = n · {c:0.00}·A_b·f_ub/γ_a2 · reduções",
            Symbols = new[] { S("d_b", diameter, "m", "diâmetro"), S("A_b", ab, "m²", "área bruta"), S("f_ub", bolt.Fub, "kN/m²", bolt.Name), S("n", planes, "", "planos de corte"), S("k", factor, "", "reduções (6.3.7, 6.3.8, 6.5.7.2)") },
            Value = rd,
            Unit = "kN",
            Norm = Nbr8800.Ref(threadsInPlane || bolt.Kind == BoltKind.Common ? "6.3.3.2-a)" : "6.3.3.2-b)"),
            Verdict = force is { } f ? Nbr8800.Verdict(f, rd) : null,
            Comment = notes,
        };
        return new ConnectionResult(rd, step);
    }

    /// <summary>
    /// Pressão de contato na parede do furo, com rasgamento (6.3.3.3), por furo: furos padrão, alargados, pouco
    /// alongados e muito alongados na direção da força, 1,2·ℓ_f·t·f_u/γ_a2 ≤ 2,4·d_b·t·f_u/γ_a2 com deformação
    /// limitada, ou 1,5 e 3,0 sem; muito alongados perpendiculares à força, 1,0 e 2,0.
    /// </summary>
    /// <param name="clearDistance">ℓ_f, da borda do furo à borda do furo adjacente ou à borda livre, na direção da força.</param>
    /// <param name="diameter">d_b.</param>
    /// <param name="thickness">t, da parte ligada.</param>
    /// <param name="steel">Aço da parede do furo.</param>
    /// <param name="deformationLimited">A deformação do furo em serviço é limitação de projeto.</param>
    /// <param name="longSlotPerpendicular">Furo muito alongado perpendicular à força.</param>
    /// <param name="fillerThickness">Chapas de enchimento (6.5.7.2-a).</param>
    /// <param name="jointLength">Ligação longa (6.3.8).</param>
    /// <param name="force">F_c,Sd.</param>
    public static ConnectionResult Bearing(double clearDistance, double diameter, double thickness, SteelGrade steel, bool deformationLimited = true, bool longSlotPerpendicular = false, double fillerThickness = 0, double jointLength = 0, double? force = null)
    {
        ArgumentNullException.ThrowIfNull(steel);
        Nbr8800.Positive(clearDistance, diameter, thickness, steel.Fu);
        var (a, b) = longSlotPerpendicular ? (1.0, 2.0) : deformationLimited ? (1.2, 2.4) : (1.5, 3.0);
        var tear = a * clearDistance * thickness * steel.Fu / Nbr8800.GammaA2;
        var bear = b * diameter * thickness * steel.Fu / Nbr8800.GammaA2;
        var factor = Reductions(diameter, null, fillerThickness, jointLength, out var notes);
        var rd = Math.Min(tear, bear) * factor;
        var step = new CalcStep
        {
            Id = "nbr8800.ligacao.parafuso.contato",
            Title = "Pressão de contato e rasgamento no furo",
            Formula = $"F_c,Rd = min({a:0.0}·ℓ_f·t·f_u/γ_a2; {b:0.0}·d_b·t·f_u/γ_a2)",
            Symbols = new[] { S("ℓ_f", clearDistance, "m", "distância livre na direção da força"), S("d_b", diameter, "m", "diâmetro"), S("t", thickness, "m", "espessura"), S("f_u", steel.Fu, "kN/m²", "ruptura da parede do furo"), S("k", factor, "", "reduções (6.3.8, 6.5.7.2)") },
            Value = rd,
            Unit = "kN",
            Norm = Nbr8800.Ref(longSlotPerpendicular ? "6.3.3.3-b)" : "6.3.3.3-a)"),
            Verdict = force is { } f ? Nbr8800.Verdict(f, rd) : null,
            Comment = (tear <= bear ? "Governa o rasgamento." : "Governa o esmagamento.") + notes,
        };
        return new ConnectionResult(rd, step);
    }

    private static double Reductions(double diameter, double? grip, double filler, double jointLength, out string notes)
    {
        var factor = 1.0;
        notes = string.Empty;
        if (grip is { } g && g > 5 * diameter)
        {
            var k = Math.Max(0, 1 - 0.01 * (g - 5 * diameter) / 0.0015);
            factor *= k;
            notes += $" Pega longa: redução para {k:0.###} (6.3.7).";
        }

        if (filler > 0.0063)
        {
            if (filler > 0.019)
                throw new ArgumentException("Com enchimento acima de 19 mm, estenda o enchimento ou acrescente parafusos (6.5.7.2-b e c).", nameof(filler));
            var k = 1 - 0.0154 * (filler * 1000 - 6.3);
            factor *= k;
            notes += $" Enchimento de {filler * 1000:0.#} mm: fator {k:0.###} (6.5.7.2-a).";
        }

        if (jointLength > 0.95)
        {
            factor /= 1.2;
            notes += " Ligação longa (> 950 mm): solicitação majorada por 1,20, aplicada aqui como divisão da resistência (6.3.8).";
        }

        notes = notes.Trim();
        return factor;
    }

    /// <summary>Interação de tração e cisalhamento no parafuso (6.3.3.4): (F_t,Sd/F_t,Rd)² + (F_v,Sd/F_v,Rd)² ≤ 1.</summary>
    public static CalcStep BoltInteraction(double tension, double tensionResistance, double shear, double shearResistance)
    {
        Nbr8800.Positive(tensionResistance, shearResistance);
        var u = Math.Pow(tension / tensionResistance, 2) + Math.Pow(shear / shearResistance, 2);
        return new CalcStep
        {
            Id = "nbr8800.ligacao.parafuso.interacao",
            Title = "Tração e cisalhamento combinados no parafuso",
            Formula = "(F_t,Sd/F_t,Rd)² + (F_v,Sd/F_v,Rd)² ≤ 1",
            Symbols = new[] { S("F_t,Sd", tension, "kN", "tração"), S("F_t,Rd", tensionResistance, "kN", "6.3.3.1"), S("F_v,Sd", shear, "kN", "cisalhamento"), S("F_v,Rd", shearResistance, "kN", "6.3.3.2") },
            Value = u,
            Norm = Nbr8800.Ref("6.3.3.4"),
            Verdict = new TrailVerdict(u <= 1, u),
        };
    }

    /// <summary>
    /// Alternativa à interação (Tabela 12): F_t,Sd ≤ f_ub·A_b/γ_a2 − 1,90·F_v,Sd, ou − 1,50·F_v,Sd nos parafusos de
    /// alta resistência com o plano de corte fora da rosca. As verificações isoladas continuam valendo.
    /// </summary>
    public static double TensionLimitTable12(double diameter, BoltMaterial bolt, double shear, bool threadsInPlane = true)
    {
        ArgumentNullException.ThrowIfNull(bolt);
        var k = bolt.Kind == BoltKind.HighStrength && !threadsInPlane ? 1.50 : 1.90;
        return bolt.Fub * BoltArea(diameter) / Nbr8800.GammaA2 - k * shear;
    }

    private static readonly (double D, double A325, double A490)[] PretensionTable =
    {
        (12.7, 53, 67), (15.875, 85, 106), (16, 91, 114), (19.05, 125, 157), (20, 142, 178), (22, 176, 221),
        (22.225, 173, 217), (24, 205, 257), (25.4, 227, 285), (27, 267, 334), (28.575, 286, 358), (30, 326, 408),
        (31.75, 363, 455), (34.925, 433, 542), (35, 433, 542), (36, 475, 595), (38.1, 527, 660),
    };

    /// <summary>Força de protensão mínima F_Tb (Tabela 19), em kN, dos graus A325/F1852 ou A490/F2280.</summary>
    public static double Pretension(double diameter, bool a490 = false)
    {
        var mm = diameter * 1000;
        var row = PretensionTable.Where(r => Math.Abs(r.D - mm) < 0.05).ToArray();
        if (row.Length == 0)
            throw new ArgumentException($"O diâmetro {mm:0.##} mm não está na Tabela 19.", nameof(diameter));
        return a490 ? row[0].A490 : row[0].A325;
    }

    /// <summary>
    /// Deslizamento como estado-limite último (6.3.4.3): F_f,Rd = 1,13·μ·C_e·F_Tb·n_s/γ_e·(1 − F_t,Sd/(1,13·F_Tb)),
    /// com γ_e da Tabela 13 (1,20 em furos alargados ou pouco alongados paralelos à força, 1,40 em muito alongados).
    /// Furos padrão e pouco alongados transversais à força tratam o deslizamento em serviço (<see cref="SlipService"/>).
    /// </summary>
    /// <param name="diameter">d_b.</param>
    /// <param name="a490">Grau A490/F2280 (senão A325/F1852).</param>
    /// <param name="friction">μ (classe A 0,30, B 0,50, galvanizada 0,20).</param>
    /// <param name="slipPlanes">n_s.</param>
    /// <param name="tension">F_t,Sd, tração de cálculo no parafuso.</param>
    /// <param name="longSlot">Furo muito alongado (γ_e = 1,40).</param>
    /// <param name="twoOrMoreFillers">Duas ou mais chapas de enchimento (C_e = 0,85).</param>
    /// <param name="exceptional">Combinação última excepcional (γ_e 1,00 ou 1,15).</param>
    /// <param name="force">F_v,Sd por parafuso.</param>
    public static ConnectionResult SlipUltimate(double diameter, bool a490, double friction, int slipPlanes = 1, double tension = 0, bool longSlot = false, bool twoOrMoreFillers = false, bool exceptional = false, double? force = null)
    {
        Nbr8800.Positive(friction, slipPlanes);
        var ftb = Pretension(diameter, a490);
        var ce = twoOrMoreFillers ? 0.85 : 1.0;
        var ge = exceptional ? (longSlot ? 1.15 : 1.00) : (longSlot ? 1.40 : 1.20);
        var rd = 1.13 * friction * ce * ftb * slipPlanes / ge * Math.Max(0, 1 - tension / (1.13 * ftb));
        var step = new CalcStep
        {
            Id = "nbr8800.ligacao.atrito.ultimo",
            Title = "Deslizamento (estado-limite último)",
            Formula = "F_f,Rd = 1,13·μ·C_e·F_Tb·n_s/γ_e·(1 − F_t,Sd/(1,13·F_Tb))",
            Symbols = new[] { S("μ", friction, "", "coeficiente de atrito"), S("C_e", ce, "", "chapas de enchimento"), S("F_Tb", ftb, "kN", "protensão mínima (Tabela 19)"), S("n_s", slipPlanes, "", "planos de deslizamento"), S("γ_e", ge, "", "Tabela 13"), S("F_t,Sd", tension, "kN", "tração no parafuso") },
            Value = rd,
            Unit = "kN",
            Norm = Nbr8800.Ref("6.3.4.3", "Tabela 13"),
            Verdict = force is { } f ? Nbr8800.Verdict(f, rd) : null,
        };
        return new ConnectionResult(rd, step);
    }

    /// <summary>
    /// Deslizamento como estado-limite de serviço (6.3.4.4): F_f,Rk = 0,80·μ·C_e·F_Tb·n_s·(1 − F_t,Sk/(0,80·F_Tb)),
    /// comparado à força cortante característica (combinação rara), ou a 70 % da de cálculo, simplificadamente.
    /// </summary>
    public static ConnectionResult SlipService(double diameter, bool a490, double friction, int slipPlanes = 1, double tension = 0, bool twoOrMoreFillers = false, double? force = null)
    {
        Nbr8800.Positive(friction, slipPlanes);
        var ftb = Pretension(diameter, a490);
        var ce = twoOrMoreFillers ? 0.85 : 1.0;
        var rk = 0.80 * friction * ce * ftb * slipPlanes * Math.Max(0, 1 - tension / (0.80 * ftb));
        var step = new CalcStep
        {
            Id = "nbr8800.ligacao.atrito.servico",
            Title = "Deslizamento (estado-limite de serviço)",
            Formula = "F_f,Rk = 0,80·μ·C_e·F_Tb·n_s·(1 − F_t,Sk/(0,80·F_Tb))",
            Symbols = new[] { S("μ", friction, "", "coeficiente de atrito"), S("C_e", ce, "", "chapas de enchimento"), S("F_Tb", ftb, "kN", "protensão mínima (Tabela 19)"), S("n_s", slipPlanes, "", "planos de deslizamento"), S("F_t,Sk", tension, "kN", "tração característica no parafuso") },
            Value = rk,
            Unit = "kN",
            Norm = Nbr8800.Ref("6.3.4.4"),
            Verdict = force is { } f ? Nbr8800.Verdict(f, rk) : null,
        };
        return new ConnectionResult(rk, step);
    }

    /// <summary>
    /// Efeito alavanca (6.3.5): β = (a + 0,5·d_b)/(b − 0,5·d_b)·(F_t,Rd/F_t0,Sd − 1), δ = 1 − d_f/p,
    /// α = 1 se β ≥ 1, senão min(1; β/(δ·(1 − β))); placa rígida t ≥ √(4·(b − 0,5·d_b)·F_t0,Sd·γ_a1/(p·f_u)) e
    /// placa flexível t ≥ √(4·(b − 0,5·d_b)·F_t0,Sd·γ_a1/(p·f_u·(1 + δ·α))). A dimensão a fica limitada a 1,25·b.
    /// </summary>
    /// <param name="b">Do eixo do parafuso à face da alma ou aba (Figura 15).</param>
    /// <param name="a">Do eixo do parafuso à borda da placa (Figura 15).</param>
    /// <param name="diameter">d_b.</param>
    /// <param name="holeDimension">d_f, dimensão do furo na direção da largura tributária.</param>
    /// <param name="tributaryWidth">p (p_ext ou p_int de 6.3.5.2).</param>
    /// <param name="thickness">t da placa.</param>
    /// <param name="boltResistance">F_t,Rd do parafuso (tração, ou tração com cisalhamento).</param>
    /// <param name="boltForce">F_t0,Sd, sem o efeito alavanca.</param>
    /// <param name="plate">Aço da placa.</param>
    public static PryingResult Prying(double b, double a, double diameter, double holeDimension, double tributaryWidth, double thickness, double boltResistance, double boltForce, SteelGrade plate)
    {
        ArgumentNullException.ThrowIfNull(plate);
        Nbr8800.Positive(b, a, diameter, holeDimension, tributaryWidth, thickness, boltResistance, boltForce, plate.Fu);
        if (b <= 0.5 * diameter)
            throw new ArgumentException("A dimensão b precisa passar de metade do diâmetro.", nameof(b));
        var aa = Math.Min(a, 1.25 * b);
        var bp = b - 0.5 * diameter;
        var beta = (aa + 0.5 * diameter) / bp * (boltResistance / boltForce - 1);
        if (beta < 0)
            throw new ArgumentException("β < 0: o parafuso não resiste à força sem o efeito alavanca e deve ser alterado (6.3.5.2).");
        var delta = 1 - holeDimension / tributaryWidth;
        var alpha = beta >= 1 ? 1 : Math.Min(1, beta / (delta * (1 - beta)));
        var rigid = Math.Sqrt(4 * bp * boltForce * Nbr8800.GammaA1 / (tributaryWidth * plate.Fu));
        var flexible = Math.Sqrt(4 * bp * boltForce * Nbr8800.GammaA1 / (tributaryWidth * plate.Fu * (1 + delta * alpha)));
        var step = new CalcStep
        {
            Id = "nbr8800.ligacao.alavanca",
            Title = "Efeito alavanca",
            Formula = "t ≥ √(4·(b − 0,5·d_b)·F_t0,Sd·γ_a1/(p·f_u·(1 + δ·α)))",
            Symbols = new[] { S("b", b, "m", "Figura 15"), S("a", aa, "m", "Figura 15, até 1,25·b"), S("d_b", diameter, "m", "diâmetro"), S("p", tributaryWidth, "m", "largura tributária"), S("δ", delta, "", "1 − d_f/p"), S("β", beta, "", "6.3.5.2"), S("α", alpha, "", "6.3.5.2"), S("t_rígida", rigid, "m", "6.3.5.3"), S("t", thickness, "m", "espessura da placa") },
            Value = flexible,
            Unit = "m",
            Norm = Nbr8800.Ref("6.3.5.2 a 6.3.5.4"),
            Verdict = Nbr8800.Verdict(flexible * flexible, thickness * thickness),
            Comment = thickness >= rigid ? "Placa rígida: efeito alavanca nulo (6.3.5.3)." : "Placa flexível: o efeito alavanca está contemplado (6.3.5.4).",
        };
        return new PryingResult(rigid, flexible, alpha, beta, step);
    }

    // ---------- 6.4 Pinos ----------

    /// <summary>
    /// Pino (6.4.2): M_Rd = 1,2·W·f_y/γ_a1, F_v,Rd = 0,60·(0,75·A_g)·f_y/γ_a1 e esmagamento
    /// F_R,d = 1,5·t·d·f_y/γ_a1, com f_y o menor entre o do pino e o da chapa.
    /// </summary>
    public static PinResult Pin(double diameter, SteelGrade pin, double plateThickness, SteelGrade plate)
    {
        ArgumentNullException.ThrowIfNull(pin);
        ArgumentNullException.ThrowIfNull(plate);
        Nbr8800.Positive(diameter, pin.Fy, plateThickness, plate.Fy);
        var w = Math.PI * Math.Pow(diameter, 3) / 32;
        var ag = Math.PI * diameter * diameter / 4;
        var m = 1.2 * w * pin.Fy / Nbr8800.GammaA1;
        var v = 0.60 * 0.75 * ag * pin.Fy / Nbr8800.GammaA1;
        var fy = Math.Min(pin.Fy, plate.Fy);
        var r = 1.5 * plateThickness * diameter * fy / Nbr8800.GammaA1;
        var root = new CalcStep { Id = "nbr8800.ligacao.pino", Title = "Pino", Norm = Nbr8800.Ref("6.4.2") };
        root.Add(new CalcStep { Id = "nbr8800.ligacao.pino.momento", Title = "Momento fletor resistente", Formula = "M_Rd = 1,2·W·f_y/γ_a1, W = π·d³/32", Symbols = new[] { S("W", w, "m³", "módulo elástico") }, Value = m, Unit = "kN·m", Norm = Nbr8800.Ref("6.4.2.1") });
        root.Add(new CalcStep { Id = "nbr8800.ligacao.pino.cortante", Title = "Força cortante resistente", Formula = "F_v,Rd = 0,60·A_w·f_y/γ_a1, A_w = 0,75·A_g", Symbols = new[] { S("A_g", ag, "m²", "área bruta") }, Value = v, Unit = "kN", Norm = Nbr8800.Ref("6.4.2.2") });
        root.Add(new CalcStep { Id = "nbr8800.ligacao.pino.esmagamento", Title = "Esmagamento", Formula = "F_R,d = 1,5·t·d·f_y/γ_a1", Symbols = new[] { S("t", plateThickness, "m", "espessura da chapa"), S("f_y", fy, "kN/m²", "menor escoamento") }, Value = r, Unit = "kN", Norm = Nbr8800.Ref("6.4.2.3") });
        return new PinResult(m, v, r, root);
    }

    // ---------- 6.5 Elementos de ligação ----------

    /// <summary>
    /// Elemento de ligação tracionado (6.5.3): min(f_y·A_g/γ_a1; f_u·A_e/γ_a2); em chapa de emenda parafusada,
    /// A_e = A_n ≤ 0,85·A_g.
    /// </summary>
    public static ConnectionResult ElementTension(double grossArea, double effectiveArea, SteelGrade steel, bool boltedSplicePlate = false, double? force = null)
    {
        ArgumentNullException.ThrowIfNull(steel);
        Nbr8800.Positive(grossArea, effectiveArea, steel.Fy, steel.Fu);
        var ae = boltedSplicePlate ? Math.Min(effectiveArea, 0.85 * grossArea) : effectiveArea;
        var y = steel.Fy * grossArea / Nbr8800.GammaA1;
        var u = steel.Fu * ae / Nbr8800.GammaA2;
        var rd = Math.Min(y, u);
        return new ConnectionResult(rd, new CalcStep
        {
            Id = "nbr8800.ligacao.elemento.tracao",
            Title = "Elemento de ligação tracionado",
            Formula = "F_Rd = min(f_y·A_g/γ_a1; f_u·A_e/γ_a2)",
            Symbols = new[] { S("A_g", grossArea, "m²", "área bruta"), S("A_e", ae, "m²", boltedSplicePlate ? "A_n ≤ 0,85·A_g" : "área líquida efetiva (5.2.3)") },
            Value = rd,
            Unit = "kN",
            Norm = Nbr8800.Ref("6.5.3"),
            Verdict = force is { } f ? Nbr8800.Verdict(f, rd) : null,
        });
    }

    /// <summary>
    /// Elemento de ligação comprimido (6.5.4): f_y·A_g/γ_a1 com L_e/r ≤ 25; acima, pela 5.3 com Q = 1 (chapa maciça),
    /// χ da curva de 5.3.3 e N_e = π²·E·A_g/(L_e/r)².
    /// </summary>
    public static ConnectionResult ElementCompression(double grossArea, double bucklingLength, double radiusOfGyration, SteelGrade steel, double? force = null)
    {
        ArgumentNullException.ThrowIfNull(steel);
        Nbr8800.Positive(grossArea, bucklingLength, radiusOfGyration, steel.Fy);
        var slender = bucklingLength / radiusOfGyration;
        double chi = 1;
        if (slender > 25)
        {
            var ne = Math.PI * Math.PI * steel.E * grossArea / (slender * slender);
            chi = Chi(Math.Sqrt(grossArea * steel.Fy / ne));
        }

        var rd = chi * steel.Fy * grossArea / Nbr8800.GammaA1;
        return new ConnectionResult(rd, new CalcStep
        {
            Id = "nbr8800.ligacao.elemento.compressao",
            Title = "Elemento de ligação comprimido",
            Formula = slender <= 25 ? "F_Rd = f_y·A_g/γ_a1 (L_e/r ≤ 25)" : "F_Rd = χ·f_y·A_g/γ_a1 (5.3, Q = 1)",
            Symbols = new[] { S("A_g", grossArea, "m²", "área bruta"), S("L_e/r", slender, "", "esbeltez"), S("χ", chi, "", "5.3.3") },
            Value = rd,
            Unit = "kN",
            Norm = Nbr8800.Ref(slender <= 25 ? "6.5.4-a)" : "6.5.4-b)"),
            Verdict = force is { } f ? Nbr8800.Verdict(f, rd) : null,
        });
    }

    /// <summary>Elemento de ligação ao cisalhamento (6.5.5): min(0,60·f_y·A_g/γ_a1; 0,60·f_u·A_nv/γ_a2).</summary>
    public static ConnectionResult ElementShear(double grossArea, double netArea, SteelGrade steel, double? force = null)
    {
        ArgumentNullException.ThrowIfNull(steel);
        Nbr8800.Positive(grossArea, netArea, steel.Fy, steel.Fu);
        var rd = Math.Min(0.6 * steel.Fy * grossArea / Nbr8800.GammaA1, 0.6 * steel.Fu * netArea / Nbr8800.GammaA2);
        return new ConnectionResult(rd, new CalcStep
        {
            Id = "nbr8800.ligacao.elemento.cisalhamento",
            Title = "Elemento de ligação ao cisalhamento",
            Formula = "F_Rd = min(0,60·f_y·A_g/γ_a1; 0,60·f_u·A_nv/γ_a2)",
            Symbols = new[] { S("A_g", grossArea, "m²", "área bruta"), S("A_nv", netArea, "m²", "área líquida ao cisalhamento") },
            Value = rd,
            Unit = "kN",
            Norm = Nbr8800.Ref("6.5.5"),
            Verdict = force is { } f ? Nbr8800.Verdict(f, rd) : null,
        });
    }

    /// <summary>
    /// Colapso por rasgamento (6.5.6): (0,60·f_u·A_nv + C_ts·f_u·A_nt)/γ_a2 ≤ (0,60·f_y·A_gv + C_ts·f_u·A_nt)/γ_a2,
    /// com C_ts = 1,0 para tração uniforme e 0,5 para não uniforme.
    /// </summary>
    public static ConnectionResult BlockShear(double grossShear, double netShear, double netTension, SteelGrade steel, bool uniformTension = true, double? force = null)
    {
        ArgumentNullException.ThrowIfNull(steel);
        Nbr8800.Positive(grossShear, netShear, netTension, steel.Fy, steel.Fu);
        var cts = uniformTension ? 1.0 : 0.5;
        var a = (0.6 * steel.Fu * netShear + cts * steel.Fu * netTension) / Nbr8800.GammaA2;
        var b = (0.6 * steel.Fy * grossShear + cts * steel.Fu * netTension) / Nbr8800.GammaA2;
        var rd = Math.Min(a, b);
        return new ConnectionResult(rd, new CalcStep
        {
            Id = "nbr8800.ligacao.rasgamento",
            Title = "Colapso por rasgamento",
            Formula = "F_r,Rd = (0,60·f_u·A_nv + C_ts·f_u·A_nt)/γ_a2 ≤ (0,60·f_y·A_gv + C_ts·f_u·A_nt)/γ_a2",
            Symbols = new[] { S("A_gv", grossShear, "m²", "bruta ao cisalhamento"), S("A_nv", netShear, "m²", "líquida ao cisalhamento"), S("A_nt", netTension, "m²", "líquida à tração"), S("C_ts", cts, "", "distribuição da tração") },
            Value = rd,
            Unit = "kN",
            Norm = Nbr8800.Ref("6.5.6"),
            Verdict = force is { } f ? Nbr8800.Verdict(f, rd) : null,
            Comment = a <= b ? "Governa a ruptura por cisalhamento." : "Governa o escoamento por cisalhamento.",
        });
    }

    // ---------- 6.6 Pressão de contato ----------

    /// <summary>Superfícies usinadas (6.6.2): F_c,Rd = 1,8·A·f_y/γ_a2, com A a área de contato (projetada nos pinos).</summary>
    public static ConnectionResult MachinedBearing(double area, double fy, double? force = null)
    {
        Nbr8800.Positive(area, fy);
        var rd = 1.8 * area * fy / Nbr8800.GammaA2;
        return new ConnectionResult(rd, new CalcStep
        {
            Id = "nbr8800.ligacao.contato.usinada",
            Title = "Pressão de contato em superfície usinada",
            Formula = "F_c,Rd = 1,8·A·f_y/γ_a2",
            Symbols = new[] { S("A", area, "m²", "área de contato"), S("f_y", fy, "kN/m²", "menor escoamento") },
            Value = rd,
            Unit = "kN",
            Norm = Nbr8800.Ref("6.6.2"),
            Verdict = force is { } f ? Nbr8800.Verdict(f, rd) : null,
        });
    }

    /// <summary>
    /// Aparelho de apoio cilíndrico maciço sobre superfície plana usinada (6.6.4): d ≤ 635 mm,
    /// 1,2·(f_y − σ)·ℓ·d/20/γ_a2; acima, 6,0·(f_y − σ)·ℓ·√(d·d_aux)/20/γ_a2, com σ = 90 MPa e d_aux = 25,4 mm.
    /// </summary>
    public static ConnectionResult CylinderBearing(double diameter, double length, double fy, double? force = null)
    {
        Nbr8800.Positive(diameter, length, fy);
        const double sigma = 90e3, daux = 0.0254;
        if (fy <= sigma)
            throw new ArgumentException("f_y precisa passar de 90 MPa.", nameof(fy));
        var small = diameter <= 0.635;
        var rd = (small ? 1.2 * (fy - sigma) * length * diameter : 6.0 * (fy - sigma) * length * Math.Sqrt(diameter * daux)) / 20 / Nbr8800.GammaA2;
        return new ConnectionResult(rd, new CalcStep
        {
            Id = "nbr8800.ligacao.contato.cilindro",
            Title = "Apoio cilíndrico sobre superfície usinada",
            Formula = small ? "F_c,Rd = 1,2·(f_y − σ)·ℓ·d/(20·γ_a2)" : "F_c,Rd = 6,0·(f_y − σ)·ℓ·√(d·d_aux)/(20·γ_a2)",
            Symbols = new[] { S("d", diameter, "m", "diâmetro"), S("ℓ", length, "m", "comprimento"), S("f_y", fy, "kN/m²", "menor escoamento"), S("σ", sigma, "kN/m²", "90 MPa") },
            Value = rd,
            Unit = "kN",
            Norm = Nbr8800.Ref(small ? "6.6.4-a)" : "6.6.4-b)"),
            Verdict = force is { } f ? Nbr8800.Verdict(f, rd) : null,
        });
    }

    /// <summary>
    /// Tensão resistente de contato no concreto (6.6.5): σ_c,Rd = 0,85·f_ck/γ_c·√(A_2/A_1) ≤ 1,7·f_ck/γ_c, com A_2
    /// homotética a A_1 (Figura 20). Devolve a tensão (kN/m²).
    /// </summary>
    public static ConnectionResult ConcreteBearing(double fck, double loadedArea, double supportArea)
    {
        Nbr8800.Positive(fck, loadedArea, supportArea);
        if (supportArea < loadedArea)
            throw new ArgumentException("A_2 não pode ser menor que A_1.", nameof(supportArea));
        var s = Math.Min(0.85 * fck / Nbr8800.GammaC * Math.Sqrt(supportArea / loadedArea), 1.7 * fck / Nbr8800.GammaC);
        return new ConnectionResult(s, new CalcStep
        {
            Id = "nbr8800.ligacao.contato.concreto",
            Title = "Pressão de contato sobre o concreto",
            Formula = "σ_c,Rd = 0,85·f_ck/γ_c·√(A_2/A_1) ≤ 1,7·f_ck/γ_c",
            Symbols = new[] { S("f_ck", fck, "kN/m²", "concreto"), S("A_1", loadedArea, "m²", "área carregada"), S("A_2", supportArea, "m²", "área de concreto homotética"), S("γ_c", Nbr8800.GammaC, "", "ponderação") },
            Value = s,
            Unit = "kN/m²",
            Norm = Nbr8800.Ref("6.6.5"),
        });
    }
}
