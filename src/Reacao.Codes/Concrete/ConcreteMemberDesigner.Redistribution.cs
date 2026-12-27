using Reacao.Codes.Concrete.Beams;
using Reacao.Codes.Design;
using Reacao.Core.Model;

namespace Reacao.Codes.Concrete;

// Redistribuição dos momentos negativos das vigas contínuas nos pilares (NBR 6118:2023, 14.6.4.3), com o δ do critério.
public sealed partial class ConcreteMemberDesigner
{
    // Vão entre dois apoios (pilar, apoio ou fim da linha), no sentido da barra, que pode ter várias barras: um nó de viga transversal não corta o vão.
    private sealed record BeamSpan(Node From, Node To, double Length, double Offset, bool FreeEnd);

    /// <summary>
    /// Esforços da viga em cada combinação última, com os momentos negativos nos pilares internos reduzidos de M para δ·M. O
    /// mesmo ΔM sai dos dois lados do pilar, que assim não muda de momento, e desce em linha reta até o apoio seguinte: o
    /// positivo do vão cresce e a cortante acompanha a inclinação. Cada apoio usa o maior dos δ dos dois lados, e sobe para o
    /// que a posição da linha neutra admite (<see cref="MomentRedistribution"/>). O balanço, a ponta da linha e a viga que
    /// muda de largura não redistribuem.
    /// shortcut: a normal dos pilares e a carga nas fundações ficam as da análise elástica; a reação muda de ΔM/ℓ.
    /// </summary>
    private static (List<(string Combination, IReadOnlyList<SectionForces> Stations)> Lists, double Delta) UltimateStations(
        StructuralModel model, Member m, IDesignForces forces, IEnumerable<string> combinations, ConcreteCriteria criteria)
    {
        var elastic = combinations.Select(c => (Combination: c, Stations: forces.Stations(m.Id, c))).ToList();
        if (criteria.Redistribution >= 1 || SpanOf(model, m) is not { } span || Fck(m.Material) is not { } fck)
            return (elastic, 1);
        var concrete = new ConcreteDesignParameters(fck);
        var ends = new[] { SupportOf(model, m, span, atFrom: true, criteria), SupportOf(model, m, span, atFrom: false, criteria) };
        if (ends.All(e => e is null))
            return (elastic, 1);
        var smallest = 1.0;
        var result = elastic.Select(c =>
        {
            var (from, to) = (Relief(ends[0], c.Combination), Relief(ends[1], c.Combination));
            if (from + to <= 0)
                return c;
            var slope = (to - from) / span.Length;
            return (c.Combination, (IReadOnlyList<SectionForces>)c.Stations.Select(f =>
                f with { My = f.My + from + slope * (span.Offset + f.X), Vz = f.Vz + slope }).ToList());
        }).ToList();
        return (result, smallest);

        // ΔM do apoio na combinação, com o δ que as duas seções admitem.
        double Relief((Member Left, bool LeftAtStart, Member Right, bool RightAtStart, double Delta)? end, string combination)
        {
            if (end is not { } e)
                return 0;
            double At(Member k, bool start) => forces.Stations(k.Id, combination) is { Count: > 0 } s ? -(start ? s[0] : s[^1]).My : 0;
            var (left, right) = (At(e.Left, e.LeftAtStart), At(e.Right, e.RightAtStart));
            var basis = Math.Min(left, right);
            if (basis <= 0)
                return 0;
            var edge = criteria.NominalCover(ConcreteKind.Reinforced, CoverElement.BeamOrColumn) + 0.015;
            for (var delta = e.Delta; delta < 1 - 1e-9; delta += 0.01)
            {
                var reduced = (1 - delta) * basis;
                if (new[] { (e.Left, left - reduced), (e.Right, right - reduced) }.All(x => Ductile(x.Item1, x.Item2, delta)))
                {
                    smallest = Math.Min(smallest, delta);
                    return reduced;
                }
            }

            return 0;

            bool Ductile(Member k, double moment, double delta)
            {
                if (WebOf(k) is not var (b, h) || h <= 2 * edge)
                    return false;
                try
                {
                    var flex = RectangularBeamFlexure.Design(b, h, h - edge, edge, moment, concrete);
                    return !flex.DoubleReinforced && flex.X / (h - edge) <= MomentRedistribution.MaxNeutralAxisRatio(concrete, delta) + 1e-9;
                }
                catch (ArgumentException)
                {
                    return false;
                }
            }
        }
    }

    private static BeamSpan? SpanOf(StructuralModel model, Member m)
    {
        var (from, before, freeFrom) = Walk(m, m.Start);
        var (to, after, freeTo) = Walk(m, m.End);
        return ReferenceEquals(from, to) ? null : new BeamSpan(from, to, before + m.Length + after, before, freeFrom || freeTo);

        (Node End, double Length, bool Free) Walk(Member start, Node node)
        {
            var (current, length) = (start, 0.0);
            for (var i = 0; i < 100 && !IsBeamSupport(model, node); i++)
            {
                if (ContinuesAt(model, current, node) is not { } next)
                    return (node, length, !model.Members.Any(o => o != current && (o.Start == node || o.End == node)));
                current = model.GetMember(next);
                length += current.Length;
                node = current.Start == node ? current.End : current.Start;
            }

            return (node, length, false);
        }
    }

    private static bool IsBeamSupport(StructuralModel model, Node node) => model.GetSupport(node.Id) is not null
        || model.Members.Any(o => (o.Start == node || o.End == node) && model.EffectiveDesign(o).Role == MemberRole.Column);

    // As duas barras que se encontram no apoio e o δ dele; nulo quando a viga acaba ali ou um dos vãos é balanço.
    private static (Member Left, bool LeftAtStart, Member Right, bool RightAtStart, double Delta)? SupportOf(StructuralModel model, Member m, BeamSpan span,
        bool atFrom, ConcreteCriteria criteria)
    {
        var node = atFrom ? span.From : span.To;
        if (span.FreeEnd || !IsBeamSupport(model, node))
            return null;
        // A barra deste vão que chega ao apoio: a própria ou a última da caminhada.
        var mine = m;
        var at = atFrom ? m.Start : m.End;
        while (!ReferenceEquals(at, node))
        {
            if (ContinuesAt(model, mine, at) is not { } next)
                return null;
            mine = model.GetMember(next);
            at = mine.Start == at ? mine.End : mine.Start;
        }

        if (ContinuesAt(model, mine, node) is not { } beyond || model.GetMember(beyond) is var other && SpanOf(model, other) is not { FreeEnd: false })
            return null;
        try
        {
            var delta = Math.Max(criteria.Redistribution, ConcreteCriteria.For(model, other).Redistribution);
            return delta >= 1 ? null : (mine, mine.Start == node, other, other.Start == node, delta);
        }
        catch (FormatException)
        {
            return null;
        }
    }
}
