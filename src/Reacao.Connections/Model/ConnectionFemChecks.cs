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
            checks.Add(WeldCheck(c, linear.Result, weld.Key, weld.ToList()));
        }

        // Filete sem nenhum elo na malha (as peças não se encostaram dentro da tolerância): reprova como não verificado, em vez de sumir.
        foreach (var op in fillets.Where(id => !linear.WeldLinks.Any(l => l.Operation == id)).Order())
        {
            checks.Add(new PartCheck(op, $"Solda {op}: sem contato com as peças na malha (não verificada)", double.PositiveInfinity, false));
        }

        if (linear.ConcretePressure > 0)
        {
            // shortcut: sem f_ck informado nem bloco na ligação, 20 MPa (a menor classe estrutural da NBR 6118); ler do apoio quando o modelo tiver o bloco.
            var fck = concreteFck ?? c.Operations.OfType<ConcreteBlockOperation>().FirstOrDefault()?.Fck ?? 20e3;
            var rd = Nbr8800ColumnBase.BearingStrength(fck, Math.Max(concreteAreaRatio, 1));
            checks.Add(Part(0, "Contato no concreto: maior pressão sob a placa (6.6.5)", linear.ConcretePressure / rd));
        }

        return checks;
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
    /// filete desse comprimento (θ = 0, do lado seguro).
    /// </summary>
    private static PartCheck WeldCheck(GenericConnection c, Solver.AnalysisResult r, int op, IReadOnlyList<FemWeldLink> links)
    {
        var w = c.Operations.OfType<WeldOperation>().First(o => o.Id == op).Weld;
        var each = links.Select(l =>
        {
            var near = links.Where(x => x != l).Select(x => (x.Point - l.Point).Length).Order().Take(2).ToList();
            var f = r.MemberEnd(l.Member);
            return (l.Point, Force: Math.Sqrt(f.FxJ * f.FxJ + f.FyJ * f.FyJ + f.FzJ * f.FzJ), Strip: near.Count == 0 ? w.Length : near.Average());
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
