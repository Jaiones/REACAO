namespace Reacao.Catalogs.Sections;

/// <summary>Seção retangular cheia, de largura b (direção x) e altura h (direção y).</summary>
public sealed class RectangleSection : SectionShapeBase
{
    public RectangleSection(double b, double h, string? name = null) : base(name)
    {
        B = Positive(b, nameof(b));
        H = Positive(h, nameof(h));
    }

    public double B { get; }
    public double H { get; }

    protected override string DefaultName => $"Retângulo {F(B)} x {F(H)}";

    protected override SectionProperties Compute() => new()
    {
        Area = B * H,
        Width = B,
        Height = H,
        CentroidX = B / 2,
        CentroidY = H / 2,
        Ix = B * H * H * H / 12,
        Iy = H * B * B * B / 12,
        Wx = B * H * H / 6,
        Wy = H * B * B / 6,
        Zx = B * H * H / 4,
        Zy = H * B * B / 4,
        J = TorsionConstant(B, H),
        ShearCenterX = B / 2,
        ShearCenterY = H / 2,
        Contour = SectionContour.Rectangle(B, H),
    };

    /// <summary>
    /// Constante de torção do retângulo pela série de Saint-Venant:
    /// J = a·b³·[1/3 − (64/π⁵)·(b/a)·Σ tanh(nπa/2b)/n⁵], n ímpar, com a ≥ b.
    /// </summary>
    public static double TorsionConstant(double side1, double side2)
    {
        var a = Math.Max(side1, side2);
        var b = Math.Min(side1, side2);
        double sum = 0;
        for (var n = 1; n <= 99; n += 2)
            sum += Math.Tanh(n * Math.PI * a / (2 * b)) / Math.Pow(n, 5);
        return a * b * b * b * (1.0 / 3 - 64 / Math.Pow(Math.PI, 5) * (b / a) * sum);
    }
}

/// <summary>Seção circular cheia de diâmetro d.</summary>
public sealed class CircleSection : SectionShapeBase
{
    public CircleSection(double d, string? name = null) : base(name) => D = Positive(d, nameof(d));

    public double D { get; }

    protected override string DefaultName => $"Círculo Ø {F(D)}";

    protected override SectionProperties Compute()
    {
        var i = Math.PI * Math.Pow(D, 4) / 64;
        var w = Math.PI * D * D * D / 32;
        var z = D * D * D / 6;
        return new SectionProperties
        {
            Area = Math.PI * D * D / 4,
            Width = D,
            Height = D,
            CentroidX = D / 2,
            CentroidY = D / 2,
            Ix = i,
            Iy = i,
            Wx = w,
            Wy = w,
            Zx = z,
            Zy = z,
            J = 2 * i,
            Cw = 0,
            ShearCenterX = D / 2,
            ShearCenterY = D / 2,
            Contour = SectionContour.Ring(D),
        };
    }
}
