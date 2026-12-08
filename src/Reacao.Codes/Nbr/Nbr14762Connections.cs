using Reacao.Codes.Trail;
using static Reacao.Codes.Nbr.Nbr8800Compression;

namespace Reacao.Codes.Nbr;

/// <summary>Cabeça do parafuso auto-atarraxante para o rasgamento do metal-base (10.5.3.2, Figura 9).</summary>
public enum ScrewHead
{
    /// <summary>Cabeça circular, hexagonal ou hexagonal com flange, com arruela independente (a).</summary>
    WithWasher,

    /// <summary>Mesma cabeça, sem arruela independente (b): d_we = d_h ≤ 12,7 mm.</summary>
    WithoutWasher,

    /// <summary>Arruela em domo, não maciça e independente (c): d_we ≤ 16 mm.</summary>
    DomedWasher,
}

/// <summary>
/// Ligações de perfis formados a frio pela NBR 14762:2010, Seção 10: mínimo de 50 % (10.1), soldas (10.2),
/// parafusos (10.3), colapso por rasgamento (10.4) e parafusos auto-atarraxantes (10.5). Acima de 4,75 mm na parte
/// mais fina valem as regras da NBR 8800 (<see cref="Nbr8800Connections"/>), e o contato com o concreto (10.6)
/// também vai para a NBR 8800 (6.6.5). Unidades: kN e m. Os γ são os de cada item.
/// </summary>
public static class Nbr14762Connections
{
    private static CalcStep Step(string id, string title, string formula, double value, string item, double? force, params TrailSymbol[] symbols) => new()
    {
        Id = id,
        Title = title,
        Formula = formula,
        Symbols = symbols,
        Value = value,
        Unit = "kN",
        Norm = Nbr14762.Ref(item),
        Verdict = force is { } f ? Nbr8800.Verdict(f, value) : null,
    };

    private static void ThinPart(double t)
    {
        Nbr8800.Positive(t);
        if (t > 0.00475 + 1e-12)
            throw new ArgumentException("Acima de 4,75 mm na parte mais fina, a ligação segue a NBR 8800 (10.2.1 e 10.3.1).");
    }

    /// <summary>Força mínima de cálculo da ligação de barra axialmente solicitada (10.1-a): 50 % da resistência da barra.</summary>
    public static double MinimumForce(double designForce, double memberResistance) => Math.Max(Math.Abs(designForce), 0.5 * memberResistance);

    /// <summary>
    /// Solda de penetração em junta de topo (10.2.2): tração ou compressão L·t_ef·f_y/1,10; cisalhamento
    /// min(L·t_ef·0,6·f_w/1,25; L·t_ef·0,6·f_y/1,10).
    /// </summary>
    public static ConnectionResult GrooveWeld(double length, double throat, SteelGrade steel, double fw, bool shear, double? force = null)
    {
        ArgumentNullException.ThrowIfNull(steel);
        ThinPart(throat);
        Nbr8800.Positive(length, steel.Fy, fw);
        var a = length * throat;
        var rd = shear ? Math.Min(a * 0.6 * fw / 1.25, a * 0.6 * steel.Fy / 1.10) : a * steel.Fy / 1.10;
        return new ConnectionResult(rd, Step("nbr14762.ligacao.penetracao", "Solda de penetração em junta de topo",
            shear ? "F_Rd = min(L·t_ef·0,6·f_w/1,25; L·t_ef·0,6·f_y/1,10)" : "F_Rd = L·t_ef·f_y/1,10",
            rd, shear ? "10.2.2-b)" : "10.2.2-a)", force, S("L", length, "m", "comprimento"), S("t_ef", throat, "m", "garganta efetiva"), S("f_y", steel.Fy, "kN/m²", "metal-base"), S("f_w", fw, "kN/m²", "solda")));
    }

