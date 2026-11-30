namespace Reacao.Catalogs.Sections;

/// <summary>Tubo circular de diâmetro externo d e espessura t.</summary>
public sealed class CircularTubeSection : SectionShapeBase
{
    public CircularTubeSection(double d, double t, string? name = null) : base(name)
    {
        D = Positive(d, nameof(d));
        T = Positive(t, nameof(t));
        Require(2 * t < d, "A espessura deve ser menor que metade do diâmetro.");
    }

    public double D { get; }
    public double T { get; }

    protected override string DefaultName => $"Tubo Ø {F(D)} x {F(T)}";

    protected override SectionProperties Compute()
    {
        var di = D - 2 * T;
        var i = Math.PI * (Math.Pow(D, 4) - Math.Pow(di, 4)) / 64;
        var w = i / (D / 2);
        var z = (D * D * D - di * di * di) / 6;
        return new SectionProperties
        {
            Area = Math.PI * (D * D - di * di) / 4,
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
        };
    }
}

/// <summary>
/// Tubo retangular de largura b, altura h e espessura t constante, com cantos vivos
/// (os raios de dobra dos tubos comerciais não são considerados).
/// </summary>
public sealed class RectangularTubeSection : SectionShapeBase
{
    public RectangularTubeSection(double b, double h, double t, string? name = null) : base(name)
    {
        B = Positive(b, nameof(b));
        H = Positive(h, nameof(h));
        T = Positive(t, nameof(t));
        Require(2 * t < Math.Min(b, h), "A espessura deve ser menor que metade do menor lado.");
    }

    public double B { get; }
    public double H { get; }
    public double T { get; }

    protected override string DefaultName => $"Tubo {F(B)} x {F(H)} x {F(T)}";

    protected override SectionProperties Compute()
    {
        // Torção de parede fina (Bredt): J = 4·Am²·t / perímetro médio.
        var bm = B - T;
        var hm = H - T;
        var j = 2 * T * bm * bm * hm * hm / (bm + hm);

        return new CompositeArea()
            .AddRectangle(0, 0, B, T)
            .AddRectangle(0, H - T, B, H)
            .AddRectangle(0, T, T, H - T)
            .AddRectangle(B - T, T, B, H - T)
            .Build(j);
    }
}
