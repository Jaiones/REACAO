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

        if (Misaligned(model, c) is { } problem)
        {
            return (null, problem);
        }

        return (Core(c.Id, d, bf, tf, tw, ConnectionMaterials.Steel(member.Material), c.FlangePlate, c.FlangeBolts, c.WebPlate, c.WebBolts, axial, shear, moment), null);
    }

    /// <summary>As contas da emenda com talas (<see cref="Check"/>) para um perfil I d × b_f × t_f × t_w.</summary>
    internal static CalcStep Core(int id, double d, double bf, double tf, double tw, Codes.Nbr.SteelGrade steel, ConnectionPlate fp, BoltGroup fb, ConnectionPlate wp, BoltGroup wb,
        double axial, double shear, double moment)
    {
        var (n, v, m) = (Math.Abs(axial), Math.Abs(shear), Math.Abs(moment));
        var af = bf * tf;
        var aw = (d - 2 * tf) * tw;
        var area = 2 * af + aw;
        var h = d - tf;
        var mf = m * af / (af + aw / 6);
        var flange = mf / h + n * af / area;
        var root = new CalcStep { Id = Prefix, Title = $"Ligação {id}: emenda com talas" };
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
        var each = flange / fb.Count;
        var plate = ConnectionMaterials.Steel(fp.Steel);
        root.Add(Nbr8800Connections.BoltShear(fb.Diameter, ConnectionMaterials.Bolt(fb.Grade), fb.ThreadsInShearPlane, planes: 1, gripLength: fp.Thickness + tf, jointLength: n > 0 ? (fb.Columns - 1) * fb.Gauge : 0, force: each).Trail
            .Titled("Parafuso da mesa, corte simples"));
        Parts.Spacing(root, fb, fp.Thickness, Prefix + ".mesa");
        root.Add(Parts.Bearing(fb, fp.Thickness, plate, each, "Pressão de contato na tala da mesa", edge: true));
        root.Add(Parts.Bearing(fb, tf, steel, each, "Pressão de contato na mesa", edge: true));
        var hole = Nbr8800Tension.HoleWidth(Nbr8800Connections.Hole(fb.Diameter, HoleKind.Standard).Width);
        // Chapa de emenda parafusada: A_e = A_n, até 0,85·A_g (6.5.3).
        root.Add(Nbr8800Connections.ElementTension(fp.Height * fp.Thickness, (fp.Height - fb.Rows * hole) * fp.Thickness, plate, boltedSplicePlate: true, force: flange).Trail
            .Titled("Tração na tala da mesa"));
        // A tala da outra mesa vai comprimida (6.5.4): flamba entre as primeiras colunas de parafusos dos dois lados da junta,
        // L_e = 2·(distância à junta), com K = 1 (a favor da segurança) e r = t/√12. Faltava (pedido de 26/12).
        root.Add(Nbr8800Connections.ElementCompression(fp.Height * fp.Thickness, 2 * fb.EndDistance, fp.Thickness / Math.Sqrt(12), plate, flange).Trail
            .Titled("Compressão na tala da mesa"));
        // A mesa da barra leva a mesma força na seção dos furos (NBR 8800, 5.2.2 e 5.2.3; achado da ponte OpenSees, 22/12).
        root.Add(Nbr8800Tension.Resistance(bf * tf, (bf - fb.Rows * hole) * tf, 1, steel, flange).Trail
            .Titled("Tração na mesa da barra, seção dos furos"));
        // Colapso por rasgamento (6.5.6) da tala e da mesa: dois planos de corte ao longo das linhas de parafusos e a tração
        // entre as linhas (bloco do meio) ou das linhas às bordas (dois blocos de fora), o menor. Faltava (26/12).
        // Na tala o bloco sai pela ponta de fora (metade do comprimento menos a distância à junta); na mesa da barra, pela
        // ponta na junta. shortcut: sem descontar a folga da junta na mesa; ler a folga se apertar.
        root.Add(Parts.EndBlock(fb, fp.Width / 2 - fb.EndDistance, fp.Height, fp.Thickness, plate, flange, "Colapso por rasgamento da tala da mesa"));
        root.Add(Parts.EndBlock(fb, fb.EndDistance + (fb.Columns - 1) * fb.Gauge, bf, tf, steel, flange, "Colapso por rasgamento da mesa da barra"));

        // Alma: duas talas, corte duplo; momento que sobra mais V·a, com a do centro do grupo à junta.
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
        root.Add(Nbr8800Connections.BoltShear(wb.Diameter, ConnectionMaterials.Bolt(wb.Grade), wb.ThreadsInShearPlane, planes: 2, gripLength: 2 * wp.Thickness + tw, force: web).Trail
            .Titled("Parafuso da alma, corte duplo"));
        Parts.Spacing(root, wb, wp.Thickness, Prefix + ".alma");
        root.Add(Parts.Bearing(wb, wp.Thickness, webPlate, web / 2, "Pressão de contato na tala da alma", edge: true));
        root.Add(Parts.Bearing(wb, tw, steel, web, "Pressão de contato na alma", edge: true));
        var webHole = Nbr8800Tension.HoleWidth(Nbr8800Connections.Hole(wb.Diameter, HoleKind.Standard).Width);
        root.Add(Nbr8800Connections.ElementShear(2 * wp.Height * wp.Thickness, 2 * (wp.Height - wb.Rows * webHole) * wp.Thickness, webPlate, v).Trail
            .Titled("Cisalhamento das talas da alma"));
        // As duas talas levam o momento do grupo e a parcela de N (Pfeil, problema 9.10.1), e o bloco sai por baixo e pela ponta
        // de fora. Faltavam (leitura do Pfeil, 29/12).
        var (pair, webAxial) = (2 * wp.Thickness, n * aw / area);
        root.Add(Parts.NetFlexure(wp.Height, pair, wb, webPlate, m - mf + v * a, webAxial, "Flexão das talas da alma na seção líquida", "M_w, momento no grupo da alma",
            Prefix + ".alma", "problema resolvido 9.10.1"));
        var top = wp.Height - wb.EdgeDistance;
        var reach = wp.Width / 2 - wb.EndDistance;
        root.Add(Nbr8800Connections.BlockShear(top * pair, (top - (wb.Rows - 0.5) * webHole) * pair, (reach - (wb.Columns - 0.5) * webHole) * pair, webPlate,
            uniformTension: wb.Columns == 1, force: v).Trail.Titled("Colapso por rasgamento das talas da alma"));
        if (webAxial > 0)
        {
            root.Add(Parts.EndBlock(wb, reach, wp.Height, pair, webPlate, webAxial, "Colapso por rasgamento das talas da alma, força normal"));
            root.Add(Parts.EndBlock(wb, wb.EndDistance + (wb.Columns - 1) * wb.Gauge, d - 2 * tf, tw, steel, webAxial, "Colapso por rasgamento da alma da barra, força normal"));
        }

        return Parts.Close(root);
    }

    /// <summary>
    /// A emenda com talas só vale entre duas barras alinhadas (até 1°), de mesmo perfil e com a alma no mesmo plano (até 1°)
    /// que se encontram no nó; senão diz por quê.
    /// </summary>
    public static string? Misaligned(StructuralModel model, SpliceConnection c)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(c);
        var (a, b) = (model.Members.FirstOrDefault(m => m.Id == c.MemberA), model.Members.FirstOrDefault(m => m.Id == c.MemberB));
        if (a is null || b is null)
        {
            return $"Ligação {c.Id}: barra {(a is null ? c.MemberA : c.MemberB)} fora do modelo.";
        }

        if (!new[] { a, b }.All(m => m.Start.Id == c.Node || m.End.Id == c.Node))
        {
            return $"Ligação {c.Id}: as barras {a.Id} e {b.Id} não se encontram no nó {c.Node}.";
        }

        var cos1 = Math.Cos(Math.PI / 180);
        var (ra, rb) = (a.LocalAxes(), b.LocalAxes());
        double Dot(int i, int j) => Math.Abs(ra[i, 0] * rb[j, 0] + ra[i, 1] * rb[j, 1] + ra[i, 2] * rb[j, 2]);
        if (Dot(0, 0) < cos1)
        {
            return $"Ligação {c.Id}: as barras {a.Id} e {b.Id} não estão alinhadas (ângulo de {Math.Acos(Math.Min(1, Dot(0, 0))) * 180 / Math.PI:F1}°); a emenda com talas pede barras no mesmo eixo.";
        }

        if (a.Section.AxisOnLocalY != b.Section.AxisOnLocalY || Dot(1, 1) < cos1)
        {
            return $"Ligação {c.Id}: as barras {a.Id} e {b.Id} estão giradas uma em relação à outra; a emenda com talas pede a alma no mesmo plano.";
        }

        var names = new[] { "d", "bf", "tf", "tw" };
        if (names.Any(n => ConnectionChecks.Dimension(a, n) is not { } x || ConnectionChecks.Dimension(b, n) is not { } y || Math.Abs(x - y) > 0.0005))
        {
            return $"Ligação {c.Id}: as barras {a.Id} ({a.Section.Name}) e {b.Id} ({b.Section.Name}) têm perfis diferentes; a emenda com talas pede o mesmo perfil.";
        }

        return null;
    }

    /// <summary>
    /// Maior força da barra na emenda ou na ligação rígida (kN), para a força mínima de 6.1.5.2: a resultante de N e das
    /// cortantes mais a força das mesas, M/d, porque o momento passa pela ligação como par de forças.
    /// </summary>
    internal static double LargestForce(StructuralModel model, IDesignForces forces, SteelConnection c, Member member)
    {
        var depth = ConnectionChecks.Dimension(member, "d") ?? double.PositiveInfinity;
        return ConnectionForces.At(model, forces, c, ForceFilter.All).Where(x => x.Member == member.Id).Select(x => x.Forces)
            .Select(f => Math.Sqrt(f.N * f.N + f.Vy * f.Vy + f.Vz * f.Vz) + Math.Max(Math.Abs(f.My), Math.Abs(f.Mz)) / depth).DefaultIfEmpty(0).Max();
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
        var scale = MinimumForce.Scale(model, forces, member, LargestForce(model, forces, c, member));
        foreach (var e in ConnectionForces.At(model, forces, c, ForceFilter.All).Where(x => x.Member == c.MemberA))
        {
            var f = e.Forces;
            var (trail, problem) = Check(model, c, f.N * scale, (lying ? f.Vy : f.Vz) * scale, lying ? f.Mz : f.My);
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