    /// <summary>
    /// Filete em superfícies planas (10.2.3). Paralelo ao eixo: L/t &lt; 25, (1 − 0,01·L/t)·t·L·f_u/1,65; senão
    /// 0,75·t·L·f_u/2,00. Normal: t·L·f_u/1,55. Com t &gt; 2,5 mm, limitado à ruptura da solda 0,75·t_ef·L·f_w/1,65,
    /// t_ef = 0,7·min(w_1; w_2).
    /// </summary>
    /// <param name="length">L.</param>
    /// <param name="thickness">t, menor entre t_1 e t_2.</param>
    /// <param name="steel">Metal-base.</param>
    /// <param name="fw">f_w.</param>
    /// <param name="minLeg">Menor perna (na sobreposição, w_1 = t_1).</param>
    /// <param name="parallel">Solicitação paralela ao eixo da solda.</param>
    /// <param name="force">F_Sd.</param>
    public static ConnectionResult FilletWeld(double length, double thickness, SteelGrade steel, double fw, double minLeg, bool parallel, double? force = null)
    {
        ArgumentNullException.ThrowIfNull(steel);
        ThinPart(thickness);
        Nbr8800.Positive(length, steel.Fu, fw, minLeg);
        var lt = length / thickness;
        double rd;
        string formula, item;
        if (parallel && lt < 25)
            (rd, formula, item) = ((1 - 0.01 * lt) * thickness * length * steel.Fu / 1.65, "F_Rd = (1 − 0,01·L/t)·t·L·f_u/1,65", "10.2.3-a)");
        else if (parallel)
            (rd, formula, item) = (0.75 * thickness * length * steel.Fu / 2.00, "F_Rd = 0,75·t·L·f_u/2,00", "10.2.3-a)");
        else
            (rd, formula, item) = (thickness * length * steel.Fu / 1.55, "F_Rd = t·L·f_u/1,55", "10.2.3-b)");
        var tef = 0.7 * minLeg;
        if (thickness > 0.0025)
        {
            var weld = 0.75 * tef * length * fw / 1.65;
            if (weld < rd)
                (rd, formula, item) = (weld, "F_Rd = 0,75·t_ef·L·f_w/1,65", "10.2.3-c)");
        }

        return new ConnectionResult(rd, Step("nbr14762.ligacao.filete", "Filete em superfície plana", formula, rd, item, force,
            S("L", length, "m", "comprimento"), S("t", thickness, "m", "menor espessura"), S("t_ef", tef, "m", "0,7·menor perna"), S("f_u", steel.Fu, "kN/m²", "metal-base"), S("f_w", fw, "kN/m²", "solda")));
    }

    /// <summary>Garganta efetiva de filete em superfície curva rente ao metal-base (10.2.4): 0,3·r_e numa superfície; 0,5·r_e (0,37·r_e acima de 12,5 mm) em duas.</summary>
    public static double FlareThroat(double outerRadius, bool twoCurvedSurfaces) =>
        !twoCurvedSurfaces ? 0.3 * outerRadius : outerRadius > 0.0125 ? 0.37 * outerRadius : 0.5 * outerRadius;

