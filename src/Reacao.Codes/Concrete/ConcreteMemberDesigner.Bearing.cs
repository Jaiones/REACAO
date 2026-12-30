using System.Globalization;
using Reacao.Codes.Concrete.Columns;
using Reacao.Codes.Design;
using Reacao.Codes.Wind;
using Reacao.Core.Model;

namespace Reacao.Codes.Concrete;

// Pontas do lance onde o concreto que segue não é o do pilar: nó no concreto do piso e apoio na fundação ou na viga de transição.
public sealed partial class ConcreteMemberDesigner
{
    /// <summary>Concreto da ponta do lance: f_ck equivalente para a seção do pilar, o do piso ou da fundação, a relação Ac1/Ac0 e onde fica.</summary>
    private sealed record EndConcrete(bool Top, double Fck, double Around, double Spread, string Where, string Item);

    /// <summary>
    /// Razão entre os lados de Ac1 e Ac0 (NBR 6118:2023, 21.2.1), de 1 a 3,3: a mesma forma e o mesmo centro do pilar, dentro da
    /// fundação. O alargamento desce 1 para cada 2 na horizontal e não sai do concreto (Wight e MacGregor, 6ª ed., Figura 15-10): vale para a
    /// sapata piramidal e para a de pouca altura. Pilar com lados em razão maior que 2 só se espalha no lado curto, √k.
    /// </summary>
    internal static double BearingSpread(StructuralModel model, Foundation f, FoundationColumn c)
    {
        var (cos, sin) = (Math.Cos(f.Rotation), Math.Sin(f.Rotation));
        (double A, double B) Local(double x, double y) => (x * cos + y * sin, -x * sin + y * cos);
        var (first, node) = (model.GetNode(f.Columns[0].Node), model.GetNode(c.Node));
        var at = Local(node.X - first.X - f.OffsetX, node.Y - first.Y - f.OffsetY);
        // Quanto a base cresce para um lado: até a borda, até o fundo ou até a rampa mais íngreme que o alargamento.
        double Room(double half, double position, double side)
        {
            var edge = half - Math.Abs(position) - side / 2;
            var room = Math.Min(edge, 2 * f.H);
            var margin = f.TopMargin ?? 0;
            if (f.IsSloped && edge > margin && (f.H - f.EdgeHeight!.Value) / (edge - margin) is var slope && slope > 0.5)
                room = Math.Min(room, slope * margin / (slope - 0.5));
            return Math.Max(room, 0);
        }

        var (a, b) = (Room(f.A / 2, at.A, c.Ap), Room(f.B / 2, at.B, c.Bp));
        // Sapata associada: cada pilar com metade da folga entre eles.
        foreach (var o in f.Columns.Where(o => o.Node != c.Node))
        {
            var other = model.GetNode(o.Node);
            var (da, db) = Local(other.X - node.X, other.Y - node.Y);
            var (ga, gb) = (Math.Abs(da) - (c.Ap + o.Ap) / 2, Math.Abs(db) - (c.Bp + o.Bp) / 2);
            if (ga >= gb)
                a = Math.Min(a, Math.Max(ga, 0) / 2);
            else
                b = Math.Min(b, Math.Max(gb, 0) / 2);
        }

        var k = Math.Min(1 + 2 * a / c.Ap, 1 + 2 * b / c.Bp);
        if (Math.Max(c.Ap, c.Bp) > 2 * Math.Min(c.Ap, c.Bp) + 1e-9)
            k = Math.Sqrt(c.Ap < c.Bp ? 1 + 2 * a / c.Ap : 1 + 2 * b / c.Bp) is var strip ? Math.Min(strip, k) : k;
        return Math.Clamp(k, 1, 3.3);
    }

    // f_ck cuja tensão de pico, 0,85·ηc·fcd, é a de contato k·fcd.
    private static double BearingFck(double k, double fck) =>
        k * fck / 0.85 is var x && x <= 40 ? x : Math.Pow(x / Math.Cbrt(40), 1.5);

