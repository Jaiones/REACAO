using Reacao.Codes.Nbr;
using Reacao.Codes.Trail;
using Reacao.Connections.Model;
using Reacao.Core.Model;

namespace Reacao.Connections.Design;

/// <summary>
/// Recorte das mesas da viga secundária que, na alma da viga principal, bateria nas mesas dela (viga da mesma altura, ou de
/// topo no mesmo nível). Alturas medidas da face do perfil; comprimento da ponta da viga, a <see cref="ConnectionTemplates.Gap"/> da alma.
/// </summary>
public sealed record BeamNotch(double Top, double Bottom, double Length)
{
    /// <summary>Folga do recorte à mesa da principal, na altura e no comprimento (m).</summary>
    private const double Clearance = 0.010;

    /// <summary>O recorte que a viga apoiada precisa; nulo se as mesas dela passam entre as da principal, ou fora da alma de viga.</summary>
    public static BeamNotch? Of(StructuralModel model, SteelConnection c)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(c);
        if (c.Face != SupportFace.GirderWeb || model.Members.FirstOrDefault(m => m.Id == c.SupportedMember) is not { } beam
            || model.Members.FirstOrDefault(m => m.Id == c.SupportingMember) is not { } girder)
            return null;
        if ((WebShape.Of(beam), WebShape.Of(girder)) is not ({ Depth: var d, FlangeThickness: var tf } b, { } g))
            return null;
        // Nas costas do U principal não há mesa: a secundária encosta inteira.
        if (!g.Facing(model, c.Node, girder, beam).Open)
            return null;
        // Centro da secundária em relação ao da principal, pela disposição da seção de cada uma (topo no nível, por exemplo).
        var rise = Level(beam, c.Node) - Level(girder, c.Node);
        var clear = g.Depth / 2 - Math.Max(g.FlangeThickness, g.Lip);
        double Depth(double over) => over > 1e-6 ? Math.Max(over, Math.Max(tf, b.Lip)) + Clearance : 0;
        var overhang = (g.Flange - g.Web) / (g.Channel ? 1 : 2);
        // Viga inclinada: cada mesa anda na altura entre a alma e a ponta da mesa da principal, e o recorte mede na normal à viga.
        var slope = BeamSlope.Of(model, c);
        var (sin, cos) = Math.SinCos(slope?.Angle ?? 0);
        double Over(double side) => (d / 2 / cos + side * rise + Math.Max(0, side * sin / cos) * (overhang + g.Web / 2 + Clearance) - clear) * cos;
        var (top, bottom) = (Depth(Over(1)), Depth(Over(-1)));
        // Na viga esconsa o recorte mede ao longo dela; a parcela da quina da mesa já está no recuo da ponta (BeamSkew).
        var along = BeamSkew.Of(model, c) is { } skew ? Math.Cos(skew.Angle) : 1;
        return top + bottom > 0 ? new(top, bottom, ((overhang + Clearance - ConnectionTemplates.Gap) / along) / cos + d / 2 * Math.Abs(sin / cos)) : null;
    }

    /// <summary>Altura do centro da seção em relação ao nó, pela excentricidade e pela disposição da seção (m).</summary>
    internal static double Level(Member m, int node)
    {
        var atStart = m.Start.Id == node;
        var z = (atStart ? m.OffsetAtStart : m.OffsetAtEnd).Z;
        if (m.Placement is { IsNeutral: false } p && (p.Point == InsertionPoint.Centroid || m.Section.Bounds is not null))
        {
            var (start, end) = p.AxisOffsets(m, m.Section.Bounds);
            z += (atStart ? start : end).Z;
        }

        return z;
    }

    /// <summary>
    /// Verificações da ponta recortada (SCI P358, viga apoiada com recorte, Checks 4 a 6, com os coeficientes da NBR 8800): rasgamento da
    /// alma pela cortante, flexão com a cortante no fim do recorte e estabilidade da alma. O cisalhamento da alma entra na
    /// verificação da ligação, com a altura que sobra.
    /// </summary>
    /// <param name="bolts">Parafusos da alma da viga, com a <c>EndDistance</c> até a ponta dela e centrados na altura da viga.</param>
    /// <param name="gap">Da face do apoio à ponta da viga (m).</param>
    internal void Add(CalcStep root, double depth, double flange, double flangeThickness, double web, Codes.Nbr.SteelGrade steel, BoltGroup bolts, double shear, double gap, bool thin = false)
    {
        const string Prefix = "ligacao.recorte";
        static BookReference P358(string check) => new("sci-p358", check);
        var height = depth - Top - Bottom;
        // Do recorte mais perto ao primeiro parafuso: o bloco da alma sai pela borda livre.
        var edge = depth / 2 - Math.Max(Top, Bottom) - (bolts.Rows - 1) * bolts.Pitch / 2;
        var hole = Nbr8800Tension.HoleWidth(Nbr8800Connections.Hole(bolts.Diameter, HoleKind.Standard).Width);
        var along = edge + (bolts.Rows - 1) * bolts.Pitch;
        var tension = bolts.EndDistance + (bolts.Columns - 1) * bolts.Gauge - (bolts.Columns - 0.5) * hole;
        var (gross, net, pull) = (along * web, (along - (bolts.Rows - 0.5) * hole) * web, tension * web);
        var block = thin ? Nbr14762Connections.BlockShear(gross, net, pull, steel, shear).Trail
            : Nbr8800Connections.BlockShear(gross, net, pull, steel, uniformTension: bolts.Columns == 1, force: shear).Trail;
        root.Add(block.Titled("Viga recortada: colapso por rasgamento da alma"));
        root.Add(Parts.Geometry(Prefix, "borda", "Viga recortada: do parafuso à borda do recorte", "e ≥ e_mín (Tabela 16)", edge, Nbr8800Connections.MinEdgeDistance(bolts.Diameter), true, "6.3.11"));

        // Seção no fim do recorte: a alma, mais a mesa que sobra do outro lado.
        var af = Top > 0 && Bottom > 0 ? 0 : flange * flangeThickness;
        var stem = af > 0 ? height - flangeThickness : height;
        var aw = stem * web;
        var y = (af * flangeThickness / 2 + aw * (height - stem / 2)) / (af + aw);
        var inertia = flange * Math.Pow(af > 0 ? flangeThickness : 0, 3) / 12 + af * Math.Pow(y - flangeThickness / 2, 2) + web * Math.Pow(stem, 3) / 12 + aw * Math.Pow(height - stem / 2 - y, 2);
        var modulus = inertia / Math.Max(y, height - y);
        var vpl = 0.6 * steel.Fy * aw / Nbr8800.GammaA1;
        var reduce = shear <= 0.5 * vpl ? 1 : Math.Sqrt(Math.Max(0, 1 - Math.Pow(2 * shear / vpl - 1, 2)));
        var rd = modulus * steel.Fy / Nbr8800.GammaA1 * reduce;
        var arm = gap + Length;
        root.Add(new CalcStep
        {
            Id = Prefix + ".flexao",
            Title = "Viga recortada: flexão com a cortante no fim do recorte",
            Formula = "V·(g + ℓ_n) ≤ W_n·f_y/γ_a1, vezes √[1 − (2V/V_pl − 1)²] com V > 0,5·V_pl",
            Symbols =
            [
                new("V", shear, "kN", "cortante de cálculo"), new("g", gap, "m", "folga da ponta à alma da principal"), new("ℓ_n", Length, "m", "comprimento do recorte"),
                new("d_nt", Top, "m", "recorte de cima"), new("d_nb", Bottom, "m", "recorte de baixo"), new("h_n", height, "m", "altura que sobra"), new("W_n", modulus, "m³", "módulo elástico do que sobra"),
                new("V_pl", vpl, "kN", "0,6·f_y·A_w/γ_a1 da alma que sobra"),
            ],
            Value = rd,
            Unit = "kN·m",
            Norm = Nbr8800.Ref("5.4.2"),
            Books = [P358("chapa de cisalhamento, Check 5")],
            Verdict = new TrailVerdict(shear * arm <= rd, rd > 0 ? shear * arm / rd : double.PositiveInfinity),
        });

        // Limites do P358 escritos para f_y de 275 MPa (54,3 e 160 000) e 355 MPa (48,0 e 110 000): a razão dos dois segue √f_y e f_y^1,5.
        var root275 = Math.Sqrt(275e3 / steel.Fy);
        var slender = depth / web;
        var longest = slender <= 54.3 * root275 ? depth : 160000 * Math.Pow(root275, 3) * depth / Math.Pow(slender, 3);
        var deepest = Top > 0 && Bottom > 0 ? depth / 5 : depth / 2;
        var use = Math.Max(Length / longest, Math.Max(Top, Bottom) / deepest);
        root.Add(new CalcStep
        {
            Id = Prefix + ".estabilidade",
            Title = "Viga recortada: estabilidade da alma",
            Formula = Top > 0 && Bottom > 0 ? "ℓ_n ≤ ℓ_máx e d_n ≤ d/5" : "ℓ_n ≤ ℓ_máx e d_n ≤ d/2",
            Symbols = [new("ℓ_n", Length, "m", "comprimento do recorte"), new("ℓ_máx", longest, "m", "d, ou menos com a alma esbelta"), new("d_n", Math.Max(Top, Bottom), "m", "altura do recorte"), new("d/t_w", slender, "", "esbeltez da alma")],
            Value = use,
            Books = [P358("chapa de cisalhamento, Check 6")],
            Comment = "Além dos limites a alma recortada precisa de reforço, que o programa não dimensiona.",
            Verdict = new TrailVerdict(use <= 1 + 1e-9, use),
        });
    }
}
