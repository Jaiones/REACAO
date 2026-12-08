using System.Globalization;
using Reacao.Codes.Trail;

namespace Reacao.Codes.Nbr;

/// <summary>Grupo do elemento da seção para a flambagem local (NBR 8800:2024, 5.3.4.1, Tabela 4).</summary>
public enum PlateGroup
{
    /// <summary>AA, grupo 1: mesas e almas de tubos retangulares, lamelas e diafragmas entre parafusos ou soldas.</summary>
    AA1 = 1,

    /// <summary>AA, grupo 2: almas de I, H e U, mesas e almas de caixão e os demais elementos AA.</summary>
    AA2 = 2,

    /// <summary>AL, grupo 3: abas de cantoneiras simples ou múltiplas com chapas espaçadoras.</summary>
    AL3 = 3,

    /// <summary>AL, grupo 4: mesas de I, H, T e U laminados, abas ligadas continuamente, chapas projetadas.</summary>
    AL4 = 4,

    /// <summary>AL, grupo 5: mesas de I, H, T e U soldados.</summary>
    AL5 = 5,

    /// <summary>AL, grupo 6: almas de seções T.</summary>
    AL6 = 6,
}

/// <summary>Elemento plano da seção (largura b e espessura t, como na Tabela 4), repetido <paramref name="Count"/> vezes.</summary>
/// <param name="Name">Nome para a trilha (por exemplo, "aba", "mesa", "alma").</param>
/// <param name="Width">Largura b (m).</param>
/// <param name="Thickness">Espessura t (m).</param>
/// <param name="Group">Grupo da Tabela 4.</param>
/// <param name="Count">Quantos elementos iguais a seção tem.</param>
/// <param name="TubeWall">Verdadeiro para parede de tubo retangular (c1 e c2 próprios na Tabela 5).</param>
/// <param name="Kc">kc dos elementos do grupo 5 (nota a da Tabela 4); nulo para os demais.</param>
public sealed record PlateElement(string Name, double Width, double Thickness, PlateGroup Group, int Count = 1, bool TubeWall = false, double? Kc = null)
{
    /// <summary>Elemento AA (duas bordas apoiadas).</summary>
    public bool Stiffened => Group is PlateGroup.AA1 or PlateGroup.AA2;
}

/// <summary>Simetria da seção para a força axial de flambagem (5.3.5).</summary>
public enum SectionSymmetry
{
    /// <summary>Dupla simetria ou simétrica em relação a um ponto (5.3.5.1).</summary>
    Double,

    /// <summary>Monossimétrica com y como eixo de simetria (5.3.5.2).</summary>
    MonoY,

    /// <summary>Monossimétrica com x como eixo de simetria (5.3.5.2, troca de índices).</summary>
    MonoX,

    /// <summary>Sem eixo de simetria (5.3.5.3).</summary>
    None,
}

/// <summary>
/// Propriedades da seção bruta para a compressão (eixos centrais principais x e y). Unidades: m.
/// </summary>
/// <param name="Area">Área bruta Ag (m²).</param>
/// <param name="Ix">Momento de inércia em relação a x (m⁴).</param>
/// <param name="Iy">Momento de inércia em relação a y (m⁴).</param>
/// <param name="J">Constante de torção (m⁴).</param>
/// <param name="Cw">Constante de empenamento (m⁶).</param>
/// <param name="Symmetry">Simetria.</param>
/// <param name="X0">Coordenada x do centro de cisalhamento em relação ao centro geométrico (m).</param>
/// <param name="Y0">Coordenada y do centro de cisalhamento em relação ao centro geométrico (m).</param>
public sealed record CompressionSection(double Area, double Ix, double Iy, double J, double Cw, SectionSymmetry Symmetry = SectionSymmetry.Double, double X0 = 0, double Y0 = 0)
{
    /// <summary>Elementos planos para a área efetiva (vazio = Aef = Ag).</summary>
    public IReadOnlyList<PlateElement> Elements { get; init; } = Array.Empty<PlateElement>();

    /// <summary>Diâmetro externo, para tubo circular (5.3.4.3); nulo nas demais seções.</summary>
    public double? TubeDiameter { get; init; }

    /// <summary>Espessura da parede do tubo circular.</summary>
    public double? TubeThickness { get; init; }

    /// <summary>Raio de giração em relação a x.</summary>
    public double Rx => Math.Sqrt(Ix / Area);

    /// <summary>Raio de giração em relação a y.</summary>
    public double Ry => Math.Sqrt(Iy / Area);

    /// <summary>Raio de giração polar em relação ao centro de cisalhamento, r0 (5.3.5.1).</summary>
    public double R0 => Math.Sqrt(Rx * Rx + Ry * Ry + X0 * X0 + Y0 * Y0);
}

/// <summary>Comprimentos destravados da barra (m): flexão em x, flexão em y e torção (5.3.5.1).</summary>
public sealed record UnbracedLengths(double Lx, double Ly, double Lz);

/// <summary>Arranjo da barra composta (5.3.6.3, valores de Ki).</summary>
public enum BuiltUpKind
{
    /// <summary>Duas cantoneiras em forma de T (Ki = 0,50).</summary>
    TwoAnglesT,

    /// <summary>Dois perfis U em forma de I (Ki = 0,75).</summary>
    TwoChannelsI,

    /// <summary>Demais casos (Ki = 0,86).</summary>
    Other,
}