    /// <summary>
    /// Concreto do nó do piso (Wight e MacGregor, 6ª ed., 10-2, com a ACI 318, 10.12, e os ensaios de Ospina e Alexander): vale o do pilar até 1,4 vez
    /// o do piso, ou 1,2 no pilar de canto; acima, 0,75·fck do pilar + 0,35·fck do piso com viga ou laje nos quatro lados (o do pilar conta até
    /// 2,5 vezes o do piso) e o do piso nos demais. Pilar-parede e seção em L, T ou U ficam com o do piso (seção 18-9 do livro). A NBR 6118 não trata do caso.
    /// </summary>
    internal static double FloorFck(double column, double floor, int sides, bool wall)
    {
        if (wall)
            return Math.Min(column, floor);
        if (column <= (sides <= 2 ? 1.2 : 1.4) * floor + 1e-9)
            return column;
        return sides == 4 ? Math.Min(column, 0.75 * Math.Min(column, 2.5 * floor) + 0.35 * floor) : floor;
    }

    private static IEnumerable<EndConcrete> EndConcretes(StructuralModel model, Member m, double b, double h, double fck, bool wall)
    {
        var axes = m.LocalAxes();
        foreach (var top in new[] { true, false })
        {
            var node = m.End.Z >= m.Start.Z == top ? m.End : m.Start;
            if (!top && model.Foundations.FirstOrDefault(x => x.Columns.Any(c => c.Node == node.Id)) is { } f)
            {
                var k = BearingSpread(model, f, f.Columns.First(c => c.Node == node.Id));
                yield return new(false, Math.Min(fck, BearingFck(k, f.Fck / 1000)), f.Fck / 1000, k, f.Kind == FoundationKind.PileCap ? "no bloco" : "na sapata", "21.2.1");
                continue;
            }

            var others = model.Members.Where(o => o.Id != m.Id && (o.Start.Id == node.Id || o.End.Id == node.Id)).ToList();
            var continues = top ? Above(model, m) is not null
                : others.Any(o => IsRole(model, o, MemberRole.Column) && Math.Min(o.Start.Z, o.End.Z) < node.Z - 1e-3);
            // No topo sem lance em cima não passa carga de pilar pelo nó; no pé com apoio e sem fundação gravada não se sabe o concreto.
            if (!continues && (top || model.Supports.Any(s => s.Node.Id == node.Id)))
                continue;
            var beams = others.Where(o => IsRole(model, o, MemberRole.Beam) && IsConcrete(o.Material)).ToList();
            var slabs = model.Plates.Where(p => p.Kind == PlateKind.Slab && IsConcrete(p.Material) && p.Outline.All(v => Math.Abs(v.Z - node.Z) < 0.05)).ToList();
            var (sides, around) = (0, beams.Select(o => Fck(o.Material)).ToList());
            foreach (var (axis, half) in new[] { (1, b / 2), (2, h / 2) })
                foreach (var sign in new[] { 1, -1 })
                {
                    var u = new Vector3(axes[axis, 0], axes[axis, 1], axes[axis, 2]) * sign;
                    var p = (node.X + u.X * (half + 0.1), node.Y + u.Y * (half + 0.1));
                    var here = slabs.Where(s => WindIsopleths.Inside(p, [.. s.Outline.Select(v => (v.X, v.Y))])).ToList();
                    around.AddRange(here.Select(s => Fck(s.Material)));
                    if (here.Count > 0 || beams.Any(o => Vector3.Dot(Along(o, node), u) > 0.7))
                        sides++;
                }

            if (around.Min() is not { } floor)
                continue;
            yield return continues ? new(top, FloorFck(fck, floor, sides, wall), floor, 0, "no nó do piso", "17.2.2")
                : new(false, Math.Min(fck, BearingFck(1, floor)), floor, 1, "na viga ou laje de transição", "21.2.1");
        }
    }