    /// <summary>
    /// Filete em superfícies curvas (10.2.4). Normal ao eixo: 0,83·t·L·f_u/1,65. Paralelo: 1,50·t·L·f_u/1,80 se
    /// t_ef ≥ 2t e h ≥ L, senão 0,75·t·L·f_u/1,80. Com t &gt; 2,5 mm, limitado a 0,75·t_ef·L·f_w/1,65.
    /// </summary>
    /// <param name="length">L.</param>
    /// <param name="thickness">t.</param>
    /// <param name="throat">t_ef (<see cref="FlareThroat"/>, ou 0,7·menor perna se saliente).</param>
    /// <param name="steel">Metal-base.</param>
    /// <param name="fw">f_w.</param>
    /// <param name="parallel">Solicitação paralela ao eixo.</param>
    /// <param name="stiffenerHeight">h do enrijecedor (Figura 7d); sem ele, considera-se h &lt; L.</param>
    /// <param name="force">F_Sd.</param>
    public static ConnectionResult FlareWeld(double length, double thickness, double throat, SteelGrade steel, double fw, bool parallel, double? stiffenerHeight = null, double? force = null)
    {
        ArgumentNullException.ThrowIfNull(steel);
        ThinPart(thickness);
        Nbr8800.Positive(length, throat, steel.Fu, fw);
        double rd;
        string formula, item;
        if (!parallel)
            (rd, formula, item) = (0.83 * thickness * length * steel.Fu / 1.65, "F_Rd = 0,83·t·L·f_u/1,65", "10.2.4-a)");
        else if (throat >= 2 * thickness && stiffenerHeight >= length)
            (rd, formula, item) = (1.50 * thickness * length * steel.Fu / 1.80, "F_Rd = 1,50·t·L·f_u/1,80", "10.2.4-b)");
        else
            (rd, formula, item) = (0.75 * thickness * length * steel.Fu / 1.80, "F_Rd = 0,75·t·L·f_u/1,80", "10.2.4-b)");
        if (thickness > 0.0025)
        {
            var weld = 0.75 * throat * length * fw / 1.65;
            if (weld < rd)
                (rd, formula, item) = (weld, "F_Rd = 0,75·t_ef·L·f_w/1,65", "10.2.4-c)");
        }

        return new ConnectionResult(rd, Step("nbr14762.ligacao.filete.curvo", "Filete em superfície curva", formula, rd, item, force,
            S("L", length, "m", "comprimento"), S("t", thickness, "m", "espessura"), S("t_ef", throat, "m", "garganta efetiva"), S("f_u", steel.Fu, "kN/m²", "metal-base"), S("f_w", fw, "kN/m²", "solda")));
    }

    /// <summary>Dimensões máximas de furo (Tabela 15): até 12,5 mm, d + 0,8 mm; acima, d + 1,5 mm (padrão), com alargados e alongados.</summary>
    public static HoleSize Hole(double diameter, HoleKind kind)
    {
        Nbr8800.Positive(diameter);
        var small = diameter < 0.0125;
        var std = diameter + (small ? 0.0008 : 0.0015);
        return kind switch
        {
            HoleKind.Standard => new HoleSize(std, std),
            HoleKind.Oversized => new HoleSize(diameter + (small ? 0.0015 : 0.005), diameter + (small ? 0.0015 : 0.005)),
            HoleKind.ShortSlot => new HoleSize(std, diameter + 0.006),
            _ => new HoleSize(std, 2.5 * diameter),
        };
    }

    /// <summary>Espaçamento máximo em cobrejuntas comprimidas (10.3.3.2): 1,37·t·√(E/f_y).</summary>
    public static double MaxSpacing(double thickness, SteelGrade steel) => 1.37 * thickness * steel.RootEOverFy;

    /// <summary>Rasgamento entre furos ou entre furo e borda (10.3.4): t·e·f_u/1,45.</summary>
    /// <param name="thickness">t.</param>
    /// <param name="distance">e, do centro do furo-padrão à borda do furo adjacente ou à extremidade, na direção da força.</param>
    /// <param name="steel">Metal-base.</param>
    /// <param name="force">F_Sd.</param>
    public static ConnectionResult TearOut(double thickness, double distance, SteelGrade steel, double? force = null)
    {
        ArgumentNullException.ThrowIfNull(steel);
        ThinPart(thickness);
        Nbr8800.Positive(distance, steel.Fu);
        var rd = thickness * distance * steel.Fu / 1.45;
        return new ConnectionResult(rd, Step("nbr14762.ligacao.rasgamento.furo", "Rasgamento entre furos ou furo e borda", "F_Rd = t·e·f_u/1,45", rd, "10.3.4", force,
            S("t", thickness, "m", "espessura"), S("e", distance, "m", "distância na direção da força"), S("f_u", steel.Fu, "kN/m²", "metal-base")));
    }

