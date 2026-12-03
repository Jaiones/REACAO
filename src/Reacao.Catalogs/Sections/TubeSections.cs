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
            ShearCenterX = D / 2,
            ShearCenterY = D / 2,
            Contour = SectionContour.Ring(D, di),
        };
    }
}

/// <summary>
/// Tubo retangular ou quadrado de largura b, altura h e espessura t constante. O raio externo dos
/// cantos r é opcional (zero = cantos vivos); o raio interno é r − t.
/// </summary>
public sealed class RectangularTubeSection : SectionShapeBase
{
    public RectangularTubeSection(double b, double h, double t, double r = 0, string? name = null) : base(name)
    {
        B = Positive(b, nameof(b));
        H = Positive(h, nameof(h));
        T = Positive(t, nameof(t));
        if (r < 0) throw new ArgumentOutOfRangeException(nameof(r), r, "O raio não pode ser negativo.");
        R = r;
        Require(2 * t < Math.Min(b, h), "A espessura deve ser menor que metade do menor lado.");
        Require(2 * r <= Math.Min(b, h), "O raio dos cantos não cabe no tubo.");
    }

    public double B { get; }
    public double H { get; }
    public double T { get; }

    /// <summary>Raio externo dos cantos.</summary>
    public double R { get; }

    protected override string DefaultName => $"Tubo {F(B)} x {F(H)} x {F(T)}";

    protected override SectionProperties Compute()
    {
        // Torção de parede fina (Bredt): J = 4·Am²·t / perímetro da linha média.
        var bm = B - T;
        var hm = H - T;
        var rm = Math.Max(R - T / 2, 0);
        var am = bm * hm - (4 - Math.PI) * rm * rm;
        var pm = 2 * (bm + hm) - (8 - 2 * Math.PI) * rm;
        var j = 4 * am * am * T / pm;

        return new Outline()
            .AddRoundedRectangle(0, 0, B, H, R)
            .AddRoundedRectangle(T, T, B - T, H - T, Math.Max(R - T, 0), hole: true)
            .Build(j, cw: null, shearCenter: (B / 2, H / 2));
    }
}
