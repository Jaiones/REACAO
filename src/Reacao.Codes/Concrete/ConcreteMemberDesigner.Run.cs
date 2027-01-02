using Reacao.Codes.Concrete.Detailing;
using Reacao.Codes.Design;
using Reacao.Core.Model;

namespace Reacao.Codes.Concrete;

/// <summary>Vão da viga contínua no x dela: a peça do modelo, o detalhe e o gráfico de As (pontos no x da viga inteira).</summary>
/// <param name="Reversed">A peça foi lançada do fim para o começo da viga.</param>
public sealed record BeamRunSpan(int Member, double From, double To, bool Reversed, ConcreteBeamDetail Detail, BeamSteelChart Steel)
{
    /// <summary>Furos na alma: no x da viga inteira e na altura, da face de baixo (m).</summary>
    public IReadOnlyList<(double From, double To, double Low, double High, bool Round)> Openings { get; init; } = [];
}

/// <summary>Barras iguais e juntas: a posição na viga inteira e as camadas (1 junto à face). <see cref="Side"/>: laterais, grampos e reforços de abertura.</summary>
public sealed record BeamRunBar(DetailedBar Bar, bool Side, IReadOnlyList<int> Layers)
{
    /// <summary>Barra dobrada em U deitada, com os dois ramos no mesmo trecho: o grampo do apoio extremo ou o par de laterais que fecha nele.</summary>
    public bool Loop { get; init; }
}

/// <summary>Faixa cotada de estribos; mais de uma posição no estribo de mais de dois ramos. <see cref="Lap"/>: os que se somam nas emendas.</summary>
public sealed record BeamRunStirrups(int Member, double From, double To, double Spacing, bool Lap, IReadOnlyList<(string Mark, int Count)> Sets);

/// <summary>Estribo desdobrado: medidas de fora, comprimento e quantidade na viga inteira.</summary>
public sealed record BeamStirrupShape(string Mark, double Diameter, int Count, double Width, double Height, double Length);

/// <summary>Barra cortada numa seção: do canto de baixo da viga, em m.</summary>
public sealed record BeamCutBar(double Y, double Z, double Diameter, string Mark);

/// <summary>
/// A viga inteira, com todos os vãos, como sai na folha: cada posição tem um número só, o mesmo do Revit (<see cref="ConcreteMemberDesigner.PositionsOf"/>),
/// e tudo é lido das barras no lugar, as da lista de ferros.
/// </summary>
public sealed record BeamRun(IReadOnlyList<BeamRunSpan> Spans, IReadOnlyList<(double From, double To, bool Column)> Supports, IReadOnlyList<BeamRunBar> Bars,
    IReadOnlyList<BeamRunStirrups> Stirrups, IReadOnlyList<BeamStirrupShape> Shapes)
{
    /// <summary>Barras de cima e de baixo que passam pelo vão, no x da peça do modelo.</summary>
    public IEnumerable<DetailedBar> BarsIn(int member)
    {
        var span = Spans.First(s => s.Member == member);
        return Bars.Where(b => !b.Side && b.Bar.End > span.From && b.Bar.Start < span.To).Select(b => b.Bar).Select(b => span.Reversed
            ? b with { Start = span.To - b.End, End = span.To - b.Start, HookStart = b.HookEnd, HookEnd = b.HookStart, LegStart = b.LegEnd, LegEnd = b.LegStart }
            : b with { Start = b.Start - span.From, End = b.End - span.From });
    }
}

public sealed partial class ConcreteMemberDesigner
{
    /// <summary>
    /// Posições de uma viga: um número para as barras iguais (tipo, bitola e trechos em centímetros inteiros, nos dois sentidos) e nenhum repetido com outra
    /// medida; os estribos vêm depois das longitudinais. Com a posição vão os trechos dela, os menores entre as barras que o arredondamento juntou.
    /// </summary>
    public static IReadOnlyDictionary<(RebarKind Kind, double Diameter, string Sides), (string Mark, IReadOnlyList<double> Sides)> PositionsOf(IEnumerable<RebarPlacement> bars) =>
        bars.OrderBy(b => b.Kind != RebarKind.Longitudinal).GroupBy(PositionKey)
            .Select((g, i) => (g.Key, Mark: $"N{i + 1}", Sides: g.Select(PositionSides).Aggregate((a, b) => [.. a.Zip(b, Math.Min)]))).ToDictionary(p => p.Key, p => (p.Mark, p.Sides));