    /// <summary>Esmagamento (10.3.5): α_e·d·t·f_u/1,55, com α_e = 0,183·t + 1,53 (t em mm).</summary>
    public static ConnectionResult Bearing(double diameter, double thickness, SteelGrade steel, double? force = null)
    {
        ArgumentNullException.ThrowIfNull(steel);
        ThinPart(thickness);
        Nbr8800.Positive(diameter, steel.Fu);
        var ae = 0.183 * thickness * 1000 + 1.53;
        var rd = ae * diameter * thickness * steel.Fu / 1.55;
        return new ConnectionResult(rd, Step("nbr14762.ligacao.esmagamento", "Pressão de contato (esmagamento)", "F_Rd = α_e·d·t·f_u/1,55, α_e = 0,183·t + 1,53", rd, "10.3.5", force,
            S("α_e", ae, "", "t em mm"), S("d", diameter, "m", "diâmetro"), S("t", thickness, "m", "espessura"), S("f_u", steel.Fu, "kN/m²", "metal-base")));
    }

    /// <summary>Tração no parafuso (10.3.6): 0,75·A_b·f_ub/1,35, com f_ub da Tabela 16 (ou 4.4).</summary>
    public static ConnectionResult BoltTension(double diameter, double fub, double? force = null)
    {
        Nbr8800.Positive(diameter, fub);
        var ab = Math.PI * diameter * diameter / 4;
        var rd = 0.75 * ab * fub / 1.35;
        return new ConnectionResult(rd, Step("nbr14762.ligacao.parafuso.tracao", "Tração no parafuso", "F_t,Rd = 0,75·A_b·f_ub/1,35", rd, "10.3.6", force,
            S("A_b", ab, "m²", "área bruta"), S("f_ub", fub, "kN/m²", "Tabela 16")));
    }

    /// <summary>Cisalhamento no parafuso por plano de corte (10.3.7): 0,4·A_b·f_ub/1,35 com rosca no plano, 0,5 sem.</summary>
    public static ConnectionResult BoltShear(double diameter, double fub, bool threadsInPlane = true, int planes = 1, double? force = null)
    {
        Nbr8800.Positive(diameter, fub, planes);
        var ab = Math.PI * diameter * diameter / 4;
        var c = threadsInPlane ? 0.4 : 0.5;
        var rd = planes * c * ab * fub / 1.35;
        return new ConnectionResult(rd, Step("nbr14762.ligacao.parafuso.cisalhamento", "Cisalhamento no parafuso", $"F_v,Rd = n·{c:0.0}·A_b·f_ub/1,35", rd, threadsInPlane ? "10.3.7-a)" : "10.3.7-b)", force,
            S("A_b", ab, "m²", "área bruta"), S("f_ub", fub, "kN/m²", "Tabela 16"), S("n", planes, "", "planos de corte")));
    }

    /// <summary>
    /// Tração e cisalhamento combinados (10.3.8): quadrática para parafusos com qualificação estrutural, linear para os
    /// sem qualificação (4.4).
    /// </summary>
    public static CalcStep BoltInteraction(double tension, double tensionResistance, double shear, double shearResistance, bool structuralBolt = true)
    {
        Nbr8800.Positive(tensionResistance, shearResistance);
        double t = tension / tensionResistance, v = shear / shearResistance;
        var u = structuralBolt ? t * t + v * v : t + v;
        return new CalcStep
        {
            Id = "nbr14762.ligacao.parafuso.interacao",
            Title = "Tração e cisalhamento combinados",
            Formula = structuralBolt ? "(F_t,Sd/F_t,Rd)² + (F_v,Sd/F_v,Rd)² ≤ 1" : "F_t,Sd/F_t,Rd + F_v,Sd/F_v,Rd ≤ 1",
            Value = u,
            Norm = Nbr14762.Ref(structuralBolt ? "10.3.8-a)" : "10.3.8-b)"),
            Verdict = new TrailVerdict(u <= 1, u),
        };
    }

