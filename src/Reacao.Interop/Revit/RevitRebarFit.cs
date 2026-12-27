namespace Reacao.Interop.Revit;

/// <summary>Movimento rígido (giro e translação, sem espelhar): o ponto p vai para <see cref="Origin"/> + p.X·X + p.Y·Y + p.Z·Z.</summary>
public sealed record RevitMove(RevitPoint X, RevitPoint Y, RevitPoint Z, RevitPoint Origin)
{
    public RevitPoint Of(RevitPoint p) => new(Origin.X + X.X * p.X + Y.X * p.Y + Z.X * p.Z, Origin.Y + X.Y * p.X + Y.Y * p.Y + Z.Y * p.Z, Origin.Z + X.Z * p.X + Y.Z * p.Y + Z.Z * p.Z);
}

/// <summary>
/// Leva uma barra dobrada ao lugar de outra igual a ela. O conjunto do Revit só tem barras de uma forma, e as costelas dos dois lados da viga são
/// a mesma barra virada: sem isso cada uma sairia num conjunto, com desenho e quantidade só dela.
/// </summary>
public static class RevitRebarFit
{
    /// <summary>O movimento de <paramref name="from"/> para <paramref name="to"/>, em qualquer sentido da barra, e a maior distância que sobra entre os vértices (m); nulo se as formas não têm os mesmos vértices.</summary>
    public static (RevitMove Move, double Off)? Between(IReadOnlyList<RevitPoint> from, IReadOnlyList<RevitPoint> to)
    {
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(to);
        if (from.Count != to.Count || from.Count < 2)
            return null;
        var turned = to.Reverse().ToList();
        return new[] { Fit(from, to), Fit(from, turned) }.MinBy(f => f.Off);
    }

    /// <summary>Normal do plano da barra: a da primeira dobra ou, na barra reta, uma perpendicular qualquer.</summary>
    public static RevitPoint Normal(IReadOnlyList<RevitPoint> points)
    {
        ArgumentNullException.ThrowIfNull(points);
        return Turn(points) ?? (Unit(Minus(points[^1], points[0])) is var d && Math.Abs(d.Z) < 0.9 ? Unit(Cross(d, new(0, 0, 1))) : new(1, 0, 0));
    }

    private static (RevitMove Move, double Off) Fit(IReadOnlyList<RevitPoint> from, IReadOnlyList<RevitPoint> to)
    {
        var (a, b) = (Frame(from), Frame(to));
        // Na barra reta não há dobra que diga o giro: ela só anda.
        var (x, y, z) = a is null || b is null ? (new RevitPoint(1, 0, 0), new RevitPoint(0, 1, 0), new RevitPoint(0, 0, 1)) : (Turned(a, b, p => p.X), Turned(a, b, p => p.Y), Turned(a, b, p => p.Z));
        var turn = new RevitMove(x, y, z, new(0, 0, 0));
        var move = turn with { Origin = Minus(Middle(to), turn.Of(Middle(from))) };
        return (move, from.Zip(to, (p, q) => move.Of(p).DistanceTo(q)).Max());
    }

    /// <summary>Para onde vai um eixo global no giro que leva o terno <paramref name="a"/> ao <paramref name="b"/>.</summary>
    private static RevitPoint Turned(RevitPoint[] a, RevitPoint[] b, Func<RevitPoint, double> of) =>
        new(a.Zip(b, (p, q) => of(p) * q.X).Sum(), a.Zip(b, (p, q) => of(p) * q.Y).Sum(), a.Zip(b, (p, q) => of(p) * q.Z).Sum());

    private static RevitPoint[]? Frame(IReadOnlyList<RevitPoint> points)
    {
        if (Turn(points) is not { } normal)
            return null;
        var along = Unit(Minus(points[1], points[0]));
        return [along, Cross(normal, along), normal];
    }

    private static RevitPoint? Turn(IReadOnlyList<RevitPoint> points)
    {
        var first = Unit(Minus(points[1], points[0]));
        for (var i = 1; i + 1 < points.Count; i++)
        {
            if (Cross(first, Unit(Minus(points[i + 1], points[i]))) is var n && n.DistanceTo(new(0, 0, 0)) > 1e-3)
                return Unit(n);
        }

        return null;
    }

    private static RevitPoint Middle(IReadOnlyList<RevitPoint> points) => new(points.Average(p => p.X), points.Average(p => p.Y), points.Average(p => p.Z));

    private static RevitPoint Minus(RevitPoint a, RevitPoint b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);

    private static RevitPoint Cross(RevitPoint a, RevitPoint b) => new(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);

    private static RevitPoint Unit(RevitPoint p) => p.DistanceTo(new(0, 0, 0)) is var n and > 0 ? new(p.X / n, p.Y / n, p.Z / n) : p;
}
