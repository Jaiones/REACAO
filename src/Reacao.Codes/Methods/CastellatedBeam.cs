using Reacao.Codes.Nbr;
using Reacao.Codes.Trail;
using static Reacao.Codes.Nbr.Nbr8800Compression;

namespace Reacao.Codes.Methods;

/// <summary>Forma das aberturas da viga alveolar.</summary>
public enum OpeningShape
{
    /// <summary>Hexagonal (viga castelada, padrão Litzka ou Anglo-Saxão).</summary>
    Hexagonal,

    /// <summary>Circular (viga celular).</summary>
    Circular,
}

/// <summary>Viga alveolar de perfil I duplamente simétrico (kN e m).</summary>
/// <param name="Depth">Altura total da viga expandida, d_g.</param>
/// <param name="FlangeWidth">Largura da mesa, b_f.</param>
/// <param name="FlangeThickness">Espessura da mesa, t_f.</param>
/// <param name="WebThickness">Espessura da alma, t_w.</param>
/// <param name="Shape">Forma das aberturas.</param>
/// <param name="OpeningHeight">Altura da abertura, h_o (o diâmetro D na celular).</param>
/// <param name="OpeningLength">Comprimento horizontal no eixo da abertura (o diâmetro na celular).</param>
/// <param name="TopLength">Hexagonal: comprimento do trecho reto da abertura junto ao tê (a_0). Ignorado na celular.</param>
/// <param name="Pitch">Distância entre centros de aberturas vizinhas, s.</param>
public sealed record CastellatedSection(double Depth, double FlangeWidth, double FlangeThickness, double WebThickness, OpeningShape Shape, double OpeningHeight, double OpeningLength, double TopLength, double Pitch)
{
    /// <summary>Altura de cada tê, (d_g − h_o)/2.</summary>
    public double TeeDepth => (Depth - OpeningHeight) / 2;

    /// <summary>Largura mínima do montante de alma, s − comprimento da abertura.</summary>
    public double WebPostWidth => Pitch - OpeningLength;

    /// <summary>
    /// Comprimento do tê sujeito a Vierendeel: a_0 na hexagonal e 0,45·D na celular (abertura retangular equivalente).
    /// </summary>
    public double VierendeelLength => Shape == OpeningShape.Hexagonal ? TopLength : 0.45 * OpeningHeight;

    /// <summary>Área de um tê.</summary>
    public double TeeArea => FlangeWidth * FlangeThickness + WebThickness * (TeeDepth - FlangeThickness);

    /// <summary>Centro de gravidade do tê medido a partir da face externa da mesa.</summary>
    public double TeeCentroid
    {
        get
        {
            var stem = TeeDepth - FlangeThickness;
            return (FlangeWidth * FlangeThickness * FlangeThickness / 2 + WebThickness * stem * (FlangeThickness + stem / 2)) / TeeArea;
        }
    }

    /// <summary>Braço de alavanca entre os centros de gravidade dos dois tês.</summary>
    public double LeverArm => Depth - 2 * TeeCentroid;

    /// <summary>
    /// Seção líquida (os dois tês) como perfil I soldado, para a flambagem lateral com torção (ADR 0053): A = 2·A_t,
    /// I_x pelos tês, I_y pelas mesas e as almas dos tês, J = Σ b·t³/3, W_x = I_x/(d_g/2) e Z_x = A_t·z.
    /// </summary>
    public ISection NetSection()
    {
        var stem = TeeDepth - FlangeThickness;
        var teeOwn = FlangeWidth * Math.Pow(FlangeThickness, 3) / 12 + FlangeWidth * FlangeThickness * Math.Pow(TeeCentroid - FlangeThickness / 2, 2)
            + WebThickness * Math.Pow(stem, 3) / 12 + WebThickness * stem * Math.Pow(FlangeThickness + stem / 2 - TeeCentroid, 2);
        var ix = 2 * (teeOwn + TeeArea * Math.Pow(Depth / 2 - TeeCentroid, 2));
        var iy = 2 * (FlangeThickness * Math.Pow(FlangeWidth, 3) / 12 + stem * Math.Pow(WebThickness, 3) / 12);
        var j = 2 * (FlangeWidth * Math.Pow(FlangeThickness, 3) + stem * Math.Pow(WebThickness, 3)) / 3;
        return new ISection(Depth, FlangeWidth, FlangeThickness, WebThickness, Depth - 2 * FlangeThickness, 2 * TeeArea, ix, iy, j, ix / (Depth / 2), TeeArea * LeverArm, Welded: true);
    }
}

/// <summary>Esforços solicitantes de cálculo no centro de uma abertura (kN e kN·m).</summary>
public sealed record OpeningForces(double Moment, double Shear);

/// <summary>Resultado da viga alveolar: as verificações e a maior razão.</summary>
public sealed record CastellatedResult(double GlobalBending, double Shear, double Vierendeel, double WebPostShear, double WebPostBuckling, CalcStep Trail)
{
    /// <summary>Maior razão solicitante/resistente.</summary>
    public double Utilization => new[] { GlobalBending, Shear, Vierendeel, WebPostShear, WebPostBuckling }.Max();
}