    /// <summary>Colapso por rasgamento (10.4): min((0,6·A_gv·f_y + A_nt·f_u)/1,65; (0,6·A_nv·f_u + A_nt·f_u)/1,65).</summary>
    public static ConnectionResult BlockShear(double grossShear, double netShear, double netTension, SteelGrade steel, double? force = null)
    {
        ArgumentNullException.ThrowIfNull(steel);
        Nbr8800.Positive(grossShear, netShear, netTension, steel.Fy, steel.Fu);
        var rd = Math.Min(0.6 * grossShear * steel.Fy + netTension * steel.Fu, 0.6 * netShear * steel.Fu + netTension * steel.Fu) / 1.65;
        return new ConnectionResult(rd, Step("nbr14762.ligacao.rasgamento", "Colapso por rasgamento", "F_Rd = min(0,6·A_gv·f_y + A_nt·f_u; 0,6·A_nv·f_u + A_nt·f_u)/1,65", rd, "10.4", force,
            S("A_gv", grossShear, "m²", "bruta ao cisalhamento"), S("A_nv", netShear, "m²", "líquida ao cisalhamento"), S("A_nt", netTension, "m²", "líquida à tração")));
    }

    // ---------- 10.5 Parafusos auto-atarraxantes ----------

    private static void ScrewDiameter(double d)
    {
        if (d < 0.002 - 1e-12 || d > 0.00635 + 1e-12)
            throw new ArgumentOutOfRangeException(nameof(d), "10.5 vale para diâmetro nominal de 2,00 mm a 6,35 mm.");
    }

    /// <summary>Distâncias mínimas do parafuso auto-atarraxante (10.5.1): 3·d entre centros e 1,5·d do centro à borda.</summary>
    public static (double Spacing, double Edge) ScrewMinDistances(double diameter) => (3 * diameter, 1.5 * diameter);

    /// <summary>
    /// Cisalhamento por parafuso auto-atarraxante (10.5.2), γ = 2,00: menor entre o metal-base F_c,Rd (t_2/t_1 ≤ 1:
    /// 4,2·√(t_2³·d)·f_u2, 2,7·t_1·d·f_u1 e 2,7·t_2·d·f_u2; t_2/t_1 ≥ 2,5: os dois últimos; entre, interpolação linear),
    /// o rasgamento até a borda t·e·f_u (quando a borda está na direção da força) e o parafuso F_ss,Rk.
    /// </summary>
    /// <param name="diameter">d.</param>
    /// <param name="t1">t_1, em contato com a cabeça.</param>
    /// <param name="fu1">f_u1.</param>
    /// <param name="t2">t_2.</param>
    /// <param name="fu2">f_u2.</param>
    /// <param name="screwShear">F_ss,Rk do fabricante ou de ensaio.</param>
    /// <param name="edgeDistance">e, quando a borda está na direção da força.</param>
    /// <param name="edgeThickness">t do elemento com essa borda (padrão: t_1).</param>
    /// <param name="edgeFu">f_u desse elemento (padrão: f_u1).</param>
    /// <param name="force">F_v,Sd.</param>
    public static ConnectionResult ScrewShear(double diameter, double t1, double fu1, double t2, double fu2, double screwShear, double? edgeDistance = null, double? edgeThickness = null, double? edgeFu = null, double? force = null)
    {
        ScrewDiameter(diameter);
        Nbr8800.Positive(t1, fu1, t2, fu2, screwShear);
        const double g = 2.00;
        double bearing1 = 2.7 * t1 * diameter * fu1, bearing2 = 2.7 * t2 * diameter * fu2;
        var tilt = 4.2 * Math.Sqrt(t2 * t2 * t2 * diameter) * fu2;
        var thin = Math.Min(Math.Min(tilt, bearing1), bearing2);
        var thick = Math.Min(bearing1, bearing2);
        var ratio = t2 / t1;
        var fc = (ratio <= 1 ? thin : ratio >= 2.5 ? thick : thin + (thick - thin) * (ratio - 1) / 1.5) / g;
        if (edgeDistance is { } e)
            fc = Math.Min(fc, (edgeThickness ?? t1) * e * (edgeFu ?? fu1) / g);
        var fss = screwShear / g;
        var rd = Math.Min(fc, fss);
        return new ConnectionResult(rd, new CalcStep
        {
            Id = "nbr14762.ligacao.atarraxante.cisalhamento",
            Title = "Parafuso auto-atarraxante ao cisalhamento",
            Formula = "F_v,Rd = min(F_c,Rd; F_ss,Rk/γ), γ = 2,00",
            Symbols = new[] { S("t_2/t_1", ratio, "", "relação de espessuras"), S("F_c,Rd", fc, "kN", "metal-base (10.5.2.1)"), S("F_ss,Rd", fss, "kN", "parafuso (10.5.2.2)") },
            Value = rd,
            Unit = "kN",
            Norm = Nbr14762.Ref("10.5.2"),
            Verdict = force is { } f ? Nbr8800.Verdict(f, rd) : null,
            Comment = fc <= fss ? "Governa o metal-base." : "Governa o parafuso.",
        });
    }

