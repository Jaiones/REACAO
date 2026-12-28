using Reacao.Core.Model;

namespace Reacao.Core.Preprocessing;

/// <summary>Trecho de uma linha de carga (de <c>From</c> a <c>To</c> ao longo dela, m) sobre uma viga ou uma laje.</summary>
public sealed record LineSupport(double From, double To, Member? Member, double MemberFrom, double MemberTo, Plate? Plate)
{
    /// <summary>Pontas da carga na laje: a própria linha ou uma face da faixa que ela representa.</summary>
    public Vector3 Start { get; init; }

    public Vector3 End { get; init; }
}

/// <summary>Quem recebe uma linha de carga (parede, apoio de escada) que desce sobre a estrutura.</summary>
public static class LineSupports
{
    /// <summary>Distância máxima, na vertical, entre a linha e o eixo da viga ou o plano da laje (piso acabado e meia altura).</summary>
    public const double LevelGap = 0.35;

    /// <summary>Quem recebe a reação de uma ponta da escada, na largura dela.</summary>
    public static IReadOnlyList<LineSupport> Of(IEnumerable<Member> members, IEnumerable<Plate> plates, StairRun stair, bool end)
    {
        var (a, b) = stair.SupportLine(end);
        return Find(members.Where(IsHorizontal), plates.Where(IsHorizontal), a, b, 0.2);
    }

    public static bool IsHorizontal(Member m) => Math.Abs(m.Start.Z - m.End.Z) < 0.02 && m.Length > 0.05;

    public static bool IsHorizontal(Plate p) => p.Kind == PlateKind.Slab && p.Outline.Max(v => v.Z) - p.Outline.Min(v => v.Z) < 0.02;

    /// <summary>
    /// Trechos da linha sobre as vigas paralelas a ela (a de cota e eixo mais próximos primeiro; as larguras precisam se
    /// sobrepor) e, no que sobrar, sobre as lajes. O que não aparece em nenhum trecho está sem apoio.
    /// </summary>
    /// <param name="beams">Barras horizontais.</param>
    /// <param name="slabs">Lajes horizontais.</param>
    /// <param name="width">Largura da faixa que a linha representa (espessura da parede), m.</param>
    public static IReadOnlyList<LineSupport> Find(IEnumerable<Member> beams, IEnumerable<Plate> slabs, Vector3 a, Vector3 b, double width)
    {
        var line = new Line(a, b);
        var spots = new List<LineSupport>();
        var free = new List<(double From, double To)> { (0, line.Length) };
        var under = beams.Where(m => Math.Abs(m.Start.Z - a.Z) <= LevelGap)
            .Select(m => (Member: m, Over: Over(m, a, b, width))).Where(x => x.Over is not null)
            .OrderBy(x => Math.Round(Math.Abs(x.Member.Start.Z - a.Z), 2)).ThenBy(x => x.Over!.Value.Distance);
        foreach (var (m, over) in under)
        {
            Take(over!.Value.From, over.Value.To, (from, to) =>
            {
                double Along(double s)
                {
                    var p = line.At(s);
                    return Math.Clamp(((p.X - m.Start.X) * (m.End.X - m.Start.X) + (p.Y - m.Start.Y) * (m.End.Y - m.Start.Y)) / m.Length, 0, m.Length);
                }

                var (x, y) = (Along(from), Along(to));
                return new LineSupport(from, to, m, Math.Min(x, y), Math.Max(x, y), null);
            });
        }

        foreach (var p in slabs.Where(p => Math.Abs(p.Outline[0].Z - a.Z) <= LevelGap).OrderBy(p => Math.Abs(p.Outline[0].Z - a.Z)))
        {
            // Parede na borda da laje: o eixo pode cair no contorno ou logo fora dele; a carga entra por uma das faces dela.
            foreach (var side in new[] { 0, 0.5, -0.5 }.Select(k => line.Beside(k * width)))
            {
                foreach (var (from, to) in Inside(p, side))
                    Take(from, to, (x, y) => new LineSupport(x, y, null, 0, 0, p) { Start = side.At(x), End = side.At(y) });
            }
        }

        return spots;

        void Take(double from, double to, Func<double, double, LineSupport> spot)
        {
            foreach (var f in free.ToList())
            {
                var (x, y) = (Math.Max(from, f.From), Math.Min(to, f.To));
                if (y - x <= 0.02)
                    continue;
                spots.Add(spot(x, y));
                free.Remove(f);
                if (x - f.From > 0.02)
                    free.Add((f.From, x));
                if (f.To - y > 0.02)
                    free.Add((y, f.To));
            }
        }
    }