/// <summary>Ligações intermediárias da barra composta (5.3.6.3).</summary>
public enum BuiltUpConnection
{
    /// <summary>Parafusos com aperto normal (5.3.6.3-a).</summary>
    SnugBolts,

    /// <summary>Solda ou parafusos protendidos com superfície Classe A ou B (5.3.6.3-b).</summary>
    WeldedOrPretensioned,
}

/// <summary>Eixo central da seção composta.</summary>
public enum SectionAxis2D
{
    X,
    Y,
}

/// <summary>
/// Barra composta de dois perfis iguais em contato ou com chapas espaçadoras (presilhas) — NBR 8800:2024, 5.3.6.
/// </summary>
/// <param name="Kind">Arranjo (Ki).</param>
/// <param name="Connection">Tipo das ligações intermediárias.</param>
/// <param name="Spacing">Distância entre ligações (presilhas), ℓ (m).</param>
/// <param name="ComponentMinRadius">Raio de giração mínimo de um perfil componente, rmin (m).</param>
/// <param name="IntermediateConnections">Número de ligações intermediárias ao longo do comprimento.</param>
/// <param name="UniformSpacing">Verdadeiro quando as ligações estão uniformemente espaçadas.</param>
/// <param name="EndConnectionsWeldedOrPretensioned">Ligações de extremidade soldadas ou com parafusos protendidos (5.3.6.2).</param>
/// <param name="ShearAxis">Eixo cuja flambagem por flexão desloca um perfil em relação ao outro (o de simetria na dupla cantoneira em T).</param>
public sealed record BuiltUpMember(
    BuiltUpKind Kind, BuiltUpConnection Connection, double Spacing, double ComponentMinRadius, int IntermediateConnections,
    bool UniformSpacing = true, bool EndConnectionsWeldedOrPretensioned = true, SectionAxis2D ShearAxis = SectionAxis2D.Y)
{
    /// <summary>Ki de 5.3.6.3.</summary>
    public double Ki => Kind switch { BuiltUpKind.TwoAnglesT => 0.50, BuiltUpKind.TwoChannelsI => 0.75, _ => 0.86 };
}

/// <summary>Resultado das exigências da barra composta (5.3.6.1 e 5.3.6.2).</summary>
/// <param name="ComponentSlenderness">ℓ/rmin de um perfil entre ligações.</param>
/// <param name="ComponentLimit">3/4 da maior esbeltez da barra composta, (L/r)0.</param>
/// <param name="SpacingOk">ℓ/rmin dentro do limite.</param>
/// <param name="ConnectionsOk">Pelo menos duas ligações, uniformemente espaçadas.</param>
/// <param name="EndConnectionsOk">Ligações de extremidade como pede 5.3.6.2.</param>
/// <param name="MaxSpacing">Maior distância entre ligações que atende ao limite (m).</param>
public sealed record BuiltUpCheck(double ComponentSlenderness, double ComponentLimit, bool SpacingOk, bool ConnectionsOk, bool EndConnectionsOk, double MaxSpacing)
{
    /// <summary>Todas as exigências atendidas.</summary>
    public bool Ok => SpacingOk && ConnectionsOk && EndConnectionsOk;
}

/// <summary>Resultado da compressão.</summary>
/// <param name="Ne">Força axial de flambagem que governa (kN).</param>
/// <param name="Mode">Modo que governa (flexão em x, flexão em y, torção, flexo-torção).</param>
/// <param name="Lambda0">Índice de esbeltez reduzido.</param>
/// <param name="Chi">Fator de redução χ.</param>
/// <param name="EffectiveArea">Área efetiva Aef (m²).</param>
/// <param name="Resistance">Força axial resistente de cálculo Nc,Rd (kN).</param>
/// <param name="BuiltUp">Exigências da barra composta, quando é composta.</param>
/// <param name="Trail">Trilha de cálculo.</param>
public sealed record CompressionResult(double Ne, string Mode, double Lambda0, double Chi, double EffectiveArea, double Resistance, BuiltUpCheck? BuiltUp, CalcStep Trail);

/// <summary>
/// Barras prismáticas comprimidas pela NBR 8800:2024, 5.3: força axial de flambagem (5.3.5), fator χ (5.3.3), área
/// efetiva (5.3.4) e barras compostas (5.3.6). Unidades: kN e m. Cada conta grava a trilha (ADR 0019).
/// </summary>
public static class Nbr8800Compression
{
    /// <summary>Força axial de compressão resistente de cálculo.</summary>
    /// <param name="section">Seção bruta e elementos.</param>
    /// <param name="lengths">Comprimentos destravados.</param>
    /// <param name="steel">Aço.</param>
    /// <param name="builtUp">Dados da barra composta, quando é composta (5.3.6).</param>
    /// <param name="axialForce">NSd (kN), para a conclusão na trilha; nulo = só a resistência.</param>
    public static CompressionResult Resistance(CompressionSection section, UnbracedLengths lengths, SteelGrade steel, BuiltUpMember? builtUp = null, double? axialForce = null)
    {
        ArgumentNullException.ThrowIfNull(section);
        ArgumentNullException.ThrowIfNull(lengths);
        ArgumentNullException.ThrowIfNull(steel);
        Nbr8800.Positive(section.Area, section.Ix, section.Iy, lengths.Lx, lengths.Ly, lengths.Lz, steel.Fy);
        var root = new CalcStep
        {
            Id = "nbr8800.compressao",
            Title = "Força axial de compressão resistente de cálculo",
            Formula = "N_c,Rd = χ · A_ef · f_y / γ_a1",
            Norm = Nbr8800.Ref("5.3.2"),
            Comment = "A barra comprimida perde a estabilidade antes de escoar: χ mede a flambagem global e A_ef a local.",
        };

        var (ne, mode, builtUpCheck) = BucklingForce(section, lengths, steel, builtUp, root);
        return Finish(root, section, ne, mode, builtUpCheck, steel, axialForce);
    }

