using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Connections.Design;
using Reacao.Core.Model;

namespace Reacao.Connections.Model;

/// <summary>Diagonal lida de uma ligação genérica de contraventamento.</summary>
public sealed record BraceRead(Member Brace, BraceSection Section, BraceLayout Layout, BraceGeometry Geometry)
{
    /// <summary>Cantoneiras nas mesas da diagonal I emendada (<see cref="BracingTemplates.IAngleSplice"/>); nula sem elas.</summary>
    public FlangeAngleLayout? FlangeAngles { get; init; }
}

/// <summary>Emenda de tubo lida de uma ligação genérica.</summary>
public sealed record SpliceRead(Member Tube, BraceSection Section, TubeSpliceLayout Layout);

/// <summary>A emenda de tubo retangular lida da ligação genérica.</summary>
public sealed record BoxSpliceRead(Member Tube, BraceSection Section, BoxSpliceLayout Layout);

/// <summary>
/// Modelos prontos de contraventamento e de tubos (catálogo de ligações clássicas, itens 4 e 5; ADR 0165), montados como
/// <see cref="GenericConnection"/> sem formato novo:
/// <list type="bullet">
/// <item>diagonal em cantoneira, U ou barra chata sobreposta a uma cartela, parafusada (uma linha de parafusos) ou
/// soldada (dois cordões);</item>
/// <item>diagonal tubular (CHS ou RHS): soldada, com a cartela entrando no rasgo do tubo; parafusada, com uma chapa
/// soldada no rasgo e parafusada na cartela;</item>
/// <item>emenda de tubo circular com duas chapas de topo e parafusos em círculo (SCI P358 6.8).</item>
/// </list>
/// A cartela fica no plano que contém a diagonal e a barra de apoio, soldada nesta por um lado (filete duplo ao longo da
/// face), e cresce até depois da ligação da diagonal. Peças nos eixos locais da diagonal, com x a partir do nó. O rasgo
/// do tubo não é uma operação do formato: a vista o desenha a partir das chapas soldadas no tubo (ConnectionGeometry.Members).
/// </summary>
public static partial class BracingTemplates
{
    /// <summary>Folga entre a face do apoio e a ponta da peça ligada, e entre a cartela e a ponta do tubo (m).</summary>
    public const double Gap = 0.015;

    private static readonly double Tan30 = Math.Tan(Math.PI / 6);

    /// <summary>Plano da cartela nos eixos da diagonal: normal à barra de apoio no plano (n_u, n_v) e meia altura do apoio nessa direção.</summary>
    /// <remarks>
    /// Apoio que termina no nó (viga encostada no pilar, tesoura na cumeeira): a ligação vai para além da face da outra
    /// barra. <paramref name="Back"/> é a distância do nó, ao longo do apoio, onde a cartela começa a encostar nele (meia
    /// dimensão da outra barra mais a folga); (<paramref name="Su"/>, <paramref name="Sv"/>) é a direção do apoio no plano.
    /// Zero quando o apoio passa pelo nó.
    /// </remarks>
    internal sealed record GussetPlane(PartPlane Kind, double Nu, double Nv, double Face, double Back = 0, double Su = 0, double Sv = 0)
    {
        /// <summary>Cartela encaixada entre as abas do U de apoio, perpendicular a ele (<see cref="IntoChannel"/>).</summary>
        public bool IntoChannel { get; init; }

        /// <summary>
        /// Cartela embaixo da alma do U de apoio, no plano perpendicular a ele, com a diagonal chegando pelo lado das abas e
        /// passando ao lado do U (<see cref="UnderWeb"/>): a normal (n_u, n_v) aponta para a alma, <see cref="Face"/> é a
        /// face de fora dela, <see cref="Tip"/> a altura da ponta das abas para o outro lado e <see cref="Slot"/> a meia
        /// largura do U.
        /// </summary>
        public bool Under { get; init; }

        /// <summary>Altura da ponta das abas do U, na mesma medida de <see cref="Face"/>.</summary>
        public double Tip { get; init; }

        /// <summary>Meia largura livre entre as abas, já com a folga de montagem.</summary>
        public double Slot { get; init; }

        /// <summary>
        /// Semiplano a·u + b·v ≥ c (bissetriz com a diagonal vizinha do mesmo plano que tem cartela própria, paralela a esta):
        /// a ponta da diagonal fica do seu lado, e a cartela é aparada nele.
        /// </summary>
        public (double A, double B, double C)? Split { get; init; }
    }

    /// <summary>Normal ao plano da cartela entre a diagonal e o apoio (o mesmo critério de <see cref="PlaneOf"/>).</summary>
    internal static Vector3 GussetNormal(StructuralModel model, int node, Member brace, Member support)
    {
        var f = ConnectionGeometry.Frame(model, node, new PartPlacement(brace.Id, 0, 0, 0, PartPlane.XY));
        var d = Direction(support, node);
        return Math.Abs(Vector3.Dot(d, f.V)) >= Math.Abs(Vector3.Dot(d, f.N)) ? f.N : f.V;
    }

    /// <summary>O plano da cartela entre a diagonal e o apoio; nulo se o apoio for quase paralelo à diagonal (menos de 10°).</summary>
    internal static GussetPlane? PlaneOf(StructuralModel model, int node, Member brace, Member support)
    {
        if (PlaneCore(model, node, brace, support) is not { } p)
        {
            return null;
        }

        // Cartela embaixo do U: perto do nó ela fica só sob a alma, longe das cantoneiras da outra mão-francesa.
        if (p.Under)
        {
            return p;
        }

        // Duas mãos-francesas no mesmo nó do banzo, uma para cada lado, cada uma com a sua cartela, paralelas e uma de cada
        // lado das cantoneiras: a aba de fora de uma atravessa a cartela da outra (achado da frente Revit no galpão, 27/12).
        // A bissetriz entre as duas separa as peças: cada ponta recua para o seu lado e cada cartela é aparada nela.
        var f = ConnectionGeometry.Frame(model, node, new PartPlacement(brace.Id, 0, 0, 0, PartPlane.XY));
        var (n, v) = Axes(f, p.Kind);
        var d = Direction(brace, node);
        var near = model.Members
            .Where(m => m != brace && m != support && (m.Start.Id == node || m.End.Id == node) && BracingDesign.Section(m) is { Shape: not BraceShape.RoundBar })
            .Select(m => (Member: m, Dir: Direction(m, node)))
            .Where(x => Math.Abs(Vector3.Dot(x.Dir, n)) < 0.05 && Vector3.Dot(x.Dir, d) > -0.99
                && PlaneCore(model, node, x.Member, support) is { } q
                && Math.Abs(Vector3.Dot(n, Axes(ConnectionGeometry.Frame(model, node, new PartPlacement(x.Member.Id, 0, 0, 0, PartPlane.XY)), q.Kind).N)) > 0.99
                && Vector3.Dot(Normal(brace, support, node), Normal(x.Member, support, node)) <= 0.99)
            .OrderByDescending(x => Vector3.Dot(x.Dir, d)).Select(x => x.Dir).ToList();
        // Barras redondas dos dois X da cobertura na cumeeira, cada uma na cartela da sua água: com menos de 40° entre elas (módulo
        // longo), as duas cartelas se cruzavam sobre a cumeeira. A mesma bissetriz as separa; mais abertas, elas não se tocam.
        if (near.Count == 0 && BracingDesign.Section(brace) is { Shape: BraceShape.RoundBar })
        {
            bool Ridge(Member m) => m != support && m.Section.Name == support.Section.Name && (m.Start.Id == node || m.End.Id == node)
                && Vector3.Dot(Direction(m, node), Direction(support, node)) is < -0.9 and > -0.9999;
            if (model.Members.FirstOrDefault(Ridge) is { } slope)
            {
                near = [.. model.Members.Where(m => m != brace && (m.Start.Id == node || m.End.Id == node) && BracingDesign.Section(m) is { Shape: BraceShape.RoundBar })
                    .Select(m => Direction(m, node))
                    .Where(x => Vector3.Dot(x, d) > Math.Cos(40 * Math.PI / 180) && Vector3.Dot(x, Direction(slope, node)) > Vector3.Dot(x, Direction(support, node)))];
            }
        }

        if (near.Count == 0)
        {
            return p;
        }

        var m0 = d - near[0];
        var (a, b) = (Vector3.Dot(m0, f.U), Vector3.Dot(m0, v));
        var size = Math.Sqrt(a * a + b * b);
        return p with { Split = (a / size, b / size, 0) };
    }

    /// <summary>Normal da cartela e eixo v dela no sistema da diagonal (ver <see cref="Place"/>).</summary>
    private static (Vector3 N, Vector3 V) Axes((Vector3 Origin, Vector3 U, Vector3 V, Vector3 N) f, PartPlane kind) =>
        kind == PartPlane.XY ? (f.N, f.V) : (f.V, f.N);

    private static GussetPlane? PlaneCore(StructuralModel model, int node, Member brace, Member support)
    {
        var f = ConnectionGeometry.Frame(model, node, new PartPlacement(brace.Id, 0, 0, 0, PartPlane.XY));
        var d = Direction(support, node);
        var (sx, sy, sz) = (Vector3.Dot(d, f.U), Vector3.Dot(d, f.V), Vector3.Dot(d, f.N));
        var xy = Math.Abs(sy) >= Math.Abs(sz);
        var axis = xy ? f.V : f.N;
        var sv = xy ? sy : sz;
        var length = Math.Sqrt(sx * sx + sv * sv);
        if (length < 1e-9)
        {
            return null;
        }

        var (nu, nv) = (-sv / length, sx / length);
        if (nu < 0)
        {
            (nu, nv) = (-nu, -nv);
        }

        if (nu < Math.Sin(10 * Math.PI / 180))
        {
            return null;
        }

        // Meia altura do apoio na direção da normal: retângulo envolvente da seção, ou o perfil I de catálogo.
        var n3 = f.U * nu + axis * nv;
        var r = support.LocalAxes();
        var (ys, zs) = (new Vector3(r[1, 0], r[1, 1], r[1, 2]), new Vector3(r[2, 0], r[2, 1], r[2, 2]));
        var (hy, hz) = support.Section.Bounds is { } b
            ? (Math.Max(Math.Abs(b.YMin), Math.Abs(b.YMax)), Math.Max(Math.Abs(b.ZMin), Math.Abs(b.ZMax)))
            : (ConnectionChecks.Dimension(support, "bf") ?? 0, ConnectionChecks.Dimension(support, "d") ?? 0) is var (bf, h)
                ? support.Section.AxisOnLocalY == SectionAxis.Y ? (h / 2, bf / 2) : (bf / 2, h / 2)
                : (0, 0);
        var face = Math.Abs(Vector3.Dot(n3, ys)) * hy + Math.Abs(Vector3.Dot(n3, zs)) * hz;
        // Perfil I com a cartela fora do plano da alma (contravento de cobertura na viga, de parede no pilar): a chapa
        // passa entre as mesas e é soldada na face da alma; o retângulo envolvente a deixaria solta na ponta das mesas.
        if (ConnectionChecks.Dimension(support, "tw") is { } tw && ConnectionChecks.Dimension(support, "tf") is not null)
        {
            var across = Math.Abs(Vector3.Dot(n3, support.Section.AxisOnLocalY == SectionAxis.Y ? zs : ys));
            if (across > Math.Sin(15 * Math.PI / 180))
            {
                // Chapa a mais de 30° do esquadro com a alma: filete fora de 60° a 120° (NBR 8800, 6.2.6.1); não cabe cartela.
                if (across < Math.Cos(30 * Math.PI / 180))
                {
                    return null;
                }

                face = tw / 2 / across;
            }
        }

        // Diagonal como referência (cruzamento): a faixa que ela ocupa na chapa, do eixo à ponta mais longe da aba.
        if (face == 0 && BracingDesign.Section(support) is { } other)
        {
            face = other.Shape == BraceShape.Angle ? Math.Max(other.Eccentricity, other.Width - other.Eccentricity) : other.Width / 2;
        }

        // Banzo em 2L com a cartela no plano das abas verticais (plano da treliça): ela entra entre as duas cantoneiras e
        // vai até o eixo dele. Fora desse plano (contravento da cobertura), fica na face, como em qualquer barra.
        // shortcut: a cartela para no eixo do banzo, sem olhar para que lado a aba vertical aponta; ler o giro quando o desenho pedir.
        var stem = support.Section.AxisOnLocalY == SectionAxis.Y ? ys : zs;
        if (BracingDesign.Section(support) is { Shape: BraceShape.DoubleAngle } && Math.Abs(Vector3.Dot(n3, stem)) > Math.Cos(25 * Math.PI / 180))
        {
            face = 0;
        }

        // Chapa que sai pelo lado aberto do U (só a ponta das abas para soldar): vai no plano perpendicular ao U, encaixada
        // entre as abas e soldada na alma. Chapa que encontra a face do apoio de viés (o retângulo envolvente encosta só na
        // quina): o filete fica fora de 60° a 120° (NBR 8800, 6.2.6.1) e não cabe cartela.
        if (face > 0 && support.Section.Bounds is { } sb && BracingDesign.Section(support) is not { Shape: BraceShape.CircularTube }
            && ConnectionChecks.Dimension(support, "tw") is null)
        {
            var oblique = Math.Max(Math.Abs(Vector3.Dot(n3, ys)), Math.Abs(Vector3.Dot(n3, zs))) < Math.Cos(30 * Math.PI / 180);
            if (ChannelOpening(sb, ys, zs) is { } open && (Vector3.Dot(n3, open) > 0.5 || (oblique && Vector3.Dot(n3, open) < -0.5)))
            {
                // Do lado da alma, a mesma chapa perpendicular ao U fica soldada no dorso dela.
                // Vão do U ocupado no nó pelas barras da treliça encaixadas ali: a cartela vai embaixo da alma, como no
                // detalhe típico 2 do projeto IBLab (escolha do João, 27/12), e não atravessa as pontas delas.
                return Vector3.Dot(n3, open) > 0 && SlotTaken(model, node, brace, support, open, d)
                    ? UnderWeb(f, d, support, sb, ys, zs, open)
                    : IntoChannel(f, d, support, sb, ys, zs, Vector3.Dot(n3, open) < 0);
            }

            if (oblique)
            {
                return null;
            }

            // Chapa até 30° fora do esquadro: a borda encosta na face plana do lado para onde ela vai (e não na quina do
            // retângulo envolvente, que a deixava 2 a 6 mm afastada da mesa da terça girada; achado da Testes, 26/12).
            var (cy, cz) = (Vector3.Dot(n3, ys), Vector3.Dot(n3, zs));
            face = Math.Abs(cy) >= Math.Abs(cz)
                ? (cy > 0 ? sb.YMax : -sb.YMin) / Math.Abs(cy)
                : (cz > 0 ? sb.ZMax : -sb.ZMin) / Math.Abs(cz);
        }

        var back = Setback(model, node, brace, support, d);
        if (back > 0 && sx <= 0.2)
        {
            // Diagonal quase perpendicular a um apoio que termina na face de outra barra: a cartela cairia dentro dela.
            return null;
        }

        return back > 0
            ? new GussetPlane(xy ? PartPlane.XY : PartPlane.XZ, nu, nv, face, back + EndPlateAllowance + Gap, sx, sv)
            : new GussetPlane(xy ? PartPlane.XY : PartPlane.XZ, nu, nv, face);
    }

    /// <summary>
    /// Cartela no plano da diagonal perpendicular ao U de apoio, encaixada entre as abas e soldada na face de dentro da alma
    /// (mão-francesa no banzo de baixo da tesoura de U). Nulo se o apoio não for U, se a diagonal não sair perpendicular a ele
    /// (até 20°) ou se não sair para o lado das abas (ao menos 30° da alma).
    /// </summary>
    private static GussetPlane? IntoChannel((Vector3 Origin, Vector3 U, Vector3 V, Vector3 N) f, Vector3 d, Member support, SectionBounds b, Vector3 ys, Vector3 zs, bool back = false)
    {
        var t = PurlinDesign.Section(support)?.Thickness ?? (BracingDesign.Section(support) is { Shape: BraceShape.Channel } c ? c.Thickness : 0);
        if (t <= 0 || Math.Abs(Vector3.Dot(d, f.U)) > Math.Sin(20 * Math.PI / 180))
        {
            return null;
        }

        // Lado das abas: o eixo da seção com envolvente assimétrica, para o lado maior. Alma na outra ponta. O Z (simétrico
        // pelo centro) fica de fora.
        var (onY, sum) = Math.Abs(b.YMax + b.YMin) >= Math.Abs(b.ZMax + b.ZMin) ? (true, b.YMax + b.YMin) : (false, b.ZMax + b.ZMin);
        if (Math.Abs(sum) < 1e-4 || Math.Abs(onY ? b.ZMax + b.ZMin : b.YMax + b.YMin) > 1e-6)
        {
            return null;
        }

        var w = (onY ? ys : zs) * Math.Sign(sum) * (back ? -1 : 1);
        var web = (sum > 0 ? (onY ? b.YMin : b.ZMin) : -(onY ? b.YMax : b.ZMax)) + t;
        // Plano da cartela: o da diagonal que não contém o apoio (o apoio fica na normal dele).
        var xy = Math.Abs(Vector3.Dot(d, f.N)) >= Math.Abs(Vector3.Dot(d, f.V));
        var axis = xy ? f.V : f.N;
        var (nu, nv) = (Vector3.Dot(w, f.U), Vector3.Dot(w, axis));
        var length = Math.Sqrt(nu * nu + nv * nv);
        var tip = sum > 0 ? (onY ? b.YMax : b.ZMax) : -(onY ? b.YMin : b.ZMin);
        var half = (onY ? Math.Max(Math.Abs(b.ZMin), Math.Abs(b.ZMax)) : Math.Max(Math.Abs(b.YMin), Math.Abs(b.YMax))) - t - SlotGap;
        if (back)
        {
            // Dorso da alma: a face fica do outro lado da espessura, e a solda vai até as quinas da alma (sem abas em volta).
            (web, tip, half) = (-(web - t), -(web - t) + 1e-6, half + t + SlotGap);
        }

        return nu / Math.Max(length, 1e-12) < 0.5 || half <= 0
            ? null
            : new GussetPlane(xy ? PartPlane.XY : PartPlane.XZ, nu / length, nv / length, web / length) { IntoChannel = true, Tip = tip / length, Slot = half };
    }

    /// <summary>
    /// Alguma barra (fora a diagonal e o apoio) chega ao nó pelo lado das abas do U, no plano do eixo dele com a abertura
    /// (barra da treliça encaixada entre as abas): o vão do U no nó está ocupado.
    /// </summary>
    private static bool SlotTaken(StructuralModel model, int node, Member brace, Member support, Vector3 open, Vector3 along)
    {
        var side = Vector3.Cross(along, open);
        side = side * (1 / side.Length);
        return model.Members.Any(m => m != brace && m != support && (m.Start.Id == node || m.End.Id == node)
            && Direction(m, node) is var e && Vector3.Dot(e, open) > 0.3 && Math.Abs(Vector3.Dot(e, side)) < Math.Sin(10 * Math.PI / 180));
    }

    /// <summary>
    /// Cartela no plano da diagonal perpendicular ao U de apoio, embaixo da alma (do lado de fora dela), soldada ao longo
    /// da largura do U; a diagonal chega pelo lado das abas e passa ao lado do U (<see cref="GussetPlane.Under"/>). Nulo
    /// se a diagonal não sair perpendicular ao U (até 20°).
    /// </summary>
    private static GussetPlane? UnderWeb((Vector3 Origin, Vector3 U, Vector3 V, Vector3 N) f, Vector3 d, Member support, SectionBounds b, Vector3 ys, Vector3 zs, Vector3 open)
    {
        if (Math.Abs(Vector3.Dot(d, f.U)) > Math.Sin(20 * Math.PI / 180))
        {
            return null;
        }

        var onY = Math.Abs(Vector3.Dot(open, ys)) > 0.5;
        var sum = onY ? b.YMax + b.YMin : b.ZMax + b.ZMin;
        var (tip, web) = sum > 0 ? (onY ? b.YMax : b.ZMax, -(onY ? b.YMin : b.ZMin)) : (-(onY ? b.YMin : b.ZMin), onY ? b.YMax : b.ZMax);
        var half = onY ? Math.Max(Math.Abs(b.ZMin), Math.Abs(b.ZMax)) : Math.Max(Math.Abs(b.YMin), Math.Abs(b.YMax));
        var xy = Math.Abs(Vector3.Dot(d, f.N)) >= Math.Abs(Vector3.Dot(d, f.V));
        var axis = xy ? f.V : f.N;
        var (ou, ov) = (Vector3.Dot(open, f.U), Vector3.Dot(open, axis));
        var length = Math.Sqrt(ou * ou + ov * ov);
        return length < 0.9 ? null
            : new GussetPlane(xy ? PartPlane.XY : PartPlane.XZ, -ou / length, -ov / length, web) { Under = true, Tip = tip, Slot = half };
    }

    /// <summary>Profundidade da cartela embaixo da alma do U (<see cref="GussetPlane.Under"/>), além da face dela.</summary>
    public const double UnderDepth = 0.08;

    /// <summary>
    /// Para que lado apontam as abas de uma seção de U (envolvente assimétrica num eixo e simétrica no outro); nulo fora do
    /// U (o Z é simétrico pelo centro; a cantoneira, assimétrica nos dois).
    /// </summary>
    private static Vector3? ChannelOpening(SectionBounds b, Vector3 ys, Vector3 zs)
    {
        var (sy, sz) = (b.YMax + b.YMin, b.ZMax + b.ZMin);
        return Math.Abs(sy) >= 1e-4 && Math.Abs(sz) < 1e-6 ? ys * Math.Sign(sy) : Math.Abs(sz) >= 1e-4 && Math.Abs(sy) < 1e-6 ? zs * Math.Sign(sz) : null;
    }

    /// <summary>Folga de cada lado entre a cartela encaixada no U e a face de dentro da aba.</summary>
    public const double SlotGap = 0.002;

    /// <summary>
    /// Chapa de topo ou de extremidade que pode haver entre o apoio e a outra barra (a mais grossa da escada de
    /// <see cref="Design.ConnectionSizing"/>): a cartela começa depois dela, sem depender da ligação já existir.
    /// </summary>
    public const double EndPlateAllowance = 0.0315;

    /// <summary>
    /// Meia dimensão, na direção <paramref name="d"/> do apoio, da maior outra barra I de pórtico no nó (o pilar onde a
    /// viga encosta, a outra tesoura na cumeeira); zero se o apoio não é perfil I, passa pelo nó (barra alinhada do
    /// outro lado) ou não há outra barra I.
    /// </summary>
    private static double Setback(StructuralModel model, int node, Member brace, Member support, Vector3 d)
    {
        bool Framing(Member m) => m.Behavior == MemberBehavior.Frame && m.Design?.Role is not (MemberRole.Brace or MemberRole.Tie or MemberRole.Purlin)
            && ConnectionChecks.Dimension(m, "d") is not null;
        if (!Framing(support) || (support.Start.Id != node && support.End.Id != node))
        {
            return 0;
        }

        // O pilar é quem fica no nó: a viga encosta na face dele e não ocupa a cartela que vai no pilar.
        static bool Upright(Member m, int node) => Math.Abs(Direction(m, node).Z) >= Math.Cos(25 * Math.PI / 180);
        var others = model.Members.Where(m => m != brace && m != support && (m.Start.Id == node || m.End.Id == node) && Framing(m)
            && !(Upright(support, node) && !Upright(m, node))).ToList();
        // Pilar que segue pelo nó (acima e abaixo): as vigas dos dois lados terminam na face dele, mesmo alinhadas; a cartela
        // na viga recua da face do pilar e da chapa de extremidade da viga.
        var column = others.Where(m => Upright(m, node)).ToList();
        if (!Upright(support, node) && column.Any(a => column.Any(b => Vector3.Dot(Direction(a, node), Direction(b, node)) < -0.99)))
        {
            others = column;
        }
        else if (others.Count == 0 || others.Any(m => Vector3.Dot(Direction(m, node), d) < -0.99))
        {
            return 0;
        }

        return others.Max(m =>
        {
            var r = m.LocalAxes();
            var (ys, zs) = (new Vector3(r[1, 0], r[1, 1], r[1, 2]), new Vector3(r[2, 0], r[2, 1], r[2, 2]));
            var (bf, h) = (ConnectionChecks.Dimension(m, "bf") ?? 0, ConnectionChecks.Dimension(m, "d")!.Value);
            var (hy, hz) = m.Section.AxisOnLocalY == SectionAxis.Y ? (h / 2, bf / 2) : (bf / 2, h / 2);
            return Math.Abs(Vector3.Dot(d, ys)) * hy + Math.Abs(Vector3.Dot(d, zs)) * hz;
        });
    }