    /// <summary>Trecho da linha sobre a viga paralela a ela, quando as duas larguras se sobrepõem em planta; nulo sem isso.</summary>
    public static (double From, double To, double Distance)? Over(Member m, Vector3 start, Vector3 end, double thickness)
    {
        var length = double.Hypot(end.X - start.X, end.Y - start.Y);
        var (ux, uy) = ((end.X - start.X) / length, (end.Y - start.Y) / length);
        (double S, double T) Local(Node n) => ((n.X - start.X) * ux + (n.Y - start.Y) * uy, (n.Y - start.Y) * ux - (n.X - start.X) * uy);
        var (a, b) = (Local(m.Start), Local(m.End));
        if (Math.Abs(b.T - a.T) > 0.05 * m.Length) // mais de 3° fora do paralelo
            return null;
        var width = m.Section.Bounds is { } box ? box.YMax - box.YMin : 0.15;
        var distance = Math.Abs(a.T + b.T) / 2;
        if (distance > (width + thickness) / 2)
            return null;
        var (from, to) = (Math.Max(Math.Min(a.S, b.S), 0), Math.Min(Math.Max(a.S, b.S), length));
        return to - from > 0.02 ? (from, to, distance) : null;
    }

    private sealed record Line(Vector3 A, Vector3 B)
    {
        public double Length { get; } = double.Hypot(B.X - A.X, B.Y - A.Y);

        public Line Beside(double by)
        {
            var side = new Vector3((A.Y - B.Y) / Length * by, (B.X - A.X) / Length * by, 0);
            return by == 0 ? this : new(A + side, B + side);
        }

        public Vector3 At(double s) => A + (B - A) * (s / Length);
    }

    /// <summary>Trechos da linha dentro da laje e fora das aberturas dela.</summary>
    private static IEnumerable<(double From, double To)> Inside(Plate plate, Line wall)
    {
        var rings = new[] { plate.Outline }.Concat(plate.Openings ?? []).ToList();
        var cuts = new List<double> { 0, wall.Length };
        var (dx, dy) = ((wall.B.X - wall.A.X) / wall.Length, (wall.B.Y - wall.A.Y) / wall.Length);
        foreach (var ring in rings)
        {
            for (var i = 0; i < ring.Count; i++)
            {
                var (a, b) = (ring[i], ring[(i + 1) % ring.Count]);
                var (ex, ey) = (b.X - a.X, b.Y - a.Y);
                var det = dx * ey - dy * ex;
                if (Math.Abs(det) < 1e-9)
                    continue;
                var s = ((a.X - wall.A.X) * ey - (a.Y - wall.A.Y) * ex) / det;
                var t = ((a.X - wall.A.X) * dy - (a.Y - wall.A.Y) * dx) / det;
                if (s > 0 && s < wall.Length && t is >= -1e-9 and <= 1 + 1e-9)
                    cuts.Add(s);
            }
        }

        cuts.Sort();
        for (var i = 1; i < cuts.Count; i++)
        {
            var mid = wall.At((cuts[i - 1] + cuts[i]) / 2);
            if (cuts[i] - cuts[i - 1] > 1e-6 && Within(rings[0], mid) && !rings.Skip(1).Any(r => Within(r, mid)))
                yield return (cuts[i - 1], cuts[i]);
        }

        static bool Within(IReadOnlyList<Vector3> ring, Vector3 p)
        {
            var inside = false;
            for (int i = 0, j = ring.Count - 1; i < ring.Count; j = i++)
            {
                if ((ring[i].Y > p.Y) != (ring[j].Y > p.Y) && p.X < (ring[j].X - ring[i].X) * (p.Y - ring[i].Y) / (ring[j].Y - ring[i].Y) + ring[i].X)
                    inside = !inside;
            }

            return inside;
        }
    }
}
