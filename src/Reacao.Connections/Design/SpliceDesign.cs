using Reacao.Codes.Design;
using Reacao.Codes.Nbr;
using Reacao.Codes.Trail;
using Reacao.Connections.Model;
using Reacao.Core.Model;

namespace Reacao.Connections.Design;

/// <summary>
/// Emenda parafusada de perfil I com talas nas mesas e na alma (roteiro 8.2b, ADR 0161), pelo método de Pfeil, 8. ed.,
/// item 9.4.2 (p. 244-245): a mesa leva M_f = M·A_f/(A_f + A_w/6), a força F = M_f/h na tala, dividida igualmente
/// entre os parafusos de cada lado; a alma leva o resto do momento mais V·a, com o grupo pelo método elástico (item
/// 3.4.2). A força axial se reparte pelas áreas. Parafusos das mesas em corte simples (tala por fora), da alma em corte
/// duplo (duas talas).
/// </summary>
public static class SpliceDesign
{
    private const string Prefix = "ligacao.emenda";

    /// <summary>Verifica a emenda para N (kN, em módulo), V (kN) e M (kN·m) no eixo de maior inércia.</summary>
    public static (CalcStep? Trail, string? Problem) Check(StructuralModel model, SpliceConnection c, double axial, double shear, double moment)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(c);
        var member = model.Members.FirstOrDefault(m => m.Id == c.MemberA);
        if (member is null)
        {
            return (null, $"Ligação {c.Id}: barra {c.MemberA} fora do modelo.");
        }

        double? D(string n) => ConnectionChecks.Dimension(member, n);
        if (D("d") is not { } d || D("bf") is not { } bf || D("tf") is not { } tf || D("tw") is not { } tw)
        {
            return (null, $"Ligação {c.Id}: a barra {member.Id} não tem perfil I de catálogo.");
        }

        var steel = ConnectionMaterials.Steel(member.Material);
        var (n, v, m) = (Math.Abs(axial), Math.Abs(shear), Math.Abs(moment));
        var af = bf * tf;
        var aw = (d - 2 * tf) * tw;
        var area = 2 * af + aw;
        var h = d - tf;
        var mf = m * af / (af + aw / 6);
        var flange = mf / h + n * af / area;
        var root = new CalcStep { Id = Prefix, Title = $"Ligação {c.Id}: emenda com talas" };
        root.Add(new CalcStep
        {
            Id = Prefix + ".mesa",
            Title = "Força na tala da mesa",
            Formula = "F = M_f/h + N·A_f/A, M_f = M·A_f/(A_f + A_w/6)",
            Symbols = new[]
            {
                new TrailSymbol("M_f", mf, "kN·m", "parcela do momento nas mesas"),
                new TrailSymbol("h", h, "m", "entre os centros das mesas"),
            },
            Value = flange,
            Unit = "kN",
            Books = new[] { new BookReference("pfeil-2009", "item 9.4.2, equações 9.1 e 9.2") },
        });

        // Mesa: tala por fora, parafusos em corte simples, de cada lado da junta.
        var fp = c.FlangePlate;
        var fb = c.FlangeBolts;
        var each = flange / fb.Count;
        var plate = ConnectionMaterials.Steel(fp.Steel);
        root.Add(Nbr8800Connections.BoltShear(fb.Diameter, ConnectionMaterials.Bolt(fb.Grade), fb.ThreadsInShearPlane, planes: 1, force: each).Trail
            .Titled("Parafuso da mesa, corte simples"));
        Parts.Spacing(root, fb, fp.Thickness, Prefix + ".mesa");
        root.Add(Parts.Bearing(fb, fp.Thickness, plate, each, "Pressão de contato na tala da mesa", edge: true));
        root.Add(Parts.Bearing(fb, tf, steel, each, "Pressão de contato na mesa", edge: true));
        var hole = Nbr8800Tension.HoleWidth(Nbr8800Connections.Hole(fb.Diameter, HoleKind.Standard).Width);
        root.Add(Nbr8800Tension.Resistance(fp.Height * fp.Thickness, (fp.Height - fb.Rows * hole) * fp.Thickness, 1, plate, flange).Trail
            .Titled("Tração na tala da mesa"));
        // A mesa da barra leva a mesma força na seção dos furos (NBR 8800, 5.2.2 e 5.2.3; achado da ponte OpenSees, 22/12).
        root.Add(Nbr8800Tension.Resistance(bf * tf, (bf - fb.Rows * hole) * tf, 1, steel, flange).Trail
            .Titled("Tração na mesa da barra, seção dos furos"));

