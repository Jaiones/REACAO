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
        var roof = Above(model, m) is null;
        MemberCheck? worst = null;
        (double Moment, double Limit, int Beam, double Steel, string Combination)? opening = null;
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

                // Canto de cobertura que abre: sem barras inclinadas o nó rompe logo depois de fissurar na diagonal.
                if (!roof || j.Beams.Any(x => Math.Sign(x.Cos) != Math.Sign(j.Beams[0].Cos)))
                    continue;
                foreach (var (x, my) in j.Beams.Zip(moments))
                {
                    var crack = 1.5 * 0.7 * concrete.Fctm / concrete.GammaC * x.Width * x.Height * x.Height / 6;
                    if (my > crack && my / crack > (opening is { } o ? o.Moment / o.Limit : 0))
                        opening = (my, crack, x.Beam.Id, StrutAndTie.TieSteel(my / x.Lever) / 2, c);
                }
            }
        }

        return (worst, opening is not { } w ? null : new CriteriaIssue(CriteriaIssueKind.Note, "NO_ABRINDO", string.Create(CultureInfo.GetCultureInfo("pt-BR"),
            $"No canto da cobertura, a viga {w.Beam} chega com {w.Moment:0.0} kN·m tracionando embaixo ({w.Combination}), que abre o nó e passa de {w.Limit:0.0} kN·m, o que o fissura. Sem barras inclinadas no canto de dentro ele resiste a cerca de um terço do momento da viga: ponha {w.Steel * 1e4:0.0} cm² a 45°, metade da armadura da viga."),
            Norm with { Item = "21.4" }));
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
