using System.Globalization;
using Reacao.Codes.Concrete.Columns;
using Reacao.Codes.Concrete.Detailing;
using Reacao.Codes.Concrete.Foundations;
using Reacao.Codes.Design;
using Reacao.Core.Model;

namespace Reacao.Codes.Concrete;

// Nó de pórtico no topo do lance (NBR 6118:2023, 21.4): cortante no nó, canto de cobertura e as armaduras dele.
public sealed partial class ConcreteMemberDesigner
{
    /// <summary>Viga que chega engastada ao nó, com o sentido dela na direção estudada e o momento na face do pilar em cada combinação.</summary>
    private sealed record JointBeam(Member Beam, double Cos, double Width, double Height, double Lever, double Eccentricity, double Face);

    /// <summary>
    /// Nó no topo do lance numa direção da seção: medida do pilar ao longo dela, a transversal, a largura efetiva
    /// bj = (bv + bp)/2 ≤ bv + hp (Wight e MacGregor, 6ª ed., eq. 17-22a), que não passa de duas vezes a menor sobra ao lado da
    /// viga fora do eixo (ACI 318, 15.4.2), e o braço da viga mais alta.
    /// </summary>
    private sealed record Joint(string Axis, double Along, double Across, double Width, double Lever, List<JointBeam> Beams);

    private static List<Joint> TopJoints(StructuralModel model, Member m, double b, double h, bool circle, double edge)
    {
        var top = m.End.Z >= m.Start.Z ? m.End : m.Start;
        if (circle)
            b = h = b * Math.Sqrt(Math.PI) / 2; // quadrado de mesma área
        var axes = m.LocalAxes();
        Vector3 Offset(Member o) => AxisOffsets(o) is var (start, end) && o.Start.Id == top.Id ? start : end;
        var joints = new List<Joint>();
        foreach (var (axis, along, across) in new[] { (1, b, h), (2, h, b) })
        {
            Vector3 u = new(axes[axis, 0], axes[axis, 1], axes[axis, 2]), v = new(axes[3 - axis, 0], axes[3 - axis, 1], axes[3 - axis, 2]);
            var beams = new List<JointBeam>();
            foreach (var o in model.Members.Where(o => (o.Start.Id == top.Id || o.End.Id == top.Id) && IsRole(model, o, MemberRole.Beam)))
            {
                var (into, atStart) = (Along(o, top), o.Start.Id == top.Id);
                var cos = Vector3.Dot(into, u);
                if (Math.Abs(cos) <= 0.5 || Math.Abs(into.Z) > 0.5 || WebOf(o) is not var (bv, hv) || (atStart ? o.ConnectionAtStart : o.ConnectionAtEnd).My == 0)
                    continue;
                var shift = Offset(o) - Offset(m);
                var face = Math.Max(0, along / 2 / Math.Abs(cos) - Vector3.Dot(atStart ? o.OffsetAtStart : o.OffsetAtEnd, into));
                beams.Add(new(o, cos, bv, hv, 0.9 * (hv - edge), Math.Abs(Vector3.Dot(shift, v)), Math.Min(face, o.Length / 2)));
            }

            if (beams.Count == 0)
                continue;
            var width = beams.Min(x =>
            {
                // Só a parte da viga dentro do pilar conta.
                var bv = Math.Clamp(Math.Min(x.Width, (x.Width + across) / 2 - x.Eccentricity), 0, across);
                var side = Math.Max(0, across / 2 - bv / 2 - x.Eccentricity);
                return Math.Min(Math.Min((bv + across) / 2, bv + along), bv + 2 * side);
            });
            joints.Add(new(axis == 1 ? "y" : "z", along, across, width, beams.Max(x => x.Lever), beams));
        }

        return joints;
    }

    // Momento da viga na face do pilar; positivo traciona embaixo.
    private static double FaceMoment(JointBeam x, Node top, IDesignForces forces, string combination) =>
        forces.ForcesAt(x.Beam.Id, combination, x.Beam.Start.Id == top.Id ? x.Face : x.Beam.Length - x.Face)?.My ?? 0;