    /// <summary>
    /// Flexo-compressão nas pontas do lance com o concreto do piso, da fundação ou da viga onde ele se apoia, quando esse é o que limita: a mesma
    /// seção e as mesmas barras (que seguem como espera), com o momento da análise e o mínimo de 11.3.3.4.3 em cada direção.
    /// </summary>
    private static (MemberCheck? Check, CriteriaIssue? Note) EndConcreteCheck(StructuralModel model, Member m, double b, double h, bool wall, double gammaN,
        ConcreteDesignParameters concrete, Func<ConcreteDesignParameters, RectangularColumnSection> section, IDesignForces forces, IReadOnlyList<string> combinations)
    {
        MemberCheck? worst = null;
        foreach (var end in EndConcretes(model, m, b, h, concrete.FckMPa, wall).Where(e => e.Fck < concrete.FckMPa - 1e-6 && e.Fck >= 20))
        {
            var weak = section(new ConcreteDesignParameters(end.Fck));
            foreach (var c in combinations)
            {
                var stations = forces.Stations(m.Id, c);
                if ((m.End.Z >= m.Start.Z == end.Top ? stations.MaxBy(f => f.X) : stations.MinBy(f => f.X)) is not { } own)
                    continue;
                var (nd, my, mz) = (-gammaN * own.N, gammaN * own.My, gammaN * own.Mz);
                if (!(nd > 0))
                    continue;
                var (minY, minZ) = (ColumnSecondOrder.MinimumMoment(nd, h), ColumnSecondOrder.MinimumMoment(nd, b));
                foreach (var (y, z) in new[] { (my, mz), (minY, 0), (-minY, 0), (0, minZ), (0, -minZ) })
                    foreach (var (sy, sz) in weak.Senses)
                    {
                        if (worst is not null && weak.Below(nd, sy * y, sz * z, worst.Utilization) || weak.Utilization(nd, sy * y, sz * z) is var u && worst is not null && u <= worst.Utilization)
                            continue;
                        var bearing = end.Spread > 0;
                        worst = new MemberCheck("CONCRETO_DA_PONTA", $"Pilar {end.Where} de C{end.Around:0}, {(end.Top ? "topo" : "pé")} do lance", Norm with { Item = end.Item }, c, own.X, u,
                            Step("CONCRETO_DA_PONTA", "Seção do pilar com o concreto que a recebe", "(Nd, Md) dentro da resistência com fck,eq", u,
                                Sym("Nd", nd, "kN", "compressão de cálculo na ponta"), Sym("Md,y", y, "kN·m", "momento em torno de y (o da análise ou o mínimo)"),
                                Sym("Md,z", z, "kN·m", "momento em torno de z"), Sym("fck", concrete.FckMPa, "MPa", "concreto do pilar"),
                                Sym("fck,p", end.Around, "MPa", bearing ? "concreto que recebe o pilar" : "concreto do piso"),
                                Sym("√(Ac1/Ac0)", bearing ? end.Spread : double.NaN, "", "aumento da resistência em área reduzida, até 3,3"),
                                Sym("fck,eq", end.Fck, "MPa", bearing ? "0,85·ηc·fcd,eq = fcd,p·√(Ac1/Ac0)" : "concreto do nó"))) { Forces = own };
                    }
            }
        }

        return (worst, worst is not { Utilization: > 1 } ? null : new CriteriaIssue(CriteriaIssueKind.Note, "CONCRETO_DA_PONTA_FRACO",
            $"{worst.Title}: o concreto ali não passa a carga do pilar. {(worst.Reference.Item == "17.2.2" ? "Concrete o nó e uma faixa do piso em volta com o concreto do pilar" : "Aumente o f_ck de quem recebe o pilar")}, ou aumente a seção ou as barras do pilar.", worst.Reference));
    }
}
