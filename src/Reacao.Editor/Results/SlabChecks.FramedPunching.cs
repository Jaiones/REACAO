using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Slabs;
using Reacao.Codes.Design;
using Reacao.Core.Model;
using Reacao.Core.Preprocessing;
using Reacao.Editor.Document;

namespace Reacao.Editor.Results;

// Punção da laje maciça no pilar em que também chega viga estreita. A força dos pilares não serve: quase toda chega pelas vigas. Vale a
// cortante das cascas no contorno C', a 2d da face, só nos trechos entre as vigas, na tensão uniforme mais a que gira em torno do centro
// desses trechos (a distribuição de 19.5.2.2). A carga que entra na viga antes de C' atravessa o contorno pela laje e está na conta.
public sealed partial record PunchingRow
{
    /// <summary>Pilar com viga e a laje abaixo de metade da resistência: a tela não lista, e o memorial e o assistente só contam quantos são.</summary>
    public bool Minor => Case == PunchingCase.Framed && Utilization < 0.5;
}

public static partial class SlabChecks
{
    // Nós de pilar de concreto em que chega viga, sem viga-faixa.
    private static List<(Node Node, List<Member> Touching)> FramedNodes(StructuralModel document) =>
        document.Members.SelectMany(m => new[] { (Node: m.Start, Member: m), (Node: m.End, Member: m) }).GroupBy(x => x.Node, x => x.Member)
            .Select(g => (Node: g.Key, Touching: g.ToList()))
            .Where(g => g.Touching.Any(m => IsColumn(document, m) && m.Section.Bounds is not null) && g.Touching.Any(m => !IsColumn(document, m)) && BandAt(document, g.Node, g.Touching) is null).ToList();

    /// <summary>Lajes maciças, ou com região maciça, em pilar com viga estreita, em que a punção não era verificada (para o aviso ao abrir).</summary>
    internal static IEnumerable<int> SlabsAtFramedColumns(StructuralModel document) =>
        FramedNodes(document) is var nodes ? Reinforced(document).Concat(document.Plates.Where(p => p is { System.IsSolid: false, Regions: { } g } && g.Any(r => r.Kind == SlabRegionKind.Solid)))
            .Where(p => nodes.Any(n => OnPlane(p, n.Node))).Select(p => p.Id) : [];