    /// <summary>
    /// Compressão diagonal no nó viga–pilar, por direção e na pior combinação. A cortante sai do equilíbrio da metade de baixo do nó
    /// (Wight e MacGregor, eq. 17-19): a soma das forças das barras das vigas, M/z na face, menos a cortante do lance; momentos de
    /// lados opostos que se equilibram não dão cortante. A biela a 45°, ou na diagonal do nó mais alto que largo, é atravessada
    /// pelas barras e pelos estribos: fcd2 (22.3.2).
    /// </summary>
    // shortcut: a força normal das vigas entra no nó sem dar cortante, e a favorável do pilar não alivia; ver se um nó real reprovar por pouco.
    private static (MemberCheck? Check, CriteriaIssue? Opening) JointChecks(StructuralModel model, Member m, double b, double h, bool circle, double edge, double gammaN,
        ConcreteDesignParameters concrete, IDesignForces forces, IReadOnlyList<string> combinations)
    {
        var top = m.End.Z >= m.Start.Z ? m.End : m.Start;
        MemberCheck? worst = null;
        foreach (var j in TopJoints(model, m, b, h, circle, edge))
        {
            var tan = Math.Max(1, j.Lever / j.Along);
            var limit = StrutAndTie.StrutStrength(StrutNode.Ctt, concrete) * tan / (1 + tan * tan);
            var resistance = limit * j.Width * j.Along;
            foreach (var c in combinations)
            {
                if (forces.ForcesAt(m.Id, c, top.Id == m.Start.Id ? 0 : m.Length) is not { } own)
                    continue;
                var moments = j.Beams.Select(x => FaceMoment(x, top, forces, c)).ToList();
                // Barras de cima puxam o nó para o lado da viga com momento negativo. V: resultante do que fica antes da seção (convencoes.md).
                var bars = j.Beams.Zip(moments).Sum(x => -x.Second / x.First.Lever * x.First.Cos);
                var column = (top.Id == m.Start.Id ? -1 : 1) * (j.Axis == "y" ? own.Vy : own.Vz);
                var v = gammaN * Math.Abs(column - bars);
                var u = resistance > 0 ? v / resistance : double.PositiveInfinity;
                if (v > 1e-6 && u > (worst?.Utilization ?? 0))
                    worst = new MemberCheck("NO_PORTICO", $"Nó viga–pilar no topo do lance, direção {j.Axis}", Norm with { Item = "21.4 e 22.3.2" }, c, own.X, u,
                        Step("NO_PORTICO", "Compressão diagonal no nó", "VSd,nó ≤ fcd2·senθ·cosθ·bj·hp", u,
                            Sym("VSd,nó", v, "kN", "cortante horizontal no nó"), Sym("F", gammaN * Math.Abs(bars), "kN", "forças M/z das vigas na face"),
                            Sym("Vp", gammaN * Math.Abs(column), "kN", "cortante do lance"), Sym("bj", j.Width, "m", "largura efetiva do nó"),
                            Sym("hp", j.Along, "m", "medida do pilar na direção"), Sym("z", j.Lever, "m", "braço da viga"), Sym("tgθ", tan, "", "biela no nó"),
                            Sym("fcd2", StrutAndTie.StrutStrength(StrutNode.Ctt, concrete), "kPa", "biela atravessada por tirantes"), Sym("VRd,nó", resistance, "kN", "resistência"))) { Forces = own };
            }
        }

        return (worst, Openings(model, m, b, h, circle, edge, concrete, forces, combinations).MaxBy(o => o.Moment / o.Limit) is { } w ? OpeningNote(w) : null);
    }

    /// <summary>Viga que abre o canto da cobertura, na pior combinação, com o momento que fissura o nó e o aço pedido nas barras inclinadas.</summary>
    private sealed record Opening(JointBeam Beam, double Moment, double Limit, double Steel, string Combination);

