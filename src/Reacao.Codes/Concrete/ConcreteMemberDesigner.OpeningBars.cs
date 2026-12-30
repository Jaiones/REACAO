using Reacao.Codes.Concrete.Beams;
using Reacao.Codes.Concrete.Detailing;
using Reacao.Codes.Design;
using Reacao.Core.Model;

namespace Reacao.Codes.Concrete;

/// <summary>Armadura própria de um banzo da abertura: as barras junto dela e os estribos fechados só na altura do banzo.</summary>
public sealed record ChordSteel(double Height, AdoptedBars Inner, AdoptedStirrups Stirrups);

/// <summary>
/// Barras de uma abertura na alma da viga (21.3): as dos dois banzos, os estribos da altura da viga de cada lado
/// (<paramref name="Beside"/>, <paramref name="BesideCount"/> por lado) e a bitola das inclinadas dos cantos, m; zero onde elas não cabem.
/// As das faces de fora são as da própria viga, que o detalhamento reforça.
/// </summary>
public sealed record OpeningSteel(MemberWebOpening Opening, ChordSteel Upper, ChordSteel Lower, AdoptedStirrups Beside, int BesideCount, double Corner);

// Barras das aberturas que a verificação cobre (Openings.cs).
public sealed partial class ConcreteMemberDesigner
{
    private sealed record OpeningNeed(MemberWebOpening Opening, Chord Upper, Chord Lower, double Hang);

    // O que cada abertura sem dispensa e dentro do alcance da conta pede.
    private static List<OpeningNeed> OpeningNeeds(Member m, double b, double h, double cover, ConcreteDesignParameters concrete, ConcreteCriteria criteria,
        List<(string Combination, SectionForces F)> stations, IDesignForces forces) =>
        [.. m.WebOpenings.Where(o => Hole(m, o, b, h, cover, concrete, stations) is { Result: { Allowed: true, Exempt: false }, Why: null })
            .Select(o => (o, Chords(m, o, b, h, cover, concrete, criteria, stations, forces).Need)).Select(x => new OpeningNeed(x.o, x.Need.Upper, x.Need.Lower, x.Need.Hang))];

    /// <summary>
    /// Escolhe as barras de uma abertura; nulo quando não cabem, e a nota FURO_ARMADURA pede para armar à mão. Todos os estribos têm
    /// a bitola dos da viga, porque abraçam as barras dela. <paramref name="low"/> e <paramref name="high"/>: do lado de fora ao fim das camadas da viga, m.
    /// </summary>
    private static OpeningSteel? OpeningBars(OpeningNeed need, double length, double b, double h, double cover, ConcreteDesignParameters concrete,
        ConcreteCriteria criteria, AdoptedStirrups hoops, double low, double high, double outer)
    {
        var o = need.Opening;
        var t = hoops.Diameter;
        var area = Math.PI * t * t / 4;
        var reach = Math.Min(o.Position, length - o.Position) - o.Width / 2 - cover;
        var legsMost = Enumerable.Range(1, 6).Select(i => 2 * i).Where(n => n == 2 || BeamDetailing.LegSpacing(b, cover, new(t, 1, n)) >= 0.04).ToList();

        ChordSteel? Chord(Chord c, double layers, bool top)
        {
            foreach (var phi in criteria.BarDiameters.Order())
            {
                var edge = cover + t + phi / 2;
                var count = Math.Max(2, (int)Math.Ceiling(c.FaceAt(edge) / (Math.PI * phi * phi / 4) - 1e-9));
                if (count > BarChoice.PerLayer(b - 2 * (cover + t), phi, criteria.Aggregate) || c.Height < layers + edge + phi / 2 + Math.Max(Math.Max(0.02, phi), 0.5 * criteria.Aggregate) - 1e-9
                    || Anchorage.Basic(phi, concrete, 500_000, goodBond: !top || h - c.Height + edge <= 0.30) > reach + 1e-9)
                    continue;
                var d = c.Height - edge;
                var legs = legsMost.FirstOrDefault(n => BeamDetailing.LegSpacing(b, cover, new(t, 1, n)) <= BeamDetailing.MaxLegSpacing(d, c.Strut, 1) + 1e-9
                    && Spacing(n) >= 0.05 - 1e-9);
                if (legs > 0)
                    return new(c.Height, new(count, phi), new(t, Spacing(legs), legs));

                // 18.3.3.2 e, para a barra comprimida não flambar, 12φ (18.4.3).
                double Spacing(int n) => Math.Floor(100 * Math.Min(Math.Min(n * area / c.HoopsAt(edge), BeamDetailing.MaxSpacing(d, c.Strut, 1)), 12 * Math.Min(phi, outer)) + 1e-9) / 100;
            }

            return null;
        }

        if (Chord(need.Upper, high, true) is not { } upper || Chord(need.Lower, low, false) is not { } lower)
            return null;
        // Estribos de cada lado em h/3, a partir do cobrimento da abertura.
        var zone = h / 3 - cover - t / 2;
        foreach (var legs in legsMost.Where(n => n >= hoops.Legs))
        {
            var count = Math.Max((int)Math.Ceiling(need.Hang / (legs * area) - 1e-9), (int)Math.Ceiling(zone / hoops.Spacing - 1e-9) + 1);
            if (zone / (count - 1) is var s && s >= 0.04 - 1e-9)
                return new(o, upper, lower, new(t, s, legs), count,
                    // shortcut: 1 φ 10 por canto em cada lateral, sem conta, porque os esforços já estão nos banzos e nos estribos ao lado.
                    Room(upper, high) && Room(lower, low) && b >= 2 * (cover + t + Math.Max(upper.Inner.Diameter, lower.Inner.Diameter) + 2 * CornerBar) + 0.02 ? CornerBar : 0);
        }

        return null;

        // No banzo elas correm entre a camada da viga e a de dentro, com o vão livre de 18.3.2.2 para as duas.
        bool Room(ChordSteel c, double layers) => c.Height >= CornerDepth(layers, criteria.Aggregate) + CornerBar / 2 + CornerGap(criteria.Aggregate, c.Inner.Diameter) + c.Inner.Diameter + t + cover - 1e-9;
    }