    /// <summary>As medidas da ligação no plano da cartela (ver <see cref="BraceGeometry"/>).</summary>
    internal static BraceGeometry Geometry(GussetPlane p, BraceSection s, BraceLayout l, bool legLine = true)
    {
        double At(double v) => (p.Face - v * p.Nv) / p.Nu;
        // Cantoneira: a aba fica de um lado do eixo (furos no meio dela); a faixa cobre os dois lados.
        var half = s.Width / 2 + (legLine ? s.LegOffset : 0);
        var start = p.Under ? 0 : Math.Max(At(-half), At(half)) + Gap;
        if (p.Under)
        {
            // A ponta da diagonal começa depois de passar a lateral do U (com folga), que ela atravessaria a caminho do nó, e
            // com ela a faixa da cartela em volta (a largura de Whitmore não depende de onde a ponta começa): o entalhe do U não
            // corta a chapa junto dos parafusos.
            var lap = Math.Ceiling(Math.Max(s.Width + 0.04, l.Welded ? s.Width + 2 * l.WeldLength * Tan30 : 2 * (l.Bolts - 1) * l.Pitch * Tan30) / 0.01 - 1e-9) * 0.01 / 2;
            var band = Math.Max(half, lap);
            var strip = new[] { (-1.0, -band), (1.0, -band), (1.0, band), (-1.0, band) };
            // Toda a faixa ao lado do U (e não por cima das abas): o entalhe da chapa é só a lateral do U.
            var side = -p.Nv >= 0 ? 1 : -1;
            var inside = HalfPlane(strip, side * p.Nv, -side * p.Nu, -p.Slot - Gap);
            start = inside.Count > 0 ? Math.Max(start, inside.Max(c => c.Item1) + Gap) : start;
        }

        if (p.Back > 0)
        {
            // A ponta da diagonal passa da face da outra barra do nó.
            start = Math.Max(start, Math.Max((p.Back - s.Width / 2 * p.Sv) / p.Su, (p.Back + s.Width / 2 * p.Sv) / p.Su));
        }

        if (p.IntoChannel)
        {
            // Cartela encaixada no U: a ponta da diagonal começa depois de sair do vão entre as abas (sem entrar nelas).
            var strip = new[] { (-1.0, -s.Width / 2), (1.0, -s.Width / 2), (1.0, s.Width / 2), (-1.0, s.Width / 2) };
            foreach (var side in new[] { 1, -1 })
            {
                var inFlange = HalfPlane(HalfPlane(strip, -p.Nu, -p.Nv, -p.Tip), -side * p.Nv, side * p.Nu, p.Slot);
                start = inFlange.Count > 0 ? Math.Max(start, inFlange.Max(c => c.Item1) + Gap) : start;
            }
        }

        if (p.Split is { } sp)
        {
            // Os dois cantos da faixa da diagonal (a aba de fora inclusive) a 5 mm da bissetriz, do lado dela.
            start = Math.Max(start, Math.Max((sp.C + 0.005 + sp.B * half) / sp.A, (sp.C + 0.005 - sp.B * half) / sp.A));
        }

        double first = 0, end, tube = start, whitmore;
        if (l.Welded)
        {
            end = start + l.WeldLength;
            whitmore = s.Width + 2 * l.WeldLength * Tan30;
        }
        else
        {
            first = start + l.EndDistance;
            end = first + (l.Bolts - 1) * l.Pitch + l.EndDistance;
            whitmore = 2 * (l.Bolts - 1) * l.Pitch * Tan30;
            if (s.Tube || s.Shape == BraceShape.ISection)
            {
                tube = end + Gap;
            }
        }

        var width = Math.Ceiling(Math.Max(s.Width + 0.04, whitmore) / 0.01 - 1e-9) * 0.01;
        end = p.Under ? end : Math.Max(end, Math.Max(At(-width / 2), At(width / 2)) + 0.02);
        var weld = Math.Sqrt(Math.Pow(At(-width / 2) - At(width / 2), 2) + width * width);
        weld = p.Under ? 2 * p.Slot : p.IntoChannel ? Math.Min(weld, 2 * p.Slot) : weld;
        return new BraceGeometry(start, first, end, tube, width, Math.Min(whitmore, width), weld, start - At(0));
    }

    /// <summary>
    /// v da linha de furos da cantoneira (meio da aba ligada) a partir do eixo: pela envolvente da seção (dorso do lado mais
    /// perto do centroide), ou <see cref="BraceSection.LegOffset"/> sem ela. Zero nas outras formas.
    /// </summary>
    private static double LegLine(Member brace, PartPlane kind, BraceSection s)
    {
        if (s.LegOffset == 0 || brace.Section.Bounds is not { } b)
        {
            return s.LegOffset;
        }

        var (lo, hi) = kind == PartPlane.XZ ? (b.ZMin, b.ZMax) : (b.YMin, b.YMax);
        return Math.Abs(hi) >= Math.Abs(lo) ? lo + s.Width / 2 : hi - s.Width / 2;
    }

    /// <summary>Posição no plano da cartela: u ao longo da diagonal, v no plano e <paramref name="o"/> ao longo da normal.</summary>
    private static PartPlacement Place(GussetPlane p, int brace, double u, double v, double o) =>
        p.Kind == PartPlane.XY ? new PartPlacement(brace, u, v, o, PartPlane.XY) : new PartPlacement(brace, u, -o, v, PartPlane.XZ);

    /// <summary>
    /// Ligação da diagonal <paramref name="brace"/> na cartela soldada na barra <paramref name="support"/>, no nó.
    /// Operações: corte da diagonal, cartela, solda da cartela no apoio, (chapa no rasgo do tubo e sua solda), parafusos
    /// ou solda da diagonal. A diagonal leva só força normal no cálculo.
    /// </summary>
    public static GenericConnection Brace(StructuralModel model, int id, int node, int brace, int support, BraceLayout l)
    {
        ArgumentNullException.ThrowIfNull(l);
        return Build(model, id, node, support, new[] { (brace, l) }, nameof(Brace));
    }

    /// <summary>
    /// Uma cartela soldada em <paramref name="support"/> para várias diagonais no mesmo plano (a primeira é a barra apoiada;
    /// as outras vão em <see cref="GenericConnection.OtherMembers"/>). A cartela é o contorno convexo das cartelas de cada
    /// diagonal, com a maior espessura; a solda no apoio cobre toda a borda. Cada diagonal tem seu corte, chapas e parafusos
    /// ou solda, como em <see cref="Brace"/>.
    /// </summary>
    /// <param name="legBolts">
    /// Apoio de cantoneira simples (perna de torre): a chapa é aparafusada na aba da perna que está no plano dela, com
    /// esta linha de parafusos ao longo da perna, em vez de soldada (<see cref="LegLap"/>).
    /// </param>
    /// <param name="minFace">
    /// Comprimento mínimo da cartela ao longo da face do apoio (m): a borda soldada cresce para os dois lados, centrada no
    /// trecho de agora. Serve para espalhar a força na parede de um tubo (<see cref="BracingDesign.ChordWall"/>).
    /// </param>
    /// <param name="through">
    /// Cartela passante: atravessa o tubo circular de apoio por dois rasgos e é soldada também na face de trás
    /// (<see cref="Through"/>). Só no tubo que continua no nó, com a cartela no plano do eixo dele; senão, sai a cartela comum.
    /// </param>
    public static GenericConnection Gusset(StructuralModel model, int id, int node, int support, IReadOnlyList<(int Brace, BraceLayout Layout)> braces,
        BoltGroup? legBolts = null, double minFace = 0, bool through = false) =>
        Build(model, id, node, support, braces, nameof(Gusset), legBolts, minFace, through: through);

    /// <summary>A cartela <paramref name="c"/> atravessa o tubo <paramref name="support"/>: a mesma chapa tem duas soldas nele, uma em cada face.</summary>
    internal static bool Through(GenericConnection c, int support) =>
        c.Operations.OfType<WeldOperation>().Where(w => w.Enabled && w.TargetIsMember && w.Target == support).GroupBy(w => w.Part).Any(g => g.Count() == 2);

    /// <summary>
    /// Cruzamento em X: as diagonais que chegam ao nó (todas contraventamento) parafusadas ou soldadas numa chapa central,
    /// sem barra de apoio. Serve também de chapa de nó no canto da treliça de cantoneiras (duas ou mais barras, nenhuma
    /// passando). Cada diagonal para antes da faixa da diagonal mais perpendicular a ela. A primeira fica como
    /// barra de apoio da ligação, a segunda como apoiada e as outras nas barras adicionais.
    /// </summary>
    public static GenericConnection Crossing(StructuralModel model, int id, int node, IReadOnlyList<(int Brace, BraceLayout Layout)> braces)
    {
        ArgumentNullException.ThrowIfNull(braces);
        if (braces.Count < 2)
        {
            throw new ArgumentException("A chapa de nó precisa de ao menos duas barras.");
        }

        return Build(model, id, node, null, braces, nameof(Crossing));
    }

    /// <summary>Nomes dos parafusos das cantoneiras das mesas da diagonal I (<see cref="IAngleSplice"/>).</summary>
    public const string FlangeAngleGussetBolts = "Parafusos da cantoneira na cartela", FlangeAngleFlangeBolts = "Parafusos da cantoneira na mesa";

    /// <summary>
    /// Diagonal I com a alma emendada na cartela (como <see cref="Brace"/>) e, em cada mesa, uma cantoneira com uma aba
    /// parafusada na face de fora da mesa e a outra na cartela ("Bracing I splice angle single" do Revit). A cartela fica mais
    /// larga para receber as abas.
    /// </summary>
    public static GenericConnection IAngleSplice(StructuralModel model, int id, int node, int brace, int support, BraceLayout l, FlangeAngleLayout angles)
    {
        ArgumentNullException.ThrowIfNull(l);
        ArgumentNullException.ThrowIfNull(angles);
        if (model.Members.FirstOrDefault(m => m.Id == brace) is not { } b || BracingDesign.Section(b) is not { Shape: BraceShape.ISection } s || l.Welded)
        {
            throw new ArgumentException("As cantoneiras das mesas são só para diagonal I parafusada.");
        }

        if (angles.Bolts < 1 || !(angles.Gauge > angles.Thickness + l.Diameter / 2) || !(angles.Leg > angles.Gauge) || !(angles.Leg + l.Gusset / 2 <= s.Depth / 2 + 1e-9))
        {
            throw new ArgumentException("Cantoneira da mesa com gabarito além da espessura, aba além do gabarito e que caiba na meia mesa.");
        }

        return Build(model, id, node, support, new[] { (brace, l) }, nameof(Brace), angles: angles);
    }

    /// <summary>Nome dos parafusos da cantoneira de apoio na face do apoio (<see cref="AngleCleat"/>).</summary>
    public const string CleatBoltsName = "Parafusos da cantoneira no apoio";

    /// <summary>
    /// Diagonal de tubo com a chapa no rasgo parafusada na aba de uma cantoneira ("Tube angle bracing" do Revit): a aba no plano
    /// da diagonal faz o papel da cartela, com a espessura dela, e a outra aba, de largura <see cref="CleatLayout.Leg"/>, é
    /// aparafusada na face do apoio por uma linha de parafusos ao longo da face, a <see cref="CleatLayout.Gauge"/> do dorso.
    /// </summary>
    public static GenericConnection AngleCleat(StructuralModel model, int id, int node, int brace, int support, BraceLayout l, CleatLayout cleat)
    {
        ArgumentNullException.ThrowIfNull(l);
        ArgumentNullException.ThrowIfNull(cleat);
        if (l.Welded || l.Sandwich || model.Members.FirstOrDefault(m => m.Id == brace) is not { } b || BracingDesign.Section(b) is not { Tube: true })
        {
            throw new ArgumentException("A cantoneira de apoio recebe só tubo com uma chapa parafusada no rasgo.");
        }

        if (cleat.Bolts < 2 || !(cleat.Gauge > l.Gusset + cleat.Diameter / 2) || !(cleat.Leg > cleat.Gauge))
        {
            throw new ArgumentException("A cantoneira de apoio precisa de ao menos dois parafusos, gabarito além da aba e aba além do gabarito.");
        }

        return Build(model, id, node, support, new[] { (brace, l with { SupportWeldLeg = 0 }) }, nameof(AngleCleat), cleat: cleat);
    }

    private static GenericConnection Build(StructuralModel model, int id, int node, int? support, IReadOnlyList<(int Brace, BraceLayout Layout)> braces, string template,
        BoltGroup? legBolts = null, double minFace = 0, CleatLayout? cleat = null, FlangeAngleLayout? angles = null, bool through = false)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(braces);
        if (braces.Count == 0 || braces.Select(b => b.Brace).Distinct().Count() != braces.Count)
        {
            throw new ArgumentException("A cartela precisa de ao menos uma diagonal, sem repetir.");
        }

        var all = braces.Select(b => b.Brace).ToList();
        var (t, leg) = (braces.Max(b => b.Layout.Gusset), support is null || legBolts is not null || cleat is not null ? 0 : braces.Max(b => b.Layout.SupportWeldLeg));
        var items = braces.Select(b =>
        {
            var l = b.Layout with { Gusset = t, SupportWeldLeg = leg };
            var (_, s, p) = Resolve(model, node, b.Brace, support ?? Reference(model, node, b.Brace, all));
            // Cantoneira de apoio: a aba no plano da diagonal começa na face de fora da outra aba.
            p = cleat is null ? p : p with { Face = p.Face + t };
            return (Id: b.Brace, Layout: l, Section: s, Plane: p, Geometry: Geometry(p, angles is null ? s : s with { Width = s.Width + 2 * angles.Leg }, l), Frame: ConnectionGeometry.Frame(model, node, Place(p, b.Brace, 0, 0, 0)));
        }).ToList();

        // Cartela no plano da primeira diagonal: cantos de cada cartela levados a esse plano.
        var first = items[0];
        // Perna de cantoneira: a chapa encosta na face interna da aba que está no plano dela, e não no dorso da diagonal.
        var legLap = legBolts is not null && support is { } lapOn
            ? LegLap(model, node, model.Members.First(m => m.Id == first.Id), model.Members.First(m => m.Id == lapOn), t)
            : null;
        var o0 = legLap?.Offset ?? GussetOffset(model, node, first.Section, first.Layout, model.Members.First(m => m.Id == first.Id), first.Plane.Kind);
        (double U, double V) InFirst(Vector3 point) => (Vector3.Dot(point - first.Frame.Origin, first.Frame.U), Vector3.Dot(point - first.Frame.Origin, first.Frame.V));
        var corners = new List<(double U, double V)>();
        foreach (var x in items)
        {
            double At(double v) => (x.Plane.Face - v * x.Plane.Nv) / x.Plane.Nu;
            var w = x.Geometry.GussetWidth / 2;
            Vector3 World(double u, double v) => x.Frame.Origin + x.Frame.U * u + x.Frame.V * v;
            if (x.Plane.Back > 0)
            {
                // Apoio que termina no nó: a cartela encosta nele só depois da face da outra barra, de Back até além da
                // projeção da diagonal (pelo menos 100 mm de solda).
                var p = x.Plane;
                // Canto da faixa que cairia antes de Back (a chapa é mais larga que a diagonal) desliza ao longo dela até Back.
                (double, double) Past((double U, double V) z) => (Math.Max(z.U, (p.Back - z.V * p.Sv) / p.Su), z.V);
                var zone = new[] { (x.Geometry.Start, -w), (x.Geometry.Start, w), (x.Geometry.GussetEnd, -w), (x.Geometry.GussetEnd, w) }.Select(Past).ToArray();
                var far = Math.Max(p.Back + 0.10, zone.Max(z => z.Item1 * p.Su + z.Item2 * p.Sv));
                var det = p.Nu * p.Sv - p.Nv * p.Su;
                (double, double) OnFace(double t) => ((p.Face * p.Sv - p.Nv * t) / det, (p.Nu * t - p.Su * p.Face) / det);
                corners.AddRange(zone.Append(OnFace(p.Back)).Append(OnFace(far)).Select(z => InFirst(World(z.Item1, z.Item2))));
                continue;
            }

            if (x.Plane.Under)
            {
                // Faixa da diagonal e a borda embaixo da alma, na largura do U, com a profundidade da chapa abaixo dela.
                var q = x.Plane;
                (double, double) Ha(double h, double a) => (-h * q.Nu - a * q.Nv, -h * q.Nv + a * q.Nu);
                corners.AddRange(new[] { (x.Geometry.Start, -w), (x.Geometry.Start, w), (x.Geometry.GussetEnd, -w), (x.Geometry.GussetEnd, w),
                    Ha(-q.Face, -q.Slot), Ha(-q.Face, q.Slot), Ha(-q.Face - UnderDepth, -q.Slot), Ha(-q.Face - UnderDepth, q.Slot) }
                    .Select(z => InFirst(World(z.Item1, z.Item2))));
                continue;
            }

            corners.AddRange(new[] { World(At(-w), -w), World(x.Geometry.GussetEnd, -w), World(x.Geometry.GussetEnd, w), World(At(w), w) }.Select(InFirst));
        }

        // Perna de cantoneira: a chapa cobre a parte livre da aba no plano dela, com a linha de parafusos no meio, ao longo da
        // perna; na ponta da perna (topo ou pé), a linha entra na perna.
        (double U, double V, double Rotation)? lap = null;
        if (legBolts is not null && support is { } legId && legLap is { } ll)
        {
            var p0 = first.Plane;
            var (au, av) = (-p0.Nv, p0.Nu);
            var length = (legBolts.Columns - 1) * legBolts.Gauge + 2 * legBolts.EndDistance;
            var legMember = model.Members.First(m => m.Id == legId);
            var axis = Direction(legMember, node);
            var sense = Vector3.Dot(axis, first.Frame.U * au + first.Frame.V * av) >= 0 ? 1 : -1;
            var center = Continues(legMember, node, model) ? 0 : sense * length / 2;
            var mid = (ll.From + ll.To) / 2;
            (double, double) At2(double across, double run) => (across * p0.Nu + run * au, across * p0.Nv + run * av);
            foreach (var (across, run) in new[] { (ll.From, center - length / 2), (ll.From, center + length / 2), (ll.To, center - length / 2), (ll.To, center + length / 2) })
            {
                corners.Add(At2(across, run));
            }

            var (cu, cv) = At2(mid, center);
            lap = (cu, cv, Math.Atan2(av, au));
        }

        var outline = items.Count == 1 && items[0].Plane.Back == 0 && !items[0].Plane.Under && lap is null ? corners : Hull(corners);
        if (first.Plane.Under)
        {
            outline = AroundChannel(outline, first.Plane);
        }
        else if (support is not null && legBolts is null && cleat is null)
        {
            // Nada da cartela além da face do apoio: o contorno convexo levava um canto da faixa da diagonal para dentro da
            // viga, e a borda soldada deixava de correr junto da mesa (a solda contada não existia).
            var (nu0, nv0, f0) = (first.Plane.Nu, first.Plane.Nv, first.Plane.Face);
            outline = Clip(outline.Select(c => (c.U - f0 * nu0, c.V - f0 * nv0)).ToList(), nu0, nv0)
                .Select(c => (c.U + f0 * nu0, c.V + f0 * nv0)).ToList();
        }

        if (legLap is { } cut)
        {
            // Nada da chapa antes do início da faixa livre da aba: a chapa da outra face da perna fica ali.
            var (nu, nv) = (first.Plane.Nu, first.Plane.Nv);
            outline = Clip(outline.Select(c => (c.U - cut.From * nu, c.V - cut.From * nv)).ToList(), nu, nv)
                .Select(c => (c.U + cut.From * nu, c.V + cut.From * nv)).ToList();
        }

        // Cartela alongada na face do apoio: dois cantos na face, centrados no trecho soldado de agora.
        bool OnSupport((double U, double V) c) => Math.Abs(c.U * first.Plane.Nu + c.V * first.Plane.Nv - first.Plane.Face) < 0.002;
        var (gu, gv) = (-first.Plane.Nv, first.Plane.Nu);
        if (minFace > 0 && support is not null && legBolts is null && outline.Where(OnSupport).Select(c => c.U * gu + c.V * gv).ToList() is { Count: > 1 } edge
            && edge.Max() - edge.Min() < minFace)
        {
            // Apoio que termina no nó: só cresce para o lado da barra; que continua: para os dois lados.
            var on = model.Members.First(m => m.Id == support);
            var way = Direction(on, node) is var d && !Continues(on, node, model) ? Math.Sign(Vector3.Dot(d, first.Frame.U) * gu + Vector3.Dot(d, first.Frame.V) * gv) : 0;
            var from = way > 0 ? edge.Min() : way < 0 ? edge.Max() - minFace : (edge.Max() + edge.Min() - minFace) / 2;
            (double, double) At(double t) => (first.Plane.Face * first.Plane.Nu + t * gu, first.Plane.Face * first.Plane.Nv + t * gv);
            outline = Hull(outline.Append(At(from)).Append(At(from + minFace)));
        }

        // Pé de pilar no apoio: a cartela e as chapas das diagonais param no nível do nó, apoiadas na placa de base (a placa é de outra ligação).
        Vector3? baseUp = support is { } col && ConnectionGenerator.Bearing(model).Contains(node) && model.Members.First(m => m.Id == col) is var column
            && Direction(column, node) is var up && up.Z >= Math.Cos(25 * Math.PI / 180) ? up : null;
        if (baseUp is { } up0)
        {
            outline = Clip(outline, Vector3.Dot(up0, first.Frame.U), Vector3.Dot(up0, first.Frame.V));
        }

        if (items.Count == 1 && first.Plane.Split is { } split && !first.Plane.Under)
        {
            // shortcut: a solda no apoio encurta aqui e a escada de tamanhos (Geometry) ainda a conta inteira; a verificação lê
            // a da operação. Contar o trecho aparado em Geometry se alguma solda passar a reprovar por isso.
            outline = HalfPlane(outline, split.A, split.B, split.C + 0.001).Select(c => (U: c.Item1, V: c.Item2)).ToList();
        }

        if (first.Plane.IntoChannel)
        {
            outline = IntoSlot(outline, first.Plane);
        }

        // Comprimento da solda no apoio: extensão, ao longo da face, dos cantos da cartela que estão nela. Os cantos de outra
        // diagonal chegam projetados no plano da primeira e podem passar a face por pouco (plano da cobertura levemente
        // diferente); 2 mm de tolerância.
        var (fu, fv) = (-first.Plane.Nv, first.Plane.Nu);
        var along = outline.Where(c => Math.Abs(c.U * first.Plane.Nu + c.V * first.Plane.Nv - first.Plane.Face) < 0.002).Select(c => c.U * fu + c.V * fv).ToList();
        var weld = along.Count > 1 ? along.Max() - along.Min() : 0;
        weld = first.Plane.Under ? Math.Min(weld, 2 * first.Plane.Slot) : weld;

        // Cartela passante: a borda da face desce, na mesma largura, até passar da face de trás pelo cordão mais 10 mm.
        through = through && weld > 0 && baseUp is null && legBolts is null && cleat is null && Math.Abs(o0 + t / 2) < 0.001
            && model.Members.First(m => m.Id == support) is var pierced && BracingDesign.Section(pierced) is { Shape: BraceShape.CircularTube } && Continues(pierced, node, model);
        if (through)
        {
            var far = -first.Plane.Face - leg - 0.010;
            (double U, double V) Behind(double at) => (far * first.Plane.Nu + at * fu, far * first.Plane.Nv + at * fv);
            // Os dois cantos de trás entram entre os dois da face, na ordem em que o contorno percorre a borda.
            var ring = outline.ToList();
            bool OnFace((double U, double V) c) => Math.Abs(c.U * first.Plane.Nu + c.V * first.Plane.Nv - first.Plane.Face) < 0.002;
            var start = Enumerable.Range(0, ring.Count).First(i => OnFace(ring[i]) && !OnFace(ring[(i + ring.Count - 1) % ring.Count]));
            var ascending = ring[start].U * fu + ring[start].V * fv < along.Average();
            ring.InsertRange(start + 1, ascending ? [Behind(along.Min()), Behind(along.Max())] : [Behind(along.Max()), Behind(along.Min())]);
            outline = ring;
        }