    /// <summary>
    /// N_c,Rd (5.3.2 a 5.3.4) com a força de flambagem elástica dada, por exemplo de análise de estabilidade
    /// (5.3.6.4) ou de <see cref="BuiltUpAnalysis.ShearFlexible"/>.
    /// </summary>
    public static CompressionResult ResistanceFromNe(CompressionSection section, double ne, string mode, SteelGrade steel, double? axialForce = null, CalcStep? detail = null)
    {
        ArgumentNullException.ThrowIfNull(section);
        Nbr8800.Positive(ne);
        var root = new CalcStep
        {
            Id = "nbr8800.compressao",
            Title = "Força axial de compressão resistente de cálculo, com N_e de análise",
            Formula = "N_c,Rd = χ · A_ef · f_y / γ_a1",
            Unit = "kN",
            Norm = Nbr8800.Ref("5.3.2"),
        };
        if (detail is not null)
            root.Add(detail);
        return Finish(root, section, ne, mode, null, steel, axialForce);
    }

    private static CompressionResult Finish(CalcStep root, CompressionSection section, double ne, string mode, BuiltUpCheck? builtUpCheck, SteelGrade steel, double? axialForce)
    {
        var lambda0 = Math.Sqrt(section.Area * steel.Fy / ne);
        root.Add(new CalcStep
        {
            Id = "nbr8800.compressao.lambda0",
            Title = "Índice de esbeltez reduzido",
            Formula = "λ0 = √(A_g · f_y / N_e)",
            Symbols = new[] { S("A_g", section.Area, "m²", "área bruta"), S("f_y", steel.Fy, "kN/m²", "escoamento"), S("N_e", ne, "kN", "força axial de flambagem", "nbr8800.compressao.ne") },
            Value = lambda0,
            Norm = Nbr8800.Ref("5.3.3.2"),
        });
        var chi = Chi(lambda0);
        root.Add(new CalcStep
        {
            Id = "nbr8800.compressao.chi",
            Title = "Fator de redução",
            Formula = lambda0 <= 1.5 ? "χ = 0,658^(λ0²)" : "χ = 0,877 / λ0²",
            Symbols = new[] { S("λ0", lambda0, "", "índice de esbeltez reduzido", "nbr8800.compressao.lambda0") },
            Value = chi,
            Norm = Nbr8800.Ref("5.3.3.1"),
        });

        var aef = EffectiveArea(section, chi, steel, root);
        var resistance = chi * aef * steel.Fy / Nbr8800.GammaA1;
        root.Symbols = new[] { S("χ", chi, "", "fator de redução", "nbr8800.compressao.chi"), S("A_ef", aef, "m²", "área efetiva", "nbr8800.compressao.aef"), S("f_y", steel.Fy, "kN/m²", "escoamento"), S("γ_a1", Nbr8800.GammaA1, "", "coeficiente de ponderação") };
        root.Value = resistance;
        root.Unit = "kN";
        root.Verdict = axialForce is { } n ? Nbr8800.Verdict(n, resistance) : null;
        return new CompressionResult(ne, mode, lambda0, chi, aef, resistance, builtUpCheck, root);
    }

    /// <summary>
    /// Cantoneira simples conectada por uma aba (5.3.5.4): flambagem por flexão em relação ao eixo paralelo à aba
    /// conectada com o comprimento equivalente de 5.3.5.4.2 (treliça plana ou barra isolada) ou 5.3.5.4.3 (treliça
    /// espacial). A aba conectada é a <see cref="BuiltUpSections.Angle.VerticalLeg"/> e <see cref="BuiltUpSections.Angle.Iy"/>
    /// é a inércia em relação ao eixo paralelo a ela. Com b/t acima de 0,71·√(E/fy), soma a flexo-torção (5.3.5.4.4), só
    /// para abas iguais. Outras ligações ou abas com razão acima de 1,7 vão para a flexocompressão (5.3.5.4.5).
    /// </summary>
    public static CompressionResult SingleAngle(BuiltUpSections.Angle a, double length, SteelGrade steel, bool spaceTruss = false, double? axialForce = null)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(steel);
        Nbr8800.Positive(a.Area, a.Iy, a.MinRadius, length, steel.Fy);
        var large = Math.Max(a.VerticalLeg, a.HorizontalLeg);
        var small = Math.Min(a.VerticalLeg, a.HorizontalLeg);
        if (large / small > 1.7)
            throw new NotSupportedException("Abas com razão acima de 1,7: tratar como flexocompressão (5.3.5.4.5).");