    /// <summary>Diâmetro efetivo d_we para o rasgamento do metal-base (10.5.3.2, Figura 9).</summary>
    /// <param name="head">Tipo de cabeça.</param>
    /// <param name="headDiameter">d_h.</param>
    /// <param name="washerProjection">2·t_w da Figura 9 (casos a e c).</param>
    /// <param name="t1">t_1.</param>
    /// <param name="washerDiameter">d_w, limite superior (casos a e c).</param>
    public static double PullOverDiameter(ScrewHead head, double headDiameter, double washerProjection = 0, double t1 = 0, double? washerDiameter = null) => head switch
    {
        ScrewHead.WithoutWasher => Math.Min(headDiameter, 0.0127),
        ScrewHead.WithWasher => Math.Min(headDiameter + washerProjection + t1, washerDiameter ?? double.PositiveInfinity),
        _ => Math.Min(Math.Min(headDiameter + washerProjection + t1, washerDiameter ?? double.PositiveInfinity), 0.016),
    };

    /// <summary>
    /// Tração por parafuso auto-atarraxante (10.5.3), γ = 2,00: menor entre o arrancamento 0,85·t_c·d·f_u2, o rasgamento
    /// do metal-base 1,5·t_1·d_we·f_u1 e o parafuso F_ts,Rk. A cabeça (ou arruela) precisa ter pelo menos 8 mm.
    /// </summary>
    /// <param name="diameter">d.</param>
    /// <param name="penetration">t_c, penetração ou t_2, o menor.</param>
    /// <param name="fu2">f_u2.</param>
    /// <param name="t1">t_1.</param>
    /// <param name="fu1">f_u1.</param>
    /// <param name="pullOverDiameter">d_we (<see cref="PullOverDiameter"/>).</param>
    /// <param name="screwTension">F_ts,Rk.</param>
    /// <param name="headOrWasherDiameter">d_h ou d_w, para o mínimo de 8 mm.</param>
    /// <param name="force">F_t,Sd.</param>
    public static ConnectionResult ScrewTension(double diameter, double penetration, double fu2, double t1, double fu1, double pullOverDiameter, double screwTension, double headOrWasherDiameter, double? force = null)
    {
        ScrewDiameter(diameter);
        Nbr8800.Positive(penetration, fu2, t1, fu1, pullOverDiameter, screwTension, headOrWasherDiameter);
        if (headOrWasherDiameter < 0.008 - 1e-12)
            throw new ArgumentException("Na tração, a cabeça ou a arruela precisa ter pelo menos 8 mm (10.5).", nameof(headOrWasherDiameter));
        const double g = 2.00;
        var pullOut = 0.85 * penetration * diameter * fu2 / g;
        var pullOver = 1.5 * t1 * pullOverDiameter * fu1 / g;
        var screw = screwTension / g;
        var rd = Math.Min(Math.Min(pullOut, pullOver), screw);
        return new ConnectionResult(rd, new CalcStep
        {
            Id = "nbr14762.ligacao.atarraxante.tracao",
            Title = "Parafuso auto-atarraxante à tração",
            Formula = "F_t,Rd = min(0,85·t_c·d·f_u2; 1,5·t_1·d_we·f_u1; F_ts,Rk)/γ, γ = 2,00",
            Symbols = new[] { S("F_a,Rd", pullOut, "kN", "arrancamento (10.5.3.1)"), S("F_r,Rd", pullOver, "kN", "rasgamento do metal-base (10.5.3.2)"), S("F_ts,Rd", screw, "kN", "parafuso (10.5.3.3)") },
            Value = rd,
            Unit = "kN",
            Norm = Nbr14762.Ref("10.5.3"),
            Verdict = force is { } f ? Nbr8800.Verdict(f, rd) : null,
        });
    }