    private const double CornerBar = 0.010;

    private static double CornerGap(double aggregate, double phi) => Math.Max(Math.Max(0.02, phi), 0.5 * aggregate);

    // Da face da viga ao eixo do trecho reto da barra inclinada, depois das camadas dela.
    // shortcut: com barra da viga acima de 20 mm a folga pedida é o φ dela; medir pela bitola se aparecer.
    private static double CornerDepth(double layers, double aggregate) => layers + CornerGap(aggregate, 0) + CornerBar / 2;

    // Estribos do conjunto fora do trecho [from, to], em conjuntos contínuos.
    private static IEnumerable<(double X0, int Count, double Spacing)> Outside((double X0, int Count, double Spacing) set, IReadOnlyList<(double From, double To)> gaps)
    {
        var start = 0;
        for (var i = 0; i <= set.Count; i++)
        {
            var x = set.X0 + i * set.Spacing;
            if (i < set.Count && !gaps.Any(g => x > g.From - 1e-9 && x < g.To + 1e-9))
                continue;
            if (i > start)
                yield return (set.X0 + start * set.Spacing, i - start, set.Spacing);
            start = i + 1;
        }
    }

    // Barra reta que atravessaria a abertura, em dois pedaços até o cobrimento dela.
    private static IEnumerable<RebarPlacement> AroundOpenings(StructuralModel model, IReadOnlyList<Member> run, RebarPlacement bar, IDesignForces forces)
    {
        List<List<Vector3>> pieces = [[.. bar.Points]];
        foreach (var m in run)
        {
            if (SavedBeamDetail(model, m.Id, forces) is not { Openings.Count: > 0 } detail)
                continue;
            var axes = m.LocalAxes();
            var (ex, ez) = (new Vector3(axes[0, 0], axes[0, 1], axes[0, 2]), new Vector3(axes[2, 0], axes[2, 1], axes[2, 2]));
            var origin = m.StartPoint + AxisOffsets(m).Start;
            foreach (var o in detail.Openings.Select(p => p.Opening))
            {
                var (from, to) = (o.Position - o.Width / 2 - detail.Cover, o.Position + o.Width / 2 + detail.Cover);
                pieces = [.. pieces.SelectMany(points =>
                {
                    for (var i = 1; i < points.Count; i++)
                    {
                        var (p, q) = (points[i - 1], points[i]);
                        var (xp, xq) = (Vector3.Dot(p - origin, ex), Vector3.Dot(q - origin, ex));
                        if (Math.Min(xp, xq) > from || Math.Max(xp, xq) < to || Math.Abs(Vector3.Dot(p - origin, ez) - o.Offset) > o.Height / 2 + detail.Cover)
                            continue;
                        Vector3 On(double x) => p + (q - p) * ((x - xp) / (xq - xp));
                        var (near, far) = xp < xq ? (from, to) : (to, from);
                        return new List<List<Vector3>> { new([.. points.Take(i), On(near)]), new([On(far), .. points.Skip(i)]) };
                    }

                    return [points];
                })];
            }
        }

        return pieces.Count == 1 ? [bar] : pieces.Select(p => bar with { Points = p });
    }