        var ops = new List<ConnectionOperation>();
        int Next() => ops.Count + 1;
        foreach (var x in items)
        {
            var (s, l, g, p, brace) = (x.Section, x.Layout, x.Geometry, x.Plane, x.Id);
            IReadOnlyList<(double U, double V)> AboveBase(IReadOnlyList<(double U, double V)> r) =>
                baseUp is { } b ? Clip(r, Vector3.Dot(b, x.Frame.U), Vector3.Dot(b, x.Frame.V)) : r;
            // Leva o empilhamento próprio da diagonal (cartela em GussetOffset) para a cartela comum; espelha se a normal vira.
            var flip = Vector3.Dot(x.Frame.N, first.Frame.N) < 0;
            var shift = o0 - GussetOffset(model, node, s, l, model.Members.First(m => m.Id == brace), p.Kind);
            double Off(double o, double thickness) => flip ? -o - thickness - shift : o + shift;
            var spliced = s.Shape == BraceShape.ISection;
            var tabbed = (s.Tube || spliced) && !l.Welded;
            var sandwich = tabbed && l.Sandwich;
            ops.Add(new CutOperation(Next(), brace, tabbed ? g.TubeEnd : g.Start) { Name = items.Count == 1 ? "Corte da diagonal" : $"Corte da diagonal {brace}" });
            if (ops.Count == 1)
            {
                ops.Add(new PlateOperation(2, outline, t, BracingDesign.Steel, Place(p, brace, 0, 0, o0)) { Name = support is null ? "Chapa central" : through ? "Cartela passante" : cleat is null ? "Cartela" : "Aba da cantoneira na diagonal" });
                if (support is { } on && lap is { } at)
                {
                    ops.Add(new BoltOperation(3, legBolts!, Place(p, brace, at.U, at.V, o0) with { Rotation = at.Rotation }, new[] { 2, -on }) { Name = "Parafusos da chapa na perna" });
                }
                else if (support is { } on3 && cleat is { } k)
                {
                    // Aba no apoio: no plano da face (u ao longo da face, v ao longo da normal da cartela), do dorso (o0) a o0 + aba.
                    var fp = first.Plane;
                    var mid = along.Count > 1 ? (along.Max() + along.Min()) / 2 : 0;
                    var length = Math.Max(weld, (k.Bolts - 1) * k.Pitch + 2 * k.EndDistance);
                    var face0 = fp.Face - t;
                    PartPlacement OnFace(double o) => Place(fp, brace, face0 * fp.Nu - mid * fp.Nv, face0 * fp.Nv + mid * fp.Nu, o) with
                        { Rotation = Math.Atan2(fp.Nu, -fp.Nv), Tilt = Math.PI / 2 };
                    var h = length / 2;
                    ops.Add(new PlateOperation(3, new[] { (-h, o0), (h, o0), (h, o0 + k.Leg), (-h, o0 + k.Leg) }, t, BracingDesign.Steel, OnFace(0)) { Name = "Aba da cantoneira no apoio" });
                    ops.Add(new ContactOperation(4, 2, 3, ContactKind.Welded) { Name = "Canto da cantoneira" });
                    ops.Add(new BoltOperation(5, new BoltGroup(k.Diameter, BracingDesign.Grade, 1, k.Bolts, 0, k.Pitch, k.EndDistance, k.EndDistance),
                        OnFace(o0 + k.Gauge), new[] { 3, -on3 }) { Name = CleatBoltsName });
                }
                else if (support is { } on2)
                {
                    ops.Add(new WeldOperation(3, 2, on2, true, new FilletWeld(leg, weld, BracingDesign.Fw)) { Name = "Solda da cartela no apoio" });
                }
            }

            var parts = new List<int>();
            if (spliced)
            {
                // Chapas de emenda dos dois lados da cartela e da alma; parafusos na cartela e na alma.
                // shortcut: sem chapa de enchimento quando a alma é mais fina que a cartela; desenhar o enchimento se pedirem.
                var (end, h) = (g.TubeEnd + 2 * l.EndDistance + (l.Bolts - 1) * l.Pitch, BracingDesign.ISplicePlateHeight(s) / 2);
                var rect = AboveBase(new[] { (g.Start, -h), (end, -h), (end, h), (g.Start, h) });
                foreach (var (o, name) in new[] { (l.Gusset / 2, "Chapa de emenda (1)"), (-l.Gusset / 2 - l.Tab, "Chapa de emenda (2)") })
                {
                    parts.Add(Next());
                    ops.Add(new PlateOperation(parts[^1], rect, l.Tab, BracingDesign.Steel, Place(p, brace, 0, 0, Off(o, l.Tab))) { Name = name });
                }

                var group = new BoltGroup(l.Diameter, BracingDesign.Grade, 1, l.Bolts, 0, l.Pitch, l.EndDistance, l.EndDistance);
                ops.Add(new BoltOperation(Next(), group, Place(p, brace, g.FirstBolt + (l.Bolts - 1) * l.Pitch / 2, 0, Off(0, 0)), new[] { parts[0], 2, parts[1] })
                    { Name = "Parafusos na cartela" });
                ops.Add(new BoltOperation(Next(), group, Place(p, brace, g.TubeEnd + l.EndDistance + (l.Bolts - 1) * l.Pitch / 2, 0, Off(0, 0)), new[] { parts[0], -brace, parts[1] })
                    { Name = "Parafusos na alma" });
                if (angles is { } fa)
                {
                    // Cantoneira em cada mesa: aba na face +o da cartela, de d/2 para fora, e aba na face de fora da mesa, de
                    // o = t/2 + t_a a t/2 + aba (o canto fica na aba da cartela). Parafusos na cartela antes da ponta dela e na mesa
                    // depois da ponta do I.
                    var (d2, face, ta) = (s.Width / 2, l.Gusset / 2, fa.Thickness);
                    var run = 2 * fa.EndDistance + (fa.Bolts - 1) * fa.Pitch;
                    var (u0, u1) = (g.GussetEnd - run, g.TubeEnd + run);
                    var angleBolts = new BoltGroup(l.Diameter, BracingDesign.Grade, 1, fa.Bolts, 0, fa.Pitch, fa.EndDistance, fa.EndDistance);
                    var xy = p.Kind == PartPlane.XY;
                    foreach (var side in new[] { 1, -1 })
                    {
                        var (v0, v1) = side > 0 ? (d2, d2 + fa.Leg) : (-d2 - fa.Leg, -d2);
                        var onGusset = Next();
                        ops.Add(new PlateOperation(onGusset, new[] { (u0, v0), (u1, v0), (u1, v1), (u0, v1) }, ta, BracingDesign.Steel, Place(p, brace, 0, 0, Off(face, ta)))
                            { Name = $"Cantoneira da mesa ({(side > 0 ? 1 : 2)}), aba na cartela" });
                        // Aba na mesa: plano com u e a normal da cartela, por fora da mesa (v de d/2 a d/2 + t_a do lado +).
                        var (oa, ob1) = (face + ta, face + fa.Leg);
                        var onFlange = Next();
                        ops.Add(new PlateOperation(onFlange, xy ? new[] { (u0, oa), (u1, oa), (u1, ob1), (u0, ob1) } : new[] { (u0, -ob1), (u1, -ob1), (u1, -oa), (u0, -oa) }, ta, BracingDesign.Steel,
                            xy ? new PartPlacement(brace, 0, side > 0 ? d2 + ta : -d2, 0, PartPlane.XZ) : new PartPlacement(brace, 0, 0, side > 0 ? d2 : -d2 - ta, PartPlane.XY))
                            { Name = $"Cantoneira da mesa ({(side > 0 ? 1 : 2)}), aba na mesa" });
                        ops.Add(new ContactOperation(Next(), onGusset, onFlange, ContactKind.Welded) { Name = "Canto da cantoneira" });
                        ops.Add(new BoltOperation(Next(), angleBolts, Place(p, brace, g.GussetEnd - run / 2, side * (d2 + fa.Gauge), Off(face, 0)), new[] { onGusset, 2 })
                            { Name = FlangeAngleGussetBolts });
                        var (ub, ob) = (g.TubeEnd + run / 2, face + fa.Gauge);
                        ops.Add(new BoltOperation(Next(), angleBolts,
                            xy ? new PartPlacement(brace, ub, side * d2, ob, PartPlane.XZ) : new PartPlacement(brace, ub, -ob, side * d2, PartPlane.XY), new[] { onFlange, -brace })
                            { Name = FlangeAngleFlangeBolts });
                    }
                }

                continue;
            }

            if (tabbed)
            {
                var (end, h) = (g.TubeEnd + l.WeldLength, s.Width / 2);
                var rect = AboveBase(new[] { (g.Start, -h), (end, -h), (end, h), (g.Start, h) });
                foreach (var (o, name) in sandwich
                    ? new[] { (l.Gusset / 2, "Chapa no rasgo do tubo (1)"), (-l.Gusset / 2 - l.Tab, "Chapa no rasgo do tubo (2)") }
                    : new[] { (-l.Tab / 2, "Chapa no rasgo do tubo") })
                {
                    var plate = Next();
                    parts.Add(plate);
                    ops.Add(new PlateOperation(plate, rect, l.Tab, BracingDesign.Steel, Place(p, brace, 0, 0, Off(o, l.Tab))) { Name = name });
                    ops.Add(new WeldOperation(Next(), plate, brace, true, new FilletWeld(l.WeldLeg, l.WeldLength, BracingDesign.Fw))
                        { Name = sandwich && parts.Count == 2 ? "Solda da chapa (2) no tubo" : "Solda da chapa no tubo" });
                }
            }

            if (l.Welded)
            {
                ops.Add(new WeldOperation(Next(), 2, brace, true, new FilletWeld(l.WeldLeg, l.WeldLength, BracingDesign.Fw)) { Name = "Solda da diagonal na cartela" });
            }
            else
            {
                var center = g.FirstBolt + (l.Bolts - 1) * l.Pitch / 2;
                ops.Add(new BoltOperation(Next(), new BoltGroup(l.Diameter, BracingDesign.Grade, 1, l.Bolts, 0, l.Pitch, l.EndDistance, l.EndDistance),
                    Place(p, brace, center, tabbed ? 0 : LegLine(model.Members.First(m => m.Id == brace), p.Kind, s), Off(0, 0)),
                    sandwich ? new[] { parts[0], 2, parts[1] } : new[] { 2, tabbed ? parts[0] : -brace }) { Name = "Parafusos" });
            }
        }

        if (through)
        {
            // Por último: a primeira solda no apoio continua a ser a da face da diagonal, que a leitura usa.
            ops.Add(new WeldOperation(Next(), 2, support!.Value, true, new FilletWeld(leg, weld, BracingDesign.Fw)) { Name = "Solda da cartela na face de trás" });
        }

