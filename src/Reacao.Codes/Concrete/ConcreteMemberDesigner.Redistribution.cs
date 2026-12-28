using Reacao.Codes.Concrete.Beams;
using Reacao.Codes.Design;
using Reacao.Core.Model;

namespace Reacao.Codes.Concrete;

// Redistribuição dos momentos negativos das vigas contínuas nos pilares (NBR 6118:2023, 14.6.4.3), com o δ do critério, e o
// piso do momento positivo da viga contínua sobre apoios simples (14.6.6.1 a).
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
        var (lists, delta) = Redistributed(model, m, forces, combinations, criteria);
        // O piso entra como outra lista da mesma combinação: o negativo da análise continua valendo na mesma seção.
        if (SimpleSpan(model, m) is { } span)
            lists = [.. lists, .. lists.Select(l => (l.Combination, Stations: PositiveFloor(m, span, forces, l))).Where(l => l.Stations.Count > 0)];
        return (lists, delta);
    }

    // Trechos do vão com a posição do começo e o sentido, quando os dois apoios são simples (sem pilar), e quais são internos.
    private sealed record SimpleSpanData(IReadOnlyList<(Member Member, double From, bool Along)> Pieces, double Length, bool FixFrom, bool FixTo);

    private static SimpleSpanData? SimpleSpan(StructuralModel model, Member m)
    {
        if (SpanOf(model, m) is not { FreeEnd: false } span || !Simple(span.From) || !Simple(span.To))
            return null;
        var (pieces, node, at) = (new List<(Member, double, bool)>(), span.From, 0.0);
        // Do apoio From, a barra que segue para dentro do vão: anda de m até ele e volta.
        var current = m;
        for (var n = m.Start; !ReferenceEquals(n, span.From);)
        {
            current = model.GetMember(ContinuesAt(model, current, n)!.Value);
            n = current.Start == n ? current.End : current.Start;
        }

        var (first, last) = (current, current);
        while (true)
        {
            var along = current.Start == node;
            pieces.Add((current, at, along));
            at += current.Length;
            (node, last) = (along ? current.End : current.Start, current);
            if (ReferenceEquals(node, span.To))
                break;
            current = model.GetMember(ContinuesAt(model, current, node)!.Value);
        }

        // Rótula no meio do vão ou viga sobre solo: a reta de Mohr não vale.
        if (pieces.Any(p => p.Item1.Foundation is { IsActive: true }
                || new[] { p.Item1.Start, p.Item1.End }.Any(n => !ReferenceEquals(n, span.From) && !ReferenceEquals(n, span.To) && !Rigid(p.Item1, n))))
            return null;
        var (from, to) = (Interior(first, span.From), Interior(last, span.To));
        return from || to ? new(pieces, at, from, to) : null;

        // shortcut: apoio elástico (viga sobre solo ou sobre mola) fica fora do piso; o recalque muda o momento de engastamento.
        bool Simple(Node n) => model.GetSupport(n.Id) is { } s && s.Fixes[2]
            && !model.Members.Any(o => (o.Start == n || o.End == n) && model.EffectiveDesign(o).Role == MemberRole.Column);
        // Apoio interno: a viga segue rígida dos dois lados até outro apoio. Rótula no apoio e balanço vizinho não engastam.
        bool Interior(Member k, Node n) => ContinuesAt(model, k, n) is { } id && model.GetMember(id) is var next && SpanOf(model, next) is { FreeEnd: false }
            && Rigid(k, n) && Rigid(next, n);
        static bool Rigid(Member k, Node n) => double.IsPositiveInfinity((k.Start == n ? k.ConnectionAtStart : k.ConnectionAtEnd).My);
    }

    /// <summary>
    /// Momento positivo não menor que o do vão com engastamento perfeito nos apoios internos (14.6.6.1 a). Sai das próprias
    /// seções: soma ao diagrama a reta que zera a rotação nesses apoios (analogia de Mohr, EI constante no vão).
    /// </summary>
    private static List<SectionForces> PositiveFloor(Member m, SimpleSpanData span, IDesignForces forces, (string Combination, IReadOnlyList<SectionForces> Stations) list)
    {
        var points = span.Pieces.SelectMany(p => forces.Stations(p.Member.Id, list.Combination)
            .Select(f => (X: p.From + (p.Along ? f.X : p.Member.Length - f.X), f.My))).OrderBy(p => p.X).ToList();
        // a = ∫M·(1 − x/ℓ)dx e b = ∫M·(x/ℓ)dx, proporcionais às rotações nas pontas.
        var (a, b, l) = (0.0, 0.0, span.Length);
        for (var i = 1; i < points.Count; i++)
        {
            var (p, q, dx) = (points[i - 1], points[i], points[i].X - points[i - 1].X);
            a += dx / 2 * (p.My * (1 - p.X / l) + q.My * (1 - q.X / l));
            b += dx / 2 * (p.My * p.X / l + q.My * q.X / l);
        }

        // Momentos a somar nas pontas: ℓ/3·c + ℓ/6·e = −a e ℓ/6·c + ℓ/3·e = −b, com zero na ponta que não é engastada.
        var (c, e) = (span.FixFrom, span.FixTo) switch
        {
            (true, true) => ((2 * b - 4 * a) / l, (2 * a - 4 * b) / l),
            (true, false) => (-3 * a / l, 0.0),
            _ => (0.0, -3 * b / l),
        };
        var piece = span.Pieces.First(p => p.Member.Id == m.Id);
        double At(double x) => (piece.From + (piece.Along ? x : m.Length - x)) / l;
        // A lista pode vir redistribuída; o engastamento sai sempre dos esforços da análise.
        var floor = list.Stations.Zip(forces.Stations(m.Id, list.Combination), (f, g) => (F: f, My: g.My + c * (1 - At(f.X)) + e * At(f.X))).ToList();
        return floor.Any(f => f.My > Math.Max(0, f.F.My) + 1e-6)
            ? floor.Select(f => f.F with { My = f.My > 0 ? ContinuousBeam.PositiveMoment(f.F.My, f.My) : f.F.My }).ToList() : [];
    }

    private static (List<(string Combination, IReadOnlyList<SectionForces> Stations)> Lists, double Delta) Redistributed(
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
                    return (node, length, !model.Members.Any(o => o != current && (o.Start == node || o.End == node) && model.EffectiveDesign(o).Role != MemberRole.Column));
                current = model.GetMember(next);
                length += current.Length;
                node = current.Start == node ? current.End : current.Start;
            }

            return (node, length, false);
        }
    }

    private static bool IsBeamSupport(StructuralModel model, Node node) => model.GetSupport(node.Id) is not null
        || model.Members.Any(o => (o.Start == node || o.End == node) && model.EffectiveDesign(o).Role == MemberRole.Column && Holds(model, o, node));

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