/// <summary>
/// Vigas alveolares (casteladas e celulares) por método próprio (ADR 0053). A NBR 8800:2024 não traz as expressões e
/// manda, no Anexo F (F.2), usar um procedimento baseado em princípios reconhecidos; este segue a linha do AISC
/// Design Guide 2 e do SCI P355 com a resistência dos materiais da NBR 8800 (γa1, χ de 5.3.3). Verifica, em cada
/// abertura: flexão global pelos tês, cortante na seção líquida, flexão Vierendeel do tê (interação linear),
/// cisalhamento horizontal e flambagem do montante de alma. A flambagem lateral com torção sai de
/// <see cref="LateralTorsional"/>, pela seção líquida. Unidades: kN e m.
/// </summary>
public static class CastellatedBeam
{
    /// <summary>Verifica a viga na abertura dada.</summary>
    public static CastellatedResult Check(CastellatedSection s, SteelGrade steel, OpeningForces forces)
    {
        ArgumentNullException.ThrowIfNull(s);
        ArgumentNullException.ThrowIfNull(steel);
        ArgumentNullException.ThrowIfNull(forces);
        Nbr8800.Positive(s.Depth, s.FlangeWidth, s.FlangeThickness, s.WebThickness, s.OpeningHeight, s.OpeningLength, s.Pitch, steel.Fy);
        if (s.TeeDepth <= s.FlangeThickness || s.WebPostWidth <= 0 || s.VierendeelLength <= 0)
            throw new ArgumentException("Geometria da abertura incompatível: o tê precisa de alma abaixo da mesa, o montante precisa de largura e o trecho de Vierendeel precisa de comprimento.");

        var fyd = steel.Fy / Nbr8800.GammaA1;
        var m = Math.Abs(forces.Moment);
        var v = Math.Abs(forces.Shear);
        var tw = s.WebThickness;
        var stem = s.TeeDepth - s.FlangeThickness;
        var z = s.LeverArm;
        var root = new CalcStep
        {
            Id = "alveolar",
            Title = "Viga alveolar: verificação na abertura",
            Formula = "maior razão entre as verificações",
            Norm = Nbr8800.Ref("F.2"),
            Books = new[] { new BookReference("darwin-dg2", "cap. 3 e 5"), new BookReference("sci-p355", "seções 2 e 3"), new BookReference("kerdal-nethercot-1984", "montante de alma") },
            Comment = "Método próprio (ADR 0053): a norma remete o cálculo de aberturas na alma a procedimento reconhecido.",
        };

        // 1. Flexão global: os tês formam um binário.
        var nt = m / z;
        var ntRd = s.TeeArea * fyd;
        var global = nt / ntRd;
        root.Add(new CalcStep
        {
            Id = "alveolar.flexao",
            Title = "Flexão global: força axial no tê",
            Formula = "N_t = M_Sd / z ≤ A_t · f_y / γ_a1",
            Symbols = new[] { S("M_Sd", m, "kN·m", "momento no centro da abertura"), S("z", z, "m", "distância entre centros dos tês"), S("A_t", s.TeeArea, "m²", "área de um tê") },
            Value = nt,
            Unit = "kN",
            Verdict = new TrailVerdict(global <= 1, global),
            Books = new[] { new BookReference("darwin-dg2", "flexão na abertura") },
        });

        // 2. Cortante na seção líquida (alma dos dois tês).
        var vRd = 2 * 0.6 * fyd * tw * s.TeeDepth;
        var shear = v / vRd;
        root.Add(new CalcStep
        {
            Id = "alveolar.cortante",
            Title = "Força cortante na seção líquida",
            Formula = "V_Rd = 2 · 0,60 · f_y · t_w · h_t / γ_a1",
            Symbols = new[] { S("h_t", s.TeeDepth, "m", "altura do tê"), S("t_w", tw, "m", "espessura da alma") },
            Value = vRd,
            Unit = "kN",
            Norm = Nbr8800.Ref("5.4.3.1"),
            Verdict = new TrailVerdict(shear <= 1, shear),
            Comment = "Admite a alma do tê compacta ao cisalhamento; V_pl de 5.4.3.1 com a altura do tê.",
        });

        // 3. Vierendeel: cada tê leva V/2 e o momento secundário V/2 · a/2, combinado à força axial.
        var mv = v / 2 * s.VierendeelLength / 2;
        var mplTee = TeePlasticModulus(s.FlangeWidth, s.FlangeThickness, tw, stem) / Nbr8800.GammaA1;
        var vierendeel = nt / ntRd + mv / (mplTee * steel.Fy);
        root.Add(new CalcStep
        {
            Id = "alveolar.vierendeel",
            Title = "Flexão Vierendeel do tê",
            Formula = "N_t / N_t,Rd + M_v / M_pl,t,Rd ≤ 1, M_v = (V_Sd/2) · (a/2)",
            Symbols = new[] { S("a", s.VierendeelLength, "m", s.Shape == OpeningShape.Hexagonal ? "trecho reto a0" : "0,45·D"), S("M_v", mv, "kN·m", "momento secundário no tê"), S("M_pl,t,Rd", mplTee * steel.Fy, "kN·m", "momento plástico do tê / γa1") },
            Value = vierendeel,
            Verdict = new TrailVerdict(vierendeel <= 1, vierendeel),
            Books = new[] { new BookReference("darwin-dg2", "Vierendeel"), new BookReference("sci-p355", "abertura retangular equivalente 0,45·D") },
            Comment = "Interação linear, a favor da segurança; ignora o efeito da cortante na resistência do tê.",
        });

        // 4. Cisalhamento horizontal no montante de alma.
        var vh = v * s.Pitch / z;
        var vhRd = 0.6 * fyd * tw * s.WebPostWidth;
        var postShear = vh / vhRd;
        root.Add(new CalcStep
        {
            Id = "alveolar.montante.cisalhamento",
            Title = "Montante de alma: cisalhamento horizontal",
            Formula = "V_h = V_Sd · s / z ≤ 0,60 · f_y · t_w · w / γ_a1",
            Symbols = new[] { S("s", s.Pitch, "m", "passo das aberturas"), S("w", s.WebPostWidth, "m", "largura mínima do montante") },
            Value = vh,
            Unit = "kN",
            Verdict = new TrailVerdict(postShear <= 1, postShear),
            Books = new[] { new BookReference("darwin-dg2", "montante de alma") },
        });

        // 5. Flambagem do montante como escora de comprimento 0,5·√(w² + h_o²), com χ da 5.3.3.
        var le = 0.5 * Math.Sqrt(s.WebPostWidth * s.WebPostWidth + s.OpeningHeight * s.OpeningHeight);
        var lambda0 = le / (tw / Math.Sqrt(12)) / Math.PI * Math.Sqrt(steel.Fy / steel.E);
        var chi = Chi(lambda0);
        var postRd = chi * tw * s.WebPostWidth * fyd;
        var buckling = vh / postRd;
        root.Add(new CalcStep
        {
            Id = "alveolar.montante.flambagem",
            Title = "Montante de alma: flambagem como escora",
            Formula = "V_h ≤ χ · t_w · w · f_y / γ_a1, L_e = 0,5 · √(w² + h_o²), λ0 = L_e/(t_w/√12) · √(f_y/E)/π",
            Symbols = new[] { S("L_e", le, "m", "comprimento de flambagem da escora"), S("λ0", lambda0, "", "índice de esbeltez reduzido"), S("χ", chi, "", "curva de 5.3.3") },
            Value = postRd,
            Unit = "kN",
            Norm = Nbr8800.Ref("5.3.3"),
            Verdict = new TrailVerdict(buckling <= 1, buckling),
            Books = new[] { new BookReference("sci-p355", "modelo de escora do montante"), new BookReference("kerdal-nethercot-1984", "modos de colapso") },
            Comment = "Modelo simplificado de escora; não substitui as expressões de flambagem do montante com momento do Darwin DG2 em vigas de alma muito esbelta.",
        });

        var result = new CastellatedResult(global, shear, vierendeel, postShear, buckling, root);
        root.Value = result.Utilization;
        root.Verdict = new TrailVerdict(result.Utilization <= 1, result.Utilization);
        return result;
    }