    /// <summary>
    /// Cisalhamento com rasgamento do metal-base combinados (10.5.4): F_v,Sd/F_c0,Rd + 0,71·F_t,Sd/F_r0,Rd ≤ 1,10, com
    /// F_c0,Rd = 2,7·t_1·d·f_u1/1,55 e F_r0,Rd = 1,5·t_1·d_w·f_u1/1,55 (d_w = d_h sem arruela). Vale dentro dos limites
    /// de 10.5.4-a a e; fora deles, a expressão é recusada.
    /// </summary>
    public static CalcStep ScrewInteraction(double shear, double tension, double diameter, double t1, double fu1, double t2, double washerDiameter)
    {
        Nbr8800.Positive(diameter, t1, fu1, t2, washerDiameter);
        var inRange = t1 >= 0.00072 - 1e-12 && t1 <= 0.00113 + 1e-12
            && (Math.Abs(diameter - 0.0055) < 1e-6 || Math.Abs(diameter - 0.0063) < 1e-6)
            && washerDiameter <= 0.019 + 1e-12 && fu1 <= 483e3 + 1e-6 && t2 / t1 >= 2.5;
        if (!inRange)
            throw new ArgumentException("Fora dos limites de 10.5.4 (t_1 de 0,72 a 1,13 mm, d de 5,5 ou 6,3 mm, d_w ≤ 19 mm, f_u1 ≤ 483 MPa, t_2/t_1 ≥ 2,5).");
        var fc0 = 2.7 * t1 * diameter * fu1 / 1.55;
        var fr0 = 1.5 * t1 * washerDiameter * fu1 / 1.55;
        var u = Math.Abs(shear) / fc0 + 0.71 * Math.Abs(tension) / fr0;
        return new CalcStep
        {
            Id = "nbr14762.ligacao.atarraxante.interacao",
            Title = "Cisalhamento e rasgamento do metal-base combinados",
            Formula = "F_v,Sd/F_c0,Rd + 0,71·F_t,Sd/F_r0,Rd ≤ 1,10",
            Symbols = new[] { S("F_c0,Rd", fc0, "kN", "2,7·t_1·d·f_u1/1,55"), S("F_r0,Rd", fr0, "kN", "1,5·t_1·d_w·f_u1/1,55") },
            Value = u,
            Norm = Nbr14762.Ref("10.5.4"),
            Verdict = new TrailVerdict(u <= 1.10, u / 1.10),
        };
    }
}