        var rx1 = Math.Sqrt(a.Iy / a.Area);
        var ratio = length / rx1;
        double leq = spaceTruss
            ? (ratio <= 75 ? 60 * rx1 + 0.80 * length : 45 * rx1 + length)
            : (ratio <= 80 ? 72 * rx1 + 0.75 * length : 32 * rx1 + 1.25 * length);
        var shortConnected = a.VerticalLeg < a.HorizontalLeg;
        if (shortConnected)
        {
            var bump = (spaceTruss ? 6 : 4) * (Math.Pow(large / small, 2) - 1) * rx1;
            leq = Math.Max(leq + bump, (spaceTruss ? 0.82 : 0.95) * length * rx1 / a.MinRadius);
        }

        var root = new CalcStep
        {
            Id = "nbr8800.compressao",
            Title = "Cantoneira simples conectada por uma aba: força axial de compressão resistente de cálculo",
            Formula = "N_c,Rd = χ · A_ef · f_y / γ_a1",
            Norm = Nbr8800.Ref("5.3.5.4"),
        };
        var ne = Euler(steel.E, a.Iy, leq);
        var step = root.Add(new CalcStep
        {
            Id = "nbr8800.compressao.ne",
            Title = "Flambagem com o comprimento equivalente",
            Formula = spaceTruss
                ? (ratio <= 75 ? "L_x1,eq = 60·r_x1 + 0,80·L_x1" : "L_x1,eq = 45·r_x1 + L_x1")
                : (ratio <= 80 ? "L_x1,eq = 72·r_x1 + 0,75·L_x1" : "L_x1,eq = 32·r_x1 + 1,25·L_x1"),
            Symbols = new[] { S("L_x1", length, "m", "comprimento entre pontos de trabalho"), S("r_x1", rx1, "m", "raio em relação ao eixo paralelo à aba conectada"), S("L_x1,eq", leq, "m", shortConnected ? "com o acréscimo e o mínimo da aba menor conectada" : "comprimento equivalente") },
            Value = ne,
            Unit = "kN",
            Norm = Nbr8800.Ref(spaceTruss ? "5.3.5.4.3" : "5.3.5.4.2"),
            Comment = $"N_ex = π²·E·I_x1/L_x1,eq². L_x1,eq/r_x1 = {leq / rx1:0.#}.",
            Verdict = new TrailVerdict(leq / rx1 <= 200, leq / rx1 / 200),
        });
        if (leq / rx1 > 200)
            step.Comment += " Acima de 200: o comprimento equivalente não se aplica (5.3.5.4.1-d).";

        var mode = "flexão (comprimento equivalente)";
        var bt = large / a.Thickness;
        if (bt > 0.71 * steel.RootEOverFy)
        {
            var (principal, offsetText) = AnglePrincipal(a);
            var ne1 = Euler(steel.E, principal.Ix, length);
            var ne2 = Euler(steel.E, principal.Iy, length);
            var nez = Torsional(principal, steel, length);
            var equal = a.VerticalLeg == a.HorizontalLeg;
            var neft = equal
                ? FlexuralTorsional(ne1, nez, principal.X0, principal.R0)
                : Cubic(ne1, ne2, nez, principal.X0 / principal.R0, principal.Y0 / principal.R0);
            step.Add(new CalcStep
            {
                Id = "nbr8800.compressao.neuz",
                Title = "Flexo-torção da cantoneira (b/t acima de 0,71·√(E/fy))",
                Formula = equal ? "N_euz pela expressão de seção monossimétrica, eixo de simetria u" : "menor raiz da cúbica de 5.3.5.3 nos eixos principais",
                Symbols = new[] { S("N_eu", ne1, "kN", "flexão em relação ao eixo principal maior"), S("N_ev", ne2, "kN", "flexão em relação ao eixo principal menor"), S("N_ez", nez, "kN", "torção"), S("e0", Math.Sqrt(principal.X0 * principal.X0 + principal.Y0 * principal.Y0), "m", offsetText) },
                Value = neft,
                Unit = "kN",
                Norm = Nbr8800.Ref(equal ? "5.3.5.4.4 e 5.3.5.2" : "5.3.5.4.4 e 5.3.5.3"),
            });
            if (neft < ne)
                (ne, mode) = (neft, "flexo-torção");
        }

