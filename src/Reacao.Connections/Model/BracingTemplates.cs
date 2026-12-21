using Reacao.Codes.Design;
using Reacao.Connections.Design;
using Reacao.Core.Model;

namespace Reacao.Connections.Model;

/// <summary>Diagonal lida de uma ligação genérica de contraventamento.</summary>
public sealed record BraceRead(Member Brace, BraceSection Section, BraceLayout Layout, BraceGeometry Geometry);

/// <summary>Emenda de tubo lida de uma ligação genérica.</summary>
public sealed record SpliceRead(Member Tube, BraceSection Section, TubeSpliceLayout Layout);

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
/// do tubo não é desenhado (o formato não tem essa operação).
/// </summary>
public static class BracingTemplates
{
    /// <summary>Folga entre a face do apoio e a ponta da peça ligada, e entre a cartela e a ponta do tubo (m).</summary>
    public const double Gap = 0.015;

    private static readonly double Tan30 = Math.Tan(Math.PI / 6);

    /// <summary>Plano da cartela nos eixos da diagonal: normal à barra de apoio no plano (n_u, n_v) e meia altura do apoio nessa direção.</summary>
    internal sealed record GussetPlane(PartPlane Kind, double Nu, double Nv, double Face);

    /// <summary>O plano da cartela entre a diagonal e o apoio; nulo se o apoio for quase paralelo à diagonal (menos de 15°).</summary>
    internal static GussetPlane? PlaneOf(StructuralModel model, int node, Member brace, Member support)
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