        var (supporting, rest) = support is { } a ? (a, items) : (items[0].Id, items.Skip(1).ToList());
        return new GenericConnection(id, node, supporting, rest[0].Id, SupportFace.ColumnFlange, ops, otherMembers: rest.Skip(1).Select(x => x.Id).ToList())
        {
            MemberModels = items.Select(x => new ConnectionMemberModel(x.Id, ForceComponents.N)).ToList(),
            Template = template,
        };
    }

    /// <summary>A diagonal de <paramref name="among"/> mais perpendicular a <paramref name="brace"/> (fora as colineares): a faixa que ela não pode invadir.</summary>
    private static int Reference(StructuralModel model, int node, int brace, IEnumerable<int> among)
    {
        var d = Direction(model.Members.First(m => m.Id == brace), node);
        return among.Where(x => x != brace).Select(x => (Id: x, Cos: Math.Abs(Vector3.Dot(d, Direction(model.Members.First(m => m.Id == x), node)))))
            .Where(x => x.Cos < 0.99).OrderBy(x => x.Cos).Select(x => x.Id).DefaultIfEmpty(0).First() is var r and > 0
            ? r : throw new ArgumentException($"Nenhuma diagonal cruza a barra {brace} no nó {node}.");
    }

    /// <summary>Onde a cartela fica ao longo da normal, no empilhamento próprio de cada tipo de diagonal.</summary>
    // shortcut: a cartela fica do lado −normal do elemento ligado, sem olhar para que lado o catálogo vira a aba de fora; ler o giro da seção quando o desenho pedir.
    private static double GussetOffset(StructuralModel model, int node, BraceSection s, BraceLayout l, Member brace, PartPlane kind)
    {
        var tabbed = (s.Tube || s.Shape == BraceShape.ISection) && !l.Welded;
        if (tabbed || s.Tube || s.Shape == BraceShape.DoubleAngle)
        {
            return tabbed && l.Sandwich ? -l.Gusset / 2 : tabbed ? l.Tab / 2 : -l.Gusset / 2;
        }

        // Barra redonda do X da cobertura: a chapa vai por cima dela, longe da cartela da diagonal vertical entre tesouras, que desce do mesmo nó.
        if (s.Shape == BraceShape.RoundBar && Axes(ConnectionGeometry.Frame(model, node, new PartPlacement(brace.Id, 0, 0, 0, PartPlane.XY)), kind).N.Z is var up && Math.Abs(up) > 0.5)
        {
            return up > 0 ? s.Width / 2 : -s.Width / 2 - l.Gusset;
        }

        // Cantoneira ou U: a chapa encosta no dorso da aba (ou da alma) no plano dela, do lado oposto à outra aba. O dorso é o
        // lado da envolvente mais perto do centro, ao longo da normal da cartela (z local no plano XY, −y no XZ). Achado da
        // Testes, 26/12: no XZ a chapa saía do lado da outra aba, 24 mm afastada dos parafusos.
        if (brace.Section.Bounds is { } b)
        {
            var (lo, hi) = kind == PartPlane.XZ ? (-b.YMax, -b.YMin) : (b.ZMin, b.ZMax);
            return Math.Abs(lo) <= Math.Abs(hi) ? lo - l.Gusset : hi;
        }

        return -s.Eccentricity - l.Gusset;
    }

    /// <summary>Corta o polígono no semiplano u·a + v·b ≥ 0 (Sutherland–Hodgman com uma aresta).</summary>
    private static List<(double U, double V)> Clip(IReadOnlyList<(double U, double V)> polygon, double a, double b)
    {
        var result = new List<(double U, double V)>();
        for (var i = 0; i < polygon.Count; i++)
        {
            var (p, q) = (polygon[i], polygon[(i + 1) % polygon.Count]);
            var (hp, hq) = (p.U * a + p.V * b, q.U * a + q.V * b);
            if (hp >= 0)
            {
                result.Add(p);
            }

            if ((hp < 0) != (hq < 0))
            {
                var t = hp / (hp - hq);
                result.Add((p.U + t * (q.U - p.U), p.V + t * (q.V - p.V)));
            }
        }

        return result;
    }

    /// <summary>
    /// Cartela encaixada no U (<see cref="GussetPlane.IntoChannel"/>): abaixo da ponta das abas, a chapa fica entre elas, com
    /// folga; acima, segue o contorno. O resultado é a união das duas partes, que têm em comum o trecho na altura da ponta.
    /// </summary>
    private static List<(double U, double V)> IntoSlot(IReadOnlyList<(double U, double V)> outline, GussetPlane p)
    {
        // (h, a): altura a partir do eixo do apoio, para o lado das abas, e posição entre as abas.
        var (nu, nv) = (p.Nu, p.Nv);
        var ha = outline.Select(c => (c.U * nu + c.V * nv, -c.U * nv + c.V * nu)).ToList();
        var above = HalfPlane(ha, 1, 0, p.Tip);
        var below = HalfPlane(HalfPlane(HalfPlane(ha, -1, 0, -p.Tip), 0, -1, -p.Slot), 0, 1, -p.Slot);
        var union = Stitch(above, below, p.Tip);
        // Cantos repetidos (a parte de baixo já cabia entre as abas na altura da ponta) saem.
        var back = union.Select(c => (U: c.Item1 * nu - c.Item2 * nv, V: c.Item1 * nv + c.Item2 * nu)).ToList();
        return back.Where((c, i) => Math.Abs(c.U - back[(i + 1) % back.Count].U) + Math.Abs(c.V - back[(i + 1) % back.Count].V) > 1e-9).ToList();
    }

    /// <summary>
    /// Cartela embaixo do U (<see cref="GussetPlane.Under"/>): do lado da diagonal, além da lateral do U (com folga), segue o
    /// contorno; no resto, fica abaixo da face de fora da alma. O U fica num entalhe da chapa.
    /// </summary>
    private static List<(double U, double V)> AroundChannel(IReadOnlyList<(double U, double V)> outline, GussetPlane p)
    {
        // (x, y): x lateral, positivo para o lado da faixa da diagonal; y para o lado das abas.
        var (nu, nv) = (p.Nu, p.Nv);
        var raw = outline.Select(c => (X: -c.U * nv + c.V * nu, Y: -(c.U * nu + c.V * nv))).ToList();
        var side = raw.MaxBy(c => Math.Abs(c.X)).X >= 0 ? 1.0 : -1.0;
        var xy = raw.Select(c => (c.X * side, c.Y)).ToList();
        var edge = p.Slot + Gap;
        var beside = HalfPlane(xy, 1, 0, edge);
        var under = HalfPlane(HalfPlane(xy, -1, 0, -edge), 0, -1, p.Face);
        var union = Stitch(beside, under, edge);
        var back = union.Select(c => (U: -c.Item1 * side * nv - c.Item2 * nu, V: c.Item1 * side * nu - c.Item2 * nv)).ToList();
        return back.Where((c, i) => Math.Abs(c.U - back[(i + 1) % back.Count].U) + Math.Abs(c.V - back[(i + 1) % back.Count].V) > 1e-9).ToList();
    }

    /// <summary>
    /// União de dois polígonos convexos dos dois lados da reta x = <paramref name="line"/> (o de baixo com a borda nela contida
    /// na borda do de cima), emendada nessa borda.
    /// </summary>
    private static List<(double, double)> Stitch(List<(double, double)> above, List<(double, double)> below, double line)
    {
        bool OnTip((double H, double A) c) => Math.Abs(c.H - line) < 1e-9;
        List<(double, double)> union;
        var i0 = Enumerable.Range(0, above.Count).FirstOrDefault(i => OnTip(above[i]) && OnTip(above[(i + 1) % above.Count]), -1);
        var k0 = Enumerable.Range(0, below.Count).FirstOrDefault(k => OnTip(below[k]) && OnTip(below[(k + 1) % below.Count]), -1);
        if (above.Count < 3 || i0 < 0)
        {
            union = below;
        }
        else if (below.Count < 3 || k0 < 0)
        {
            union = above;
        }
        else
        {
            // Borda de cima da parte de baixo corre ao contrário da borda de baixo da parte de cima: emenda nela.
            union = [.. above.Take(i0 + 1), .. Enumerable.Range(1, below.Count).Select(j => below[(k0 + j) % below.Count]), .. above.Skip(i0 + 1)];
        }

        return union;
    }

    /// <summary>Parte do polígono com a·x + b·y ≥ c (Sutherland–Hodgman com um lado).</summary>
    private static List<(double, double)> HalfPlane(IReadOnlyList<(double X, double Y)> poly, double a, double b, double c)
    {
        var r = new List<(double, double)>();
        for (var i = 0; i < poly.Count; i++)
        {
            var (x, y) = (poly[i], poly[(i + 1) % poly.Count]);
            var (fx, fy) = (x.X * a + x.Y * b - c, y.X * a + y.Y * b - c);
            if (fx >= 0)
            {
                r.Add(x);
            }

            if ((fx < 0) != (fy < 0))
            {
                var t = fx / (fx - fy);
                r.Add((x.X + t * (y.X - x.X), x.Y + t * (y.Y - x.Y)));
            }
        }

        return r;
    }

    /// <summary>Contorno convexo (cadeia monótona), no sentido anti-horário.</summary>
    private static List<(double U, double V)> Hull(IEnumerable<(double U, double V)> points)
    {
        // Arredondado a 1 nm: cantos na mesma face vindos de diagonais diferentes diferem no último dígito, e a cadeia
        // monótona trocava a ordem deles e perdia o canto de baixo (solda da cartela de 4 mm no pilar).
        var p = points.Select(x => (U: Math.Round(x.U, 9), V: Math.Round(x.V, 9))).Distinct().OrderBy(x => x.U).ThenBy(x => x.V).ToList();
        if (p.Count < 3)
        {
            return p;
        }

        static double Cross((double U, double V) o, (double U, double V) a, (double U, double V) b) => (a.U - o.U) * (b.V - o.V) - (a.V - o.V) * (b.U - o.U);
        var h = new List<(double U, double V)>();
        foreach (var pass in new[] { p, Enumerable.Reverse(p).ToList() })
        {
            var start = h.Count;
            foreach (var x in pass)
            {
                while (h.Count >= start + 2 && Cross(h[^2], h[^1], x) <= 1e-12)
                {
                    h.RemoveAt(h.Count - 1);
                }

                h.Add(x);
            }

            h.RemoveAt(h.Count - 1);
        }

        return h;
    }

    /// <summary>
    /// A face da mesa do apoio no plano da diagonal (o plano da diagonal paralelo à mesa), para parafusar direto: a
    /// distância do eixo à face ao longo da normal (com sinal: mesa de cima quando dá), a largura da mesa, a espessura e
    /// o seno do ângulo entre as barras. Nulo se a mesa não estiver no plano ou o apoio não for I de catálogo.
    /// </summary>
    // Aba da diagonal deitada na mesa ou na alma: até 1° fora do plano (a 8°, a mão-francesa vertical não encostava na alma
    // da terça inclinada da cobertura; achado da frente Revit no galpão IBLab, 26/12).
    private const double FlatContact = 0.99985;

    internal static (GussetPlane Plane, double Offset, double Width, double Thickness, double Sin)? FlangeOf(StructuralModel model, int node, Member brace, Member support)
    {
        if (PlaneOf(model, node, brace, support) is not { } p)
        {
            return null;
        }

        // U ou Z formado a frio (terça, banzo de treliça leve): a cantoneira encosta no dorso da alma.
        if (ConnectionChecks.Dimension(support, "tf") is null && PurlinDesign.Section(support) is { } ps)
        {
            var w = ConnectionGeometry.Frame(model, node, Place(p, brace.Id, 0, 0, 0));
            if (Math.Abs(Vector3.Dot(w.N, WebNormal(support))) < FlatContact)
            {
                return null;
            }

            // shortcut: lado da alma pelo mesmo critério da mesa (normal para cima ou +); ler o lado do dorso pelos eixos do perfil quando o desenho pedir.
            var s = Math.Abs(w.N.Z) > 0.5 ? Math.Sign(w.N.Z) : 1;
            var a = Vector3.Dot(Direction(brace, node), Direction(support, node));
            return (p, s * ps.Eccentricity, ps.Depth - 2 * ps.Thickness, ps.Thickness, Math.Sqrt(Math.Max(0, 1 - a * a)));
        }

        if ((ConnectionChecks.Dimension(support, "d"), ConnectionChecks.Dimension(support, "bf"), ConnectionChecks.Dimension(support, "tf")) is not ({ } d, { } bf, { } tf))
        {
            return null;
        }

        var f = ConnectionGeometry.Frame(model, node, Place(p, brace.Id, 0, 0, 0));
        var r = support.LocalAxes();
        var height = support.Section.AxisOnLocalY == SectionAxis.Y ? new Vector3(r[1, 0], r[1, 1], r[1, 2]) : new Vector3(r[2, 0], r[2, 1], r[2, 2]);
        var cos = Vector3.Dot(f.N, height);
        if (Math.Abs(cos) < FlatContact)
        {
            return null;
        }

        var side = Math.Abs(f.N.Z) > 0.5 ? Math.Sign(f.N.Z) : 1;
        var along = Vector3.Dot(Direction(brace, node), Direction(support, node));
        return (p, side * d / 2, bf, tf, Math.Sqrt(Math.Max(0, 1 - along * along)));
    }

    /// <summary>Parafusos que cabem na mesa: o último a uma distância à borda da mesa ao menos igual à distância à ponta.</summary>
    internal static bool FitsFlange(BraceLayout l, double width, double sin) =>
        (l.EndDistance + (l.Bolts - 1) * l.Pitch) * sin <= width / 2 - l.EndDistance + 1e-9;

    /// <summary>
    /// Diagonal (cantoneira ou chata) parafusada direto na mesa de <paramref name="support"/>, sem cartela: o primeiro furo
    /// a uma distância à ponta do nó, a linha de furos no eixo da diagonal, na face da mesa.
    /// </summary>
    public static GenericConnection Direct(StructuralModel model, int id, int node, int brace, int support, BraceLayout l)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(l);
        var b = model.Members.FirstOrDefault(m => m.Id == brace) ?? throw new ArgumentException($"Barra {brace} fora do modelo.");
        var a = model.Members.FirstOrDefault(m => m.Id == support) ?? throw new ArgumentException($"Barra {support} fora do modelo.");
        var f = FlangeOf(model, node, b, a) ?? throw new ArgumentException($"A mesa da barra {support} não está no plano da diagonal {brace}.");
        var center = l.EndDistance + (l.Bolts - 1) * l.Pitch / 2;
        var ops = new ConnectionOperation[]
        {
            new BoltOperation(1, new BoltGroup(l.Diameter, BracingDesign.Grade, 1, l.Bolts, 0, l.Pitch, l.EndDistance, l.EndDistance), Place(f.Plane, brace, center, 0, f.Offset),
                new[] { -support, -brace }) { Name = "Parafusos na mesa" },
        };
        return new GenericConnection(id, node, support, brace, SupportFace.ColumnFlange, ops)
        {
            Template = nameof(Direct),
            MemberModels = new[] { new ConnectionMemberModel(brace, ForceComponents.N) },
        };
    }

    /// <summary>A ligação montada por <see cref="Direct"/>: diagonal, seção, medidas (espessura da cartela = da mesa); nula se não for uma.</summary>
    public static (Member Brace, Member Support, BraceSection Section, BraceLayout Layout)? ReadDirect(StructuralModel model, GenericConnection c)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(c);
        var ops = c.Operations.Where(o => o.Enabled).ToList();
        var b = model.Members.FirstOrDefault(m => m.Id == c.SupportedMember);
        var a = model.Members.FirstOrDefault(m => m.Id == c.SupportingMember);
        if (b is null || a is null || ops.OfType<PlateOperation>().Any() || ops.OfType<BoltOperation>().ToList() is not [var bolts]
            || !bolts.Parts.Contains(-a.Id) || !bolts.Parts.Contains(-b.Id) || bolts.Layout.Rows != 1
            || BracingDesign.Section(b) is not { Shape: BraceShape.Angle or BraceShape.Flat } s
            || (ConnectionChecks.Dimension(a, "tf") ?? PurlinDesign.Section(a)?.Thickness) is not { } tf)
        {
            return null;
        }

        var g = bolts.Layout;
        return (b, a, s, new BraceLayout(g.Columns, g.Diameter, g.Gauge, g.EndDistance, tf, 0, 0, 0));
    }

    private static (Member Brace, BraceSection Section, GussetPlane Plane) Resolve(StructuralModel model, int node, int brace, int support)
    {
        var b = model.Members.FirstOrDefault(m => m.Id == brace) ?? throw new ArgumentException($"Barra {brace} fora do modelo.");
        var a = model.Members.FirstOrDefault(m => m.Id == support) ?? throw new ArgumentException($"Barra {support} fora do modelo.");
        var s = BracingDesign.Section(b) ?? throw new ArgumentException($"A barra {brace} não é cantoneira, U, barra chata ou tubo de catálogo.");
        var p = PlaneOf(model, node, b, a) ?? throw new ArgumentException($"A barra {support} é quase paralela à diagonal {brace}: não cabe cartela.");
        return (b, s, p);
    }

    /// <summary>
    /// Emenda de tubo circular no nó: chapas de topo nas pontas de <paramref name="a"/> e <paramref name="b"/>, soldadas em
    /// todo o contorno, e parafusos em círculo de raio D/2 + e₁.
    /// </summary>
    public static GenericConnection TubeSplice(StructuralModel model, int id, int node, int a, int b, TubeSpliceLayout l)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(l);
        var tube = model.Members.FirstOrDefault(m => m.Id == a) ?? throw new ArgumentException($"Barra {a} fora do modelo.");
        if (BracingDesign.Section(tube) is not { Shape: BraceShape.CircularTube } s)
        {
            throw new ArgumentException($"A barra {a} não é tubo circular de catálogo.");
        }

        var radius = s.Width / 2 + l.E1;
        var outer = radius + l.E2;
        var circle = Enumerable.Range(0, 24).Select(i => (outer * Math.Cos(i * Math.PI / 12), outer * Math.Sin(i * Math.PI / 12))).ToArray();
        var weld = new FilletWeld(l.WeldLeg, Math.PI * s.Width, BracingDesign.Fw);
        var ops = new List<ConnectionOperation>
        {
            new PlateOperation(1, circle, l.Plate, BracingDesign.Steel, new PartPlacement(a, 0, 0, 0, PartPlane.YZ)) { Name = "Chapa de topo" },
            new PlateOperation(2, circle, l.Plate, BracingDesign.Steel, new PartPlacement(a, -l.Plate, 0, 0, PartPlane.YZ)) { Name = "Chapa de topo" },
            new CutOperation(3, a, l.Plate),
            new CutOperation(4, b, l.Plate),
            new WeldOperation(5, 1, a, true, weld),
            new WeldOperation(6, 2, b, true, weld),
        };
        for (var i = 0; i < l.Bolts; i++)
        {
            var angle = (i + 0.5) * 2 * Math.PI / l.Bolts;
            ops.Add(new BoltOperation(7 + i, new BoltGroup(l.Diameter, BracingDesign.Grade, 1, 1, 0, 0, l.E2, l.E2),
                new PartPlacement(a, 0, radius * Math.Cos(angle), radius * Math.Sin(angle), PartPlane.YZ), new[] { 1, 2 }));
        }

        return new GenericConnection(id, node, a, b, SupportFace.ColumnFlange, ops) { Template = nameof(TubeSplice) };
    }

    /// <summary>
    /// Emenda de tubo retangular no nó (SCI P358 item 6.7): chapas de topo nas pontas de <paramref name="a"/> e <paramref name="b"/>,
    /// soldadas em todo o contorno, e duas linhas de parafusos por fora das faces de altura h (h no z local; no y, com o
    /// perfil deitado).
    /// </summary>
    public static GenericConnection BoxSplice(StructuralModel model, int id, int node, int a, int b, BoxSpliceLayout l)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(l);
        var tube = model.Members.FirstOrDefault(m => m.Id == a) ?? throw new ArgumentException($"Barra {a} fora do modelo.");
        if (BracingDesign.Section(tube) is not { Shape: BraceShape.RectangularTube } s)
        {
            throw new ArgumentException($"A barra {a} não é tubo retangular de catálogo.");
        }

        var lying = tube.Section.AxisOnLocalY == SectionAxis.Y;
        (double Y, double Z) At(double across, double along) => lying ? (along, across) : (across, along);
        var (w, hh) = (l.Width(s.Depth) / 2, l.Height / 2);
        var outline = new[] { At(-w, -hh), At(w, -hh), At(w, hh), At(-w, hh) };
        var weld = new FilletWeld(l.WeldLeg, 2 * (s.Width + s.Depth), BracingDesign.Fw);
        var ops = new List<ConnectionOperation>
        {
            new PlateOperation(1, outline, l.Plate, BracingDesign.Steel, new PartPlacement(a, 0, 0, 0, PartPlane.YZ)) { Name = "Chapa de topo" },
            new PlateOperation(2, outline, l.Plate, BracingDesign.Steel, new PartPlacement(a, -l.Plate, 0, 0, PartPlane.YZ)) { Name = "Chapa de topo" },
            new CutOperation(3, a, l.Plate),
            new CutOperation(4, b, l.Plate),
            new WeldOperation(5, 1, a, true, weld),
            new WeldOperation(6, 2, b, true, weld),
        };
        var across = s.Depth / 2 + l.E1;
        foreach (var side in new[] { -1, 1 })
        {
            for (var i = 0; i < l.Rows; i++)
            {
                var (y, z) = At(side * across, (i - (l.Rows - 1) / 2.0) * l.Pitch);
                ops.Add(new BoltOperation(ops.Count + 1, new BoltGroup(l.Diameter, BracingDesign.Grade, 1, 1, 0, 0, l.E2, l.E2),
                    new PartPlacement(a, 0, y, z, PartPlane.YZ), new[] { 1, 2 }));
            }
        }

        return new GenericConnection(id, node, a, b, SupportFace.ColumnFlange, ops) { Template = nameof(BoxSplice) };
    }

    /// <summary>A emenda de tubo retangular montada por <see cref="BoxSplice"/>; nula se não for uma.</summary>
    public static BoxSpliceRead? ReadBoxSplice(StructuralModel model, GenericConnection c)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(c);
        var tube = model.Members.FirstOrDefault(m => m.Id == c.SupportingMember);
        var other = model.Members.FirstOrDefault(m => m.Id == c.SupportedMember);
        if (tube is null || other is null || BracingDesign.Section(tube) is not { Shape: BraceShape.RectangularTube } s || other.Section.Name != tube.Section.Name)
        {
            return null;
        }

        var ops = c.Operations.Where(o => o.Enabled).ToList();
        var plates = ops.OfType<PlateOperation>().Where(p => p.At.Plane == PartPlane.YZ).ToList();
        var bolts = ops.OfType<BoltOperation>().ToList();
        var weld = ops.OfType<WeldOperation>().FirstOrDefault(w => w.TargetIsMember);
        if (plates.Count != 2 || bolts.Count < 4 || bolts.Count % 2 != 0 || weld is null || bolts.Any(b => b.Layout.Count != 1 || !plates.All(p => b.Parts.Contains(p.Id))))
        {
            return null;
        }

        var lying = tube.Section.AxisOnLocalY == SectionAxis.Y;
        double Across(PartPlacement p) => Math.Abs(lying ? p.Z : p.Y);
        var along = bolts.Select(b => lying ? b.At.Y : b.At.Z).Distinct().Order().ToList();
        var rows = bolts.Count / 2;
        var pitch = rows > 1 ? (along[^1] - along[0]) / (rows - 1) : 0;
        var width = plates[0].Outline.Max(q => Math.Abs(lying ? q.V : q.U));
        var e1 = Across(bolts[0].At) - s.Depth / 2;
        return new BoxSpliceRead(tube, s, new BoxSpliceLayout(rows, bolts[0].Layout.Diameter, pitch, plates[0].Thickness, e1, width - Across(bolts[0].At), weld.Weld.Leg));
    }

    /// <summary>
    /// Montante tubular <paramref name="post"/> de guarda-corpo em pé sobre a viga <paramref name="beam"/>: placa quadrada
    /// soldada na ponta do montante, apoiada na mesa de cima, e quatro parafusos nos cantos; com <see cref="RailPostLayout.Welded"/>,
    /// o montante é cortado pela face da mesa e soldado direto nela. Na viga inclinada (banzo de escada), a placa ou o corte
    /// segue o plano da mesa.
    /// </summary>
    public static GenericConnection RailPost(StructuralModel model, int id, int node, int post, int beam, RailPostLayout l)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(l);
        var p = model.Members.FirstOrDefault(m => m.Id == post) ?? throw new ArgumentException($"Barra {post} fora do modelo.");
        var b = model.Members.FirstOrDefault(m => m.Id == beam) ?? throw new ArgumentException($"Barra {beam} fora do modelo.");
        if (BracingDesign.Section(p) is not { Tube: true } s || ConnectionChecks.Dimension(b, "d") is not { } d)
        {
            throw new ArgumentException($"O montante {post} precisa ser tubo e a viga {beam}, perfil I ou U de catálogo.");
        }

        // shortcut: montante vertical e viga em pé (mesa de cima a d/2 do eixo, na normal da viga); viga deitada pede a face pela seção.
        // O plano da mesa: v gira até a direção da viga em planta e inclina com ela (formato 31).
        var axis = Direction(b, node);
        var slope = Math.Asin(Math.Clamp(Math.Abs(axis.Z), 0, 1));
        var frame = ConnectionGeometry.Frame(model, node, new PartPlacement(post, 0, 0, 0, PartPlane.YZ));
        var uphill = axis.Z < 0 ? axis * -1 : axis;
        var turn = slope < 1e-6 ? 0 : Math.Atan2(-Vector3.Dot(uphill, frame.U), Vector3.Dot(uphill, frame.V));
        var at = new PartPlacement(post, d / 2 / Math.Cos(slope), 0, 0, PartPlane.YZ, turn) { Tilt = slope < 1e-6 ? 0 : slope };
        var h = l.Side / 2;
        var ops = l.Welded
            ? new ConnectionOperation[]
            {
                new ReferencePlaneOperation(1, at) { Name = "Face da mesa" },
                new CutOperation(2, post, 0) { Part = 1, Name = "Corte do montante" },
                new WeldOperation(3, -beam, post, true, new FilletWeld(l.WeldLeg, RailingDesign.WeldLine(s).Perimeter, BracingDesign.Fw)) { Name = "Solda do montante na mesa" },
            }
            : new ConnectionOperation[]
            {
                new PlateOperation(1, new[] { (-h, -h), (h, -h), (h, h), (-h, h) }, l.Plate, BracingDesign.Steel, at) { Name = "Placa do montante" },
                new CutOperation(2, post, 0) { Part = 1, Name = "Corte do montante" },
                new WeldOperation(3, 1, post, true, new FilletWeld(l.WeldLeg, RailingDesign.WeldLine(s).Perimeter, BracingDesign.Fw)) { Name = "Solda do montante na placa" },
                new BoltOperation(4, new BoltGroup(l.Diameter, BracingDesign.Grade, 2, 2, l.Lever, l.Lever, l.Edge, l.Edge), at, new[] { 1, -beam }) { Name = "Parafusos na mesa" },
            };
        return new GenericConnection(id, node, beam, post, SupportFace.ColumnFlange, ops)
        {
            MemberModels = new[] { new ConnectionMemberModel(post, ForceComponents.N | ForceComponents.Vy | ForceComponents.Vz | ForceComponents.My | ForceComponents.Mz) },
            Template = nameof(RailPost),
        };
    }

    /// <summary>
    /// Perfil U de catálogo em pé (m): altura, espessura da mesa, da alma e o y local da face de trás da alma (o lado do
    /// contorno mais perto do centroide); nulo se não for U.
    /// </summary>
    internal static (double Depth, double Flange, double Web, double Back)? Channel(Member m)
    {
        if (m.Section.Profile is not { } reference || reference.Arrangement is not null
            || ProfileCatalogs.WithUser.FirstOrDefault(c => c.Name == reference.Catalog) is not { } catalog
            || !catalog.TryFind(reference.Designation, out var p) || p.Shape is not (ProfileShape.TaperedFlangeChannel or ProfileShape.ColdFormedChannel)
            || p.Properties.Contour is not { } contour || contour.Loops.FirstOrDefault(l => !l.IsHole) is not { } outer)
        {
            return null;
        }

        double D(string n) => p.Dimensions.TryGetValue(n, out var v) ? v / 1000 : double.NaN;
        var cold = p.Shape == ProfileShape.ColdFormedChannel;
        var (d, tf, tw) = cold ? (D("bw"), D("t"), D("t")) : (D("d"), D("tf"), D("tw"));
        var scale = (outer.Points.Max(q => q.Y) - outer.Points.Min(q => q.Y)) / d;
        var (lo, hi) = (outer.Points.Min(q => q.X) / scale, outer.Points.Max(q => q.X) / scale);
        return double.IsNaN(d + tf + tw) ? null : (d, tf, tw, Math.Abs(lo) < Math.Abs(hi) ? lo : hi);
    }

    /// <summary>
    /// Montante tubular <paramref name="post"/> de guarda-corpo preso de lado no banzo U <paramref name="stringer"/>: placa
    /// quadrada encostada na face de trás da alma, quatro parafusos na alma e o montante soldado na placa.
    /// </summary>
    public static GenericConnection RailPostSide(StructuralModel model, int id, int node, int post, int stringer, RailPostLayout l)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(l);
        var p = model.Members.FirstOrDefault(m => m.Id == post) ?? throw new ArgumentException($"Barra {post} fora do modelo.");
        var b = model.Members.FirstOrDefault(m => m.Id == stringer) ?? throw new ArgumentException($"Barra {stringer} fora do modelo.");
        if (BracingDesign.Section(p) is not { Tube: true } s || Channel(b) is not { } u || l.Welded)
        {
            throw new ArgumentException($"O montante {post} precisa ser tubo, o banzo {stringer} perfil U de catálogo e a placa parafusada.");
        }

        // shortcut: o montante fica no eixo do banzo, como no modelo (o desenho cruza o U); deslocar o montante pede o nó do modelo fora do banzo.
        // Placa no plano x–z do banzo (normal −y): a espessura vai de y = Back para fora.
        var y = u.Back > 0 ? u.Back + l.Plate : u.Back;
        var at = new PartPlacement(stringer, 0, y, 0, PartPlane.XZ);
        var h = l.Side / 2;
        var ops = new ConnectionOperation[]
        {
            new PlateOperation(1, new[] { (-h, -h), (h, -h), (h, h), (-h, h) }, l.Plate, BracingDesign.Steel, at) { Name = "Placa lateral do montante" },
            new WeldOperation(2, 1, post, true, new FilletWeld(l.WeldLeg, RailingDesign.WeldLine(s).Perimeter, BracingDesign.Fw)) { Name = "Solda do montante na placa" },
            new BoltOperation(3, new BoltGroup(l.Diameter, BracingDesign.Grade, 2, 2, l.Lever, l.Lever, l.Edge, l.Edge), at, new[] { 1, -stringer }) { Name = "Parafusos na alma" },
        };
        return new GenericConnection(id, node, stringer, post, SupportFace.ColumnWeb, ops)
        {
            MemberModels = new[] { new ConnectionMemberModel(post, ForceComponents.N | ForceComponents.Vy | ForceComponents.Vz | ForceComponents.My | ForceComponents.Mz) },
            Template = nameof(RailPostSide),
        };
    }

    /// <summary>O montante montado por <see cref="RailPost"/>: montante, viga, seção e medidas; nulo se não for um.</summary>
    public static (Member Post, Member Beam, BraceSection Section, RailPostLayout Layout)? ReadRailPost(StructuralModel model, GenericConnection c)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(c);
        var post = model.Members.FirstOrDefault(m => m.Id == c.SupportedMember);
        var beam = model.Members.FirstOrDefault(m => m.Id == c.SupportingMember);
        var ops = c.Operations.Where(o => o.Enabled).ToList();
        var weld = ops.OfType<WeldOperation>().FirstOrDefault(w => w.TargetIsMember && w.Target == post?.Id);
        if (post is null || beam is null || weld is null || BracingDesign.Section(post) is not { Tube: true } s)
        {
            return null;
        }

        if (weld.Part == -beam.Id)
        {
            return ops.OfType<PlateOperation>().Any() || ops.OfType<BoltOperation>().Any() ? null : (post, beam, s, RailPostLayout.Weld(weld.Weld.Leg));
        }

        var plate = ops.OfType<PlateOperation>().FirstOrDefault(x => x.Id == weld.Part && x.At.Plane == (c.Template == nameof(RailPostSide) ? PartPlane.XZ : PartPlane.YZ));
        if (plate is null || ops.OfType<BoltOperation>().ToList() is not [var bolts] || bolts.Layout.Rows != 2 || bolts.Layout.Columns != 2
            || !bolts.Parts.SequenceEqual(new[] { plate.Id, -beam.Id }))
        {
            return null;
        }

        var side = 2 * plate.Outline.Max(q => Math.Abs(q.U));
        return (post, beam, s, new RailPostLayout(side, plate.Thickness, bolts.Layout.Diameter, (side - bolts.Layout.Pitch) / 2, weld.Weld.Leg));
    }

    /// <summary>Altura e largura da mesa do banzo de escada: perfil I de catálogo ou U (laminado ou formado a frio); nulo nos outros.</summary>
    public static (double Depth, double Width)? StairStringer(Member m)
    {
        ArgumentNullException.ThrowIfNull(m);
        return ConnectionChecks.Dimension(m, "d") is { } d && ConnectionChecks.Dimension(m, "bf") is { } b ? (d, b)
            : BracingDesign.Section(m) is { Shape: BraceShape.Channel } c ? (c.Width, c.Depth) : null;
    }

    /// <summary>
    /// Pé do banzo de escada <paramref name="stringer"/> no apoio: placa horizontal sob o nó (a face de cima na cota do nó),
    /// banzo cortado por ela e soldado em volta, quatro chumbadores nos cantos.
    /// </summary>
    public static GenericConnection StairBase(StructuralModel model, int id, int node, int stringer, StairBaseLayout l)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(l);
        var m = model.Members.FirstOrDefault(x => x.Id == stringer) ?? throw new ArgumentException($"Barra {stringer} fora do modelo.");
        if (StairStringer(m) is not { } size)
        {
            throw new ArgumentException($"O banzo {stringer} precisa ser perfil I ou U de catálogo.");
        }

        // A placa gira em torno do eixo horizontal perpendicular ao banzo até ficar deitada (formato 31): a normal sobe na vertical.
        var f = ConnectionGeometry.Frame(model, node, new PartPlacement(stringer, 0, 0, 0, PartPlane.YZ));
        var up = new Vector3(0, 0, 1);
        var sin = Vector3.Dot(f.N, up);
        if (sin <= 0.1 || sin >= 0.99)
        {
            throw new ArgumentException($"O banzo {stringer} precisa subir do apoio, inclinado.");
        }

        var cos = Math.Sqrt(1 - sin * sin);
        var rv = (up - f.N * sin) * (1 / cos);
        var turn = Math.Atan2(-Vector3.Dot(rv, f.U), Vector3.Dot(rv, f.V));
        var at = new PartPlacement(stringer, -l.Plate * sin, -l.Plate * Vector3.Dot(up, f.U), -l.Plate * Vector3.Dot(up, f.V), PartPlane.YZ, turn)
            { Tilt = -(Math.PI / 2 - Math.Asin(sin)) };
        var ops = new ConnectionOperation[]
        {
            PlateOperation.Rectangle(1, l.Width, l.Length, l.Plate, BracingDesign.Steel, at) with { Name = "Placa do pé" },
            new AnchorOperation(2, new BoltGroup(l.Anchor, "ASTM A36", 2, 2, l.Length - 2 * l.Edge, l.Width - 2 * l.Edge, l.Edge, l.Edge), at, new[] { 1 }, 12 * l.Anchor)
                { Name = "Chumbadores" },
            new WeldOperation(3, 1, stringer, true, new FilletWeld(l.WeldLeg, 2 * (size.Depth + size.Width), BracingDesign.Fw)) { Name = "Solda do banzo na placa" },
            new CutOperation(4, stringer, 0) { Part = 1, Name = "Corte do banzo" },
        };
        return new GenericConnection(id, node, 0, stringer, SupportFace.ColumnFlange, ops) { Template = nameof(StairBase) };
    }

    /// <summary>O pé montado por <see cref="StairBase"/>: banzo, altura, mesa, inclinação e medidas; nulo se não for um.</summary>
    public static (Member Stringer, double Depth, double Width, double Slope, StairBaseLayout Layout)? ReadStairBase(StructuralModel model, GenericConnection c)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(c);
        var m = model.Members.FirstOrDefault(x => x.Id == c.SupportedMember);
        if (c.Template != nameof(StairBase) || c.SupportingMember != 0 || m is null || StairStringer(m) is not { } size)
        {
            return null;
        }

        var ops = c.Operations.Where(o => o.Enabled).ToList();
        var plate = ops.OfType<PlateOperation>().FirstOrDefault();
        var anchors = ops.OfType<AnchorOperation>().FirstOrDefault();
        var weld = ops.OfType<WeldOperation>().FirstOrDefault(w => w.TargetIsMember && w.Target == m.Id);
        if (plate is null || anchors is null || weld is null)
        {
            return null;
        }

        var slope = Math.Asin(Math.Clamp(Math.Abs(Direction(m, c.Node).Z), 0, 1));
        var (width, length) = (2 * plate.Outline.Max(q => Math.Abs(q.U)), 2 * plate.Outline.Max(q => Math.Abs(q.V)));
        return (m, size.Depth, size.Width, slope, new StairBaseLayout(length, width, plate.Thickness, anchors.Layout.Diameter, anchors.Layout.EdgeDistance, weld.Weld.Leg, 25e3));
    }

    /// <summary>
    /// Placa de base do pilar tubular <paramref name="column"/> (apoio na fundação): placa sob o pilar, quatro chumbadores
    /// nos cantos e filete em todo o contorno do tubo.
    /// </summary>
    public static GenericConnection TubeBase(StructuralModel model, int id, int node, int column, TubeBaseLayout l)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(l);
        var member = model.Members.FirstOrDefault(m => m.Id == column) ?? throw new ArgumentException($"Barra {column} fora do modelo.");
        if (BracingDesign.Section(member) is not { Tube: true } s)
        {
            throw new ArgumentException($"A barra {column} não é tubo de catálogo.");
        }

        var perimeter = s.Shape == BraceShape.CircularTube ? Math.PI * s.Width : 2 * (s.Width + s.Depth);
        var under = new PartPlacement(column, -l.Plate, 0, 0, PartPlane.YZ);
        var ops = new ConnectionOperation[]
        {
            PlateOperation.Rectangle(1, l.Width, l.Length, l.Plate, BracingDesign.Steel, under) with { Name = "Placa de base" },
            new AnchorOperation(2, new BoltGroup(l.Anchor, "ASTM A36", 2, 2, l.Length - 2 * l.Edge, l.Width - 2 * l.Edge, l.Edge, l.Edge), under, new[] { 1 }, 12 * l.Anchor)
                { Name = "Chumbadores" },
            new WeldOperation(3, 1, column, true, new FilletWeld(l.WeldLeg, perimeter, BracingDesign.Fw)) { Name = "Solda do tubo na placa" },
        };
        return new GenericConnection(id, node, 0, column, SupportFace.ColumnFlange, ops) { Template = nameof(TubeBase) };
    }

    /// <summary>
    /// Placa de base da perna de cantoneira <paramref name="leg"/> (torre treliçada): placa quadrada centrada no centroide,
    /// quatro chumbadores nos cantos, além das pontas das abas, e filete em volta da cantoneira.
    /// </summary>
    public static GenericConnection AngleBase(StructuralModel model, int id, int node, int leg, TubeBaseLayout l)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(l);
        var member = model.Members.FirstOrDefault(m => m.Id == leg) ?? throw new ArgumentException($"Barra {leg} fora do modelo.");
        if (BracingDesign.Section(member) is not { Shape: BraceShape.Angle } s)
        {
            throw new ArgumentException($"A barra {leg} não é cantoneira simples de catálogo.");
        }

        var under = new PartPlacement(leg, -l.Plate, 0, 0, PartPlane.YZ);
        var ops = new ConnectionOperation[]
        {
            PlateOperation.Rectangle(1, l.Width, l.Length, l.Plate, BracingDesign.Steel, under) with { Name = "Placa de base" },
            new AnchorOperation(2, new BoltGroup(l.Anchor, "ASTM A36", 2, 2, l.Length - 2 * l.Edge, l.Width - 2 * l.Edge, l.Edge, l.Edge), under, new[] { 1 }, 12 * l.Anchor)
                { Name = "Chumbadores" },
            new WeldOperation(3, 1, leg, true, new FilletWeld(l.WeldLeg, 2 * (s.Width + s.Depth), BracingDesign.Fw)) { Name = "Solda da cantoneira na placa" },
        };
        return new GenericConnection(id, node, 0, leg, SupportFace.ColumnFlange, ops) { Template = nameof(AngleBase) };
    }

    /// <summary>A base montada por <see cref="AngleBase"/> (f_ck padrão de 25 MPa); nula se não for uma.</summary>
    public static (Member Leg, BraceSection Section, TubeBaseLayout Layout)? ReadAngleBase(StructuralModel model, GenericConnection c)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(c);
        var leg = model.Members.FirstOrDefault(m => m.Id == c.SupportedMember);
        if (c.SupportingMember != 0 || leg is null || BracingDesign.Section(leg) is not { Shape: BraceShape.Angle } s)
        {
            return null;
        }

        var ops = c.Operations.Where(o => o.Enabled).ToList();
        var plate = ops.OfType<PlateOperation>().FirstOrDefault(p => p.At.Plane == PartPlane.YZ);
        var anchors = ops.OfType<AnchorOperation>().FirstOrDefault();
        var weld = ops.OfType<WeldOperation>().FirstOrDefault(w => w.TargetIsMember && w.Target == leg.Id);
        if (plate is null || anchors is null || weld is null)
        {
            return null;
        }

        var fck = ops.OfType<ConcreteBlockOperation>().FirstOrDefault()?.Fck ?? 25e3;
        return (leg, s, new TubeBaseLayout(plate.Height, plate.Width, plate.Thickness, anchors.Layout.Diameter, anchors.Layout.EdgeDistance, weld.Weld.Leg, fck));
    }

    /// <summary>
    /// A base de tubo montada por <see cref="TubeBase"/> (e o f_ck padrão de 25 MPa, que o formato não guarda); nula se
    /// não for uma.
    /// </summary>
    public static (Member Column, BraceSection Section, TubeBaseLayout Layout)? ReadTubeBase(StructuralModel model, GenericConnection c)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(c);
        var column = model.Members.FirstOrDefault(m => m.Id == c.SupportedMember);
        if (c.SupportingMember != 0 || column is null || BracingDesign.Section(column) is not { Tube: true } s)
        {
            return null;
        }

        var ops = c.Operations.Where(o => o.Enabled).ToList();
        var plate = ops.OfType<PlateOperation>().FirstOrDefault(p => p.At.Plane == PartPlane.YZ);
        var anchors = ops.OfType<AnchorOperation>().FirstOrDefault();
        var weld = ops.OfType<WeldOperation>().FirstOrDefault(w => w.TargetIsMember && w.Target == column.Id);
        if (plate is null || anchors is null || weld is null)
        {
            return null;
        }

        // Sem bloco de concreto: f_ck de 25 MPa e A_2 = A_1. Com bloco: f_ck e A_2 dele (NBR 8800 6.6.5).
        var block = ops.OfType<ConcreteBlockOperation>().FirstOrDefault();
        var a2 = block is null ? 0 : TubeBaseLayout.HomotheticArea(plate.Height, plate.Width, block.A, block.B);
        return (column, s, new TubeBaseLayout(plate.Height, plate.Width, plate.Thickness, anchors.Layout.Diameter, anchors.Layout.EdgeDistance, weld.Weld.Leg, block?.Fck ?? 25e3, a2));
    }

    /// <summary>
    /// Nó soldado de treliça em tubo circular: cada diagonal (CHS) cortada na parede do banzo <paramref name="chord"/> e
    /// soldada em volta, sem chapa. O corte é reto, onde o eixo da diagonal fura a parede.
    /// </summary>
    /// <remarks>
    /// Com <paramref name="extend"/> &gt; 0 (canto da tesoura: o banzo termina no nó), o banzo passa do nó essa distância e
    /// leva uma tampa de 6 mm na ponta, para a diagonal assentar toda na parede.
    /// </remarks>
    /// <param name="spliced">
    /// Outra ponta do banzo emendada no nó (<see cref="ChordSplices"/>): soldada de topo no banzo, com penetração total
    /// (perna = parede do banzo, no contorno); nula sem emenda.
    /// </param>
    public static GenericConnection TubeJoint(StructuralModel model, int id, int node, int chord, IReadOnlyList<(int Brace, double WeldLeg)> braces, double extend = 0,
        int? spliced = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(braces);
        var c = model.Members.FirstOrDefault(m => m.Id == chord) ?? throw new ArgumentException($"Barra {chord} fora do modelo.");
        var cs = BracingDesign.Section(c) is { Tube: true } x ? x : throw new ArgumentException($"O banzo {chord} não é tubo.");
        var (d0, b0) = (cs.Width, cs.Shape == BraceShape.CircularTube ? cs.Width : cs.Depth);
        var ops = new List<ConnectionOperation>();
        foreach (var (brace, leg) in braces)
        {
            var b = model.Members.First(m => m.Id == brace);
            var s = BracingDesign.Section(b)!;
            var angle = Foot(model, b, c, node).Angle;
            if (cs.Shape == BraceShape.CircularTube)
            {
                // shortcut: corte reto no ponto em que o eixo fura a parede; a boca de lobo (sela) fica para a vista de fabricação.
                ops.Add(new CutOperation(ops.Count + 1, brace, d0 / 2 / Math.Sin(angle)) { Name = $"Corte da barra {brace} no banzo" });
            }
            else
            {
                // Banzo retangular: a diagonal é cortada em esquadro pelo plano da face do banzo voltada para ela (formato 32).
                var axes = c.LocalAxes();
                var away = Direction(b, node);
                var (dy, dz) = (away.X * axes[1, 0] + away.Y * axes[1, 1] + away.Z * axes[1, 2], away.X * axes[2, 0] + away.Y * axes[2, 1] + away.Z * axes[2, 2]);
                var face = Math.Abs(dz) >= Math.Abs(dy)
                    ? new PartPlacement(chord, 0, 0, Math.Sign(dz) * ConnectionChecks.TubeFace(c, cs, away), PartPlane.XY)
                    : new PartPlacement(chord, 0, Math.Sign(dy) * ConnectionChecks.TubeFace(c, cs, away), 0, PartPlane.XZ);
                var plane = ops.Count + 1;
                ops.Add(new ReferencePlaneOperation(plane, face) { Name = $"Face do banzo para a barra {brace}" });
                ops.Add(new CutOperation(ops.Count + 1, brace, 0) { Part = plane, Name = $"Corte da barra {brace} no banzo" });
            }

            ops.Add(new WeldOperation(ops.Count + 1, -brace, chord, true, new FilletWeld(leg, FootWeld(b, s, c, node, angle), BracingDesign.Fw)) { Name = $"Solda da barra {brace} no banzo" });
        }

        if (spliced is { } other)
        {
            ops.Add(new WeldOperation(ops.Count + 1, -other, chord, true, new FilletWeld(cs.Thickness, cs.Shape == BraceShape.CircularTube ? Math.PI * d0 : 2 * (d0 + b0), BracingDesign.Fw))
                { Name = "Emenda do banzo (penetração total)" });
        }

        if (extend > 0)
        {
            ops.Add(new ExtendOperation(ops.Count + 1, chord, extend) { Name = "Prolongamento do banzo" });
            ops.Add(PlateOperation.Rectangle(ops.Count + 1, b0, d0, 0.006, BracingDesign.Steel, new PartPlacement(chord, -extend - 0.006, 0, 0, PartPlane.YZ)) with { Name = "Tampa do banzo" });
            ops.Add(new WeldOperation(ops.Count + 1, ops.Count, chord, true, new FilletWeld(0.004, cs.Shape == BraceShape.CircularTube ? Math.PI * d0 : 2 * (d0 + b0), BracingDesign.Fw)) { Name = "Solda da tampa" });
        }

        return new GenericConnection(id, node, chord, braces[0].Brace, SupportFace.ColumnFlange, ops,
            [.. braces.Skip(1).Select(x => x.Brace), .. spliced is { } tail ? new[] { tail } : []]) { Template = nameof(TubeJoint) };
    }

    /// <summary>
    /// Montante tubular <paramref name="post"/> sobre o pilar tubular <paramref name="column"/>, que termina no nó: chapa de
    /// topo sobre o pilar, montante cortado pela espessura dela, filetes em volta dos dois.
    /// </summary>
    public static GenericConnection TubeCap(StructuralModel model, int id, int node, int column, int post, TubeCapLayout l)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(l);
        var (c, p) = (model.Members.First(m => m.Id == column), model.Members.First(m => m.Id == post));
        var (cs, ps) = (BracingDesign.Footprint(c)!, BracingDesign.Section(p)!);
        static double Perimeter(BraceSection s) => TubeCapDesign.Perimeter(s);
        var ops = new ConnectionOperation[]
        {
            PlateOperation.Rectangle(1, l.Width, l.Width, l.Plate, BracingDesign.Steel, new PartPlacement(column, -l.Plate, 0, 0, PartPlane.YZ)) with { Name = "Chapa de topo" },
            new CutOperation(2, post, l.Plate) { Name = "Corte do montante" },
            new WeldOperation(3, 1, column, true, new FilletWeld(l.ColumnWeld, Perimeter(cs), BracingDesign.Fw)) { Name = "Solda do pilar na chapa" },
            new WeldOperation(4, 1, post, true, new FilletWeld(l.PostWeld, Perimeter(ps), BracingDesign.Fw)) { Name = "Solda do montante na chapa" },
        };
        return new GenericConnection(id, node, column, post, SupportFace.ColumnFlange, ops) { Template = nameof(TubeCap) };
    }

    /// <summary>O pilar, o montante e as medidas de uma chapa montada por <see cref="TubeCap"/>; nulo se não for uma.</summary>
    public static (Member Column, Member Post, TubeCapLayout Layout)? ReadTubeCap(StructuralModel model, GenericConnection c)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(c);
        var (column, post) = (model.Members.FirstOrDefault(m => m.Id == c.SupportingMember), model.Members.FirstOrDefault(m => m.Id == c.SupportedMember));
        var ops = c.Operations.Where(o => o.Enabled).ToList();
        var plate = ops.OfType<PlateOperation>().FirstOrDefault();
        var welds = ops.OfType<WeldOperation>().Where(w => w.TargetIsMember).ToList();
        if (c.Template != nameof(TubeCap) || column is null || post is null || plate is null
            || welds.FirstOrDefault(w => w.Target == column.Id) is not { } wc || welds.FirstOrDefault(w => w.Target == post.Id) is not { } wp)
        {
            return null;
        }

        return (column, post, new TubeCapLayout(plate.Width, plate.Thickness, wc.Weld.Leg, wp.Weld.Leg));
    }

    /// <summary>
    /// Terças de tubo retangular (uma, ou duas em linha) deitadas sobre o banzo de tubo circular <paramref name="chord"/>:
    /// a terça é cortada na face de cima do banzo e soldada nele ao longo do contato.
    /// </summary>
    public static GenericConnection TubePurlin(StructuralModel model, int id, int node, int chord, IReadOnlyList<int> purlins, TubePurlinLayout l)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(purlins);
        ArgumentNullException.ThrowIfNull(l);
        var ops = purlins.Select((p, i) => (ConnectionOperation)new WeldOperation(i + 1, -p, chord, true, new FilletWeld(l.WeldLeg, 2 * l.Contact, BracingDesign.Fw))
            { Name = $"Solda da terça {p} no banzo" }).ToList();
        return new GenericConnection(id, node, chord, purlins[0], SupportFace.ColumnFlange, ops, purlins.Skip(1).ToList()) { Template = nameof(TubePurlin) };
    }

    /// <summary>O banzo, as terças e as medidas de uma ligação montada por <see cref="TubePurlin"/>; nulo se não for uma.</summary>
    public static (Member Chord, IReadOnlyList<Member> Purlins, TubePurlinLayout Layout)? ReadTubePurlin(StructuralModel model, GenericConnection c)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(c);
        var chord = model.Members.FirstOrDefault(m => m.Id == c.SupportingMember);
        var purlins = new[] { c.SupportedMember }.Concat(c.OtherMembers ?? []).Select(i => model.Members.FirstOrDefault(m => m.Id == i)).ToList();
        var weld = c.Operations.OfType<WeldOperation>().FirstOrDefault(w => w.Enabled && w.TargetIsMember);
        if (c.Template != nameof(TubePurlin) || chord is null || weld is null || purlins.Any(p => p is null || BracingDesign.Section(p) is not { Shape: BraceShape.RectangularTube }))
        {
            return null;
        }

        return (chord, purlins!, new TubePurlinLayout(weld.Weld.Length / 2, weld.Weld.Leg));
    }

    /// <summary>Comprimento do filete em volta do pé da diagonal tubular: π·d na circular, 2·h/sen θ + 2·b na retangular.</summary>
    internal static double FootWeld(Member brace, BraceSection s, Member chord, int node, double angle) =>
        s.Shape == BraceShape.CircularTube ? Math.PI * s.Width : FootSize(brace, s, chord, node) is var (h, b) ? 2 * h / Math.Sin(angle) + 2 * b : 0;

    /// <summary>Medidas do tubo na direção <paramref name="d"/> e na outra; na circular, o diâmetro nas duas.</summary>
    internal static (double Along, double Other) FaceSize(Member m, BraceSection s, Vector3 d) =>
        s.Shape == BraceShape.CircularTube ? (s.Width, s.Width) : 2 * ConnectionChecks.TubeFace(m, s, d) is var x ? (x, s.Width + s.Depth - x) : default;

    /// <summary>O pé da barra tubular no banzo: o lado no plano das duas (H) e o que atravessa a face (B).</summary>
    internal static (double H, double B) FootSize(Member brace, BraceSection s, Member chord, int node) =>
        FaceSize(brace, s, Vector3.Cross(Direction(chord, node), Direction(brace, node))) is var (b, h) ? (h, b) : default;

    /// <summary>O banzo visto pela barra que chega nele: altura na direção dela (h₀) e largura da face em que ela solda (b₀).</summary>
    internal static (double H0, double B0) ChordSize(Member chord, BraceSection cs, Member brace, int node)
    {
        var (axis, d) = (Direction(chord, node), Direction(brace, node));
        return FaceSize(chord, cs, d - axis * Vector3.Dot(d, axis));
    }

    /// <summary>Largura da seção tubular fora do plano da treliça: d na circular, b na retangular.</summary>
    internal static double Breadth(BraceSection s) => s.Shape == BraceShape.CircularTube ? s.Width : s.Depth;

    /// <summary>
    /// Diagonais que o banzo tubular aceita soldadas direto: no circular, só circulares (EN 1993-1-8, 7.4); no
    /// retangular, retangulares ou circulares (7.5). A diagonal não passa da largura do banzo.
    /// </summary>
    internal static bool Weldable(Member chord, Member brace, int node) =>
        BracingDesign.Section(chord) is { } cs && BracingDesign.Section(brace) is { Tube: true } web && (cs.Shape == BraceShape.RectangularTube || web.Shape == BraceShape.CircularTube)
        && FootSize(brace, web, chord, node).B <= ChordSize(chord, cs, brace, node).B0 + 1e-9;

    /// <summary>
    /// A outra ponta do banzo emendada de topo num nó de <see cref="TubeJoint"/> (barra adicional com a seção do banzo,
    /// em linha com ele até <see cref="Kink"/>); nula sem emenda.
    /// </summary>
    public static Member? SplicedChord(StructuralModel model, GenericConnection c)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(c);
        var chord = model.Members.FirstOrDefault(m => m.Id == c.SupportingMember);
        return chord is null || c.Template != nameof(TubeJoint) ? null
            : (c.OtherMembers ?? []).Select(i => model.Members.FirstOrDefault(m => m.Id == i))
                .FirstOrDefault(m => m is not null && m.Section.Name == chord.Section.Name && Cos(m, chord, c.Node) < -Math.Cos(Kink));
    }

    /// <summary>
    /// Cartela no lugar do nó soldado de tubo <paramref name="joint"/>: as diagonais dele dimensionadas pela escada
    /// (soldadas, como o nó) numa cartela soldada no banzo. É a saída que a verificação propõe quando o nó reprova; não
    /// entra no modelo. Nula se não for um nó de tubo ou se alguma diagonal não tiver plano com o banzo.
    /// </summary>
    internal static GenericConnection? GussetInstead(StructuralModel model, IDesignForces forces, GenericConnection joint)
    {
        if (ReadTubeJoint(model, joint) is not { } j)
        {
            return null;
        }

        var layouts = new List<(int Brace, BraceLayout Layout)>();
        foreach (var (b, _) in j.Braces)
        {
            if (PlaneOf(model, joint.Node, b, j.Chord) is not { } plane || BracingDesign.Section(b) is not { } s)
            {
                return null;
            }

            var (_, tension, compression) = MinimumForce.Axial(model, forces, b, joint.Node);
            layouts.Add((b.Id, BracingDesign.Size(s, l => Geometry(plane, s, l), b.Material, tension, compression, welded: true)));
        }

        return Gusset(model, joint.Id, joint.Node, j.Chord.Id, layouts);
    }

    /// <summary>O banzo e as diagonais (barra, perna do filete) de um nó montado por <see cref="TubeJoint"/>; nulo se não for um.</summary>
    public static (Member Chord, IReadOnlyList<(Member Brace, double WeldLeg)> Braces)? ReadTubeJoint(StructuralModel model, GenericConnection c)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(c);
        var chord = model.Members.FirstOrDefault(m => m.Id == c.SupportingMember);
        if (c.Template != nameof(TubeJoint) || chord is null || BracingDesign.Section(chord) is not { Tube: true })
        {
            return null;
        }

        var braces = new List<(Member, double)>();
        foreach (var id in new[] { c.SupportedMember }.Concat(c.OtherMembers ?? []).Where(i => SplicedChord(model, c) is not { } sp || sp.Id != i))
        {
            var weld = c.Operations.OfType<WeldOperation>().FirstOrDefault(w => w.Enabled && w.Part == -id && w.TargetIsMember && w.Target == chord.Id);
            var brace = model.Members.FirstOrDefault(m => m.Id == id);
            if (weld is null || brace is null || BracingDesign.Section(brace) is not { Tube: true })
            {
                return null;
            }

            braces.Add((brace, weld.Weld.Leg));
        }

        return (chord, braces);
    }

    /// <summary>
    /// Cartela gravada de viés na face do U de apoio, antes de ela ir encaixada entre as abas (achado do Revit, 26/12: a chapa da
    /// mão-francesa no banzo de baixo encostava só na ponta da aba, com o filete fora de 60° a 120°, NBR 8800 6.2.6.1). A ligação
    /// gravada assim reprova: a solda passa da largura entre as abas, ou a diagonal começa dentro delas. Nulo se estiver certa.
    /// </summary>
    public static string? OutOfSquare(StructuralModel model, GenericConnection c)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(c);
        var ops = c.Operations.Where(o => o.Enabled).ToList();
        if (model.Members.FirstOrDefault(m => m.Id == c.SupportingMember) is not { } support
            || ops.OfType<WeldOperation>().FirstOrDefault(w => w.TargetIsMember && w.Target == support.Id) is not { } weld)
        {
            return null;
        }

        foreach (var id in new[] { c.SupportedMember }.Concat(c.OtherMembers ?? []))
        {
            if (model.Members.FirstOrDefault(m => m.Id == id) is not { } brace || BracingDesign.Section(brace) is not { } s
                || PlaneOf(model, c.Node, brace, support) is not { IntoChannel: true } p)
            {
                continue;
            }

            var cut = ops.OfType<CutOperation>().FirstOrDefault(x => x.Member == id);
            // Sem a linha de furos no meio da aba (correção 76): a cartela gravada antes dela recua menos e não está de viés.
            var start = Geometry(p with { Split = null }, s, new BraceLayout(2, 0.016, 0.05, 0.03, 0.008, 0, 0, weld.Weld.Leg), legLine: false).Start;
            var plate = ops.OfType<PlateOperation>().FirstOrDefault(x => x.Id == weld.Part);
            if ((plate is not null && plate.At.Plane != p.Kind) || weld.Weld.Length > 2 * p.Slot + 0.001 || (cut is not null && cut.Distance < start - 0.001))
            {
                return $"Ligação {c.Id}: a cartela da barra {id} está soldada de viés na face do banzo {support.Id}, encostando só na ponta da aba "
                    + "(filete fora de 60° a 120°, NBR 8800, 6.2.6.1). Gere a ligação de novo: a cartela passa a ir encaixada entre as abas do U, soldada na alma.";
            }
        }

        return null;
    }

    /// <summary>A diagonal, a seção, as dimensões e as medidas de uma ligação montada por <see cref="Brace"/>; nulo se não for uma delas.</summary>
    public static BraceRead? Read(StructuralModel model, GenericConnection c) => ReadAll(model, c) is [var first, ..] ? first : null;

    /// <summary>Cada diagonal da cartela montada por <see cref="Gusset"/> (a apoiada e as outras barras); vazia se alguma não for lida.</summary>
    public static IReadOnlyList<BraceRead> ReadAll(StructuralModel model, GenericConnection c)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(c);
        // No cruzamento (Crossing) a barra de apoio também é diagonal cortada.
        var crossing = c.Operations.OfType<CutOperation>().Any(x => x.Enabled && x.Member == c.SupportingMember);
        var members = (crossing ? new[] { c.SupportingMember } : []).Append(c.SupportedMember).Concat(c.OtherMembers ?? []).ToList();
        var reads = members.Select(b => ReadOne(model, c, b, crossing ? members : null)).ToList();
        return reads.All(x => x is not null) ? reads.Select(x => x!).ToList() : [];
    }

    private static BraceRead? ReadOne(StructuralModel model, GenericConnection c, int braceId, IReadOnlyList<int>? crossing)
    {
        var brace = model.Members.FirstOrDefault(m => m.Id == braceId);
        // Corte na barra de apoio sem diagonal cruzando (emenda de pilar como genérica): não é cartela, vai aos elementos finitos.
        if (crossing is not null && !crossing.Any(x => x != braceId && Math.Abs(Vector3.Dot(Direction(model.Members.First(m => m.Id == braceId), c.Node), Direction(model.Members.First(m => m.Id == x), c.Node))) < 0.99))
        {
            return null;
        }

        var support = model.Members.FirstOrDefault(m => m.Id == (crossing is null ? c.SupportingMember : Reference(model, c.Node, braceId, crossing)));
        if (brace is null || support is null || BracingDesign.Section(brace) is not { } s)
        {
            return null;
        }

        var ops = c.Operations.Where(o => o.Enabled).ToList();
        var welds = ops.OfType<WeldOperation>().Where(w => w.TargetIsMember).ToList();
        var onSupport = crossing is null ? welds.FirstOrDefault(w => w.Target == support.Id) : null;
        // Chapa de nó aparafusada na perna de cantoneira: a chapa é a outra peça dos parafusos na perna.
        var onLeg = crossing is null && onSupport is null ? LegBoltsOf(c) : null;
        // Cantoneira de apoio: a "cartela" é a aba no plano da diagonal, a outra peça do canto.
        var onCleat = crossing is null && onSupport is null ? ReadCleat(c) : null;
        // Sem solda no apoio (cruzamento), a chapa central é a primeira chapa, como Crossing monta.
        var gusset = crossing is null
            ? ops.OfType<PlateOperation>().FirstOrDefault(p => p.Id == (onSupport?.Part ?? onCleat?.Gusset ?? onLeg?.Parts.First(x => x > 0)))
            : ops.OfType<PlateOperation>().MinBy(p => p.Id);
        if ((crossing is null && onSupport is null && onLeg is null && onCleat is null) || gusset is null)
        {
            return null;
        }

        // I emendado: parafusos na cartela entre as duas chapas e parafusos na alma entre as mesmas chapas.
        if (s.Shape == BraceShape.ISection)
        {
            var onGusset = ops.OfType<BoltOperation>().FirstOrDefault(b => b.Parts.Count == 3 && b.Parts[1] == gusset.Id);
            var onWeb = onGusset is null ? null : ops.OfType<BoltOperation>().FirstOrDefault(b => b.Parts.SequenceEqual(new[] { onGusset.Parts[0], -brace.Id, onGusset.Parts[2] }));
            var splice = onGusset is null ? null : ops.OfType<PlateOperation>().FirstOrDefault(x => x.Id == onGusset.Parts[0]);
            if (onWeb is null || splice is null || PlaneOf(model, c.Node, brace, support) is not { } ip)
            {
                return null;
            }

            var gb = onGusset!.Layout;
            var il = new BraceLayout(gb.Columns, gb.Diameter, gb.Gauge, gb.EndDistance, gusset.Thickness, 0, 0, onSupport?.Weld.Leg ?? 0, splice.Thickness, true);
            // Cantoneiras nas mesas: a aba na cartela dá a aba e a espessura; os parafusos nela, a linha e o gabarito.
            FlangeAngleLayout? fa = null;
            if (ops.OfType<BoltOperation>().FirstOrDefault(b => b.Name == FlangeAngleGussetBolts && b.Parts.Contains(gusset.Id)) is { } ab
                && ops.OfType<PlateOperation>().FirstOrDefault(x => x.Id == ab.Parts[0]) is { } legA)
            {
                var v = Math.Abs(ip.Kind == PartPlane.XY ? ab.At.Y : ab.At.Z);
                fa = new FlangeAngleLayout(Math.Round(legA.Outline.Max(z => z.V) - legA.Outline.Min(z => z.V), 6), legA.Thickness, ab.Layout.Columns, ab.Layout.Gauge, ab.Layout.EndDistance, Math.Round(v - s.Width / 2, 6));
            }

            var ig = Geometry(ip, fa is null ? s : s with { Width = s.Width + 2 * fa.Leg }, il);
            return new BraceRead(brace, s, il, onSupport is null ? ig : ig with { SupportWeld = Math.Min(ig.SupportWeld, onSupport.Weld.Length) }) { FlangeAngles = fa };
        }

        var onBrace = welds.FirstOrDefault(w => w.Target == brace.Id);
        var tab = onBrace is not null && onBrace.Part != gusset.Id ? ops.OfType<PlateOperation>().FirstOrDefault(p => p.Id == onBrace.Part) : null;
        var bolts = ops.OfType<BoltOperation>().FirstOrDefault(b => b.Parts.Contains(gusset.Id) && (b.Parts.Contains(-brace.Id) || (tab is not null && b.Parts.Contains(tab.Id))));
        // Duas chapas soldadas no tubo e presas pelos mesmos parafusos: sanduíche.
        var sandwich = tab is not null && bolts is not null && welds.Count(w => w.Target == brace.Id && w.Part != gusset.Id && bolts.Parts.Contains(w.Part)) == 2;
        if ((bolts is null && onBrace is null) || bolts?.Layout.Rows > 1 || (s.Tube && bolts is not null && tab is null) || PlaneOf(model, c.Node, brace, support) is not { } p)
        {
            return null;
        }

        var l = bolts is { Layout: var g }
            ? new BraceLayout(g.Columns, g.Diameter, g.Gauge, g.EndDistance, gusset.Thickness, onBrace?.Weld.Leg ?? 0, onBrace?.Weld.Length ?? 0, onSupport?.Weld.Leg ?? 0, tab?.Thickness ?? 0, sandwich)
            : new BraceLayout(0, 0, 0, 0, gusset.Thickness, onBrace!.Weld.Leg, onBrace.Weld.Length, onSupport?.Weld.Leg ?? 0);
        // A solda no apoio pode ter ficado mais curta (cartela cortada no pé do pilar): vale a da operação.
        // shortcut: só com uma diagonal na cartela; com várias, a solda comum segue com a soma das normais, sem o momento da resultante.
        var geometry = Geometry(p, s, l) with { WeldArm = onSupport is null || ops.OfType<CutOperation>().Count(x => x.Member != support.Id) > 1 ? 0 : WeldArm(gusset, brace.Id, p) };
        return new BraceRead(brace, s, l, onSupport is null ? geometry : geometry with { SupportWeld = Math.Min(geometry.SupportWeld, onSupport.Weld.Length) });
    }

    /// <summary>
    /// Distância do centro da borda soldada da cartela (cantos dela na face do apoio) à linha da diagonal (v = 0), quando a
    /// cartela está no sistema desta diagonal; zero nos outros casos.
    /// </summary>
    private static double WeldArm(PlateOperation gusset, int brace, GussetPlane p)
    {
        var on = gusset.At.Member == brace ? gusset.Outline.Where(c => Math.Abs(c.U * p.Nu + c.V * p.Nv - p.Face) < 0.002).ToList() : [];
        if (on.Count < 2)
        {
            return 0;
        }

        var (a, b) = (on.MinBy(c => -c.U * p.Nv + c.V * p.Nu), on.MaxBy(c => -c.U * p.Nv + c.V * p.Nu));
        return Math.Abs((a.V + b.V) / 2);
    }

    /// <summary>A emenda de tubo montada por <see cref="TubeSplice"/>; nula se não for uma.</summary>
    public static SpliceRead? ReadSplice(StructuralModel model, GenericConnection c)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(c);
        var tube = model.Members.FirstOrDefault(m => m.Id == c.SupportingMember);
        var other = model.Members.FirstOrDefault(m => m.Id == c.SupportedMember);
        if (tube is null || other is null || BracingDesign.Section(tube) is not { Shape: BraceShape.CircularTube } s || other.Section.Name != tube.Section.Name)
        {
            return null;
        }

        var ops = c.Operations.Where(o => o.Enabled).ToList();
        var plates = ops.OfType<PlateOperation>().Where(p => p.At.Plane == PartPlane.YZ).ToList();
        var bolts = ops.OfType<BoltOperation>().ToList();
        var weld = ops.OfType<WeldOperation>().FirstOrDefault(w => w.TargetIsMember);
        if (plates.Count != 2 || bolts.Count < 4 || weld is null || bolts.Any(b => b.Layout.Count != 1 || !plates.All(p => b.Parts.Contains(p.Id))))
        {
            return null;
        }

        var radius = Math.Sqrt(bolts[0].At.Y * bolts[0].At.Y + bolts[0].At.Z * bolts[0].At.Z);
        var outer = plates[0].Outline.Min(q => Math.Sqrt(q.U * q.U + q.V * q.V));
        var e1 = radius - s.Width / 2;
        return new SpliceRead(tube, s, new TubeSpliceLayout(bolts.Count, bolts[0].Layout.Diameter, plates[0].Thickness, e1, outer - radius, weld.Weld.Leg));
    }

    /// <summary>
    /// Gera as ligações de contraventamento que faltam (ADR 0165): cada ponta de diagonal (cantoneira, U, barra chata ou
    /// tubo de catálogo, marcada como contraventamento ou tirante, ou inclinada entre 25° e 65°) ganha cartela na barra
    /// do nó que não é diagonal (viga I primeiro, depois pilar I, depois qualquer outra). Com <paramref name="splices"/>,
    /// nó só com dois tubos circulares alinhados do mesmo perfil ganha emenda com chapas de topo. Pé de pilar tubular no apoio ganha placa de base
    /// (<see cref="TubeBaseDesign"/>). Parafusada ou soldada
    /// pela escolha do usuário; a escolha rígida não se aplica (contraventamento é articulado). Com os esforços, cada
    /// ligação é dimensionada pela tração e pela compressão das combinações últimas.
    /// </summary>
    /// <param name="firstId">Primeiro número livre; nulo = depois das ligações do modelo.</param>
    /// <param name="gussets">Falso: sem as cartelas, para quem só quer os nós soldados (<see cref="TubeJoints.Check"/>).</param>
    public static GeneratedConnections Generate(StructuralModel model, ConnectionPreference preference, IDesignForces? forces = null, bool splices = false,
        IReadOnlySet<int>? nodes = null, int? firstId = null, bool gussets = true)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(preference);
        var next = firstId ?? model.Connections.Select(c => c.Id).DefaultIfEmpty(0).Max() + 1;
        var existing = model.Connections.SelectMany(c => new[] { c.SupportingMember, c.SupportedMember }.Concat((c as GenericConnection)?.OtherMembers ?? []).Select(m => (c.Node, m))).ToHashSet();
        var taken = model.Connections.Select(c => c.Node).ToHashSet();
        var supported = ConnectionGenerator.Bearing(model);
        var chordSplices = splices ? ChordSplices(model) : new Dictionary<int, (int A, int B)>();
        var created = new List<SteelConnection>();
        var keys = new Dictionary<int, string>();
        // Barras iguais saem com a mesma ligação, pela mais solicitada delas (João, 29/12/2026).
        var level = forces is null ? _ => ("", 0.0, 0.0) : ConnectionGroups.Axial(model, forces);
        foreach (var node in model.Nodes.OrderBy(n => n.Id).Where(n => nodes is null || nodes.Contains(n.Id)))
        {
            var here = model.Members.Where(m => m.Start.Id == node.Id || m.End.Id == node.Id).OrderBy(m => m.Id).ToList();
            if (splices && here.Count == 2 && !supported.Contains(node.Id) && !taken.Contains(node.Id)
                && BracingDesign.Section(here[0]) is { Shape: BraceShape.CircularTube } tube && here[0].Section.Name == here[1].Section.Name
                && Vector3.Dot(Direction(here[0], node.Id), Direction(here[1], node.Id)) < -0.99)
            {
                var tension = level(here[0]).Tension;
                var layout = forces is null ? BracingDesign.SpliceLadder(tube.Width).First() : BracingDesign.SizeSplice(tube.Width, tube.Thickness, tube.Area, here[0].Material, tension);
                created.Add(TubeSplice(model, next, node.Id, here[0].Id, here[1].Id, layout));
                keys[next++] = $"emenda-tubo|{here[0].Section.Name}|{layout}";
                continue;
            }

            if (splices && here.Count == 2 && !supported.Contains(node.Id) && !taken.Contains(node.Id)
                && BracingDesign.Section(here[0]) is { Shape: BraceShape.RectangularTube } box && here[0].Section.Name == here[1].Section.Name
                && Vector3.Dot(Direction(here[0], node.Id), Direction(here[1], node.Id)) < -0.99)
            {
                var tension = level(here[0]).Tension;
                var layout = forces is null ? BracingDesign.BoxSpliceLadder(box.Width).First()
                    : BracingDesign.SizeBoxSplice(box.Width, box.Depth, box.Thickness, box.Area, here[0].Material, tension);
                created.Add(BoxSplice(model, next, node.Id, here[0].Id, here[1].Id, layout));
                keys[next++] = $"emenda-tubo-ret|{here[0].Section.Name}|{layout}";
                continue;
            }

            // Linha de corrente: barras redondas atravessando a alma da terça ou longarina (contínua ou na ponta).
            var rods = here.Where(m => SagRodDesign.Diameter(m) is not null && !existing.Contains((node.Id, m.Id))).ToList();
            var carriers = here.Where(m => m.Design?.Role == MemberRole.Purlin && PurlinDesign.Section(m) is not null).ToList();
            // X de barra redonda da cobertura: no nó da viga I (tesoura), as barras chegam inclinadas e atravessam a alma dela.
            // A corrente segue ao longo da tesoura (paralela) e fica na terça.
            var limit = 0.5;
            // Na terça, a barra inclinada no plano da cobertura (diagonal do X ancorada na terça) também fura a alma.
            bool Pierce() => carriers.Count > 0 && rods.All(r => Math.Abs(Vector3.Dot(Direction(r, node.Id), Direction(carriers[0], node.Id))) < limit
                || (limit < 0.95 && Math.Abs(Vector3.Dot(Direction(r, node.Id), Direction(carriers[0], node.Id))) < 0.95
                    && Math.Abs(Vector3.Dot(Direction(r, node.Id), WebNormal(carriers[0]))) > 0.3));
            // X de parede no nó de pilar com viga I articulada: a barra na alma da viga perpendicular puxaria a ponta dela de
            // lado, e a ligação articulada não tem como segurar; vai na cartela soldada, abaixo.
            var framed = rods.Count > 0 && carriers.Count == 0 && rods.All(r => Math.Abs(Direction(r, node.Id).Z) > 0.35)
                && here.Any(m => m.Design?.Role == MemberRole.Column)
                && here.Any(m => m.Design?.Role == MemberRole.Beam && ConnectionChecks.Dimension(m, "tw") is not null && ConnectionChecks.Dimension(m, "tf") is not null
                    && !ConnectionGenerator.Rigid(m, node.Id, preference.Rigid));
            if (rods.Count > 0 && !framed)
            {
                // Banzo U formado a frio da treliça (galpão leve) serve como a alma da viga I.
                var webs = here.Where(m => m.Design?.Role is not (MemberRole.Purlin or MemberRole.Brace or MemberRole.Tie or MemberRole.Column)
                    && ((ConnectionChecks.Dimension(m, "tw") is not null && ConnectionChecks.Dimension(m, "tf") is not null)
                        || BracingDesign.Section(m) is { Shape: BraceShape.Channel } && PurlinDesign.Section(m) is not null)
                    && rods.All(r => Math.Abs(Vector3.Dot(Direction(r, node.Id), Direction(m, node.Id))) < 0.95)).ToList();
                // X de parede: sem viga no nó, a barra atravessa a alma do pilar. Também quando só há a terça, paralela demais à
                // barra para ela furar a alma (beiral do galpão de treliça de tubo).
                if (webs.Count == 0 && !Pierce())
                {
                    webs = here.Where(m => m.Design?.Role == MemberRole.Column && ConnectionChecks.Dimension(m, "tw") is not null
                        && rods.All(r => Math.Abs(Vector3.Dot(Direction(r, node.Id), Direction(m, node.Id))) < 0.95)).ToList();
                }

                // A barra precisa furar a alma: chegar com componente na normal dela (no plano da alma ela passaria rente).
                // No banzo U deitado da treliça leve (alma na horizontal), a barra da cobertura fura a aba, de mesma espessura.
                webs = webs.Where(m => rods.All(r => Math.Abs(Vector3.Dot(Direction(r, node.Id), WebNormal(m))) > 0.3
                    || (ConnectionChecks.Dimension(m, "tf") is null && Math.Abs(Vector3.Dot(Direction(r, node.Id), FlangeNormal(m))) > 0.3))).ToList();
                if (webs.Count > 0)
                {
                    (carriers, limit) = (webs, 0.95);
                }
            }

            // Alma do pilar que rasgaria sob a arruela (X de parede de prédio): também na cartela soldada.
            if (rods.Count > 0 && Pierce() && (forces is null || carriers[0].Design?.Role != MemberRole.Column || ConnectionChecks.Dimension(carriers[0], "tw") is not { } web
                || rods.All(r => SagRodDesign.MinimumWeb(SagRodDesign.Diameter(r)!.Value, level(r).Tension, ConnectionMaterials.Steel(carriers[0].Material).Fu) <= web)))
            {
                created.Add(PurlinTemplates.SagRod(model, next, node.Id, carriers[0].Id, rods.Select(r => r.Id).ToList(),
                    carriers.Skip(1).Where(m => !existing.Contains((node.Id, m.Id))).Select(m => m.Id).ToList()));
                keys[next++] = $"corrente|{rods[0].Section.Name}|{carriers[0].Section.Name}|{limit}";
                foreach (var m in rods.Concat(carriers))
                {
                    existing.Add((node.Id, m.Id));
                }
            }

            // Topo de pilarete de oitão: pilar I que acaba embaixo da viga do pórtico, contínua ou na cumeeira. Chapa soldada
            // na mesa de baixo da viga, parafusada na alma do pilarete; o pilarete recebe só o cortante do vento.
            if (!supported.Contains(node.Id)
                && here.Where(m => m.Design?.Role == MemberRole.Column && ConnectionChecks.Dimension(m, "tw") is not null && !existing.Contains((node.Id, m.Id))
                    && Direction(m, node.Id).Z < -0.9).ToList() is [var post]
                && !here.Any(m => m.Design?.Role == MemberRole.Column && Direction(m, node.Id).Z > 0.5)
                && here.Where(m => m.Design?.Role == MemberRole.Beam && ConnectionChecks.Dimension(m, "d") is not null && Math.Abs(Direction(m, node.Id).Z) < 0.5)
                    .ToList() is [var rafter, _])
            {
                var start = ConnectionDefaults.ShearPlate(model, next, node.Id, rafter.Id, post.Id);
                // Cortante e normal da ponta, com a força mínima, como a verificação: só com o cortante ela saía reprovando.
                var (shear, axial, _) = forces is null ? (0, 0, 1) : ConnectionChecks.ShearAndAxial(model, forces, start, post);
                var top = forces is null ? start : ConnectionSizing.Size(model, [start], shear, axial);
                created.Add(top);
                keys[next++] = $"pilarete|{post.Section.Name}|{rafter.Section.Name}|{(top as ShearPlateConnection)?.Plate}|{(top as ShearPlateConnection)?.Bolts}";
                existing.Add((node.Id, post.Id));
            }

            // Emenda de terça: só duas terças iguais, em linha, num nó sem apoio.
            if (!supported.Contains(node.Id) && here.Count == 2 && here.All(m => m.Design?.Role == MemberRole.Purlin && !existing.Contains((node.Id, m.Id)))
                && PurlinDesign.Section(here[0]) is { } spliced && here[0].Section.Name == here[1].Section.Name
                && Vector3.Dot(Direction(here[0], node.Id), Direction(here[1], node.Id)) < -0.99
                // A terça gravada como uma peça só passa contínua (nó onde chegava uma mão-francesa que saiu).
                && !(model.PieceOf(here[0].Id) is { } piece && piece.Members.Contains(here[1].Id)))
            {
                var layout = forces is null ? PurlinDesign.SpliceLadder(spliced).First()
                    : PurlinDesign.SizeSplice(spliced, here[0].Material, here.SelectMany(m => PurlinDesign.SpliceForces(forces, m, node.Id)).ToList());
                created.Add(PurlinTemplates.Splice(model, next, node.Id, here[0].Id, here[1].Id, layout));
                keys[next++] = $"emenda-terca|{here[0].Section.Name}|{layout}";
                continue;
            }

            // Terças formadas a frio na mesa do apoio: chapa de apoio para uma ou duas terças em linha.
            foreach (var (_, support, purlins) in PurlinTemplates.Find(model, node.Id, existing))
            {
                if (PurlinDesign.Section(purlins[0]) is not { } ps)
                {
                    // Terça I: mesa com mesa. Onde não assenta ou nenhum parafuso cabe, a proposta avisa a ponta sem ligação.
                    var rest = model.Members.First(m => m.Id == support);
                    if (PurlinTemplates.SitsOnTube(node.Id, purlins[0], rest) && FlangePurlinDesign.SizeSeat(model, forces, node.Id, purlins, rest, Reserve.Factor) is { } tee)
                    {
                        created.Add(PurlinTemplates.FlangeSeat(model, next, node.Id, support, purlins.Select(p => p.Id).ToList(), tee));
                        keys[next++] = $"terca-i-tubo|{purlins[0].Section.Name}|{rest.Section.Name}|{purlins.Count}|{tee}";
                        continue;
                    }

                    var tips = PurlinTemplates.SitsOnTips(node.Id, purlins[0], rest);
                    if (!tips && !PurlinTemplates.SitsOnFlange(model, node.Id, purlins[0], rest))
                    {
                        continue;
                    }

                    // A mesma folga da chapa de apoio (Reserve), nos máximos.
                    var ends = forces is null ? [] : purlins.Select(p => PurlinDesign.Governing(forces, p, node.Id)).ToList();
                    double Most(Func<(string Combination, double N, double VWeb, double VLat), double> of) => Reserve.Factor * ends.Select(of).DefaultIfEmpty(0).Max();
                    if (tips)
                    {
                        if (FlangePurlinDesign.SizeInfill(purlins[0], rest, Most(x => x.N), Most(x => x.VWeb), Most(x => x.VLat)) is { } infill)
                        {
                            created.Add(PurlinTemplates.FlangeInfill(model, next, node.Id, support, purlins.Select(p => p.Id).ToList(), infill));
                            keys[next++] = $"longarina-i-alma|{purlins[0].Section.Name}|{rest.Section.Name}|{purlins.Count}|{infill}";
                        }

                        continue;
                    }

                    if (FlangePurlinDesign.Size(purlins[0], rest, Most(x => x.N), Most(x => x.VWeb), Most(x => x.VLat)) is { } bolted)
                    {
                        created.Add(PurlinTemplates.FlangePurlin(model, next, node.Id, support, purlins.Select(p => p.Id).ToList(), bolted));
                        keys[next++] = $"terca-i|{purlins[0].Section.Name}|{rest.Section.Name}|{purlins.Count}|{bolted}";
                    }

                    continue;
                }

                // Mão-francesa onde a mesa inferior da tesoura I comprime no nó (momento negativo): trava essa mesa de lado.
                // Não no joelho, na cumeeira nem na ponta da tesoura (mísula e chapas de extremidade já estão na mesa inferior;
                // o nó com ligação clássica fica de fora): só onde a tesoura segue pelo nó e não chega pilar.
                if (forces is not null && model.Members.First(m => m.Id == support) is var flyOn && flyOn.Design?.Role != MemberRole.Column
                    && !here.Any(m => m.Design?.Role == MemberRole.Column) && !taken.Contains(node.Id)
                    // Diagonal de perfil no nó: a cartela dela ocupa o lugar da chapa na mesa inferior (só a barra redonda atravessa a alma).
                    && !here.Any(m => m.Design?.Role is MemberRole.Brace or MemberRole.Tie && BracingDesign.Section(m) is { Shape: not BraceShape.RoundBar })
                    && here.Count(m => m.Id != flyOn.Id && m.Section.Name == flyOn.Section.Name && Vector3.Dot(Direction(m, node.Id), Direction(flyOn, node.Id)) < -0.9) == 1
                    && PurlinTemplates.FlyGeometry(flyOn, purlins[0]).Geometry is { } fly && FlyBraceDesign.Hogging(model, forces, flyOn, node.Id) is { Moment: < 0 } hog)
                {
                    var flyLayout = FlyBraceDesign.Size(fly.Reach * Math.Sqrt(2), fly.Reach, PurlinTemplates.FlyGeometry(flyOn).H0, hog.Moment, flyOn.Length, ps.Thickness, purlins[0].Material, ps.Depth, hog.Cd, PurlinTemplates.FlyFinEdge(flyOn),
                        FlyBraceDesign.Purlins(model, purlins, node.Id));
                    created.Add(PurlinTemplates.FlyBrace(model, next, node.Id, support, purlins.Select(p => p.Id).ToList(), flyLayout));
                    keys[next++] = $"maofrancesa|{flyOn.Section.Name}|{purlins.Count}|{flyLayout}";
                }

                PurlinLayout layout;
                if (forces is null)
                {
                    layout = PurlinDesign.Ladder(ps, preference.Welded).First();
                }
                else
                {
                    // Folga para a rigidez das ligações no cálculo seguinte, como nas bases; só nos máximos, porque copiar as seções
                    // das 12 mil combinações do galpão com ponte levava 15 s.
                    const double spare = Reserve.Factor;
                    var f = purlins.Select(p => PurlinDesign.Governing(forces, p, node.Id)).Select(x => (N: spare * x.N, VWeb: spare * x.VWeb, VLat: spare * x.VLat)).ToList();
                    var moment = spare * purlins.SelectMany(p => PurlinDesign.SpliceForces(forces, p, node.Id)).Select(x => Math.Abs(x.M)).DefaultIfEmpty(0).Max();
                    // Terças contínuas no modelo (momento no apoio): transpasse, para manter a continuidade.
                    // shortcut: o transpasse sai sempre parafusado, mesmo com preferência por solda; soldar o transpasse se pedirem.
                    if (purlins.Count == 2 && moment > 1e-6)
                    {
                        var (cleat, lap, ends) = PurlinDesign.SizeLap(ps, purlins[0].Material, f.Max(x => x.N), f.Max(x => x.VWeb), f.Max(x => x.VLat), moment);
                        cleat = PurlinDesign.ForWall(model, forces, model.Members.First(m => m.Id == support), node.Id, purlins, ps, cleat, spare);
                        created.Add(PurlinTemplates.Lap(model, next, node.Id, support, purlins[0].Id, purlins[1].Id, cleat, lap, ends));
                        keys[next++] = $"transpasse|{purlins[0].Section.Name}|{cleat}|{lap}|{ends}";
                        continue;
                    }

                    layout = PurlinDesign.Size(ps, purlins[0].Material, f.Max(x => x.N), f.Max(x => x.VWeb), f.Max(x => x.VLat), preference.Welded,
                        width: PurlinTemplates.SeatWidth(model, node.Id, purlins[0], model.Members.First(m => m.Id == support)),
                        tension: spare * purlins.Max(p => PurlinDesign.Tension(forces, p, node.Id)));
                    layout = PurlinDesign.ForWall(model, forces, model.Members.First(m => m.Id == support), node.Id, purlins, ps, layout, spare);
                }

                created.Add(PurlinTemplates.Cleat(model, next, node.Id, support, purlins.Select(p => p.Id).ToList(), layout));
                keys[next++] = $"terca|{purlins[0].Section.Name}|{purlins.Count}|{layout}";
            }

            // Terça de tubo retangular sobre banzo de tubo circular ou sobre a mesa de viga I, quase perpendicular: soldada direto
            // (uma ou duas em linha). Na viga I, os filetes correm pelas paredes da terça ao longo da largura da mesa.
            var boxPurlins = here.Where(m => m.Design?.Role == MemberRole.Purlin && BracingDesign.Section(m) is { Shape: BraceShape.RectangularTube }
                && !existing.Contains((node.Id, m.Id))).ToList();
            if (boxPurlins.Count > 0 && here.Where(m => m.Design?.Role != MemberRole.Purlin
                    && (BracingDesign.Section(m) is { Shape: BraceShape.CircularTube } || ConnectionChecks.Dimension(m, "bf") is not null)
                    && Math.Abs(Vector3.Dot(Direction(m, node.Id), Direction(boxPurlins[0], node.Id))) < 0.5)
                .OrderBy(m => Math.Abs(Direction(m, node.Id).Z)).FirstOrDefault() is { } roundChord)
            {
                while (boxPurlins.Count > 0)
                {
                    var p = boxPurlins[0];
                    var mate = boxPurlins.Skip(1).FirstOrDefault(q => Vector3.Dot(Direction(q, node.Id), Direction(p, node.Id)) < -0.99 && q.Section.Name == p.Section.Name);
                    var group = mate is null ? new[] { p } : new[] { p, mate };
                    boxPurlins.RemoveAll(group.Contains);
                    var ps = BracingDesign.Section(p)!;
                    // shortcut: contato = menor lado da terça (a terça deitada com a altura na vertical); ler o giro da seção se houver terça de lado.
                    var contact = ConnectionChecks.Dimension(roundChord, "bf") ?? Math.Min(ps.Width, ps.Depth);
                    var force = forces is null ? 0 : group.Select(x => PurlinDesign.Governing(forces, x, node.Id)).Sum(f => Math.Sqrt(f.N * f.N + f.VWeb * f.VWeb + f.VLat * f.VLat));
                    var layout = new TubePurlinLayout(contact, TubePurlinDesign.WeldLeg(ConnectionChecks.Dimension(roundChord, "tf") is { } tf
                        ? TubePurlinDesign.FlangeContact(contact, ConnectionChecks.Dimension(roundChord, "tw") ?? 0, tf, ConnectionMaterials.Steel(roundChord.Material).Fy, ps.Thickness, ConnectionMaterials.Steel(p.Material).Fy)
                        : contact, ps.Thickness, force));
                    created.Add(TubePurlin(model, next, node.Id, roundChord.Id, group.Select(x => x.Id).ToList(), layout));
                    keys[next++] = $"terca-tubo|{p.Section.Name}|{roundChord.Section.Name}|{layout}";
                    foreach (var x in group)
                    {
                        existing.Add((node.Id, x.Id));
                    }
                }
            }

            // Montante tubular em pé sobre viga I ou U em pé, deitada ou inclinada até 60° (banzo de escada): só a viga, inteira
            // ou contínua, e o montante no nó. Placa parafusada quando ela cabe na mesa; senão, soldado direto na mesa.
            if (!supported.Contains(node.Id) && !taken.Contains(node.Id) && here.Count is 2 or 3
                && here.SingleOrDefault(m => BracingDesign.Section(m) is { Tube: true } && Direction(m, node.Id).Z >= 0.99
                    && m.Design?.Role is not (MemberRole.Brace or MemberRole.Tie or MemberRole.Purlin)) is { } upright
                && here.Where(m => m != upright).ToList() is var beams
                && beams.All(m => StairStringer(m) is not null && m.Section.AxisOnLocalY != SectionAxis.Y && Math.Abs(Direction(m, node.Id).Z) < Math.Sin(60 * Math.PI / 180))
                && (beams.Count == 1 || Vector3.Dot(Direction(beams[0], node.Id), Direction(beams[1], node.Id)) < -0.99))
            {
                var postSection = BracingDesign.Section(upright)!;
                var width = StairStringer(beams[0])!.Value.Width;
                var welded = RailingDesign.Ladder(postSection).First().Side > width;
                if (ConnectionChecks.Dimension(beams[0], "tf") is not { } flange || (welded && Math.Max(postSection.Width, postSection.Depth) + 2 * 0.008 > width))
                {
                    // Banzo U (ou mesa estreita demais): placa lateral parafusada na alma, se as duas linhas de parafusos couberem
                    // nela; senão, sem ligação (o montante leva momento e não vai para a cartela como diagonal).
                    if (Channel(beams[0]) is { } channel && RailingDesign.SideLadder(postSection, channel.Depth - 2 * channel.Flange).Any())
                    {
                        var clear = channel.Depth - 2 * channel.Flange;
                        var side = forces is null ? RailingDesign.SideLadder(postSection, clear).First()
                            : RailingDesign.Size(postSection, channel.Web, beams[0].Material, RailingDesign.Governing(forces, upright, node.Id), clear: clear);
                        created.Add(RailPostSide(model, next, node.Id, upright.Id, beams[0].Id, side));
                        keys[next++] = $"montante-alma|{upright.Section.Name}|{beams[0].Section.Name}|{side}";
                    }

                    continue;
                }

                var layout = forces is null ? welded ? RailPostLayout.Weld(0.005) : RailingDesign.Ladder(postSection).First()
                    : RailingDesign.Size(postSection, flange, beams[0].Material, RailingDesign.Governing(forces, upright, node.Id), welded);
                created.Add(RailPost(model, next, node.Id, upright.Id, beams[0].Id, layout));
                keys[next++] = $"montante|{upright.Section.Name}|{beams[0].Section.Name}|{layout}";
                continue;
            }

            // Pé do banzo de escada (só ele no apoio, I ou U em pé subindo de 25° a 60°, sem papel de diagonal): placa horizontal com chumbadores.
            if (supported.Contains(node.Id) && here.Count == 1 && !taken.Contains(node.Id) && here[0].Design?.Role is not (MemberRole.Brace or MemberRole.Tie or MemberRole.Column)
                && Direction(here[0], node.Id).Z is var rise && rise > Math.Sin(25 * Math.PI / 180) && rise < Math.Sin(60 * Math.PI / 180)
                && here[0].Section.AxisOnLocalY != SectionAxis.Y && StairStringer(here[0]) is { } stair)
            {
                var slope = Math.Asin(rise);
                var layout = forces is null ? StairBaseDesign.Ladder(stair.Depth, stair.Width, slope).First()
                    : StairBaseDesign.Size(stair.Depth, stair.Width, slope, TubeBaseDesign.Governing(forces, here[0], node.Id));
                created.Add(StairBase(model, next, node.Id, here[0].Id, layout));
                keys[next++] = $"pe-escada|{here[0].Section.Name}|{layout}";
                continue;
            }

            // Pé de pilar tubular: placa de base pela área efetiva (P358 cap. 7). Com outras barras no apoio (diagonais, escora),
            // a base é a do pilar, com a reação do nó inteiro, e elas seguem para a ligação delas no pilar.
            if (supported.Contains(node.Id) && !existing.Contains((node.Id, 0)) && TubeFoot(here, node.Id) is { } foot)
            {
                var column = BracingDesign.Section(foot)!;
                var layout = forces is null ? TubeBaseDesign.Ladder(column).First() : TubeBaseDesign.Size(column, TubeBaseDesign.AtSupport(model, forces, foot, node.Id));
                created.Add(TubeBase(model, next, node.Id, foot.Id, layout));
                keys[next++] = $"base-tubo|{foot.Section.Name}|{layout}";
                if (here.Count == 1)
                {
                    continue;
                }
            }

            // Pé da perna de cantoneira (torre treliçada): placa de base com a reação do nó inteiro; as diagonais do pé seguem
            // para a cartela na perna.
            if (supported.Contains(node.Id) && !existing.Contains((node.Id, 0)) && TubeFoot(here, node.Id, BraceShape.Angle) is { } angleFoot)
            {
                var leg = BracingDesign.Section(angleFoot)!;
                var layout = forces is null ? AngleBaseDesign.Ladder(leg).First() : AngleBaseDesign.Size(leg, TubeBaseDesign.AtSupport(model, forces, angleFoot, node.Id));
                created.Add(AngleBase(model, next, node.Id, angleFoot.Id, layout));
                keys[next++] = $"base-cantoneira|{angleFoot.Section.Name}|{layout}";
                if (here.Count == 1)
                {
                    continue;
                }
            }

            // Treliça de tubos (todas as barras do nó, fora as terças e as barras redondas do X da cobertura, são tubos): banzo
            // contínuo e diagonais soldadas direto nele, sem chapa. Duas diagonais do mesmo lado do banzo formam um nó K/N, três
            // um KT; as demais, nós T/Y. As barras redondas ficam com a ligação delas (na terça); antes, uma só delas no nó
            // jogava as diagonais de tubo numa cartela, que reprovava fora do plano (tesoura de tubo do galpão, 26/12).
            var frame = here.Where(m => m.Design?.Role != MemberRole.Purlin && SagRodDesign.Diameter(m) is null).ToList();
            double Leg(Member chord, Member web, double leg) => forces is null ? leg : TubeBeamDesign.WeldLeg(model, forces, chord, web, node.Id, leg);
            var through = false;
            var continuous = new HashSet<int>(); // banzo de tubo que passa pelo nó: apoio do contravento, não escora
            if (!taken.Contains(node.Id) && frame.All(m => BracingDesign.Section(m) is { Tube: true }) && frame is var round
                && round.Where(m => m.Design?.Role != MemberRole.Column && !TubeBeam(m, node.Id, model)).ToList() is var chords
                && chords.SelectMany(a => chords.Where(b => b.Id > a.Id && a.Section.Name == b.Section.Name
                    && Vector3.Dot(Direction(a, node.Id), Direction(b, node.Id)) < -Math.Cos(Kink)).Select(b => (A: a, B: b))).FirstOrDefault() is { A: not null } pair)
            {
                through = true;
                continuous = [pair.A.Id, pair.B.Id];
                var axis = Direction(pair.A, node.Id);
                var chordSection = BracingDesign.Section(pair.A)!;
                var webs = round.Where(m => m != pair.A && m != pair.B && !existing.Contains((node.Id, m.Id))
                    && Weldable(pair.A, m, node.Id) && Foot(model, m, pair.A, node.Id).Angle > 10 * Math.PI / 180).ToList();
                Vector3 Side(Member m)
                {
                    var d = Direction(m, node.Id);
                    var p = d - axis * Vector3.Dot(d, axis);
                    return p * (1 / p.Length);
                }

                var sides = new List<List<Member>>();
                foreach (var w in webs)
                {
                    var g = sides.FirstOrDefault(x => Vector3.Dot(Side(x[0]), Side(w)) > 0.99);
                    if (g is null)
                    {
                        sides.Add([w]);
                    }
                    else
                    {
                        g.Add(w);
                    }
                }

                // Contravento de tubo fora do plano da treliça, com o pé cruzando o das diagonais dela na parede do banzo: nenhuma
                // tabela cobre o nó soldado. Vai para a cartela (adiante), e ficam soldadas as do plano mais em pé.
                // Na treliça espacial os planos são igualmente inclinados, nenhum é contravento do outro: seguem soldados, com a pendência.
                // No banzo retangular, também a que fica a menos de 60° do plano de outra barra do nó (fora das tabelas 7.9 e 7.20 da EN 1993-1-8) e a
                // que divide o lado do nó com a barra redonda do X da cobertura, cuja cartela cortava o tubo soldado na face.
                bool Aside(List<Member> g) => chordSection.Shape == BraceShape.RectangularTube
                    && (webs.Any(w => Math.Abs(Vector3.Dot(Side(g[0]), Side(w))) is > 0.5001 and < 0.99)
                        || here.Any(m => SagRodDesign.Diameter(m) is not null && Vector3.Dot(Side(m), Side(g[0])) > 0.5));
                sides = [.. sides.OrderByDescending(x => Math.Abs(Side(x[0]).Z))];
                for (var i = sides.Count - 1; i > 0; i--)
                {
                    if (Math.Abs(Side(sides[0][0]).Z) - Math.Abs(Side(sides[i][0]).Z) > 0.3 && sides[i].All(m => m.Design?.Role is MemberRole.Brace or MemberRole.Tie)
                        && (sides.Take(i).SelectMany(x => x).Any(a => sides[i].Any(b => BracingDesign.FeetCross(model, node.Id, pair.A, a, b) is not null)) || Aside(sides[i])))
                    {
                        sides.RemoveAt(i);
                    }
                }

                // Diagonais do contravento no meio da escora a menos de 30° dela (módulo longo): fora do domínio do nó soldado (EN 1993-1-8,
                // tabela 7.1); vão em cartelas soldadas ao longo do tubo.
                if (pair.A.Design?.Role == MemberRole.Brace && pair.B.Design?.Role == MemberRole.Brace)
                    sides.RemoveAll(x => x.Any(w => Foot(model, w, pair.A, node.Id).Angle < 30 * Math.PI / 180));

                foreach (var g in sides.SelectMany(x => x.Count is 2 or 3 ? [x] : x.Select(w => new List<Member> { w })))
                {
                    var legs = g.Select(w =>
                    {
                        var ws = BracingDesign.Section(w)!;
                        var (_, tension, compression) = level(w);
                        return (w.Id, Leg(pair.A, w, TubeJointDesign.WeldLeg(FootWeld(w, ws, pair.A, node.Id, Foot(model, w, pair.A, node.Id).Angle), ws.Thickness, Math.Max(tension, compression))));
                    }).ToList();
                    // A emenda do banzo vai com o primeiro grupo de diagonais do nó.
                    int? joined = chordSplices.TryGetValue(node.Id, out var sp) && new[] { sp.A, sp.B }.Contains(pair.A.Id) && new[] { sp.A, sp.B }.Contains(pair.B.Id)
                        && !existing.Contains((node.Id, pair.B.Id)) ? pair.B.Id : null;
                    created.Add(TubeJoint(model, next, node.Id, pair.A.Id, legs, spliced: joined));
                    keys[next++] = $"no-tubo|{pair.A.Section.Name}|{joined is not null}|{string.Join("|", g.Zip(legs).Select(z => $"{z.First.Section.Name}|{z.Second.Item2}"))}";
                    existing.Add((node.Id, pair.B.Id));
                    foreach (var w in g)
                    {
                        existing.Add((node.Id, w.Id));
                    }
                }

                existing.Add((node.Id, pair.A.Id));
                existing.Add((node.Id, pair.B.Id));
            }

            // Canto de tesoura em tubo circular (o banzo termina no nó, sem banzo contínuo nem pilar): as outras barras são
            // soldadas no banzo, com ele prolongado e tampado; duas do mesmo lado formam um nó K/N, as demais nós T/Y.
            if (!through && !taken.Contains(node.Id) && !here.Any(m => m.Design?.Role == MemberRole.Column)
                && here.Where(m => m.Design?.Role != MemberRole.Purlin && !existing.Contains((node.Id, m.Id))).ToList() is { Count: >= 2 } corner
                && corner.All(m => BracingDesign.Section(m) is { Tube: true } && !Continues(m, node.Id, model)))
            {
                var chordEnd = corner.OrderBy(m => Math.Abs(Direction(m, node.Id).Z)).ThenByDescending(m => BracingDesign.Section(m)!.Width).ThenByDescending(m => BracingDesign.Section(m)!.Thickness).First();
                var cs = BracingDesign.Section(chordEnd)!;
                var webs = corner.Where(m => m != chordEnd).ToList();
                if (webs.All(w => Weldable(chordEnd, w, node.Id) && Angle(w, chordEnd, node.Id) >= 30 * Math.PI / 180))
                {
                    var axis = Direction(chordEnd, node.Id);
                    Vector3 Side(Member m)
                    {
                        var d = Direction(m, node.Id);
                        var p = d - axis * Vector3.Dot(d, axis);
                        return p * (1 / p.Length);
                    }

                    var sides2 = webs.GroupBy(w => webs.First(o => Vector3.Dot(Side(o), Side(w)) > 0.99).Id).Select(g => g.ToList()).ToList();
                    var cornerGroups = sides2.SelectMany(x => x.Count is 2 or 3 ? [x] : x.Select(w => new List<Member> { w })).ToList();
                    // O prolongamento e a tampa do banzo são um só (o da diagonal que pede mais), na ligação do primeiro grupo; com
                    // um em cada ligação, as tampas se cruzavam (canto da malha de baixo da treliça espacial, 26/12).
                    double Reach(List<Member> g) => Math.Ceiling(g.Max(w => BracingDesign.Section(w)!.Width / (2 * Math.Sin(Angle(w, chordEnd, node.Id))) + cs.Width / 2) / 0.010 - 1e-9) * 0.010;
                    var reach = cornerGroups.Max(Reach);
                    foreach (var g in cornerGroups)
                    {
                        var legs = g.Select(w =>
                        {
                            var ws = BracingDesign.Section(w)!;
                            var (_, tension, compression) = level(w);
                            return (w.Id, Leg(chordEnd, w, TubeJointDesign.WeldLeg(FootWeld(w, ws, chordEnd, node.Id, Angle(w, chordEnd, node.Id)), ws.Thickness, Math.Max(tension, compression))));
                        }).ToList();
                        // A diagonal assenta toda na parede: o banzo passa do nó meia largura do pé dela mais o raio dele.
                        var extend = g == cornerGroups[0] ? reach : 0;
                        created.Add(TubeJoint(model, next, node.Id, chordEnd.Id, legs, extend));
                        keys[next++] = $"canto-tubo|{chordEnd.Section.Name}|{extend}|{string.Join("|", g.Zip(legs).Select(z => $"{z.First.Section.Name}|{z.Second.Item2}"))}";
                    }

                    foreach (var m in corner)
                    {
                        existing.Add((node.Id, m.Id));
                    }
                }
            }

            // Treliça leve de U: banzo U deitado com diagonais e montantes U encaixados entre as abas, soldados nelas.
            if (!taken.Contains(node.Id))
            {
                ChannelTruss(model, forces is null ? null : level, node.Id, here, existing, created, keys, ref next);
                ChannelEnds(model, node.Id, here, existing, created, keys, ref next);
            }

            // Montante (tubo, cantoneira ou 2L) sobre pilar tubular ou I mais baixo, em linha e com outra seção (o montante de
            // ponta da treliça apoiada no topo do pilar): chapa de topo no pilar. As outras barras do nó vão para a cartela.
            if (here.FirstOrDefault(m => m.Design?.Role == MemberRole.Column && BracingDesign.Footprint(m) is { Tube: true } or { Shape: BraceShape.ISection }
                    && Direction(m, node.Id).Z <= -0.99) is { } lower
                && here.FirstOrDefault(m => m != lower && BracingDesign.Section(m) is { Tube: true } or { Shape: BraceShape.Angle or BraceShape.DoubleAngle }
                    && Direction(m, node.Id).Z >= 0.99 && m.Section.Name != lower.Section.Name) is { } upper
                && !existing.Contains((node.Id, upper.Id)))
            {
                var (cs, ps) = (BracingDesign.Footprint(lower)!, BracingDesign.Section(upper)!);
                var f = forces is null ? null : TubeBaseDesign.Governing(forces, upper, node.Id);
                var layout = TubeCapDesign.Size(cs, ps, f?.Tension ?? 0, f?.Compression ?? 0, f?.Shear ?? 0);
                created.Add(TubeCap(model, next, node.Id, lower.Id, upper.Id, layout));
                keys[next++] = $"topo-tubo|{lower.Section.Name}|{upper.Section.Name}|{layout}";
                existing.Add((node.Id, upper.Id));
            }

            // Banzo de cantoneira emendado no nó: as duas pontas vão para a chapa de nó, como as diagonais.
            var braces = here.Where(m => (!continuous.Contains(m.Id) && (IsBrace(m, node.Id, model) || IsStrut(m, node.Id, here)))
                || (chordSplices.TryGetValue(node.Id, out var cut) && (m.Id == cut.A || m.Id == cut.B) && BracingDesign.Section(m) is { Tube: false })).ToList();
            BraceLayout SizeAt(Member brace, GussetPlane plane, Member? support = null)
            {
                var s = BracingDesign.Section(brace)!;
                if (forces is null)
                {
                    return BracingDesign.Ladder(s, preference.Welded).First();
                }

                var (_, tension, compression) = level(brace);
                return BracingDesign.Size(s, l => Geometry(plane, s, l), brace.Material, tension, compression, preference.Welded,
                    support is null ? default : MinimumForce.Ends(model, forces, brace, node.Id, GussetNormal(model, node.Id, brace, support)),
                    BracingDesign.MaxGusset(model, brace, support, node.Id));
            }

            // Cruzamento em X: só quatro diagonais no nó, em duas retas, no mesmo plano.
            if (!supported.Contains(node.Id) && here.Count == 4 && braces.Count == 4 && !braces.Any(b => existing.Contains((node.Id, b.Id))) && IsCrossing(braces, node.Id))
            {
                var ids = braces.Select(b => b.Id).ToList();
                var x = braces.Select(b => (b.Id, Layout: SizeAt(b, PlaneOf(model, node.Id, b, model.Members.First(m => m.Id == Reference(model, node.Id, b.Id, ids)))!))).ToList();
                x = ThickerPlate(model, forces, next, node.Id, x);
                created.Add(Crossing(model, next, node.Id, x));
                keys[next++] = $"cruzamento|{string.Join("|", braces.Zip(x).Select(z => $"{z.First.Section.Name}|{z.Second.Layout}"))}";
                continue;
            }

            // Nó sem barra de apoio (canto da treliça: ponta do banzo, montante e diagonal, todas de cantoneira): chapa de nó
            // com todas parafusadas ou soldadas nela, como no cruzamento.
            // Banzo emendado no nó com barras fora do plano da treliça (contravento da cobertura na cumeeira): a chapa de nó leva
            // só as do plano do banzo, e as de fora vão em cartela no banzo.
            var cutChords = chordSplices.TryGetValue(node.Id, out var cutHere) ? braces.Where(b => b.Id == cutHere.A || b.Id == cutHere.B).ToList() : [];
            var plate = cutChords.Count == 2 && !Coplanar(braces, node.Id) && Coplanar(cutChords, node.Id)
                ? braces.Where(b => cutChords.Contains(b) || Coplanar([.. cutChords, b], node.Id)).ToList()
                : braces;
            if (!supported.Contains(node.Id) && plate.Count >= 2 && here.Where(m => m.Design?.Role != MemberRole.Purlin).All(braces.Contains)
                && !plate.Any(b => existing.Contains((node.Id, b.Id))) && Coplanar(plate, node.Id))
            {
                var ids = plate.Select(b => b.Id).ToList();
                var x = plate.Select(b => (b.Id, Layout: SizeAt(b, PlaneOf(model, node.Id, b, model.Members.First(m => m.Id == Reference(model, node.Id, b.Id, ids)))!))).ToList();
                x = ThickerPlate(model, forces, next, node.Id, x);
                created.Add(Crossing(model, next, node.Id, x));
                keys[next++] = $"chapa-no|{string.Join("|", plate.Zip(x).Select(z => $"{z.First.Section.Name}|{z.Second.Layout}"))}";
                if (plate.Count == braces.Count)
                {
                    continue;
                }

                foreach (var b in plate)
                {
                    existing.Add((node.Id, b.Id));
                }

                braces = [.. braces.Except(plate), .. cutChords];
            }

            var sized = new List<(Member Brace, Member Support, BraceLayout Layout)>();
            foreach (var brace in braces)
            {
                if (existing.Contains((node.Id, brace.Id)))
                {
                    continue;
                }

                // O apoio cujo plano com a diagonal contém outra barra do nó (o painel do contraventamento: pilar e escora na
                // parede, viga e escora na cobertura) vem antes; senão a diagonal de parede iria para a viga do beiral.
                // Tirante (redondo) não apoia cartela: com o banzo de tubo afinado pela troca, a cartela ia para ele (solda NaN).
                var choice = here.Except(braces.Except(cutChords)).Where(m => m != brace && m.Design?.Role is not (MemberRole.Purlin or MemberRole.Tie))
                    .Where(m => !TubeBeam(brace, node.Id, model) || Upright(m, node.Id))
                    .Select(m => (Member: m, Plane: PlaneOf(model, node.Id, brace, m)))
                    .Where(x => x.Plane is not null)
                    .OrderByDescending(x => Panel(here, brace, x.Member, node.Id))
                    .ThenBy(x => Rank(x.Member, node.Id))
                    .FirstOrDefault();
                // Mão-francesa modelada entre a terça e a tesoura: na ponta da terça só há terças. A cantoneira vai direto na
                // alma quando a aba deita nela; senão (terça girada com a cobertura), na cartela soldada na terça.
                if (choice.Member is null && here.Where(m => m != brace).All(m => m.Design?.Role == MemberRole.Purlin))
                {
                    choice = here.Where(m => m != brace).Select(m => (Member: m, Plane: PlaneOf(model, node.Id, brace, m))).Where(x => x.Plane is not null)
                        .OrderByDescending(x => FlangeOf(model, node.Id, brace, x.Member) is not null).FirstOrDefault();
                }

                if (choice.Member is null)
                {
                    continue;
                }

                // Cantoneira ou chata no plano da mesa do apoio: parafusada direto, se a furação couber na mesa.
                if (!preference.Welded && BracingDesign.Section(brace) is { Shape: BraceShape.Angle or BraceShape.Flat } bs
                    && FlangeOf(model, node.Id, brace, choice.Member) is { } flange)
                {
                    var (_, tension, compression) = level(brace);
                    var direct = BracingDesign.Ladder(bs, false).Where(l => FitsFlange(l, flange.Width, flange.Sin))
                        .FirstOrDefault(l => BracingDesign.CheckDirect(bs, l, flange.Thickness, choice.Member.Material, brace.Material, tension, compression,
                            thin: BracingDesign.ThinSupport(choice.Member)).Verdict!.Ok);
                    if (direct is not null)
                    {
                        created.Add(Direct(model, next, node.Id, brace.Id, choice.Member.Id, direct));
                        keys[next++] = $"direta|{brace.Section.Name}|{choice.Member.Section.Name}|{direct}";
                        continue;
                    }
                }

                sized.Add((brace, choice.Member, SizeAt(brace, choice.Plane!, choice.Member)));
            }

            // Diagonais no mesmo apoio, no mesmo plano e do mesmo lado dele dividem uma cartela (o sinal da normal diz o lado).
            var shared = new List<List<(Member Brace, Member Support, BraceLayout Layout)>>();
            foreach (var x in sized)
            {
                var normal = Normal(x.Brace, x.Support, node.Id);
                var group = shared.FirstOrDefault(g => g[0].Support.Id == x.Support.Id && Vector3.Dot(Normal(g[0].Brace, g[0].Support, node.Id), normal) > 0.99);
                if (group is null)
                {
                    shared.Add([x]);
                }
                else
                {
                    group.Add(x);
                }
            }

            // Um rasgo só por nó, e sem cartela do outro lado do banzo, onde a ponta da passante ficaria.
            bool CanPierce(List<(Member Brace, Member Support, BraceLayout Layout)> g) =>
                !created.OfType<GenericConnection>().Any(c => c.Node == node.Id && Through(c, c.SupportingMember))
                && !shared.Any(o => o != g && Vector3.Dot(Outward(o[0]), Outward(g[0])) < -0.9);
            Vector3 Outward((Member Brace, Member Support, BraceLayout Layout) x)
            {
                var (d, axis) = (Direction(x.Brace, node.Id), Direction(x.Support, node.Id));
                return (d - axis * Vector3.Dot(d, axis)).Normalized();
            }

            foreach (var g in gussets ? shared : [])
            {
                // Perna de cantoneira (torre): chapa aparafusada na aba da perna, pela resultante das barras.
                BoltGroup? legBolts = null;
                if (LegLap(model, node.Id, g[0].Brace, g[0].Support, g.Max(x => x.Layout.Gusset)) is { } lap)
                {
                    var bars = g.Select(x => (Direction(x.Brace, node.Id), level(x.Brace) is var f ? Math.Max(f.Tension, f.Compression) : 0)).ToList();
                    legBolts = BracingDesign.SizeLegBolts(g.Max(x => x.Layout.Gusset), lap.Thickness, lap.To - lap.From, g[0].Support.Material, BracingDesign.Resultant(bars));
                }

                var gusset = Gusset(model, next, node.Id, g[0].Support.Id, g.Select(x => (x.Brace.Id, x.Layout)).ToList(), legBolts);
                // Fora do pé do pilar, a parede do tubo governa antes da solda e tem saída própria, abaixo.
                if (forces is not null && legBolts is null && (BracingDesign.Section(g[0].Support) is not { Tube: true }
                    || ConnectionGenerator.Bearing(model).Contains(node.Id) && Direction(g[0].Support, node.Id).Z >= Math.Cos(25 * Math.PI / 180)))
                {
                    gusset = StrongerWeld(model, forces, gusset, next, node.Id, g);
                }

                if (forces is not null && legBolts is null && BracingDesign.Section(g[0].Support) is { Tube: true })
                {
                    gusset = LongerOnTube(model, forces, gusset, next, node.Id, g[0].Support.Id, pierce: CanPierce(g));
                }

                if (forces is not null && legBolts is null)
                {
                    gusset = Thicker(model, forces, gusset, next, node.Id, g);
                }

                created.Add(gusset);
                keys[next++] = $"cartela{(Through(gusset, g[0].Support.Id) ? " passante" : "")}|{g[0].Support.Section.Name}|{legBolts}|{string.Join("|", g.Select(x => $"{x.Brace.Section.Name}|{x.Layout}"))}";
            }
        }

        NotchCaps(model, created, keys);
        var groups = created.GroupBy(c => keys[c.Id]).Select(g => (IReadOnlyList<int>)g.Select(c => c.Id).ToList()).ToList();
        return new GeneratedConnections(created, groups);
    }

    /// <summary>
    /// A chapa de topo (<see cref="TubeCap"/>) passa do pilar; a chapa de outra ligação do mesmo nó que cruza a borda dela
    /// (a cartela do banzo, soldada na face do pilar) ganha um entalhe na chapa de topo, com 2 mm de folga de cada lado.
    /// </summary>
    private static void NotchCaps(StructuralModel model, List<SteelConnection> created, Dictionary<int, string> keys)
    {
        const double gap = 0.002;
        for (var i = 0; i < created.Count; i++)
        {
            if (created[i] is not GenericConnection { Template: nameof(TubeCap) } cap || cap.Operations.OfType<PlateOperation>().FirstOrDefault() is not { } top)
            {
                continue;
            }

            var f = ConnectionGeometry.Frame(model, cap.Node, top.At);
            var half = top.Width / 2;
            var notches = new List<(double U0, double U1, double V0, double V1)>();
            foreach (var other in created.OfType<GenericConnection>().Where(c => c.Node == cap.Node && c != cap))
            {
                foreach (var solid in ConnectionGeometry.Plates(model, other))
                {
                    var q = solid.Faces.SelectMany(x => x).Select(p => p - f.Origin)
                        .Select(p => (U: Vector3.Dot(p, f.U), V: Vector3.Dot(p, f.V), N: Vector3.Dot(p, f.N))).ToList();
                    var (u0, u1, v0, v1) = (q.Min(x => x.U), q.Max(x => x.U), q.Min(x => x.V), q.Max(x => x.V));
                    const double touch = 0.001;
                    if (q.Max(x => x.N) <= touch || q.Min(x => x.N) >= top.Thickness - touch
                        || u1 <= -half + touch || u0 >= half - touch || v1 <= -half + touch || v0 >= half - touch)
                    {
                        continue;
                    }

                    notches.Add((Math.Max(u0 - gap, -half), Math.Min(u1 + gap, half), Math.Max(v0 - gap, -half), Math.Min(v1 + gap, half)));
                }
            }

            if (notches.Count == 0)
            {
                continue;
            }

            var notched = top with { Outline = Notched(half, notches), Shape = PlateShape.Polygon };
            created[i] = new GenericConnection(cap.Id, cap.Node, cap.SupportingMember, cap.SupportedMember, cap.Face,
                cap.Operations.Select(o => o.Id == top.Id ? notched : o).ToList(), cap.OtherMembers) { MemberModels = cap.MemberModels, Template = cap.Template };
            keys[cap.Id] += "|entalhe|" + string.Join("|", notches.Select(n => $"{n.U0:F3},{n.U1:F3},{n.V0:F3},{n.V1:F3}"));
        }
    }

    /// <summary>Quadrado de meia largura <paramref name="half"/>, anti-horário, com os entalhes que chegam a uma borda (os outros ficam de fora).</summary>
    private static IReadOnlyList<(double U, double V)> Notched(double half, IReadOnlyList<(double U0, double U1, double V0, double V1)> notches)
    {
        var e = 1e-9;
        // Lados anti-horários: baixo (v = −h), direita (u = h), cima (v = h), esquerda (u = −h); em cada um, os entalhes que o tocam, na ordem do percurso.
        var points = new List<(double U, double V)>();
        points.Add((-half, -half));
        foreach (var n in notches.Where(n => n.V0 <= -half + e).OrderBy(n => n.U0))
        {
            points.AddRange([(n.U0, -half), (n.U0, n.V1), (n.U1, n.V1), (n.U1, -half)]);
        }

        points.Add((half, -half));
        foreach (var n in notches.Where(n => n.U1 >= half - e && n.V0 > -half + e).OrderBy(n => n.V0))
        {
            points.AddRange([(half, n.V0), (n.U0, n.V0), (n.U0, n.V1), (half, n.V1)]);
        }

        points.Add((half, half));
        foreach (var n in notches.Where(n => n.V1 >= half - e && n.V0 > -half + e && n.U1 < half - e).OrderByDescending(n => n.U1))
        {
            points.AddRange([(n.U1, half), (n.U1, n.V0), (n.U0, n.V0), (n.U0, half)]);
        }

        points.Add((-half, half));
        foreach (var n in notches.Where(n => n.U0 <= -half + e && n.V0 > -half + e && n.V1 < half - e && n.U1 < half - e).OrderByDescending(n => n.V1))
        {
            points.AddRange([(-half, n.V1), (n.U1, n.V1), (n.U1, n.V0), (-half, n.V0)]);
        }

        return points;
    }

    /// <summary>
    /// Cartela soldada na face de um tubo (banzo ou pilar): se a parede dele não aguenta a cartela
    /// (<see cref="BracingDesign.ChordWall"/>), a cartela cresce ao longo do tubo, de 25 em 25 mm, até a parede passar ou
    /// até 4 vezes a face (o limite de η da tabela 7.5) e metade da barra; no tubo circular, depois disso, a cartela atravessa
    /// o tubo. Fica a primeira que passa; senão, a mais longa, e a verificação
    /// propõe a saída (<see cref="TubeJoints.WallProposal"/>).
    /// </summary>
    private static GenericConnection LongerOnTube(StructuralModel model, IDesignForces forces, GenericConnection gusset, int id, int node, int support, bool pierce)
    {
        var reads = ReadAll(model, gusset);
        var braces = reads.Select(r => r.Brace).ToList();
        if (BracingDesign.ChordWall(model, forces, gusset, braces) is not { Verdict.Ok: false })
        {
            return gusset;
        }

        var cs = BracingDesign.Section(model.Members.First(m => m.Id == support))!;
        var face = Math.Max(cs.Width, Breadth(cs));
        var start = gusset.Operations.OfType<WeldOperation>().First(w => w.TargetIsMember && w.Target == support).Weld.Length;
        var tube = model.Members.First(m => m.Id == support);
        var longest = gusset;
        for (var h = Math.Floor(start / 0.025 + 1e-9) * 0.025 + 0.025; h <= Math.Min(4 * face, tube.Length / 2) + 1e-9; h += 0.025)
        {
            longest = Gusset(model, id, node, support, reads.Select(r => (r.Brace.Id, r.Layout)).ToList(), minFace: h);
            if (BracingDesign.ChordWall(model, forces, longest, braces) is { Verdict.Ok: true })
            {
                return longest;
            }
        }

        // Tubo circular: a cartela passante, que mobiliza as duas paredes, da menor para a maior.
        for (var h = start; pierce && cs.Shape == BraceShape.CircularTube && h <= Math.Max(start, Math.Min(2.5 * face, tube.Length / 2)) + 1e-9; h += 0.025)
        {
            // Parafusada, a cartela de chapa simples no rasgo sai do eixo do banzo; com uma chapa de cada lado, fica nele.
            var pierced = Gusset(model, id, node, support, reads.Select(r => (r.Brace.Id, r.Layout with { Sandwich = !r.Layout.Welded })).ToList(), minFace: h, through: true);
            if (BracingDesign.ChordWall(model, forces, pierced, braces) is { Verdict.Ok: true })
            {
                return pierced;
            }
        }

        // Nenhuma passa: fica a mais longa, que deixa a saída proposta (reforço, tubo mais grosso) mais leve.
        return longest;
    }

    /// <summary>
    /// Chapa de nó sem apoio cuja seção entre as barras em linha não passa (<see cref="BracingDesign.PlateSection"/>): engrossa
    /// até 25 mm; se nem assim, fica a de partida, e a verificação mostra a falha.
    /// </summary>
    private static List<(int Id, BraceLayout Layout)> ThickerPlate(StructuralModel model, IDesignForces? forces, int id, int node, List<(int Id, BraceLayout Layout)> bars)
    {
        if (forces is null)
        {
            return bars;
        }

        var members = bars.Select(b => model.Members.First(m => m.Id == b.Id)).ToList();
        var t0 = bars.Max(b => b.Layout.Gusset);
        foreach (var t in new[] { t0, 0.0095, 0.0125, 0.016, 0.019, 0.0224, 0.025 }.Where(t => t >= t0).Distinct())
        {
            var trial = bars.Select(b => (b.Id, b.Layout with { Gusset = t })).ToList();
            if (BracingDesign.PlateSection(model, forces, Crossing(model, id, node, trial), members) is not { Verdict.Ok: false })
            {
                return t == t0 ? bars : trial;
            }
        }

        return bars;
    }

    /// <summary>
    /// Cartela que reprova (em geral fora do plano: o banzo da tesoura da ponta leva ao pilar o vento do oitão): engrossa
    /// até 25 mm, nos degraus da escada; fica a primeira que passa, senão a de partida, e a verificação mostra a falha.
    /// </summary>
    private static GenericConnection Thicker(StructuralModel model, IDesignForces forces, GenericConnection gusset, int id, int node,
        IReadOnlyList<(Member Brace, Member Support, BraceLayout Layout)> g)
    {
        static bool Ok(Reacao.Codes.Trail.CalcStep? trail) => trail is null || trail.All().All(x => x.Verdict is not { Ok: false });
        if (Ok(BracingDesign.Governing(model, forces, gusset)?.Trail))
        {
            return gusset;
        }

        var reads = ReadAll(model, gusset);
        var t0 = reads.Max(r => r.Layout.Gusset);
        // No tubo, a cartela já cresceu (ou atravessou) pela parede dele: engrossar não pode desfazer isso.
        var support = g[0].Support;
        var face = BracingDesign.Section(support) is { Tube: true } && gusset.Operations.OfType<WeldOperation>().FirstOrDefault(w => w.TargetIsMember && w.Target == support.Id) is { } edge
            ? edge.Weld.Length : 0;
        foreach (var t in new[] { 0.0095, 0.0125, 0.016, 0.019, 0.0224, 0.025 }.Where(t => t > t0 + 1e-9))
        {
            var trial = Gusset(model, id, node, g[0].Support.Id, reads.Select(r => (r.Brace.Id, r.Layout with { Gusset = t })).ToList(),
                minFace: face, through: Through(gusset, support.Id));
            if (Ok(BracingDesign.Governing(model, forces, trial)?.Trail))
            {
                return trial;
            }
        }

        return gusset;
    }

    /// <summary>
    /// Solda da cartela montada no apoio: no pé do pilar a cartela é cortada no nível do nó e a solda fica só com o trecho de
    /// cima; na viga com a diagonal de um lado só, ela leva também o momento N·e. Se essa solda não passar, a perna cresce de 1 em 1 mm até a espessura da
    /// cartela e, depois, a cartela engrossa (até 25 mm), na ligação já cortada.
    /// </summary>
    private static GenericConnection StrongerWeld(StructuralModel model, IDesignForces forces, GenericConnection gusset, int id, int node,
        IReadOnlyList<(Member Brace, Member Support, BraceLayout Layout)> g)
    {
        static bool WeldOk(Reacao.Codes.Trail.CalcStep? trail) => trail is not null && trail.All().Where(x => x.Title.StartsWith("Solda da cartela no apoio", StringComparison.Ordinal)).All(x => x.Verdict is not { Ok: false });
        if (WeldOk(BracingDesign.Governing(model, forces, gusset)?.Trail))
        {
            return gusset;
        }

        var t0 = g.Max(x => x.Layout.Gusset);
        foreach (var t in new[] { t0, 0.016, 0.019, 0.0224, 0.025 }.Where(t => t >= t0 - 1e-9).Distinct())
        {
            var start = Math.Max(g.Max(x => x.Layout.SupportWeldLeg), 0.006);
            for (var leg = start; leg <= t + 1e-9; leg += 0.001)
            {
                var trial = Gusset(model, id, node, g[0].Support.Id, g.Select(x => (x.Brace.Id, x.Layout with { Gusset = t, SupportWeldLeg = leg })).ToList());
                if (WeldOk(BracingDesign.Governing(model, forces, trial)?.Trail))
                {
                    return trial;
                }
            }
        }

        return gusset;
    }

    /// <summary>
    /// O pilar tubular que apoia no nó: a única barra em pé (até 25° da vertical) ou, com mais de uma, a única marcada como
    /// pilar. Diagonal quase vertical ao lado de outras barras não conta.
    /// </summary>
    private static Member? TubeFoot(IReadOnlyList<Member> here, int node, BraceShape? shape = null)
    {
        var upright = here.Where(m => Math.Abs(Direction(m, node).Z) >= Math.Cos(25 * Math.PI / 180)
            && (here.Count == 1 || m.Design?.Role is not (MemberRole.Brace or MemberRole.Tie))).ToList();
        if (upright.Count > 1)
        {
            upright = upright.Where(m => m.Design?.Role == MemberRole.Column).ToList();
        }

        return upright is [var foot] && BracingDesign.Section(foot) is { } s && (shape is null ? s.Tube : s.Shape == shape) ? foot : null;
    }

    /// <summary>Diagonal: perfil aceito, não terça, e marcada como contraventamento ou tirante, ou inclinada entre 25° e 65°.</summary>
    private static bool IsBrace(Member m, int node, StructuralModel model)
    {
        if (m.Design?.Role == MemberRole.Purlin || BracingDesign.Section(m) is null)
        {
            return false;
        }

        var z = Math.Abs(Direction(m, node).Z);
        // Barra inclinada marcada como viga (banzo de escada) não é diagonal.
        return m.Design?.Role is MemberRole.Brace or MemberRole.Tie || (m.Design?.Role != MemberRole.Beam && z > Math.Sin(25 * Math.PI / 180) && z < Math.Cos(25 * Math.PI / 180))
            // Barra de treliça (rotulada) que termina no nó: só esforço normal.
            || (m.Behavior == MemberBehavior.Truss && m.Design?.Role != MemberRole.Column && !Continues(m, node, model))
            // Banzo de treliça em cantoneira que termina no nó (no pilar): só esforço normal, vai para a cartela como diagonal.
            || (m.Design?.Role != MemberRole.Column && BracingDesign.Section(m) is { Shape: BraceShape.Angle or BraceShape.DoubleAngle } && !Continues(m, node, model))
            // Banzo de treliça de tubo que termina no nó (no pilar), com diagonal tubular num dos seus nós: idem.
            || (m.Design?.Role != MemberRole.Column && BracingDesign.Section(m) is { Tube: true } && !Continues(m, node, model) && new[] { m.Start.Id, m.End.Id }.Any(k =>
                model.Members.Any(o => o != m && (o.Start.Id == k || o.End.Id == k) && o.Design?.Role != MemberRole.Column
                    && BracingDesign.Section(o) is { Tube: true } && Math.Abs(Direction(o, k).Z) < Math.Cos(25 * Math.PI / 180)
                    && Angle(o, m, k) > 25 * Math.PI / 180)))
            || TubeBeam(m, node, model);
    }

    /// <summary>Viga de tubo articulada que termina num pilar: chapa no rasgo dela, na cartela em pé do pilar, que leva também a cortante.</summary>
    internal static bool TubeBeam(Member m, int node, StructuralModel model) =>
        m.Design?.Role == MemberRole.Beam && Math.Abs(Direction(m, node).Z) <= Math.Sin(25 * Math.PI / 180) && BracingDesign.Section(m) is { Tube: true }
        && ConnectionGenerator.Strong(m, node) is 0.0
        && model.Members.Any(o => (o.Start.Id == node || o.End.Id == node) && Upright(o, node));

    private static bool Upright(Member m, int node) => m.Design?.Role == MemberRole.Column && Math.Abs(Direction(m, node).Z) >= Math.Cos(25 * Math.PI / 180);

    /// <summary>
    /// A barra segue do outro lado do nó (outra barra da mesma seção, em linha ou dobrando até <see cref="Kink"/>): é o
    /// banzo contínuo, não uma ponta. A dobra cobre o banzo curvo ou poligonal da treliça (Warren e Pratt com alturas
    /// diferentes); a cumeeira mais inclinada fica como duas pontas.
    /// </summary>
    // Pilar que segue pelo nó (acima e abaixo): o banzo deitado dos dois lados termina na face dele, mesmo em linha.
    private static bool Continues(Member m, int node, StructuralModel model) =>
        !TubeBeam(m, node, model) && model.Members.Any(o => o != m && (o.Start.Id == node || o.End.Id == node) && o.Section.Name == m.Section.Name
            && Vector3.Dot(Direction(o, node), Direction(m, node)) < -Math.Cos(Kink))
        && !(Math.Abs(Direction(m, node).Z) < Math.Cos(25 * Math.PI / 180) && ColumnThrough(model, node));

    private static bool ColumnThrough(StructuralModel model, int node)
    {
        var up = model.Members.Where(o => (o.Start.Id == node || o.End.Id == node) && o.Design?.Role == MemberRole.Column
            && Math.Abs(Direction(o, node).Z) >= Math.Cos(25 * Math.PI / 180)).ToList();
        return up.Any(a => up.Any(b => Vector3.Dot(Direction(a, node), Direction(b, node)) < -0.99));
    }

    /// <summary>Maior dobra do banzo contínuo num nó (rad).</summary>
    public const double Kink = 20 * Math.PI / 180;

    /// <summary>
    /// Escora de contraventamento: tubo deitado (não pilar) num nó onde chega diagonal de contraventamento, como a escora
    /// de beiral. Vai para a cartela como as diagonais (só esforço normal).
    /// </summary>
    private static bool IsStrut(Member m, int node, IReadOnlyList<Member> here) =>
        m.Design?.Role is not (MemberRole.Column or MemberRole.Purlin) && BracingDesign.Section(m) is { Tube: true }
        && Math.Abs(Direction(m, node).Z) <= Math.Sin(25 * Math.PI / 180)
        && here.Any(o => o != m && o.Design?.Role is MemberRole.Brace or MemberRole.Tie);

    /// <summary>Preferência do apoio: viga I, pilar I, outra barra I, qualquer outra.</summary>
    private static int Rank(Member m, int node)
    {
        if (ConnectionChecks.Dimension(m, "d") is null)
        {
            return 3;
        }

        var z = Math.Abs(Direction(m, node).Z);
        return z <= Math.Sin(25 * Math.PI / 180) ? 0 : z >= Math.Cos(25 * Math.PI / 180) ? 1 : 2;
    }

    /// <summary>Quatro barras em duas retas que se cruzam no nó, todas no mesmo plano.</summary>
    private static bool IsCrossing(IReadOnlyList<Member> braces, int node)
    {
        var d = braces.Select(b => Direction(b, node)).ToList();
        var other = d.FirstOrDefault(x => Math.Abs(Vector3.Dot(x, d[0])) < 0.99);
        if (other == default)
        {
            return false;
        }

        var n = Vector3.Cross(d[0], other);
        n *= 1 / n.Length;
        return d.All(x => d.Any(y => Vector3.Dot(x, y) < -0.99) && Math.Abs(Vector3.Dot(x, n)) < 0.01);
    }

    /// <summary>
    /// A parte livre da aba da perna de cantoneira simples <paramref name="support"/> que fica no plano da cartela da
    /// diagonal, como faixa [From, To] ao longo da normal do plano (a mesma medida de <see cref="GussetPlane.Face"/>), fora
    /// a espessura da outra aba; e a espessura. Nula se o apoio não for cantoneira simples ou nenhuma aba estiver no plano.
    /// </summary>
    /// <param name="plate">Espessura da chapa: a faixa começa depois da chapa da outra aba, e o afastamento (Offset, como
    /// em GussetOffset) põe a chapa na face interna da aba.</param>
    internal static (double From, double To, double Thickness, double Offset)? LegLap(StructuralModel model, int node, Member brace, Member support, double plate)
    {
        if (BracingDesign.Section(support) is not { Shape: BraceShape.Angle } s || support.Section.Bounds is not { } b
            || PlaneOf(model, node, brace, support) is not { } p)
        {
            return null;
        }

        var f = ConnectionGeometry.Frame(model, node, Place(p, brace.Id, 0, 0, 0));
        var n3 = f.U * p.Nu + f.V * p.Nv;
        var r = support.LocalAxes();
        var (ys, zs) = (new Vector3(r[1, 0], r[1, 1], r[1, 2]), new Vector3(r[2, 0], r[2, 1], r[2, 2]));
        // Aba no plano: a normal da chapa é a normal da aba. O vértice fica em (y_min, z_min) do contorno.
        // Faixa livre: depois da espessura da outra aba e da chapa encostada nela (folga de 2 mm).
        // Perna inclinada (torre afunilada): a borda da chapa acompanha a perna e a outra chapa fica no prumo, então elas se
        // aproximam ao longo da altura da chapa; no topo, onde a perna acaba, a chapa fica inteira para um lado do nó.
        // shortcut: altura da chapa de 170 mm (3 parafusos); ler a altura real se pernas com mais parafusos no topo se cruzarem.
        var leg = Direction(support, node);
        var across = Vector3.Cross(f.N, new Vector3(0, 0, 1));
        var slope = Math.Abs(leg.Z) > 0.9 && across.Length > 0.9 ? Math.Abs(Vector3.Dot(leg, across)) / across.Length / Math.Abs(leg.Z) : 0;
        var start = s.Thickness + plate + 0.002 + slope * (ColumnThrough(model, node) ? 0.085 : 0.170);
        (double Lo, double Hi, double Sign, double Inner, double Out)? range = Math.Abs(Vector3.Dot(f.N, zs)) > 0.99
            ? (b.YMin + start, b.YMax, Math.Sign(Vector3.Dot(n3, ys)), b.ZMin + s.Thickness, Math.Sign(Vector3.Dot(f.N, zs)))
            : Math.Abs(Vector3.Dot(f.N, ys)) > 0.99 ? (b.ZMin + start, b.ZMax, Math.Sign(Vector3.Dot(n3, zs)), b.YMin + s.Thickness, Math.Sign(Vector3.Dot(f.N, ys)))
            : null;
        if (range is not { } x)
        {
            return null;
        }

        // A chapa ocupa [o, o + t] na normal; a face interna da aba está em Out·Inner, com a aba do lado do vértice.
        var offset = x.Out > 0 ? x.Inner : -x.Inner - plate;
        return x.Sign >= 0 ? (x.Lo, x.Hi, s.Thickness, offset) : (-x.Hi, -x.Lo, s.Thickness, offset);
    }

    /// <summary>
    /// Excentricidade da chapa de nó na perna de cantoneira: distância do plano médio da chapa ao centroide da perna, ao longo
    /// da normal da chapa, e o momento de inércia e a distância à fibra mais afastada da perna em torno do eixo paralelo à aba
    /// encostada (o eixo do momento que a força da chapa ao longo da perna dá). Nula nos mesmos casos de <see cref="LegLap"/>.
    /// </summary>
    internal static (double Eccentricity, double Inertia, double Fiber)? LegBending(StructuralModel model, int node, Member brace, Member support, double plate)
    {
        if (LegLap(model, node, brace, support, plate) is not { } lap || support.Section.Bounds is not { } b || PlaneOf(model, node, brace, support) is not { } p)
        {
            return null;
        }

        var f = ConnectionGeometry.Frame(model, node, Place(p, brace.Id, 0, 0, 0));
        var r = support.LocalAxes();
        var zs = new Vector3(r[2, 0], r[2, 1], r[2, 2]);
        // Normal da chapa no z local: flexão em torno do y local (I_y, fibra em z); senão em torno do z local.
        var onZ = Math.Abs(Vector3.Dot(f.N, zs)) > 0.99;
        return (Math.Abs(lap.Offset + plate / 2), onZ ? support.Section.InertiaY : support.Section.InertiaZ,
            onZ ? Math.Max(Math.Abs(b.ZMin), Math.Abs(b.ZMax)) : Math.Max(Math.Abs(b.YMin), Math.Abs(b.YMax)));
    }

    /// <summary>Os parafusos da chapa na perna de cantoneira (chapa e −perna), se a cartela for aparafusada nela.</summary>
    public static BoltOperation? LegBoltsOf(GenericConnection c) =>
        c.Operations.OfType<BoltOperation>().FirstOrDefault(b => b.Enabled && b.Name != CleatBoltsName && b.Parts.Count == 2 && b.Parts.Contains(-c.SupportingMember) && b.Parts.Any(x => x > 0));

    /// <summary>
    /// A cantoneira de apoio de <see cref="AngleCleat"/>: medidas, aba no plano da diagonal (<c>Gusset</c>), espessura e o dorso
    /// (<c>Back</c>, posição do dorso ao longo da normal da cartela); nula se a ligação não tiver uma.
    /// </summary>
    public static (CleatLayout Layout, int Gusset, double Thickness, double Back)? ReadCleat(GenericConnection c)
    {
        ArgumentNullException.ThrowIfNull(c);
        var ops = c.Operations.Where(o => o.Enabled).ToList();
        if (ops.OfType<BoltOperation>().FirstOrDefault(b => b.Name == CleatBoltsName && b.Parts.Count == 2 && b.Parts.Contains(-c.SupportingMember)) is not { } bolts
            || ops.OfType<PlateOperation>().FirstOrDefault(p => p.Id == bolts.Parts.First(x => x > 0)) is not { } leg
            || ops.OfType<ContactOperation>().FirstOrDefault(k => k.PartA == leg.Id || k.PartB == leg.Id) is not { } corner)
        {
            return null;
        }

        var back = leg.Outline.Min(x => x.V);
        var at = bolts.At.Plane == PartPlane.XY ? bolts.At.Z : -bolts.At.Y;
        var g = bolts.Layout;
        return (new CleatLayout(g.Columns, g.Diameter, g.Gauge, g.EndDistance, at - back, leg.Outline.Max(x => x.V) - back), corner.PartA == leg.Id ? corner.PartB : corner.PartA,
            leg.Thickness, back);
    }

    /// <summary>Comprimento comercial da barra de banzo (m): cantoneira e tubo vêm em 6 ou 12 m.</summary>
    public const double StockLength = 12;

    /// <summary>
    /// Emendas dos banzos de treliça (tubo, cantoneira ou 2L, fora pilar, terça e diagonal): cada linha de barras da mesma
    /// seção que seguem uma na outra (<see cref="Continues"/>) e passa de <see cref="StockLength"/> é dividida em n =
    /// ⌈L/12⌉ peças iguais, com a emenda no nó mais perto de cada divisão. Devolve, por nó, as duas pontas emendadas.
    /// </summary>
    public static IReadOnlyDictionary<int, (int A, int B)> ChordSplices(StructuralModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        var chords = model.Members.Where(m => m.Design?.Role is not (MemberRole.Column or MemberRole.Purlin or MemberRole.Brace or MemberRole.Tie)
            && BracingDesign.Section(m) is { Tube: true } or { Shape: BraceShape.Angle or BraceShape.DoubleAngle }).ToList();
        static int Far(Member m, int node) => m.Start.Id == node ? m.End.Id : m.Start.Id;
        Member? Next(Member m, int node) => TubeBeam(m, node, model) ? null : chords
            .Where(o => o != m && (o.Start.Id == node || o.End.Id == node) && o.Section.Name == m.Section.Name)
            .Select(o => (o, Cos: Vector3.Dot(Direction(o, node), Direction(m, node))))
            .Where(x => x.Cos < -Math.Cos(Kink)).OrderBy(x => x.Cos).Select(x => x.o).FirstOrDefault();

        var result = new Dictionary<int, (int A, int B)>();
        var seen = new HashSet<int>();
        foreach (var m in chords.Where(m => !seen.Contains(m.Id)))
        {
            // Volta até a ponta da linha.
            var (first, free) = (m, m.Start.Id);
            for (var i = 0; i < chords.Count && Next(first, free) is { } back && back != m; i++)
            {
                (first, free) = (back, Far(back, free));
            }

            var line = new List<(Member Member, int End)>();
            var (cur, at) = (first, Far(first, free));
            for (var i = 0; i < chords.Count && seen.Add(cur.Id); i++)
            {
                line.Add((cur, at));
                if (Next(cur, at) is not { } next)
                {
                    break;
                }

                (cur, at) = (next, Far(next, at));
            }

            var lengths = line.Select(x => x.Member.Length).ToList();
            var total = lengths.Sum();
            if (total <= StockLength + 1e-9 || line.Count < 2)
            {
                continue;
            }

            var cumulative = lengths.Select((_, i) => lengths.Take(i + 1).Sum()).ToList();
            var pieces = (int)Math.Ceiling(total / StockLength - 1e-9);
            for (var k = 1; k < pieces; k++)
            {
                var i = Enumerable.Range(0, line.Count - 1).MinBy(j => Math.Abs(cumulative[j] - k * total / pieces));
                result[line[i].End] = (line[i].Member.Id, line[i + 1].Member.Id);
            }
        }

        return result;
    }

    /// <summary>Todas as barras no mesmo plano pelo nó (a menos de 1°).</summary>
    internal static bool Coplanar(IReadOnlyList<Member> members, int node)
    {
        var d = members.Select(b => Direction(b, node)).ToList();
        var other = d.FirstOrDefault(x => Math.Abs(Vector3.Dot(x, d[0])) < 0.99);
        if (other == default)
        {
            return false;
        }

        var n = Vector3.Cross(d[0], other);
        n *= 1 / n.Length;
        return d.All(x => Math.Abs(Vector3.Dot(x, n)) < 0.02);
    }

    /// <summary>Quantas outras barras do nó ficam no plano da diagonal com o apoio (a menos de 5°).</summary>
    private static int Panel(IReadOnlyList<Member> here, Member brace, Member support, int node)
    {
        var n = Normal(brace, support, node);
        return here.Count(m => m != brace && m != support && Math.Abs(Vector3.Dot(n, Direction(m, node))) < Math.Sin(5 * Math.PI / 180));
    }

    private static Vector3 Normal(Member brace, Member support, int node)
    {
        var n = Vector3.Cross(Direction(brace, node), Direction(support, node));
        return n * (1 / n.Length);
    }

    /// <summary>Normal da alma do perfil I (y local; z local com o perfil deitado).</summary>
    private static Vector3 WebNormal(Member m)
    {
        var r = m.LocalAxes();
        return m.Section.AxisOnLocalY == SectionAxis.Y ? new Vector3(r[2, 0], r[2, 1], r[2, 2]) : new Vector3(r[1, 0], r[1, 1], r[1, 2]);
    }

    private static Vector3 FlangeNormal(Member m)
    {
        var r = m.LocalAxes();
        return m.Section.AxisOnLocalY == SectionAxis.Y ? new Vector3(r[1, 0], r[1, 1], r[1, 2]) : new Vector3(r[2, 0], r[2, 1], r[2, 2]);
    }

    /// <summary>Direção da barra saindo do nó.</summary>
    internal static Vector3 Away(Member m, int node) => Direction(m, node);

    /// <summary>Cosseno com sinal entre as duas barras saindo do nó.</summary>
    internal static double Cos(Member a, Member b, int node) => Vector3.Dot(Direction(a, node), Direction(b, node));

    /// <summary>Ângulo entre as retas das duas barras no nó, de 0 a 90° (rad).</summary>
    internal static double Angle(Member a, Member b, int node) =>
        Math.Acos(Math.Min(1, Math.Abs(Vector3.Dot(Direction(a, node), Direction(b, node)))));

    /// <summary>
    /// A barra é o outro trecho do banzo no nó, em linha ou dobrando até <see cref="Kink"/>: não é diagonal do outro lado, nem
    /// quando o arredondamento das coordenadas da treliça girada a deixa um fio fora da reta.
    /// </summary>
    internal static bool SameChord(Member m, Member chord, int node) =>
        m.Section.Name == chord.Section.Name && Cos(m, chord, node) < -Math.Cos(Kink);

    /// <summary>
    /// Ângulo (0 a 90°) e cosseno com sinal no sentido do banzo de uma diagonal soldada nele. Onde o banzo dobra no nó (até
    /// <see cref="Kink"/>, como no banzo curvo e na tesoura), o pé dela assenta no trecho para o qual ela se inclina, e o
    /// ângulo é com esse trecho: medido sempre com o mesmo, o nó dava um valor de um lado da treliça e outro no espelho.
    /// </summary>
    internal static (double Angle, double Lean) Foot(StructuralModel model, Member brace, Member chord, int node)
    {
        var own = Cos(brace, chord, node);
        var other = model.Members.Where(m => m.Id != chord.Id && m.Id != brace.Id && (m.Start.Id == node || m.End.Id == node)
            && SameChord(m, chord, node)).MinBy(m => Cos(m, chord, node));
        return other is not null && Cos(brace, other, node) is var far && far > own ? (Angle(brace, other, node), -far) : (Angle(brace, chord, node), own);
    }

    internal static Vector3 Direction(Member m, int node)
    {
        var (a, b) = m.Start.Id == node ? (m.Start, m.End) : (m.End, m.Start);
        var d = new Vector3(b.X - a.X, b.Y - a.Y, b.Z - a.Z);
        return d * (1 / d.Length);
    }
}
