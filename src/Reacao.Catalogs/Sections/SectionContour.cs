namespace Reacao.Catalogs.Sections;

/// <summary>Laço fechado do contorno da seção.</summary>
/// <param name="Points">Vértices, sem repetir o primeiro. Contorno externo no sentido anti-horário; furo no horário.</param>
/// <param name="IsHole">Furo (tubos e seções vazadas).</param>
public sealed record ContourLoop(IReadOnlyList<(double X, double Y)> Points, bool IsHole)
{
    /// <summary>Área com sinal pela fórmula do polígono: positiva no externo, negativa no furo.</summary>
    public double SignedArea
    {
        get
        {
            double a = 0;
            for (var i = 0; i < Points.Count; i++)
            {
                var (x0, y0) = Points[i];
                var (x1, y1) = Points[(i + 1) % Points.Count];
                a += x0 * y1 - x1 * y0;
            }

            return a / 2;
        }
    }

    public bool Equals(ContourLoop? other) =>
        other is not null && IsHole == other.IsHole && Points.SequenceEqual(other.Points);

    public override int GetHashCode() => HashCode.Combine(IsHole, Points.Count, Points.Count > 0 ? Points[0] : default);
}

/// <summary>
/// Contorno real da seção, o mesmo de onde saem as propriedades: raios de laminação e de dobra, mesas inclinadas e
/// furos incluídos (os arcos vêm discretizados). Serve para desenhar a barra em perfil real e para as verificações
/// que precisam da forma.
/// <para>
/// Coordenadas em metros (as unidades das cotas), nos eixos centroidais da seção: x horizontal e y vertical, como em
/// <see cref="SectionProperties"/>. Com o perfil em pé (<c>BendingAxis.X</c> em <c>CoreAdapters.ToCoreSection</c>),
/// x fica no y local da barra e y no z local.
/// </para>
/// </summary>
public sealed class SectionContour : IEquatable<SectionContour>
{
    public SectionContour(IReadOnlyList<ContourLoop> loops)
    {
        ArgumentNullException.ThrowIfNull(loops);
        if (loops.Count == 0)
            throw new ArgumentException("O contorno precisa de pelo menos um laço.", nameof(loops));
        foreach (var loop in loops)
        {
            if (loop.Points.Count < 3)
                throw new ArgumentException("Laço do contorno com menos de três pontos.", nameof(loops));
            if (loop.SignedArea > 0 == loop.IsHole)
                throw new ArgumentException("Externo no sentido anti-horário e furo no horário.", nameof(loops));
        }

        Loops = loops;
    }

    /// <summary>Laços: um ou mais externos e os furos.</summary>
    public IReadOnlyList<ContourLoop> Loops { get; }

    /// <summary>Área líquida do contorno (externos menos furos).</summary>
    public double Area => Loops.Sum(l => l.SignedArea);

    /// <summary>Monta o contorno a partir de laços em coordenadas quaisquer, deslocando para o centroide dado.</summary>
    internal static SectionContour FromLoops(IEnumerable<(double X, double Y)[]> loops, double cx, double cy) =>
        new(loops.Select(l =>
        {
            var points = l.Select(p => (p.X - cx, p.Y - cy)).ToArray();
            var loop = new ContourLoop(points, false);
            return loop.SignedArea < 0 ? loop with { IsHole = true } : loop;
        }).ToArray());

    /// <summary>Retângulo b × h centrado na origem.</summary>
    internal static SectionContour Rectangle(double b, double h) =>
        new([new ContourLoop([(-b / 2, -h / 2), (b / 2, -h / 2), (b / 2, h / 2), (-b / 2, h / 2)], false)]);

    /// <summary>Círculo (ou coroa circular) centrado na origem, discretizado para o desenho.</summary>
    internal static SectionContour Ring(double outerDiameter, double innerDiameter = 0)
    {
        const int segments = 128;
        static (double X, double Y)[] Circle(double r, bool clockwise) =>
            Enumerable.Range(0, segments)
                .Select(i => (clockwise ? -1 : 1) * 2 * Math.PI * i / segments)
                .Select(a => (r * Math.Cos(a), r * Math.Sin(a)))
                .ToArray();

        var loops = new List<ContourLoop> { new(Circle(outerDiameter / 2, clockwise: false), false) };
        if (innerDiameter > 0)
            loops.Add(new ContourLoop(Circle(innerDiameter / 2, clockwise: true), true));
        return new SectionContour(loops);
    }

    public bool Equals(SectionContour? other) => other is not null && Loops.SequenceEqual(other.Loops);

    public override bool Equals(object? obj) => Equals(obj as SectionContour);

    public override int GetHashCode() => HashCode.Combine(Loops.Count, Loops.Count > 0 ? Loops[0].GetHashCode() : 0);
}
