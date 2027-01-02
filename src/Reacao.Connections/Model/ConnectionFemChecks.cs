using Reacao.Codes.Nbr;
using Reacao.Connections.Design;
using Reacao.Core.Model;

namespace Reacao.Connections.Model;

public static partial class ConnectionFem
{
    /// <summary>
    /// Verificação pelos elementos finitos (8.8a, ADR 0163), por peça como em <see cref="ConnectionParts.ByPart"/>:
    /// parafusos e chumbadores pelas forças das barras da malha (tração, cortante por plano, pressão de contato em cada
    /// peça e interação, NBR 8800 6.3), soldas de filete pela força de cada elo na sua faixa de cordão (6.2.5), e chapas e
    /// perfis pela deformação plástica de 5% (<paramref name="plastic"/>) ou, sem ela, por σ_vM/f_y da análise linear; com
    /// placa de base apoiada no concreto, a maior pressão sob ela contra σ_c,Rd (NBR 8800, 6.6.5).
    /// </summary>
    /// <param name="concreteFck">f_ck do concreto sob a placa (kN/m²); nulo = o do bloco de concreto da ligação ou, sem ele, 20 MPa.</param>
    /// <param name="concreteAreaRatio">A_2/A_1 de 6.6.5 (1 sem informação, a favor da segurança).</param>
    /// <remarks>shortcut: forças de parafusos e soldas da análise linear, até a 8.8b dar ao parafuso a mola não linear da norma.</remarks>
    public static IReadOnlyList<PartCheck> Check(StructuralModel model, GenericConnection c, ConnectionFemResult linear, FemPlasticResult? plastic = null,
        double? concreteFck = null, double concreteAreaRatio = 1)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(c);
        c = ConnectionOperations.Prepared(model, c);
        ArgumentNullException.ThrowIfNull(linear);
        var checks = new List<PartCheck>();
        if (plastic is { Converged: false })
        {
            checks.Add(new PartCheck(0, "Análise elastoplástica: não convergiu antes da carga (mecanismo ou dificuldade numérica; inconclusiva)", double.PositiveInfinity, false));
        }

        checks.AddRange(plastic is { Converged: true }
            ? plastic.Parts.Select(p => new PartCheck(p.Part, "Deformação plástica (limite de 5%)", p.PlasticStrain / PlasticLimit, p.Ok))
            : linear.Parts.Select(p => new PartCheck(p.Part, "Tensão de von Mises (regime linear)", p.Utilization, p.Utilization <= 1)));

        foreach (var bolt in linear.BoltLinks.GroupBy(l => (l.Operation, l.Bolt)))
        {
            checks.AddRange(BoltChecks(model, c, linear.Result, bolt.Key.Operation, bolt.Key.Bolt, bolt.ToList()));
        }

        // Só as soldas de filete: o contato soldado (as abas de uma cantoneira, por exemplo) não tem cordão a verificar.
        var fillets = c.Operations.OfType<WeldOperation>().Select(o => o.Id).ToHashSet();
        foreach (var weld in linear.WeldLinks.Where(l => fillets.Contains(l.Operation)).GroupBy(l => l.Operation))
        {
            checks.Add(WeldCheck(model, c, linear, weld.Key, weld.ToList()));
        }

        // Filete sem nenhum elo na malha (as peças não se encostaram dentro da tolerância): reprova como não verificado, em vez de sumir.
        foreach (var op in fillets.Where(id => !linear.WeldLinks.Any(l => l.Operation == id)).Order())
        {
            checks.Add(new PartCheck(op, $"Solda {op}: sem contato com as peças na malha (não verificada)", double.PositiveInfinity, false));
        }

        checks.AddRange(PartialContact(model, c, linear.WeldLinks, fillets));