        step.Title += $": governa {mode}";
        step.Value = ne;
        var section = new CompressionSection(a.Area, a.Ix, a.Iy, a.J, 0)
        {
            Elements = new[]
            {
                new PlateElement("aba vertical", a.VerticalLeg, a.Thickness, PlateGroup.AL3),
                new PlateElement("aba horizontal", a.HorizontalLeg, a.Thickness, PlateGroup.AL3),
            },
        };
        return Finish(root, section, ne, mode, null, steel, axialForce);
    }

    /// <summary>
    /// Propriedades principais da cantoneira (aba vertical em x ∈ [0, t], horizontal em y ∈ [0, t]), com o centro de
    /// cisalhamento no encontro das linhas médias das abas, em coordenadas principais (X0 no eixo maior u). I_x e I_y do
    /// resultado são os momentos principais maior e menor. Quando as propriedades do catálogo (I_x, I_y, centro
    /// geométrico e r_mín, com o raio da raiz) são coerentes entre si, saem delas: I_v = A·r_mín², I_u = I_x + I_y − I_v
    /// e o produto de inércia pela diferença; senão, pelas chapas.
    /// </summary>
    internal static (CompressionSection Section, string OffsetText) AnglePrincipal(BuiltUpSections.Angle a)
    {
        var imin = a.Area * a.MinRadius * a.MinRadius;
        var imax = a.Ix + a.Iy - imin;
        var half = (imax - imin) / 2;
        var diff = (a.Ix - a.Iy) / 2;
        if (a.Xc > 0 && a.Yc > 0 && imin > 0 && half * half >= diff * diff && imin <= Math.Min(a.Ix, a.Iy) + 1e-15)
        {
            var ixyCat = -Math.Sqrt(half * half - diff * diff); // abas para +x e +y: produto de inércia negativo
            var thetaCat = 0.5 * Math.Atan2(-2 * ixyCat, a.Ix - a.Iy);
            var (ex, ey) = (a.Thickness / 2 - a.Xc, a.Thickness / 2 - a.Yc);
            var uc = ex * Math.Cos(thetaCat) + ey * Math.Sin(thetaCat);
            var vc = -ex * Math.Sin(thetaCat) + ey * Math.Cos(thetaCat);
            var fromCatalog = new CompressionSection(a.Area, imax, imin, a.J, 0, a.VerticalLeg == a.HorizontalLeg ? SectionSymmetry.MonoX : SectionSymmetry.None, uc, vc);
            return (fromCatalog, "propriedades do catálogo; centro de cisalhamento no encontro das abas, nos eixos principais");
        }

        var t = a.Thickness;
        (double A, double X, double Y, double Ix, double Iy)[] parts =
        {
            (t * a.VerticalLeg, t / 2, a.VerticalLeg / 2, t * Math.Pow(a.VerticalLeg, 3) / 12, a.VerticalLeg * Math.Pow(t, 3) / 12),
            ((a.HorizontalLeg - t) * t, t + (a.HorizontalLeg - t) / 2, t / 2, (a.HorizontalLeg - t) * Math.Pow(t, 3) / 12, t * Math.Pow(a.HorizontalLeg - t, 3) / 12),
        };
        var area = parts.Sum(p => p.A);
        var xc = parts.Sum(p => p.A * p.X) / area;
        var yc = parts.Sum(p => p.A * p.Y) / area;
        var ix = parts.Sum(p => p.Ix + p.A * Math.Pow(p.Y - yc, 2));
        var iy = parts.Sum(p => p.Iy + p.A * Math.Pow(p.X - xc, 2));
        var ixy = parts.Sum(p => p.A * (p.X - xc) * (p.Y - yc));
        var avg = (ix + iy) / 2;
        var radius = Math.Sqrt(Math.Pow((ix - iy) / 2, 2) + ixy * ixy);
        var theta = 0.5 * Math.Atan2(-2 * ixy, ix - iy); // eixo u (maior) a partir de x
        var (dx, dy) = (t / 2 - xc, t / 2 - yc);
        var u = dx * Math.Cos(theta) + dy * Math.Sin(theta);
        var v = -dx * Math.Sin(theta) + dy * Math.Cos(theta);
        var section = new CompressionSection(a.Area, avg + radius, avg - radius, a.J, 0, a.VerticalLeg == a.HorizontalLeg ? SectionSymmetry.MonoX : SectionSymmetry.None, u, v);
        return (section, "centro de cisalhamento no encontro das abas, nos eixos principais");
    }

    /// <summary>χ em função de λ0 (5.3.3.1).</summary>
    public static double Chi(double lambda0) => lambda0 <= 1.5 ? Math.Pow(0.658, lambda0 * lambda0) : 0.877 / (lambda0 * lambda0);

    /// <summary>Força axial de flambagem elástica por flexão, π²EI/L².</summary>
    public static double Euler(double e, double inertia, double length) => Math.PI * Math.PI * e * inertia / (length * length);

    /// <summary>Força axial de flambagem por torção (5.3.5.1-c).</summary>
    public static double Torsional(CompressionSection s, SteelGrade steel, double lz) =>
        (Math.PI * Math.PI * steel.E * s.Cw / (lz * lz) + steel.G * s.J) / (s.R0 * s.R0);

    /// <summary>Força axial de flambagem por flexo-torção de seção monossimétrica (5.3.5.2-b).</summary>
    public static double FlexuralTorsional(double neFlexure, double neTorsion, double offset, double r0)
    {
        var k = 1 - offset * offset / (r0 * r0);
        var sum = neFlexure + neTorsion;
        return sum / (2 * k) * (1 - Math.Sqrt(1 - 4 * neFlexure * neTorsion * k / (sum * sum)));
    }

    private static (double Ne, string Mode, BuiltUpCheck? Check) BucklingForce(
        CompressionSection s, UnbracedLengths l, SteelGrade steel, BuiltUpMember? builtUp, CalcStep root)
    {
        var step = root.Add(new CalcStep
        {
            Id = "nbr8800.compressao.ne",
            Title = "Força axial de flambagem",
            Unit = "kN",
            Norm = Nbr8800.Ref(s.Symmetry switch { SectionSymmetry.Double => "5.3.5.1", SectionSymmetry.None => "5.3.5.3", _ => "5.3.5.2" }),
        });
        double Flexure(string id, string axis, double inertia, double length)
        {
            var value = Euler(steel.E, inertia, length);
            step.Add(new CalcStep
            {
                Id = id,
                Title = $"Flambagem por flexão em relação a {axis}",
                Formula = $"N_e{axis} = π² · E · I_{axis} / L_{axis}²",
                Symbols = new[] { S("E", steel.E, "kN/m²", "módulo de elasticidade"), S($"I_{axis}", inertia, "m⁴", "momento de inércia"), S($"L_{axis}", length, "m", "comprimento destravado") },
                Value = value,
                Unit = "kN",
                Norm = Nbr8800.Ref("5.3.5.1"),
            });
            return value;
        }

        var nex = Flexure("nbr8800.compressao.nex", "x", s.Ix, l.Lx);
        var ney = Flexure("nbr8800.compressao.ney", "y", s.Iy, l.Ly);
        BuiltUpCheck? check = null;
        if (builtUp is not null)
        {
            check = BuiltUp(s, l, builtUp, step);
            if (builtUp.ShearAxis == SectionAxis2D.X)
                nex = Modified(nex, l.Lx / s.Rx, builtUp, step, "x");
            else
                ney = Modified(ney, l.Ly / s.Ry, builtUp, step, "y");
        }

        var nez = Torsional(s, steel, l.Lz);
        step.Add(new CalcStep
        {
            Id = "nbr8800.compressao.nez",
            Title = "Flambagem por torção",
            Formula = "N_ez = [π² · E · C_w / L_z² + G · J] / r0²",
            Symbols = new[] { S("C_w", s.Cw, "m⁶", "constante de empenamento"), S("J", s.J, "m⁴", "constante de torção"), S("G", steel.G, "kN/m²", "módulo transversal"), S("L_z", l.Lz, "m", "comprimento destravado à torção"), S("r0", s.R0, "m", "raio de giração polar") },
            Value = nez,
            Unit = "kN",
            Norm = Nbr8800.Ref("5.3.5.1"),
        });

        (double, string)[] candidates = s.Symmetry switch
        {
            SectionSymmetry.Double => new[] { (nex, "flexão em x"), (ney, "flexão em y"), (nez, "torção") },
            SectionSymmetry.MonoY => new[] { (nex, "flexão em x"), (Ft(ney, nez, s.Y0, "yz"), "flexo-torção") },
            SectionSymmetry.MonoX => new[] { (ney, "flexão em y"), (Ft(nex, nez, s.X0, "xz"), "flexo-torção") },
            _ => new[] { (Cubic(nex, ney, nez, s.X0 / s.R0, s.Y0 / s.R0), "flexo-torção (seção assimétrica)") },
        };
        var (ne, mode) = candidates.MinBy(c => c.Item1);
        step.Title = $"Força axial de flambagem: governa {mode}";
        step.Formula = "N_e = menor dos valores";
        step.Value = ne;
        return (ne, mode, check);

        double Ft(double neFlexure, double neTorsion, double offset, string axes)
        {
            var value = FlexuralTorsional(neFlexure, neTorsion, offset, s.R0);
            step.Add(new CalcStep
            {
                Id = "nbr8800.compressao.ne" + axes,
                Title = "Flambagem por flexo-torção",
                Formula = $"N_e{axes} = (N_f + N_ez) / [2(1 − (e0/r0)²)] · [1 − √(1 − 4 · N_f · N_ez · (1 − (e0/r0)²) / (N_f + N_ez)²)]",
                Symbols = new[] { S("N_f", neFlexure, "kN", "flexão em relação ao eixo de simetria"), S("N_ez", neTorsion, "kN", "torção", "nbr8800.compressao.nez"), S("e0", offset, "m", "posição do centro de cisalhamento no eixo de simetria"), S("r0", s.R0, "m", "raio de giração polar") },
                Value = value,
                Unit = "kN",
                Norm = Nbr8800.Ref("5.3.5.2"),
            });
            return value;
        }
    }

    /// <summary>Menor raiz da cúbica de 5.3.5.3, por bisseção entre 0 e o menor dos três valores.</summary>
    internal static double Cubic(double nex, double ney, double nez, double ax, double ay)
    {
        double F(double n) => (n - nex) * (n - ney) * (n - nez) - n * n * (n - ney) * ax * ax - n * n * (n - nex) * ay * ay;
        double lo = 0, hi = Math.Min(nex, Math.Min(ney, nez));
        for (var i = 0; i < 200; i++)
        {
            var mid = 0.5 * (lo + hi);
            if (Math.Sign(F(mid)) == Math.Sign(F(lo)))
                lo = mid;
            else
                hi = mid;
        }

        return 0.5 * (lo + hi);
    }

    private static BuiltUpCheck BuiltUp(CompressionSection s, UnbracedLengths l, BuiltUpMember b, CalcStep step)
    {
        Nbr8800.Positive(b.Spacing, b.ComponentMinRadius);
        var overall = Math.Max(l.Lx / s.Rx, l.Ly / s.Ry);
        var component = b.Spacing / b.ComponentMinRadius;
        var limit = 0.75 * overall;
        var check = new BuiltUpCheck(component, limit, component <= limit, b.IntermediateConnections >= 2 && b.UniformSpacing,
            b.EndConnectionsWeldedOrPretensioned, limit * b.ComponentMinRadius);
        step.Add(new CalcStep
        {
            Id = "nbr8800.compressao.composta.espacamento",
            Title = "Barra composta: esbeltez de cada perfil entre ligações",
            Formula = "ℓ / r_min ≤ 3/4 · (L/r)0",
            Symbols = new[] { S("ℓ", b.Spacing, "m", "distância entre ligações"), S("r_min", b.ComponentMinRadius, "m", "raio mínimo de um perfil"), S("(L/r)0", overall, "", "maior esbeltez da barra composta") },
            Value = component,
            Norm = Nbr8800.Ref("5.3.6.1"),
            Verdict = new TrailVerdict(check.SpacingOk, component / limit),
            Comment = $"Distância máxima entre ligações: {check.MaxSpacing.ToString("0.###", CultureInfo.InvariantCulture)} m; pelo menos duas ligações intermediárias, uniformemente espaçadas.",
        });
        step.Add(new CalcStep
        {
            Id = "nbr8800.compressao.composta.ligacoes",
            Title = "Barra composta: ligações (presilhas)",
            Formula = "n ≥ 2, espaçamento uniforme; extremidades soldadas ou com parafusos protendidos",
            Value = b.IntermediateConnections,
            Norm = Nbr8800.Ref("5.3.6.1"),
            Verdict = new TrailVerdict(check.ConnectionsOk && check.EndConnectionsOk, check.ConnectionsOk && check.EndConnectionsOk ? 0 : double.PositiveInfinity),
            Comment = check.EndConnectionsOk ? null : "Sem ligações de extremidade soldadas ou protendidas, 5.3.6.2 não se aplica: N_e deve vir de análise de estabilidade (5.3.6.4).",
        });
        return check;
    }

    private static double Modified(double ne0, double overall, BuiltUpMember b, CalcStep step, string axis)
    {
        var component = b.Spacing / b.ComponentMinRadius;
        double value;
        string formula;
        if (b.Connection == BuiltUpConnection.SnugBolts)
        {
            value = ne0 * overall * overall / (overall * overall + component * component);
            formula = "N_e,m = N_e,0 · (L/r)0² / [(L/r)0² + (ℓ/r_min)²]";
        }
        else if (component <= 40)
        {
            value = ne0;
            formula = "N_e,m = N_e,0 (ℓ/r_min ≤ 40)";
        }
        else
        {
            var kl = b.Ki * component;
            value = ne0 * overall * overall / (overall * overall + kl * kl);
            formula = "N_e,m = N_e,0 · (L/r)0² / [(L/r)0² + (K_i · ℓ/r_min)²]";
        }

        step.Add(new CalcStep
        {
            Id = "nbr8800.compressao.composta.nem",
            Title = $"Barra composta: flambagem por flexão em {axis} com a deformação das ligações",
            Formula = formula,
            Symbols = new[] { S("N_e,0", ne0, "kN", "barra composta como unidade"), S("(L/r)0", overall, "", "esbeltez da barra composta nessa direção"), S("ℓ/r_min", component, "", "esbeltez do perfil entre ligações"), S("K_i", b.Ki, "", "coeficiente do arranjo") },
            Value = value,
            Unit = "kN",
            Norm = Nbr8800.Ref(b.Connection == BuiltUpConnection.SnugBolts ? "5.3.6.3-a)" : "5.3.6.3-b)"),
            Comment = "Na flexo-torção da dupla cantoneira, esta força entra no lugar da flexão em relação ao eixo de simetria.",
        });
        return value;
    }

    /// <summary>Área efetiva (5.3.4.2 para elementos planos e 5.3.4.3 para tubos circulares).</summary>
    public static double EffectiveArea(CompressionSection s, double chi, SteelGrade steel, CalcStep? trail = null)
    {
        var step = new CalcStep
        {
            Id = "nbr8800.compressao.aef",
            Title = "Área efetiva da seção",
            Formula = s.TubeDiameter is null ? "A_ef = A_g − Σ (b − b_ef) · t" : "A_ef pela relação D/t",
            Unit = "m²",
            Norm = Nbr8800.Ref(s.TubeDiameter is null ? "5.3.4.2" : "5.3.4.3", s.TubeDiameter is null ? "Tabelas 4 e 5" : null),
        };
        double aef;
        if (s.TubeDiameter is { } d && s.TubeThickness is { } t)
        {
            var dt = d / t;
            var limit1 = 0.11 * steel.E / steel.Fy;
            var limit2 = 0.45 * steel.E / steel.Fy;
            if (dt > limit2)
                throw new ArgumentException($"Tubo circular com D/t = {dt:0.#} acima de 0,45·E/fy = {limit2:0.#}: a norma não prevê (5.3.4.3).");
            aef = dt <= limit1 ? s.Area : (0.038 * steel.E / (dt * steel.Fy) + 2.0 / 3.0) * s.Area;
        }
        else
        {
            aef = s.Area;
            foreach (var e in s.Elements)
            {
                var (bef, lim) = EffectiveWidth(e, chi, steel);
                aef -= (e.Width - bef) * e.Thickness * e.Count;
                step.Add(new CalcStep
                {
                    Id = "nbr8800.compressao.bef." + e.Name,
                    Title = $"Largura efetiva: {e.Name}",
                    Formula = bef < e.Width ? "b_ef = b · (1 − c1 · √(σ_el / (χ·f_y))) · √(σ_el / (χ·f_y)), σ_el = (c2 · (b/t)lim / (b/t))² · f_y" : "b/t ≤ (b/t)lim / √χ → b_ef = b",
                    Symbols = new[] { S("b", e.Width, "m", "largura"), S("t", e.Thickness, "m", "espessura"), S("(b/t)lim", lim, "", $"limite do grupo {(int)e.Group} da Tabela 4"), S("χ", chi, "", "fator de redução") },
                    Value = bef,
                    Unit = "m",
                    Norm = Nbr8800.Ref("5.3.4.2", "Tabelas 4 e 5"),
                });
            }
        }

        step.Value = aef;
        trail?.Add(step);
        return aef;
    }

    /// <summary>Largura efetiva de um elemento e o (b/t)lim da Tabela 4 (5.3.4.2).</summary>
    public static (double Width, double Limit) EffectiveWidth(PlateElement e, double chi, SteelGrade steel)
    {
        var limit = Limit(e, steel);
        var bt = e.Width / e.Thickness;
        if (bt <= limit / Math.Sqrt(chi))
            return (e.Width, limit);

        var (c1, c2) = e.Stiffened ? (e.TubeWall ? (0.20, 1.38) : (0.18, 1.31)) : (0.22, 1.49);
        var sigmaEl = Math.Pow(c2 * limit / bt, 2) * steel.Fy;
        var ratio = Math.Sqrt(sigmaEl / (chi * steel.Fy));
        return (Math.Min(e.Width, e.Width * (1 - c1 * ratio) * ratio), limit);
    }

    /// <summary>(b/t)lim da Tabela 4.</summary>
    public static double Limit(PlateElement e, SteelGrade steel) => e.Group switch
    {
        PlateGroup.AA1 => 1.40 * steel.RootEOverFy,
        PlateGroup.AA2 => 1.49 * steel.RootEOverFy,
        PlateGroup.AL3 => 0.45 * steel.RootEOverFy,
        PlateGroup.AL4 => 0.56 * steel.RootEOverFy,
        PlateGroup.AL5 => 0.64 * Math.Sqrt(steel.E / (steel.Fy / (e.Kc ?? throw new ArgumentException("Grupo 5 precisa de kc (nota a da Tabela 4).")))),
        PlateGroup.AL6 => 0.75 * steel.RootEOverFy,
        _ => throw new ArgumentOutOfRangeException(nameof(e)),
    };

    /// <summary>kc da nota a da Tabela 4: 4/√(h/tw), entre 0,35 e 0,76.</summary>
    public static double Kc(double webHeight, double webThickness) => Math.Clamp(4 / Math.Sqrt(webHeight / webThickness), 0.35, 0.76);

    internal static TrailSymbol S(string name, double value, string unit, string meaning, string? source = null) => new(name, value, unit, meaning, source);

}