        // Alma: duas talas, corte duplo; momento que sobra mais V·a, com a do centro do grupo à junta.
        var wp = c.WebPlate;
        var wb = c.WebBolts;
        var a = wb.EndDistance + (wb.Columns - 1) * wb.Gauge / 2;
        var web = Parts.EccentricBoltForce(wb, v, a, m - mf, n * aw / area);
        root.Add(new CalcStep
        {
            Id = Prefix + ".alma",
            Title = "Força no parafuso mais solicitado da alma",
            Formula = "M_w = M − M_f + V·a, método elástico, com N·A_w/A dividida igualmente",
            Symbols = new[]
            {
                new TrailSymbol("M_w", m - mf + v * a, "kN·m", "momento no grupo da alma"),
                new TrailSymbol("a", a, "m", "da junta ao centro do grupo"),
            },
            Value = web,
            Unit = "kN",
            Books = new[] { new BookReference("pfeil-2009", "item 9.4.2, equação 9.3, e item 3.4.2") },
        });
        var webPlate = ConnectionMaterials.Steel(wp.Steel);
        root.Add(Nbr8800Connections.BoltShear(wb.Diameter, ConnectionMaterials.Bolt(wb.Grade), wb.ThreadsInShearPlane, planes: 2, force: web).Trail
            .Titled("Parafuso da alma, corte duplo"));
        Parts.Spacing(root, wb, wp.Thickness, Prefix + ".alma");
        root.Add(Parts.Bearing(wb, wp.Thickness, webPlate, web / 2, "Pressão de contato na tala da alma", edge: true));
        root.Add(Parts.Bearing(wb, tw, steel, web, "Pressão de contato na alma", edge: true));
        var webHole = Nbr8800Tension.HoleWidth(Nbr8800Connections.Hole(wb.Diameter, HoleKind.Standard).Width);
        root.Add(Nbr8800Connections.ElementShear(2 * wp.Height * wp.Thickness, 2 * (wp.Height - wb.Rows * webHole) * wp.Thickness, webPlate, v).Trail
            .Titled("Cisalhamento das talas da alma"));
        return (Parts.Close(root), null);
    }

    /// <summary>A emenda na combinação última de maior aproveitamento, com os esforços da barra A no nó.</summary>
    public static (string? Combination, CalcStep? Trail, string? Problem) Governing(StructuralModel model, IDesignForces forces, SpliceConnection c)
    {
        var member = model.Members.FirstOrDefault(m => m.Id == c.MemberA);
        if (member is null)
        {
            return (null, null, $"Ligação {c.Id}: barra {c.MemberA} fora do modelo.");
        }

        var lying = member.Section.AxisOnLocalY == SectionAxis.Y;
        (string? Combination, CalcStep? Trail, string? Problem) worst = (null, null, $"Ligação {c.Id}: sem combinação última com esforços na barra {c.MemberA}.");
        foreach (var e in ConnectionForces.At(model, forces, c, ForceFilter.All).Where(x => x.Member == c.MemberA))
        {
            var f = e.Forces;
            var (trail, problem) = Check(model, c, f.N, lying ? f.Vy : f.Vz, lying ? f.Mz : f.My);
            if (trail is null)
            {
                return (null, null, problem);
            }

            if (worst.Trail is null || trail.Verdict!.Utilization > worst.Trail.Verdict!.Utilization)
            {
                worst = (e.Combination, trail, null);
            }
        }

        return worst;
    }
}
