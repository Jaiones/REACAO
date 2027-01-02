using Reacao.Codes.Design;
using Reacao.Core.Model;

namespace Reacao.Codes.Concrete;

/// <summary>
/// Os esforços do cálculo feito com o momento que o pilar passa a atrair numa seção de outra rigidez, sem calcular tudo de novo.
/// Em cada ponta o momento se reparte pela rigidez das barras do nó, com a viga alavanca da fundação (Cross): com a soma S das outras, ele muda de k/(k + S) para
/// k'/(k' + S). Ponta engastada no apoio segue a outra, de onde vem o giro; nó sem outra barra que gire junto (balanço) não muda.
/// shortcut: só as barras contam no nó, não a casca da laje; no pilar de laje lisa o momento fica como está, e a nota manda calcular de novo.
/// </summary>
internal sealed class StifferColumnForces : IDesignForces
{
    private readonly IDesignForces _source;
    private readonly int _member;
    private readonly double _length;
    private readonly (double Start, double End) _y, _z;

    public StifferColumnForces(StructuralModel model, Member today, Section larger, IDesignForces source)
    {
        (_source, _member, _length) = (source, today.Id, today.Length);
        _y = Growth(model, today, 1, today.Section.InertiaY, larger.InertiaY);
        _z = Growth(model, today, 2, today.Section.InertiaZ, larger.InertiaZ);
    }

    /// <summary>Quanto o momento em torno do eixo local cresce em cada ponta.</summary>
    private static (double Start, double End) Growth(StructuralModel model, Member m, int axis, double now, double then)
    {
        var axes = m.LocalAxes();
        double[] about = [axes[axis, 0], axes[axis, 1], axes[axis, 2]];
        var k = Stiffness(m, about);
        var ratio = then / now;
        double? At(Node node)
        {
            if (model.GetSupport(node.Id) is { } s && s.Fixes.Skip(3).Any(f => f))
                return null;
            var others = model.Members.Where(o => o.Id != m.Id && (o.Start.Id == node.Id || o.End.Id == node.Id)
                && (o.Start.Id == node.Id ? o.ConnectionAtStart : o.ConnectionAtEnd) is not { My: 0, Mz: 0 }).Sum(o => Stiffness(o, about)) + Levers(model, node, about);
            return ratio * (k + others) / (ratio * k + others);
        }

        var (a, b) = (At(m.Start), At(m.End));
        return (a ?? b ?? 1, b ?? a ?? 1);
    }

    // Rigidez ao giro em torno da direção dada (4EI/L); a torção da barra, pequena, fica de fora.
    private static double Stiffness(Member o, double[] about)
    {
        var axes = o.LocalAxes();
        double Square(int i) => Math.Pow(axes[i, 0] * about[0] + axes[i, 1] * about[1] + axes[i, 2] * about[2], 2);
        return 4 * o.Material.ElasticModulus / o.Length
            * (o.Section.InertiaY * (o.Modifiers?.BendingY ?? 1) * Square(1) + o.Section.InertiaZ * (o.Modifiers?.BendingZ ?? 1) * Square(2));
    }

    // A viga alavanca da sapata de divisa não está entre as barras do modelo: ao giro, vale EI/(e + v/3) na ponta do balanço e 3EI/v no pilar
    // interno, com v = ℓ − e. Sem a redução por fissuração, a favor da segurança: mais rígida, deixa crescer mais o momento do pilar.
    private static double Levers(StructuralModel model, Node node, double[] about) => model.Foundations.Sum(f =>
    {
        if (f is not { Kind: FoundationKind.EdgeFooting, LeverBeam: { } beam, LeverNode: { } inner } || model.FindNode(f.Columns[0].Node) is not { } n1 || model.FindNode(inner) is not { } n2
            || node.Id != n1.Id && node.Id != n2.Id || Math.Sqrt(Math.Pow(n2.X - n1.X, 2) + Math.Pow(n2.Y - n1.Y, 2)) is not (> 1e-6 and var span))
            return 0;
        var (dx, dy) = ((n2.X - n1.X) / span, (n2.Y - n1.Y) / span);
        var e = Math.Abs(f.OffsetX * dx + f.OffsetY * dy);
        if (e >= span)
            return 0;
        var ei = Catalogs.Materials.Concrete.FromFck(f.Fck / 1000).SecantModulus * beam.Width * Math.Pow(beam.Height, 3) / 12;
        return Math.Pow(dy * about[0] - dx * about[1], 2) * (node.Id == n1.Id ? ei / (e + (span - e) / 3) : 3 * ei / (span - e));
    });

    private SectionForces Grown(SectionForces f, SectionForces start, SectionForces end)
    {
        var t = f.X / _length;
        double Plus(double a, double b, (double Start, double End) g) => (g.Start - 1) * a * (1 - t) + (g.End - 1) * b * t;
        return f with
        {
            My = f.My + Plus(start.My, end.My, _y),
            Mz = f.Mz + Plus(start.Mz, end.Mz, _z),
            Vz = f.Vz * Math.Max(_y.Start, _y.End),
            Vy = f.Vy * Math.Max(_z.Start, _z.End),
        };
    }

    public object Analysis => this;

    public IReadOnlyList<DesignCombination> Combinations => _source.Combinations;

    public IReadOnlyList<SectionForces> Stations(int memberId, string combination) =>
        _source.Stations(memberId, combination) is var all && memberId == _member && all.Count > 0 ? [.. all.Select(f => Grown(f, all[0], all[^1]))] : all;

    public SectionForces? ForcesAt(int memberId, string combination, double x) =>
        _source.ForcesAt(memberId, combination, x) is { } f && memberId == _member && _source.Stations(memberId, combination) is { Count: > 0 } all ? Grown(f, all[0], all[^1])
            : _source.ForcesAt(memberId, combination, x);

    public SectionForces? CaseForcesAt(int memberId, string loadCase, double x) =>
        _source.CaseForcesAt(memberId, loadCase, x) is { } f && memberId == _member && _source.CaseForcesAt(memberId, loadCase, 0) is { } a && _source.CaseForcesAt(memberId, loadCase, _length) is { } b
            ? Grown(f, a, b) : _source.CaseForcesAt(memberId, loadCase, x);

    public double? Deflection(int memberId, string combination) => _source.Deflection(memberId, combination);

    public bool? SecondOrder => _source.SecondOrder;

    public (double B2, Stability.SwayClass Class)? Displaceability => _source.Displaceability;

    public (double Z, double Y)? DeflectionLocal(int memberId, string combination) => _source.DeflectionLocal(memberId, combination);

    public double DeflectionSpanFactor(int memberId) => _source.DeflectionSpanFactor(memberId);

    public IReadOnlyList<(int Member, double Length, bool Along)>? DeflectionSpan(int memberId) => _source.DeflectionSpan(memberId);

    public double CompositeStiffness(int memberId) => _source.CompositeStiffness(memberId);

    public (double Z, double Y)? CaseDeflectionLocal(int memberId, string loadCase) => _source.CaseDeflectionLocal(memberId, loadCase);

    public (double X, double Y, double Z)? NodeDisplacement(int nodeId, string combination) => _source.NodeDisplacement(nodeId, combination);

    public (double X, double Y, double Z)? CaseNodeDisplacement(int nodeId, string loadCase) => _source.CaseNodeDisplacement(nodeId, loadCase);
}