    /// <summary>Tipo, bitola e trechos em centímetros inteiros, iguais nos dois sentidos da barra. O aço sai da bitola.</summary>
    public static (RebarKind Kind, double Diameter, string Sides) PositionKey(RebarPlacement b) => (b.Kind, b.Diameter, Written(PositionSides(b)));

    private static string Written(IEnumerable<double> sides) => string.Join("-", sides.Select(s => Math.Round(s * 100)));

    /// <summary>Trechos da barra em metros, no sentido em que a posição é escrita.</summary>
    public static IReadOnlyList<double> PositionSides(RebarPlacement b)
    {
        List<double> sides = [.. b.Points.Zip(b.Points.Skip(1), (p, q) => (q - p).Length)];
        List<double> back = [.. Enumerable.Reverse(sides)];
        return string.CompareOrdinal(Written(sides), Written(back)) <= 0 ? sides : back;
    }

    /// <summary>A viga inteira de que a barra do modelo é um vão, igual para qualquer vão dela; nulo sem detalhamento.</summary>
    public static BeamRun? RunOf(StructuralModel model, int memberId, IDesignForces forces)
    {
        // Na ordem do modelo, como o pacote do Revit: os números das posições saem os mesmos.
        var run = RunMembers(model, model.GetMember(memberId), anyWidth: true).ToHashSet();
        var pieces = model.Members.Where(m => run.Contains(m.Id))
            .Select(m => (Member: m, Rebars: BeamRebars(model, m.Id, forces), Steel: SteelAlong(model, m.Id, forces), Detail: SavedBeamDetail(model, m.Id, forces)))
            .Where(p => p is { Rebars: not null, Steel: not null, Detail: not null }).ToList();
        if (pieces.All(p => p.Member.Id != memberId))
            return null;

        var positions = PositionsOf(pieces.SelectMany(p => p.Rebars!.Bars));
        var first = pieces[0].Member;
        var dir = (first.EndPoint - first.StartPoint).Normalized();
        var zero = pieces.SelectMany(p => new[] { p.Member.StartPoint, p.Member.EndPoint }).Min(p => Vector3.Dot(p, dir));
        double X(Vector3 p) => Vector3.Dot(p, dir) - zero;

        var (spans, bars, stirrups, shapes) = (new List<BeamRunSpan>(), new List<BeamRunBar>(), new List<BeamRunStirrups>(), new Dictionary<string, BeamStirrupShape>());
        foreach (var (m, rebars, steel, detail) in pieces)
        {
            var (x0, x1) = (X(m.StartPoint), X(m.EndPoint));
            var reversed = x1 < x0;
            var (from, to) = (Math.Min(x0, x1), Math.Max(x0, x1));
            double At(double x) => reversed ? to - x : from + x;
            var chart = steel! with { Points = [.. steel.Points.Select(p => p with { X = At(p.X) }).OrderBy(p => p.X)], Start = reversed ? steel.End : steel.Start, End = reversed ? steel.Start : steel.End };
            spans.Add(new BeamRunSpan(m.Id, from, to, reversed, detail! with { Envelope = [.. detail.Envelope.Select(p => p with { X = At(p.X) }).OrderBy(p => p.X)] }, chart)
            {
                Openings = [.. m.WebOpenings.Select(o => (From: At(o.Position) - o.Width / 2, To: At(o.Position) + o.Width / 2, Low: detail!.Height / 2 + o.Offset - o.Height / 2,
                    High: detail.Height / 2 + o.Offset + o.Height / 2, Round: o.Shape == WebOpeningShape.Circle))],
            });

            var axes = m.LocalAxes();
            var (up, axis) = (new Vector3(axes[2, 0], axes[2, 1], axes[2, 2]), m.StartPoint + AxisOffsets(m).Start);
            foreach (var bar in rebars!.Bars)
            {
                var (mark, sides) = positions[PositionKey(bar)];
                if (bar.Kind == RebarKind.Longitudinal)
                    Add(bars, bar, mark, sides, X, p => Vector3.Dot(p - axis, up) < 0);
                else if (shapes.TryGetValue(mark, out var shape))
                    shapes[mark] = shape with { Count = shape.Count + bar.Count };
                else
                    shapes[mark] = new BeamStirrupShape(mark, bar.Diameter, bar.Count, bar.Points.Count > 1 ? (bar.Points[1] - bar.Points[0]).Length + bar.Diameter : 0,
                        bar.Points.Count > 2 ? (bar.Points[2] - bar.Points[1]).Length + bar.Diameter : 0, BarLength(bar));
            }

            stirrups.AddRange(Zones(m.Id, [.. rebars.Bars.Where(b => b.Kind != RebarKind.Longitudinal)], positions, X, dir, (from + chart.Start.Inner, to - chart.End.Inner)));
        }

        spans = [.. spans.OrderBy(s => s.From)];
        return new BeamRun(spans, [.. SupportsOf(spans)], [.. bars.OrderBy(b => b.Bar.Start)], stirrups, [.. shapes.Values.OrderBy(s => int.Parse(s.Mark[1..], System.Globalization.CultureInfo.InvariantCulture))]);
    }