/// <summary>
/// Seções compostas usuais: dupla cantoneira em T (abas verticais encostadas na chapa de ligação).
/// </summary>
public static class BuiltUpSections
{
    /// <summary>
    /// Propriedades de uma cantoneira de abas iguais ou desiguais para montar a dupla cantoneira.
    /// </summary>
    /// <param name="Area">Área (m²).</param>
    /// <param name="Ix">Inércia em relação ao eixo central paralelo à aba horizontal (m⁴).</param>
    /// <param name="Iy">Inércia em relação ao eixo central paralelo à aba vertical, a que encosta na chapa (m⁴).</param>
    /// <param name="Xc">Distância do centro geométrico à face externa da aba vertical (m).</param>
    /// <param name="Yc">Distância do centro geométrico à face externa da aba horizontal (m).</param>
    /// <param name="J">Constante de torção (m⁴).</param>
    /// <param name="VerticalLeg">Largura da aba vertical (m).</param>
    /// <param name="HorizontalLeg">Largura da aba horizontal (m).</param>
    /// <param name="Thickness">Espessura (m).</param>
    /// <param name="MinRadius">Raio de giração mínimo da cantoneira (m).</param>
    public sealed record Angle(double Area, double Ix, double Iy, double Xc, double Yc, double J, double VerticalLeg, double HorizontalLeg, double Thickness, double MinRadius)
    {
        /// <summary>Cantoneira laminada de abas iguais pelas propriedades de tabela (A, I, centro geométrico, r mín).</summary>
        public static Angle EqualLegs(double leg, double thickness, double area, double inertia, double centroid, double minRadius) =>
            new(area, inertia, inertia, centroid, centroid, (2 * leg - thickness) * Math.Pow(thickness, 3) / 3, leg, leg, thickness, minRadius);
    }