        if (nu < Math.Sin(15 * Math.PI / 180))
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
        return new GussetPlane(xy ? PartPlane.XY : PartPlane.XZ, nu, nv, face);
    }

    /// <summary>As medidas da ligação no plano da cartela (ver <see cref="BraceGeometry"/>).</summary>
    internal static BraceGeometry Geometry(GussetPlane p, BraceSection s, BraceLayout l)
    {
        double At(double v) => (p.Face - v * p.Nv) / p.Nu;
        var start = Math.Max(At(-s.Width / 2), At(s.Width / 2)) + Gap;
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
            if (s.Tube)
            {
                tube = end + Gap;
            }
        }

        var width = Math.Ceiling(Math.Max(s.Width + 0.04, whitmore) / 0.01 - 1e-9) * 0.01;
        end = Math.Max(end, Math.Max(At(-width / 2), At(width / 2)) + 0.02);
        var weld = Math.Sqrt(Math.Pow(At(-width / 2) - At(width / 2), 2) + width * width);
        return new BraceGeometry(start, first, end, tube, width, Math.Min(whitmore, width), weld, start - At(0));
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
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(l);
        var (b, s, p) = Resolve(model, node, brace, support);
        var g = Geometry(p, s, l);
        var tabbed = s.Tube && !l.Welded;
        double At(double v) => (p.Face - v * p.Nv) / p.Nu;
        var w = g.GussetWidth / 2;
        // shortcut: a cartela fica do lado −normal do elemento ligado, sem olhar para que lado o catálogo vira a aba de fora; ler o giro da seção quando o desenho pedir.
        var sandwich = tabbed && l.Sandwich;
        var o = sandwich ? -l.Gusset / 2 : tabbed ? l.Tab / 2 : s.Tube ? -l.Gusset / 2 : -s.Eccentricity - l.Gusset;
        var ops = new List<ConnectionOperation>
        {
            new CutOperation(1, brace, tabbed ? g.TubeEnd : g.Start) { Name = "Corte da diagonal" },
            new PlateOperation(2, new[] { (At(-w), -w), (g.GussetEnd, -w), (g.GussetEnd, w), (At(w), w) }, l.Gusset, BracingDesign.Steel, Place(p, brace, 0, 0, o))
                { Name = "Cartela" },
            new WeldOperation(3, 2, support, true, new FilletWeld(l.SupportWeldLeg, g.SupportWeld, BracingDesign.Fw)) { Name = "Solda da cartela no apoio" },
        };
        if (tabbed)
        {
            var (end, h) = (g.TubeEnd + l.WeldLength, s.Width / 2);
            var corners = new[] { (g.Start, -h), (end, -h), (end, h), (g.Start, h) };
            ops.Add(new PlateOperation(4, corners, l.Tab, BracingDesign.Steel, Place(p, brace, 0, 0, sandwich ? l.Gusset / 2 : -l.Tab / 2))
                { Name = sandwich ? "Chapa no rasgo do tubo (1)" : "Chapa no rasgo do tubo" });
            ops.Add(new WeldOperation(5, 4, brace, true, new FilletWeld(l.WeldLeg, l.WeldLength, BracingDesign.Fw)) { Name = "Solda da chapa no tubo" });
            if (sandwich)
            {
                ops.Add(new PlateOperation(6, corners, l.Tab, BracingDesign.Steel, Place(p, brace, 0, 0, -l.Gusset / 2 - l.Tab)) { Name = "Chapa no rasgo do tubo (2)" });
                ops.Add(new WeldOperation(7, 6, brace, true, new FilletWeld(l.WeldLeg, l.WeldLength, BracingDesign.Fw)) { Name = "Solda da chapa (2) no tubo" });
            }
        }

        if (l.Welded)
        {
            ops.Add(new WeldOperation(ops.Count + 1, 2, brace, true, new FilletWeld(l.WeldLeg, l.WeldLength, BracingDesign.Fw)) { Name = "Solda da diagonal na cartela" });
        }
        else
        {
            var center = g.FirstBolt + (l.Bolts - 1) * l.Pitch / 2;
            ops.Add(new BoltOperation(ops.Count + 1, new BoltGroup(l.Diameter, BracingDesign.Grade, 1, l.Bolts, 0, l.Pitch, l.EndDistance, l.EndDistance),
                Place(p, brace, center, 0, 0), sandwich ? new[] { 4, 2, 6 } : new[] { 2, tabbed ? 4 : -brace }) { Name = "Parafusos" });
        }

        return new GenericConnection(id, node, support, brace, SupportFace.ColumnFlange, ops)
        {
            MemberModels = new[] { new ConnectionMemberModel(brace, ForceComponents.N) },
        };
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

        return new GenericConnection(id, node, a, b, SupportFace.ColumnFlange, ops);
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
        return new GenericConnection(id, node, 0, column, SupportFace.ColumnFlange, ops);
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

        // shortcut: f_ck fixo em 25 MPa porque a genérica não guarda o concreto; ler do bloco de concreto quando houver.
        var fck = ops.OfType<ConcreteBlockOperation>().FirstOrDefault()?.Fck ?? 25e3;
        return (column, s, new TubeBaseLayout(plate.Height, plate.Width, plate.Thickness, anchors.Layout.Diameter, anchors.Layout.EdgeDistance, weld.Weld.Leg, fck));
    }

    /// <summary>A diagonal, a seção, as dimensões e as medidas de uma ligação montada por <see cref="Brace"/>; nulo se não for uma delas.</summary>
    public static BraceRead? Read(StructuralModel model, GenericConnection c)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(c);
        var brace = model.Members.FirstOrDefault(m => m.Id == c.SupportedMember);
        var support = model.Members.FirstOrDefault(m => m.Id == c.SupportingMember);
        if (brace is null || support is null || BracingDesign.Section(brace) is not { } s)
        {
            return null;
        }

        var ops = c.Operations.Where(o => o.Enabled).ToList();
        var welds = ops.OfType<WeldOperation>().Where(w => w.TargetIsMember).ToList();
        var onSupport = welds.FirstOrDefault(w => w.Target == support.Id);
        var gusset = ops.OfType<PlateOperation>().FirstOrDefault(p => p.Id == onSupport?.Part);
        if (onSupport is null || gusset is null)
        {
            return null;
        }

        var bolts = ops.OfType<BoltOperation>().FirstOrDefault(b => b.Parts.Contains(gusset.Id));
        var onBrace = welds.FirstOrDefault(w => w.Target == brace.Id);
        var tab = onBrace is not null && onBrace.Part != gusset.Id ? ops.OfType<PlateOperation>().FirstOrDefault(p => p.Id == onBrace.Part) : null;
        // Duas chapas soldadas no tubo e presas pelos mesmos parafusos: sanduíche.
        var sandwich = tab is not null && bolts is not null && welds.Count(w => w.Target == brace.Id && w.Part != gusset.Id && bolts.Parts.Contains(w.Part)) == 2;
        if ((bolts is null && onBrace is null) || bolts?.Layout.Rows > 1 || (s.Tube && bolts is not null && tab is null) || PlaneOf(model, c.Node, brace, support) is not { } p)
        {
            return null;
        }

        var l = bolts is { Layout: var g }
            ? new BraceLayout(g.Columns, g.Diameter, g.Gauge, g.EndDistance, gusset.Thickness, onBrace?.Weld.Leg ?? 0, onBrace?.Weld.Length ?? 0, onSupport.Weld.Leg, tab?.Thickness ?? 0, sandwich)
            : new BraceLayout(0, 0, 0, 0, gusset.Thickness, onBrace!.Weld.Leg, onBrace.Weld.Length, onSupport.Weld.Leg);
        return new BraceRead(brace, s, l, Geometry(p, s, l));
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
    /// nó só com dois tubos circulares alinhados do mesmo perfil ganha emenda com chapas de topo. Pé de pilar tubular sozinho no apoio ganha placa de base
    /// (<see cref="TubeBaseDesign"/>). Parafusada ou soldada
    /// pela escolha do usuário; a escolha rígida não se aplica (contraventamento é articulado). Com os esforços, cada
    /// ligação é dimensionada pela tração e pela compressão das combinações últimas.
    /// </summary>
    /// <param name="firstId">Primeiro número livre; nulo = depois das ligações do modelo.</param>
    public static GeneratedConnections Generate(StructuralModel model, ConnectionPreference preference, IDesignForces? forces = null, bool splices = false,
        IReadOnlySet<int>? nodes = null, int? firstId = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(preference);
        var next = firstId ?? model.Connections.Select(c => c.Id).DefaultIfEmpty(0).Max() + 1;
        var existing = model.Connections.Select(c => (c.Node, c.SupportedMember)).ToHashSet();
        var taken = model.Connections.Select(c => c.Node).ToHashSet();
        var supported = model.Supports.Select(x => x.Node.Id).ToHashSet();
        var created = new List<SteelConnection>();
        var keys = new Dictionary<int, string>();
        foreach (var node in model.Nodes.OrderBy(n => n.Id).Where(n => nodes is null || nodes.Contains(n.Id)))
        {
            var here = model.Members.Where(m => m.Start.Id == node.Id || m.End.Id == node.Id).OrderBy(m => m.Id).ToList();
            if (splices && here.Count == 2 && !supported.Contains(node.Id) && !taken.Contains(node.Id)
                && BracingDesign.Section(here[0]) is { Shape: BraceShape.CircularTube } tube && here[0].Section.Name == here[1].Section.Name
                && Vector3.Dot(Direction(here[0], node.Id), Direction(here[1], node.Id)) < -0.99)
            {
                var tension = forces is null ? 0 : BracingDesign.GoverningAxial(forces, here[0], node.Id).Tension;
                var layout = forces is null ? BracingDesign.SpliceLadder(tube.Width).First() : BracingDesign.SizeSplice(tube.Width, tube.Thickness, tube.Area, here[0].Material.Name, tension);
                created.Add(TubeSplice(model, next, node.Id, here[0].Id, here[1].Id, layout));
                keys[next++] = $"emenda-tubo|{here[0].Section.Name}|{layout}";
                continue;
            }

            // Pé de pilar tubular (só ele no apoio): placa de base pela área efetiva (P358 cap. 7).
            if (supported.Contains(node.Id) && here.Count == 1 && !taken.Contains(node.Id) && Math.Abs(Direction(here[0], node.Id).Z) >= Math.Cos(25 * Math.PI / 180)
                && BracingDesign.Section(here[0]) is { Tube: true } column)
            {
                var layout = forces is null ? TubeBaseDesign.Ladder(column).First() : TubeBaseDesign.Size(column, TubeBaseDesign.Governing(forces, here[0], node.Id));
                created.Add(TubeBase(model, next, node.Id, here[0].Id, layout));
                keys[next++] = $"base-tubo|{here[0].Section.Name}|{layout}";
                continue;
            }

            var braces = here.Where(m => IsBrace(m, node.Id)).ToList();
            foreach (var brace in braces)
            {
                if (existing.Contains((node.Id, brace.Id)))
                {
                    continue;
                }

                var choice = here.Except(braces).Where(m => m.Design?.Role != MemberRole.Purlin)
                    .Select(m => (Member: m, Plane: PlaneOf(model, node.Id, brace, m)))
                    .Where(x => x.Plane is not null)
                    .OrderBy(x => Rank(x.Member, node.Id))
                    .FirstOrDefault();
                if (choice.Member is null)
                {
                    continue;
                }

                var s = BracingDesign.Section(brace)!;
                var plane = choice.Plane!;
                BraceLayout layout;
                if (forces is null)
                {
                    layout = BracingDesign.Ladder(s, preference.Welded).First();
                }
                else
                {
                    var (_, tension, compression) = BracingDesign.GoverningAxial(forces, brace, node.Id);
                    layout = BracingDesign.Size(s, l => Geometry(plane, s, l), brace.Material.Name, tension, compression, preference.Welded);
                }

                created.Add(Brace(model, next, node.Id, brace.Id, choice.Member.Id, layout));
                keys[next++] = $"cartela|{brace.Section.Name}|{choice.Member.Section.Name}|{layout}";
            }
        }

        var groups = created.GroupBy(c => keys[c.Id]).Select(g => (IReadOnlyList<int>)g.Select(c => c.Id).ToList()).ToList();
        return new GeneratedConnections(created, groups);
    }

    /// <summary>Diagonal: perfil aceito, não terça, e marcada como contraventamento ou tirante, ou inclinada entre 25° e 65°.</summary>
    private static bool IsBrace(Member m, int node)
    {
        if (m.Design?.Role == MemberRole.Purlin || BracingDesign.Section(m) is null)
        {
            return false;
        }

        var z = Math.Abs(Direction(m, node).Z);
        return m.Design?.Role is MemberRole.Brace or MemberRole.Tie || (z > Math.Sin(25 * Math.PI / 180) && z < Math.Cos(25 * Math.PI / 180));
    }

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

    private static Vector3 Direction(Member m, int node)
    {
        var (a, b) = m.Start.Id == node ? (m.Start, m.End) : (m.End, m.Start);
        var d = new Vector3(b.X - a.X, b.Y - a.Y, b.Z - a.Z);
        return d * (1 / d.Length);
    }
}