    // Iguais que só se afastam para o gancho de uma passar por dentro do da outra: na folha, uma linha só.
    private const double Together = 0.10;

    // Uma barra a mais na lista da viga: junta-se às da mesma posição que ficam no mesmo trecho.
    private static void Add(List<BeamRunBar> bars, RebarPlacement bar, string mark, IReadOnlyList<double> sides, Func<Vector3, double> x, Func<Vector3, bool> low)
    {
        var p = bar.Points;
        var (from, to) = (p.Min(x), p.Max(x));
        // Perna: o trecho da ponta que não anda na direção da viga.
        double Leg(Vector3 tip, Vector3 corner) => bar.Layer > 0 && p.Count > 2 && Math.Abs(x(corner) - x(tip)) < 0.5 * (corner - tip).Length ? (corner - tip).Length : 0;
        var (start, end) = (Leg(p[0], p[1]), Leg(p[^1], p[^2]));
        if (x(p[0]) > x(p[^1]))
            (start, end) = (end, start);
        var side = bar.Layer == 0;
        var bottom = !side && low(Leg(p[0], p[1]) > 0 ? p[1] : p[0]);
        var at = bars.FindIndex(b => b.Bar.Mark == mark && b.Side == side && b.Bar.Bottom == bottom && Math.Abs(b.Bar.Start - from) < Together && Math.Abs(b.Bar.End - to) < Together);
        if (at < 0)
            bars.Add(new BeamRunBar(new DetailedBar(mark, bottom, bar.Count, bar.Diameter, from, to, start > 0, end > 0, sides.Sum(), "", start, end) { Bend = bar.BendDiameter }, side, side ? [] : [bar.Layer])
            {
                Loop = side && p.Count == 4 && Math.Abs(x(p[0]) - x(p[3])) < 1e-3 && Math.Abs(x(p[1]) - x(p[2])) < 1e-3 && Math.Abs(x(p[0]) - x(p[1])) > 0.01,
            });
        else
            bars[at] = bars[at] with { Bar = bars[at].Bar with { Quantity = bars[at].Bar.Quantity + bar.Count }, Layers = [.. bars[at].Layers.Append(bar.Layer).Where(l => l > 0).Distinct().Order()] };
    }