    /// <summary>
    /// Dupla cantoneira em T: duas cantoneiras iguais, costas com costas, separadas pela espessura da chapa
    /// (<paramref name="gap"/>). O eixo y é o de simetria (vertical, no meio do afastamento); x é horizontal. O centro de
    /// cisalhamento fica no eixo y, na linha média das abas horizontais; a constante de empenamento é desprezada, como é
    /// usual para cantoneiras (pequena diante de G·J). Os elementos são as quatro abas, grupo 3 da Tabela 4.
    /// </summary>
    public static CompressionSection DoubleAngleT(Angle a, double gap)
    {
        Nbr8800.Positive(a.Area, a.Ix, a.Iy, a.Thickness);
        var arm = a.Xc + gap / 2;
        return new CompressionSection(2 * a.Area, 2 * a.Ix, 2 * (a.Iy + a.Area * arm * arm), 2 * a.J, 0.0, SectionSymmetry.MonoY, 0, a.Yc - a.Thickness / 2)
        {
            Elements = new[]
            {
                new PlateElement("aba vertical", a.VerticalLeg, a.Thickness, PlateGroup.AL3, 2),
                new PlateElement("aba horizontal", a.HorizontalLeg, a.Thickness, PlateGroup.AL3, 2),
            },
        };
    }
}