    // Barras de cada abertura da viga, com as marcas depois das que ela já tem.
    private static IEnumerable<RebarPlacement> OpeningRebars(Member m, ConcreteBeamDetail detail, ConcreteDesignParameters concrete, Func<double, double, double, Vector3> at, Vector3 ex, int mark)
    {
        var (b, h, c, t) = (detail.Width, detail.Height, detail.Cover, detail.Stirrups.Diameter);
        var e = c + t / 2;
        var (low, high) = OuterLayers(detail);

        IEnumerable<RebarPlacement> Closed(double x0, double z0, double z1, AdoptedStirrups s, int count)
        {
            RebarPlacement Hoop(double x, double y0, double y1) => new($"N{mark}", RebarKind.Stirrup, t, [at(x, y0, z0), at(x, y1, z0), at(x, y1, z1), at(x, y0, z1)], 135, Math.Max(5 * t, 0.05),
                BeamDetailing.StirrupMandrel(t), count, s.Spacing, ex);
            yield return Hoop(x0, e, b - e);
            mark++;
            var inner = BeamDetailing.InnerLegs(b, c, s);
            foreach (var (y0, y1) in inner)
                yield return Hoop(x0 + t, y0, y1);
            if (inner.Count > 0)
                mark++;
        }

        foreach (var p in detail.Openings)
        {
            var o = p.Opening;
            var (from, to) = (o.Position - o.Width / 2, o.Position + o.Width / 2);
            var (under, over) = (p.Lower.Height, h - p.Upper.Height);
            foreach (var (chord, top) in new[] { (p.Upper, true), (p.Lower, false) })
            {
                var phi = chord.Inner.Diameter;
                var edge = c + t + phi / 2;
                var z = top ? over + edge : under - edge;
                // Além da abertura, a altura do banzo mais ℓb, até o cobrimento do nó.
                var run = chord.Height + Anchorage.Basic(phi, concrete, 500_000, goodBond: z <= (h < 0.60 ? 0.30 : h - 0.30));
                var (x0, x1) = (Math.Max(from - run, c), Math.Min(to + run, m.Length - c));
                for (var i = 0; i < chord.Inner.Count; i++)
                {
                    var y = edge + (b - 2 * edge) * i / (chord.Inner.Count - 1);
                    yield return new RebarPlacement($"N{mark}", RebarKind.Longitudinal, phi, [at(x0, y, z), at(x1, y, z)], 0, 0, BeamDetailing.MandrelDiameter(phi));
                }

                mark++;
                var count = Math.Max(1, (int)Math.Ceiling(o.Width / chord.Stirrups.Spacing - 1e-9));
                var first = from + (o.Width - (count - 1) * chord.Stirrups.Spacing) / 2;
                foreach (var hoop in Closed(first, top ? over + e : e, top ? h - e : under - e, chord.Stirrups, count))
                    yield return hoop;
            }

            foreach (var x0 in new[] { from - e - (p.BesideCount - 1) * p.Beside.Spacing, to + e })
            {
                var start = mark;
                foreach (var hoop in Closed(x0, e, h - e, p.Beside, p.BesideCount))
                    yield return hoop;
                if (x0 < from)
                    mark = start; // os dois lados são iguais
            }

            if (p.Corner <= 0)
                continue;
            // Inclinadas a 45° nos quatro cantos, cruzando a fissura que sai deles: ℓb para cada lado, seguindo retas onde a camada da viga
            // as encontra. Cada diagonal da abertura num plano, para as dos cantos vizinhos passarem encostadas.
            var (d, lb) = (p.Corner, Anchorage.Basic(p.Corner, concrete, 500_000, goodBond: false));
            var plane = c + t + Math.Max(p.Upper.Inner.Diameter, p.Lower.Inner.Diameter) + d / 2;
            foreach (var (side, up) in new[] { (-1, 1), (1, 1), (-1, -1), (1, -1) })
            {
                var off = (c + d / 2) / Math.Sqrt(2);
                var (x, z) = ((side < 0 ? from : to) + side * off, (up > 0 ? over : under) + up * off);
                List<(double X, double Z)> Arm(int along, int rise)
                {
                    var level = rise > 0 ? h - CornerDepth(high, detail.Aggregate) : CornerDepth(low, detail.Aggregate);
                    var climb = Math.Min(Math.Abs(level - z), lb / Math.Sqrt(2));
                    var rest = lb - climb * Math.Sqrt(2);
                    var turn = (X: x + along * climb, Z: z + rise * climb);
                    return rest < 0.05 ? [turn] : [turn, (Math.Clamp(turn.X + along * rest, c, m.Length - c), turn.Z)];
                }

                List<(double X, double Z)> path = [.. Enumerable.Reverse(Arm(-side, up)), .. Arm(side, -up)];
                var y = plane + (side * up < 0 ? 0 : d);
                foreach (var at0 in new[] { y, b - y })
                    yield return new RebarPlacement($"N{mark}", RebarKind.Longitudinal, d, [.. path.Select(q => at(q.X, at0, q.Z))], 0, 0, BeamDetailing.MandrelDiameter(d));
                mark++;
            }
        }
    }

    // Da face ao fim das camadas de baixo e das de cima da viga, m.
    private static (double Low, double High) OuterLayers(ConcreteBeamDetail d)
    {
        double End(AdoptedBars? bars, double vibrator) => bars is null ? d.Cover + d.Stirrups.Diameter + 0.008
            : 2 * BeamDetailing.FaceEdge(bars, d.Width, d.Cover, d.Stirrups.Diameter, d.Aggregate, vibrator) - d.Cover - d.Stirrups.Diameter;
        return (End(d.Bottom, 0), End(d.Top, d.VibratorGap));
    }
}