    // Faixas de estribo do vão: da face de um apoio à do outro, divididas no meio do caminho entre o último de uma e o primeiro da seguinte.
    private static IEnumerable<BeamRunStirrups> Zones(int member, List<RebarPlacement> stirrups, IReadOnlyDictionary<(RebarKind, double, string), (string Mark, IReadOnlyList<double> Sides)> positions,
        Func<Vector3, double> x, Vector3 dir, (double From, double To) faces)
    {
        var sets = new List<(double From, double To, double Spacing, bool Lap, List<(string Mark, int Count)> Sets)>();
        foreach (var s in stirrups)
        {
            var (a, z) = (x(s.Points[0]), x(s.Points[0]) + Vector3.Dot(s.Direction, dir) * (s.Count - 1) * s.Spacing);
            var (from, to) = (Math.Min(a, z), Math.Max(a, z));
            // O estribo de dentro encosta no de fora: mesma faixa.
            if (sets.Find(o => o.Lap == s.Lap && o.Sets[0].Count == s.Count && Math.Abs(o.From - from) < 2.5 * s.Diameter && Math.Abs(o.To - to) < 2.5 * s.Diameter) is { Sets: { } same })
                same.Add((positions[PositionKey(s)].Mark, s.Count));
            else
                sets.Add((from, to, s.Spacing, s.Lap, [(positions[PositionKey(s)].Mark, s.Count)]));
        }

        var main = sets.Where(s => !s.Lap).OrderBy(s => s.From).ToList();
        for (var i = 0; i < main.Count; i++)
            yield return new BeamRunStirrups(member, i == 0 ? Math.Min(faces.From, main[i].From) : (main[i - 1].To + main[i].From) / 2,
                i == main.Count - 1 ? Math.Max(faces.To, main[i].To) : (main[i].To + main[i + 1].From) / 2, main[i].Spacing, false, main[i].Sets);
        foreach (var s in sets.Where(s => s.Lap))
            yield return new BeamRunStirrups(member, s.From, s.To, s.Spacing, true, s.Sets);
    }

    // Apoios da viga: da face de fora à de dentro nas pontas e de um vão ao outro no meio; largura zero no nó sem pilar nem viga de apoio.
    private static IEnumerable<(double From, double To, bool Column)> SupportsOf(List<BeamRunSpan> spans)
    {
        for (var i = 0; i <= spans.Count; i++)
        {
            var (left, right) = (i > 0 ? spans[i - 1] : null, i < spans.Count ? spans[i] : null);
            var node = left?.To ?? right!.From;
            var (a, b) = (left is null ? right!.Steel.Start.Outer : left.Steel.End.Inner, right is null ? left!.Steel.End.Outer : right.Steel.Start.Inner);
            yield return (node - Math.Max(a, 0), node + Math.Max(b, 0), a + b > 1e-6);
        }
    }

    /// <summary>Barras longitudinais da viga inteira cortadas em x (da peça), com a posição da viga: as que vão para o Revit, no lugar delas.</summary>
    public static IReadOnlyList<BeamCutBar> CutBars(StructuralModel model, int memberId, double x, IDesignForces forces)
    {
        var m = model.GetMember(memberId);
        if (SavedBeamDetail(model, memberId, forces) is not { } detail)
            return [];
        var run = RunMembers(model, m, anyWidth: true).ToHashSet();
        var bars = model.Members.Where(o => run.Contains(o.Id)).SelectMany(o => BeamRebars(model, o.Id, forces)?.Bars ?? []).ToList();
        var positions = PositionsOf(bars);
        var axes = m.LocalAxes();
        Vector3 Axis(int i) => new(axes[i, 0], axes[i, 1], axes[i, 2]);
        var (offStart, offEnd) = AxisOffsets(m);
        var origin = m.StartPoint + offStart + (offEnd - offStart) * (x / m.Length);
        var cut = new List<BeamCutBar>();
        foreach (var bar in bars.Where(b => b.Kind == RebarKind.Longitudinal))
            foreach (var (p, q) in bar.Points.Zip(bar.Points.Skip(1)))
            {
                var (a, b) = (Vector3.Dot(p - origin, Axis(0)), Vector3.Dot(q - origin, Axis(0)));
                // O trecho que anda na viga e passa por x: a perna do gancho fica de pé e não corta.
                if (Math.Abs(b - a) < 0.5 * (q - p).Length || a * b > 0)
                    continue;
                var at = p + (q - p) * (-a / (b - a)) - origin;
                for (var i = 0; i < bar.Count; i++)
                    cut.Add(new BeamCutBar(Vector3.Dot(at + bar.Direction * (bar.Spacing * i), Axis(1)) + detail.Width / 2,
                        Vector3.Dot(at + bar.Direction * (bar.Spacing * i), Axis(2)) + detail.Height / 2, bar.Diameter, positions[PositionKey(bar)].Mark));
            }

        return cut;
    }
}