    /// <summary>
    /// Flambagem lateral com torção da viga alveolar pela seção líquida (ADR 0053), com o Anexo D (ou o E, se a alma
    /// for esbelta) da NBR 8800.
    /// </summary>
    public static FlexureResult LateralTorsional(CastellatedSection s, SteelGrade steel, double unbracedLength, double cb = 1.0, double? moment = null)
    {
        ArgumentNullException.ThrowIfNull(s);
        var r = Nbr8800Flexure.Resistance(s.NetSection(), steel, unbracedLength, cb, moment);
        r.Trail.Comment = "Viga alveolar: propriedades da seção líquida, no centro da abertura (ADR 0053).";
        return r;
    }

    /// <summary>Módulo plástico do tê em relação à sua linha neutra plástica, Z (m³); multiplique por f_y.</summary>
    public static double TeePlasticModulus(double bf, double tf, double tw, double stem)
    {
        var af = bf * tf;
        var aw = tw * stem;
        var half = (af + aw) / 2;
        if (af >= half)
        {
            // Linha neutra na mesa, a y da face externa.
            var y = half / bf;
            return bf * y * y / 2 + bf * (tf - y) * (tf - y) / 2 + aw * (tf - y + stem / 2);
        }

        // Linha neutra na alma, a c abaixo da mesa.
        var c = (half - af) / tw;
        return af * (c + tf / 2) + tw * c * c / 2 + tw * (stem - c) * (stem - c) / 2;
    }
}