        if (linear.ConcretePressure > 0)
        {
            // shortcut: sem f_ck informado nem bloco na ligação, 20 MPa (a menor classe estrutural da NBR 6118); ler do apoio quando o modelo tiver o bloco.
            var fck = concreteFck ?? c.Operations.OfType<ConcreteBlockOperation>().FirstOrDefault()?.Fck ?? 20e3;
            var rd = Nbr8800ColumnBase.BearingStrength(fck, Math.Max(concreteAreaRatio, 1));
            checks.Add(Part(0, "Contato no concreto: maior pressão sob a placa (6.6.5)", linear.ConcretePressure / rd));
        }

        return checks;
    }

    /// <summary>Distância (m) até a borda da ponta da barra em que um elo da solda conta como cordão naquela borda: a meia
    /// espessura da mesa ou da alma (o elo fica no plano médio da casca) mais uma malha.</summary>
    internal const double PartialContactReach = 0.04;

    /// <summary>
    /// Filete na ponta de uma barra que encosta só em parte (uma mesa sim, a outra não), pela geometria: o comprimento das
    /// bordas da ponta que têm elo da malha precisa dar para os filetes declarados entre a barra e a peça (90 %, ou do
    /// contorno inteiro quando o declarado passa dele). Vale também para o filete de parte da ponta (só as mesas) quando ele
    /// não cabe nas bordas encostadas: a malha solda só parte do cordão e a força de cada elo engana. Reprova como não
    /// verificada, como o filete sem contato nenhum.
    /// shortcut: filete de parte da ponta que cabe nas bordas encostadas passa, mesmo que a borda dele seja a sem contato
    /// (a operação não diz quais bordas solda; avisar todo filete parcial com borda livre alarmava a chapa soldada na alma
    /// da viga); resolver quando a solda guardar as bordas.
    /// </summary>
    private static IEnumerable<PartCheck> PartialContact(StructuralModel model, GenericConnection c, IReadOnlyList<FemWeldLink> all, IReadOnlySet<int> fillets)
    {
        var pairs = c.Operations.OfType<WeldOperation>().Where(w => fillets.Contains(w.Id) && (w.Part < 0 || w.TargetIsMember))
            .GroupBy(w => (w.Part, w.Target, w.TargetIsMember));
        IReadOnlyList<PartSolid>? bodies = null;
        foreach (var pair in pairs)
        {
            var ids = pair.Select(w => w.Id).ToHashSet();
            var links = all.Where(l => ids.Contains(l.Operation)).Select(l => l.Point).Distinct().ToList();
            if (links.Count == 0)
            {
                continue; // sem contato nenhum: já reprova acima
            }

            var member = pair.Key.Part < 0 ? -pair.Key.Part : pair.Key.Target;
            bodies ??= ConnectionGeometry.Members(model, c);
            if (bodies.FirstOrDefault(b => b.Part == -member) is not { Faces.Count: > 0 } body)
            {
                continue;
            }

            var cap = body.Faces[0];
            // Cordão na ponta: a maior parte dos elos no plano dela (o filete ao longo da barra, como o da alma da mísula
            // na mesa da viga, fica de fora).
            var normal = cap.Select((v, i) => Vector3.Cross(v, cap[(i + 1) % cap.Length])).Aggregate((x, y) => x + y); // Newell: vale com vértices alinhados
            if (normal.Length < 1e-12 || links.Count(p => Math.Abs(Vector3.Dot(p - cap[0], normal)) / normal.Length <= PartialContactReach) * 2 < links.Count)
            {
                continue;
            }

            // Bordas encostadas: a de 5 cm ou mais com algum elo no trecho do meio; a curta (espessura da mesa) com elo perto
            // do meio dela. O cordão declarado precisa caber nelas: se não cabe, parte dele está numa borda sem contato.
            var edges = cap.Select((v, i) => (A: v, B: cap[(i + 1) % cap.Length])).Select(e => (e.A, e.B, L: (e.B - e.A).Length)).Where(e => e.L > 1e-9).ToList();
            bool Touching((Vector3 A, Vector3 B, double L) e) => e.L >= 0.05
                ? links.Any(p => NearMiddle(e.A, e.B, p))
                : links.Any(p => (p - (e.A + e.B) * 0.5).Length <= PartialContactReach);
            var touching = edges.Where(Touching).Sum(e => e.L);
            var declared = pair.Sum(w => w.Weld.Length);
            if (touching > 0 && touching < 0.9 * Math.Min(declared, edges.Sum(e => e.L)))
            {
                yield return new PartCheck(pair.Min(w => w.Id), $"Solda {string.Join(", ", ids.Order())}: a ponta da barra {member} encosta só em parte na malha ({touching * 1000:0} de {declared * 1000:0} mm de cordão sobre bordas encostadas; não verificada)",
                    double.PositiveInfinity, false);
            }
        }
    }

    // O ponto fica a até PartialContactReach da borda, no trecho do meio dela (15 % a 85 %), para o elo do canto não contar nas duas bordas.
    private static bool NearMiddle(Vector3 a, Vector3 b, Vector3 p)
    {
        var d = b - a;
        var t = Vector3.Dot(p - a, d) / Vector3.Dot(d, d);
        return t is >= 0.15 and <= 0.85 && (p - (a + d * t)).Length <= PartialContactReach;
    }

    private static IEnumerable<PartCheck> BoltChecks(StructuralModel model, GenericConnection c, Solver.AnalysisResult r, int op, int index, IReadOnlyList<FemBoltLink> links)
    {
        var (layout, anchor) = c.Operations.First(o => o.Id == op) switch
        {
            BoltOperation b => (b.Layout, false),
            AnchorOperation a => (a.Layout, true),
            _ => throw new InvalidOperationException(),
        };
        // Chumbador em barra de aço de catálogo (a base da biblioteca usa ASTM A36): f_ub = f_u do aço, como parafuso comum.
        var material = anchor && !ConnectionMaterials.Bolts.Any(x => string.Equals(x.Name, layout.Grade.Trim(), StringComparison.OrdinalIgnoreCase))
            ? new BoltMaterial(layout.Grade, ConnectionMaterials.Steel(layout.Grade).Fy, ConnectionMaterials.Steel(layout.Grade).Fu, BoltKind.Common)
            : ConnectionMaterials.Bolt(layout.Grade);
        var forces = links.Select(l =>
        {
            var f = r.MemberEnd(l.Member);
            return (Link: l, Tension: Math.Max(f.FxJ, 0), Shear: Math.Sqrt(f.FyJ * f.FyJ + f.FzJ * f.FzJ));
        }).ToList();
        var tension = forces.Max(x => x.Tension);
        var shear = forces.Max(x => x.Shear);
        var name = $"{(anchor ? "Chumbador" : "Parafuso")} {op}.{index + 1}";
        var tRd = Nbr8800Connections.BoltTension(layout.Diameter, material, anchorRod: anchor, force: tension).Resistance;
        var vRd = Nbr8800Connections.BoltShear(layout.Diameter, material, layout.ThreadsInShearPlane, planes: 1, force: shear).Resistance;
        yield return Part(op, $"{name}: tração", tension / tRd);
        yield return Part(op, $"{name}: cortante", shear / vRd);
        yield return Part(op, $"{name}: tração e cortante (6.3.3.4)", Nbr8800Connections.BoltInteraction(tension, tRd, shear, vRd).Value);

        // Pressão de contato em cada peça de aço, com a maior força cortante dos planos que encostam nela.
        foreach (var (part, t) in links.SelectMany(l => new[] { (l.PartA, l.ThicknessA), (l.PartB, l.ThicknessB) }).Where(x => x.Item1 != 0).Distinct())
        {
            var v = forces.Where(x => x.Link.PartA == part || x.Link.PartB == part).Max(x => x.Shear);
            var steel = part > 0
                ? ConnectionMaterials.Steel(ConnectionFem.PartSteel(c, part))
                : MemberSteel(model.Members.First(m => m.Id == -part));
            var step = Parts.Bearing(layout, t, steel, v, string.Empty, edge: true);
            yield return Part(part, $"{name}: pressão de contato", v / step.Value);
        }
    }

    /// <summary>Meia janela (m) em que o pico de força do filete se espalha.</summary>
    internal const double WeldSpread = 0.050;

    /// <summary>
    /// Cada elo leva a força da faixa de cordão em volta dele (metade da distância aos dois vizinhos mais próximos). O
    /// filete é dúctil e redistribui o pico da análise linear (canto reentrante, ponta da mísula) ao longo do cordão:
    /// cada elo é verificado pela soma das forças e das faixas dos elos a até <see cref="WeldSpread"/> dele, como um
    /// filete desse comprimento (θ = 0, do lado seguro). No pé do pilar (ponta da barra soldada na placa com chumbadores) a
    /// compressão passa por contato, como na conta fechada da base (<see cref="Design.ColumnBaseDesign"/>) e em AISC 360-22,
    /// J1.4(a): o filete leva a tração e a cortante.
    /// </summary>
    private static PartCheck WeldCheck(StructuralModel model, GenericConnection c, ConnectionFemResult fem, int op, IReadOnlyList<FemWeldLink> links)
    {
        var r = fem.Result;
        var weld = c.Operations.OfType<WeldOperation>().First(o => o.Id == op);
        var w = weld.Weld;
        var (bar, plate) = weld.TargetIsMember ? (weld.Target, weld.Part) : weld.Part < 0 ? (-weld.Part, weld.Target) : (0, 0);
        Vector3? foot = c.Operations.OfType<AnchorOperation>().Any(a => a.Parts.Contains(plate)) && model.Members.FirstOrDefault(m => m.Id == bar) is { } column
            ? BracingTemplates.Direction(column, c.Node) : null;
        double Force(FemWeldLink l)
        {
            var f = r.MemberEnd(l.Member);
            var total = f.FxJ * f.FxJ + f.FyJ * f.FyJ + f.FzJ * f.FzJ;
            if (foot is not { } u)
            {
                return Math.Sqrt(total);
            }

            var m = fem.Mesh.GetMember(l.Member);
            var a = m.LocalAxes();
            var normal = f.FxJ * (a[0, 0] * u.X + a[0, 1] * u.Y + a[0, 2] * u.Z) + f.FyJ * (a[1, 0] * u.X + a[1, 1] * u.Y + a[1, 2] * u.Z) + f.FzJ * (a[2, 0] * u.X + a[2, 1] * u.Y + a[2, 2] * u.Z);
            // Tração positiva: a força na ponta J puxa no sentido de I para J.
            var along = (m.End.X - m.Start.X) * u.X + (m.End.Y - m.Start.Y) * u.Y + (m.End.Z - m.Start.Z) * u.Z;
            return Math.Sqrt(Math.Max(0, normal * along < 0 ? total - normal * normal : total));
        }

        var each = links.Select(l =>
        {
            var near = links.Where(x => x != l).Select(x => (x.Point - l.Point).Length).Order().Take(2).ToList();
            return (l.Point, Force: Force(l), Strip: near.Count == 0 ? w.Length : near.Average());
        }).ToList();
        var worst = 0.0;
        foreach (var l in each)
        {
            // shortcut: janela fixa de ±50 mm (em linha reta, pode pegar elo de outro cordão a menos disso); trocar por análise plástica da solda quando houver.
            var window = each.Where(x => (x.Point - l.Point).Length <= WeldSpread + 1e-9).ToList();
            worst = Math.Max(worst, window.Sum(x => x.Force) / Nbr8800Connections.FilletWeld(w.Leg, window.Sum(x => x.Strip), w.ElectrodeStrength).Resistance);
        }

        return Part(op, $"Solda {op}: filete pelas forças da malha", worst);
    }

    private static PartCheck Part(int part, string title, double utilization) => new(part, title, utilization, utilization <= 1);

    private static SteelGrade MemberSteel(Member m)
    {
        // shortcut: aço da barra pelo nome do material; sem catálogo, MR250, até a barra guardar o aço.
        var g = Catalogs.Materials.SteelGrades.Of(m.Material) ?? Catalogs.Materials.SteelGrades.MR250;
        return new SteelGrade(g.Fy, g.Fu, g.ElasticModulus, g.ShearModulus);
    }
}