    private static IEnumerable<PunchingRow> FramedPunching(StructuralModel document, ResultSet set)
    {
        var nodes = FramedNodes(document);
        var forces = new ResultDesignForces(set);
        var states = set.States.Where(s => s.State is not null && forces.Combinations.Any(c => c.Ultimate && c.Name == s.Name)).ToList();
        if (nodes.Count == 0 || states.Count == 0)
            yield break;
        var slabs = Reinforced(document).Select(p => (Plate: p, Flexure: FlexureOf(document, set, p, out var perShell), PerShell: perShell)).Where(s => s.Flexure.Ok)
            .Concat(SolidZones(document, set)).Select(s => (Slab: s, Shells: ShellsOf(set.Plumb!, s.Plate))).ToList();
        // Lajes de alturas diferentes no mesmo pilar: cada altura com o contorno e a força dela, senão a da mais grossa iria para a mais fina.
        foreach (var (node, touching, around) in nodes.SelectMany(n => slabs.Where(s => OnPlane(s.Slab.Plate, n.Node)).GroupBy(s => Math.Round(s.Slab.Plate.Thickness, 3)).Select(g => (n.Node, n.Touching, g.ToList()))))
        {
            var column = touching.Where(m => IsColumn(document, m) && m.Section.Bounds is not null).OrderBy(m => Other(m, node).Z).First();
            var thinnest = around.Select(s => s.Slab).MinBy(s => s.Flexure.D + (s.Flexure.DepthY ?? s.Flexure.D - Bar));
            var (dx, dy) = (thinnest.Flexure.D, thinnest.Flexure.DepthY ?? thinnest.Flexure.D - Bar);
            // shortcut: pilar em L, T ou U pela caixa da seção, com o contorno uns 5 % maior que o do polígono circunscrito (19.5.2.6).
            var (b, (y, z)) = (column.Section.Bounds!, SectionAxes(column));
            var (c1, c2) = ConcreteMemberDesigner.CircleOf(column) is { } circle ? (Math.PI * circle / 4, Math.PI * circle / 4) : (b.YMax - b.YMin, b.ZMax - b.ZMin);
            var center = new Vector3(node.X, node.Y, node.Z) + y * ((b.YMin + b.YMax) / 2) + z * ((b.ZMin + b.ZMax) / 2);
            var beams = document.Members.Where(m => !IsColumn(document, m) && Math.Abs(m.Start.Z - node.Z) < 0.01 && Math.Abs(m.End.Z - node.Z) < 0.01).ToList();
            var ring = Ring(c1, c2, dx + dy).Select(q =>
                {
                    var p = center + y * q.Y + z * q.Z;
                    return (q.Y, q.Z, q.Length, Normal: y * q.NormalY + z * q.NormalZ, Shell: beams.Any(m => InBeam(m, p)) ? null
                        : around.Where(s => s.Slab.Plate.System is null or { IsSolid: true } || InSolid(s.Slab.Plate, p)).SelectMany(s => s.Shells).FirstOrDefault(s => Holds(s, p)));
                }).Where(q => q.Shell is not null).ToList();
            var length = ring.Sum(q => q.Length);
            if (length < 1e-6)
                continue; // contorno todo sobre vigas ou fora das lajes
            var (y0, z0) = (ring.Sum(q => q.Y * q.Length) / length, ring.Sum(q => q.Z * q.Length) / length);
            var (wy, wz) = (ring.Sum(q => Math.Abs(q.Y - y0) * q.Length), ring.Sum(q => Math.Abs(q.Z - z0) * q.Length));
            var concrete = new ConcreteDesignParameters(around.Min(s => Fck(s.Slab.Plate.Material)!.Value));
            var perShell = around.SelectMany(s => s.Slab.PerShell).ToDictionary(kv => kv.Key, kv => kv.Value);
            var thickness = around.Min(s => s.Slab.Plate.Thickness);
            var whole = Punching.Perimeter(c1, c2, dx + dy);
            var settings = ConcreteCriteria.ForSlabs(document).Punching with { GlobalStability = false };
            PunchingRow? worst = null;
            foreach (var st in states)
            {
                double force = 0, turnY = 0, turnZ = 0;
                foreach (var q in ring)
                {
                    var (f, axes) = (st.State!.Shell(q.Shell!.Id), q.Shell.LocalAxes());
                    var v = (f.Qx * Vector3.Dot(axes.X, q.Normal) + f.Qy * Vector3.Dot(axes.Y, q.Normal)) * Math.Sign(axes.Z.Z) * q.Length;
                    (force, turnY, turnZ) = (force + v, turnY + v * (q.Y - y0), turnZ + v * (q.Z - z0));
                }

                // A laje que apoia no pilar dá força negativa (as cascas puxam para baixo em volta dele) e traciona a face de cima.
                var (rhoX, rhoY) = Rho(set.Plumb!, node, perShell, thinnest.Flexure, dx, dy, bottom: force > 0);
                var perMeter = Math.Abs(force) / length + Math.Abs(turnY) / wy + Math.Abs(turnZ) / wz;
                // A mesma tensão no contorno inteiro: C, na face do pilar, sai dela pela razão dos perímetros.
                var (result, u) = Plain(Punching.Interior(c1, c2, dx, dy, rhoX, rhoY, perMeter * whole, concrete, slabThickness: thickness, settings: settings));
                if (worst is not null && u <= worst.Utilization)
                    continue;
                var share = length / whole; // conectores só onde há laje entre as vigas
                result = result with { AswRequired = result.AswRequired * share, Steel = result.Steel is { } t ? t with { Lines = (int)Math.Ceiling(t.Lines * share) } : null };
                worst = new PunchingRow(column.Id, around[0].Slab.Plate.Id, PositionOf([.. around.Select(s => s.Slab.Plate)], node, PlanOf(node, column), c1, c2, dx + dy).Position,
                    st.Name, Math.Abs(force), 0, 0, result, u, PunchingCase.Framed)
                { StudLength = thickness - 2 * Criteria(document, around[0].Slab.Plate).NominalCover(ConcreteKind.Reinforced, CoverElement.Slab) };
            }

            yield return worst!;
        }
    }

    // Pontos do contorno a reach da face do pilar c1 × c2, nos eixos dele, com o comprimento e a normal para fora de cada trecho.
    private static IEnumerable<(double Y, double Z, double Length, double NormalY, double NormalZ)> Ring(double c1, double c2, double reach)
    {
        const int Parts = 24;
        foreach (var sign in new[] { -1, 1 })
            for (var i = 0; i < Parts; i++)
            {
                var t = (i + 0.5) / Parts;
                yield return ((t - 0.5) * c1, sign * (c2 / 2 + reach), c1 / Parts, 0, sign);
                yield return (sign * (c1 / 2 + reach), (t - 0.5) * c2, c2 / Parts, sign, 0);
                var (sin, cos) = Math.SinCos(t * Math.PI / 2);
                foreach (var other in new[] { -1, 1 })
                    yield return (sign * (c1 / 2 + reach * cos), other * (c2 / 2 + reach * sin), reach * Math.PI / 2 / Parts, sign * cos, other * sin);
            }
    }

    // O ponto cai na casca, em planta.
    private static bool Holds(ShellElement shell, Vector3 p)
    {
        var (any, all) = (false, true);
        for (var i = 0; i < shell.Nodes.Count; i++)
        {
            var (a, b) = (shell.Nodes[i], shell.Nodes[(i + 1) % shell.Nodes.Count]);
            var left = (b.X - a.X) * (p.Y - a.Y) - (b.Y - a.Y) * (p.X - a.X) >= 0;
            (any, all) = (any || left, all && left);
        }

        return all || !any;
    }
}