    /// <summary>
    /// Canto de cobertura com momento que traciona embaixo e fissura o nó: as vigas que o abrem. Barras inclinadas no canto de dentro com
    /// metade da armadura da viga (Wight e MacGregor, 6ª ed., 17-12; Silva e Giongo, cap. 5).
    /// </summary>
    private static List<Opening> Openings(StructuralModel model, Member m, double b, double h, bool circle, double edge, ConcreteDesignParameters concrete,
        IDesignForces forces, IEnumerable<string> combinations)
    {
        var top = m.End.Z >= m.Start.Z ? m.End : m.Start;
        if (Above(model, m) is not null)
            return [];
        return [.. TopJoints(model, m, b, h, circle, edge).Where(j => j.Beams.All(x => Math.Sign(x.Cos) == Math.Sign(j.Beams[0].Cos))).SelectMany(j => j.Beams).Select(x =>
        {
            var crack = 1.5 * 0.7 * concrete.Fctm / concrete.GammaC * x.Width * x.Height * x.Height / 6;
            var (my, c) = combinations.Select(c => (Moment: FaceMoment(x, top, forces, c), c)).DefaultIfEmpty().MaxBy(v => v.Moment);
            return new Opening(x, my, crack, StrutAndTie.TieSteel(Math.Max(my, 0) / x.Lever) / 2, c);
        }).Where(o => o.Moment > o.Limit).DistinctBy(o => o.Beam.Beam.Id)];
    }

    private const string NoInclinedBars = "Sem barras inclinadas";

    private static CriteriaIssue OpeningNote(Opening w) => new(CriteriaIssueKind.Note, "NO_ABRINDO", string.Create(CultureInfo.GetCultureInfo("pt-BR"),
        $"No canto da cobertura, a viga {w.Beam.Beam.Id} chega com {w.Moment:0.0} kN·m tracionando embaixo ({w.Combination}), que abre o nó e passa de {w.Limit:0.0} kN·m, o que o fissura. {NoInclinedBars} no canto de dentro ele resiste a cerca de um terço do momento da viga: ponha {w.Steel * 1e4:0.0} cm² a 45°, metade da armadura da viga."),
        Norm with { Item = "21.4" });

    // Com as barras no detalhamento, a nota diz quais saíram e o que falta (ensaios em Silva e Giongo, cap. 5: a resistência inteira pede laço e barra inclinada).
    private static CriteriaIssue WithInclinedBars(CriteriaIssue note, IReadOnlyList<CornerBars> bars) => note with
    {
        Message = note.Message[..note.Message.IndexOf(NoInclinedBars, StringComparison.Ordinal)] + string.Create(CultureInfo.GetCultureInfo("pt-BR"),
            $"O detalhamento do pilar põe {string.Join(" e ", bars.Select(x => $"{x.Bars.Count} φ {x.Bars[0].Diameter * 1000:0.#} a 45° no canto de dentro ({x.Bars[0].Mark}, viga {x.Beam})"))}. Falta fechar em laço a barra de baixo da viga dentro do nó: com o gancho que ela tem, o nó pode não chegar à resistência da viga."),
    };

    /// <summary>Barras inclinadas que o pilar leva por causa da viga <paramref name="Beam"/>.</summary>
    private sealed record CornerBars(int Beam, IReadOnlyList<RebarPlacement> Bars);

    /// <summary>
    /// Barras inclinadas do canto de cobertura que abre (<see cref="Openings"/>): passam a 45° rente ao canto de dentro e, onde o trecho inclinado
    /// não basta para ℓb,nec (9.4.2.5), seguem por baixo das barras de cima da viga e por dentro das de fora do pilar. Procuram o lugar mais
    /// livre entre as barras do nó. A viga torta em planta ou inclinada, o pilar circular e a barra que não cabe ficam só na nota.
    /// </summary>
    // shortcut: as duas pontas contam com má aderência, a favor da segurança (9.3.1 só dá a boa acima de 45°); separar se a perna ficar longa demais.
    private static (IReadOnlyList<CornerBars> Bars, bool Complete) OpeningCornerBars(StructuralModel model, int memberId, IDesignForces forces, IReadOnlyList<RebarPlacement> cage)
    {
        var column = model.GetMember(memberId);
        if (Above(model, column) is not null || Fck(column.Material) is not { } fck || ColumnFrame(model, memberId, forces) is not { Detail: { Circle: false } detail } frame)
            return ([], true);
        var (b, h, c, t) = (detail.Width, detail.Height, detail.Cover, detail.Stirrups.Diameter);
        var openings = Openings(model, column, b, h, false, c + 0.015, new ConcreteDesignParameters(fck), forces, forces.Combinations.Where(x => x.Ultimate).Select(x => x.Name));
        if (openings.Count == 0)
            return ([], true);

        var node = column.End.Z >= column.Start.Z ? column.End : column.Start;
        var aggregate = AggregateOf(model, column);
        var taken = new Occupied([node], aggregate);
        taken.Take(cage);
        foreach (var o in model.Members.Where(o => (o.Start == node || o.End == node) && IsRole(model, o, MemberRole.Beam) && WebOf(o) is not null))
            taken.Take(MainRebars(model, o, forces));

        var found = new List<CornerBars>();
        foreach (var (x, _, _, steel, _) in openings)
        {
            var into = Along(x.Beam, node);
            if (Math.Abs(x.Cos) < 0.99 || Math.Abs(into.Z) > 0.02 || SavedBeamDetail(model, x.Beam.Id, forces) is not { } beam || Fck(x.Beam.Material) is not { } fckBeam)
                continue;
            var u = Flat(into).Normalized();
            var v = new Vector3(-u.Y, u.X, 0);
            var origin = x.Beam.Start == node ? x.Beam.StartPoint + AxisOffsets(x.Beam).Start : x.Beam.EndPoint + AxisOffsets(x.Beam).End;
            var (along, across) = Math.Abs(Vector3.Dot((frame.At(frame.Top, b, 0) - frame.At(frame.Top, 0, 0)).Normalized(), u)) > 0.7 ? (b, h) : (h, b);
            var (center, side) = (Vector3.Dot(Flat(frame.Top - origin), u), Vector3.Dot(Flat(frame.Top - origin), v));
            var soffit = origin.Z + x.Beam.Section.Bounds!.ZMin;
            Vector3 At(double s, double w, double z) => new(origin.X + u.X * s + v.X * w, origin.Y + u.Y * s + v.Y * w, z);
            var concrete = new ConcreteDesignParameters(Math.Min(fck, fckBeam));
            var options = new List<(double Cost, double Area, IReadOnlyList<RebarPlacement> Bars)>();
            foreach (var phi in ConcreteCriteria.For(model, x.Beam).BarDiameters.Where(d => d is >= 0.008 and <= 0.0201))
            {
                var n = Math.Max(2, (int)Math.Ceiling(steel / (Math.PI * phi * phi / 4) - 1e-6));
                var step = phi + ClearNeed(phi, phi, vertical: false, aggregate);
                var from = Math.Max(-beam.Width / 2 + beam.Cover + beam.Stirrups.Diameter, side - across / 2 + c + t) + phi / 2;
                var to = Math.Min(beam.Width / 2 - beam.Cover - beam.Stirrups.Diameter, side + across / 2 - c - t) - phi / 2;
                if (to - from < (n - 1) * step - 1e-9)
                    continue;
                var area = n * Math.PI * phi * phi / 4;
                var anchorage = Anchorage.Necessary(phi, concrete, steel, area, goodBond: false);
                // Eixo da barra a e do canto de dentro; os fins do trecho a 45°, por baixo das barras de cima e por dentro das de fora.
                var e = (Math.Max(c + t, beam.Cover + beam.Stirrups.Diameter) + phi / 2) / Math.Sqrt(2);
                var (s0, z0) = (center + along / 2 - e, soffit + e);
                var high = soffit + beam.Height - beam.Cover - beam.Stirrups.Diameter - (beam.Top?.Diameter ?? beam.Bottom.Diameter) - ClearNeed(phi, beam.Top?.Diameter ?? phi, vertical: true, aggregate) - phi / 2;
                var outer = center - along / 2 + c + t + detail.Bars.Diameter + ClearNeed(phi, detail.Bars.Diameter, vertical: false, aggregate) + phi / 2;
                var (rise, fall) = (high - z0, s0 - outer);
                if (rise <= 0 || fall <= 0)
                    continue;
                var (up, down) = (Math.Min(rise, anchorage / Math.Sqrt(2)), Math.Min(fall, anchorage / Math.Sqrt(2)));
                var (legUp, legDown) = (anchorage - up * Math.Sqrt(2), anchorage - down * Math.Sqrt(2));
                if (s0 + up + legUp > x.Beam.Length || legDown > column.Length / 2)
                    continue;
                Vector3[] Points(double w) => [.. new[] { legDown > 0.01 ? At(s0 - down, w, z0 - down - legDown) : (Vector3?)null, At(s0 - down, w, z0 - down), At(s0 + up, w, z0 + up),
                    legUp > 0.01 ? At(s0 + up + legUp, w, z0 + up) : null }.OfType<Vector3>()];
                // n lugares na largura, cada um no mais livre que sobra, sem tirar a folga dos que faltam.
                var (places, cost) = (new List<double>(), 0.0);
                for (var i = 0; i < n; i++)
                {
                    var (lo, hi) = (from + i * step, to - (n - 1 - i) * step);
                    lo = Math.Max(lo, places.Count > 0 ? places[^1] + step : lo);
                    var count = Math.Max(1, (int)Math.Round((hi - lo) / 0.004));
                    var best = Enumerable.Range(0, count + 1).Select(k => lo + (hi - lo) * k / count).Select(w => (w, Cost: Math.Round(taken.Overlap(phi, Points(w)), 4)))
                        .OrderBy(y => y.Cost).ThenBy(y => Math.Abs(y.w - (from + (to - from) * (i + 0.5) / n))).First();
                    places.Add(best.w);
                    cost += best.Cost;
                }

                options.Add((cost, area, [.. places.Select(w => new RebarPlacement($"N{6 + found.Count}", RebarKind.Longitudinal, phi, Points(w), 0, 0, BeamDetailing.MandrelDiameter(phi)))]));
            }

            if (options.Count == 0)
                continue;
            var chosen = options.OrderBy(o => o.Cost).ThenBy(o => o.Area).First().Bars;
            taken.Take(chosen);
            found.Add(new(x.Beam.Id, chosen));
        }

        return (found, found.Count == openings.Count);
    }

    /// <summary>
    /// Estribos no nó do canto de cobertura que fecha (viga de um lado só, momento negativo) com viga mais alta que 1,5 vez o pilar: a força da
    /// barra de fora cresce da viga, M/zv, para o pilar, M/zp − N/2, e a diferença sai em tirantes horizontais (Wight e MacGregor, Figura
    /// 17-48; Código Modelo 1990, em Silva e Giongo, Figura 5.11). Devolve a área pedida nos dois ramos e a altura em que ela se espalha.
    /// </summary>
    private static (double Area, double Height) CornerTies(StructuralModel model, Member m, double b, double h, bool circle, double edge, IDesignForces forces)
    {
        if (Above(model, m) is not null)
            return default;
        var top = m.End.Z >= m.Start.Z ? m.End : m.Start;
        var worst = (Area: 0.0, Height: 0.0);
        foreach (var j in TopJoints(model, m, b, h, circle, edge).Where(j => j.Beams.All(x => Math.Sign(x.Cos) == Math.Sign(j.Beams[0].Cos))))
            foreach (var c in forces.Combinations.Where(c => c.Ultimate))
                foreach (var x in j.Beams.Where(x => x.Height > 1.5 * j.Along))
                {
                    var moment = -FaceMoment(x, top, forces, c.Name);
                    var normal = -(forces.ForcesAt(m.Id, c.Name, top.Id == m.Start.Id ? 0 : m.Length)?.N ?? 0);
                    var force = ColumnSecondOrder.GammaN(circle ? b : Math.Min(b, h)) * (moment * (1 / (0.9 * (j.Along - edge)) - 1 / x.Lever) - Math.Max(normal, 0) / 2);
                    if (moment > 0 && StrutAndTie.TieSteel(Math.Max(force, 0)) is var area && area > worst.Area)
                        worst = (area, x.Lever);
                }

        return worst;
    }

    /// <summary>Quantas vezes o passo dos estribos se divide no nó para cobrir <see cref="CornerTies"/>, até 3 cm, e a área que resulta.</summary>
    private static (int Extra, double Area) CornerPitch(double needed, double height, AdoptedStirrups stirrups)
    {
        double Provided(int k) => 2 * Math.PI * stirrups.Diameter * stirrups.Diameter / 4 * height / stirrups.Spacing * (k + 1);
        var k = 0;
        while (Provided(k) < needed && stirrups.Spacing / (k + 2) >= 0.03 - 1e-9)
            k++;
        return (k, Provided(k));
    }
}
