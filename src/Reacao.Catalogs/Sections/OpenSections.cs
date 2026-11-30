namespace Reacao.Catalogs.Sections;

/// <summary>
/// Perfil I ou H duplamente simétrico: altura d, largura da mesa bf, espessura da alma tw,
/// espessura da mesa tf e raio de concordância r entre alma e mesa (zero em perfis soldados).
/// </summary>
public sealed class ISection : SectionShapeBase
{
    public ISection(double d, double bf, double tw, double tf, double r = 0, string? name = null) : base(name)
    {
        D = Positive(d, nameof(d));
        Bf = Positive(bf, nameof(bf));
        Tw = Positive(tw, nameof(tw));
        Tf = Positive(tf, nameof(tf));
        if (r < 0) throw new ArgumentOutOfRangeException(nameof(r), r, "O raio não pode ser negativo.");
        R = r;
        Require(2 * tf < d, "As duas mesas não cabem na altura do perfil.");
        Require(tw <= bf, "A alma não pode ser mais espessa que a largura da mesa.");
        Require(tw + 2 * r <= bf && 2 * tf + 2 * r <= d, "O raio de concordância não cabe no perfil.");
    }

    public double D { get; }
    public double Bf { get; }
    public double Tw { get; }
    public double Tf { get; }
    public double R { get; }

    protected override string DefaultName => $"I {F(D)} x {F(Bf)} x {F(Tw)} x {F(Tf)}";

    protected override SectionProperties Compute()
    {
        var area = new CompositeArea()
            .AddRectangle(-Bf / 2, 0, Bf / 2, Tf)
            .AddRectangle(-Tw / 2, Tf, Tw / 2, D - Tf)
            .AddRectangle(-Bf / 2, D - Tf, Bf / 2, D)
            .AddFillet(Tw / 2, Tf, +1, +1, R)
            .AddFillet(-Tw / 2, Tf, -1, +1, R)
            .AddFillet(Tw / 2, D - Tf, +1, -1, R)
            .AddFillet(-Tw / 2, D - Tf, -1, -1, R);

        var p = area.Build(TorsionConstant());
        var h0 = D - Tf; // distância entre os eixos das mesas
        return p with { Cw = p.Iy * h0 * h0 / 4 };
    }

    private double TorsionConstant()
    {
        if (R <= 0)
            return (2 * Bf * Tf * Tf * Tf + (D - Tf) * Tw * Tw * Tw) / 3; // parede fina aberta

        // Perfil laminado de mesas paralelas, com a contribuição das junções alma-mesa:
        // El Darwish, I. A.; Johnston, B. G. Torsion of structural shapes. ASCE, J. Struct. Div., 1965.
        var dj = ((Tf + R) * (Tf + R) + Tw * (R + Tw / 4)) / (2 * R + Tf);
        var alpha = -0.042 + 0.2204 * Tw / Tf + 0.1355 * R / Tf
                    - 0.0865 * Tw * R / (Tf * Tf) - 0.0725 * Tw * Tw / (Tf * Tf);
        return 2.0 / 3 * Bf * Tf * Tf * Tf + (D - 2 * Tf) * Tw * Tw * Tw / 3
               + 2 * alpha * Math.Pow(dj, 4) - 0.420 * Math.Pow(Tf, 4);
    }
}

/// <summary>
/// Perfil U de mesas paralelas e cantos vivos: altura d, largura da mesa bf (incluindo a alma),
/// espessura da alma tw e da mesa tf. A alma fica à esquerda (abertura para +x).
/// </summary>
public sealed class ChannelSection : SectionShapeBase
{
    public ChannelSection(double d, double bf, double tw, double tf, string? name = null) : base(name)
    {
        D = Positive(d, nameof(d));
        Bf = Positive(bf, nameof(bf));
        Tw = Positive(tw, nameof(tw));
        Tf = Positive(tf, nameof(tf));
        Require(2 * tf < d, "As duas mesas não cabem na altura do perfil.");
        Require(tw < bf, "A alma deve ser mais fina que a largura da mesa.");
    }

    public double D { get; }
    public double Bf { get; }
    public double Tw { get; }
    public double Tf { get; }

    protected override string DefaultName => $"U {F(D)} x {F(Bf)} x {F(Tw)} x {F(Tf)}";

    protected override SectionProperties Compute()
    {
        var j = (2 * (Bf - Tw / 2) * Tf * Tf * Tf + (D - Tf) * Tw * Tw * Tw) / 3; // parede fina aberta
        return new CompositeArea()
            .AddRectangle(0, 0, Tw, D)
            .AddRectangle(Tw, 0, Bf, Tf)
            .AddRectangle(Tw, D - Tf, Bf, D)
            .Build(j);
    }
}

/// <summary>
/// Cantoneira de cantos vivos: aba vertical a, aba horizontal b e espessura t.
/// O vértice fica no canto inferior esquerdo. Os eixos x e y são paralelos às abas;
/// os eixos principais vêm de <see cref="SectionProperties.PrincipalAngle"/>.
/// </summary>
public sealed class AngleSection : SectionShapeBase
{
    public AngleSection(double a, double b, double t, string? name = null) : base(name)
    {
        A = Positive(a, nameof(a));
        B = Positive(b, nameof(b));
        T = Positive(t, nameof(t));
        Require(t < Math.Min(a, b), "A espessura deve ser menor que as abas.");
    }

    /// <summary>Cantoneira de abas iguais.</summary>
    public AngleSection(double leg, double t, string? name = null) : this(leg, leg, t, name) { }

    public double A { get; }
    public double B { get; }
    public double T { get; }

    protected override string DefaultName => $"L {F(A)} x {F(B)} x {F(T)}";

    protected override SectionProperties Compute()
    {
        var j = (A + B - T) * T * T * T / 3; // parede fina aberta
        return new CompositeArea()
            .AddRectangle(0, 0, B, T)
            .AddRectangle(0, T, T, A)
            .Build(j);
    }
}

/// <summary>
/// Perfil T de cantos vivos, com a mesa em cima: altura total d, largura da mesa bf,
/// espessura da alma tw e da mesa tf.
/// </summary>
public sealed class TeeSection : SectionShapeBase
{
    public TeeSection(double d, double bf, double tw, double tf, string? name = null) : base(name)
    {
        D = Positive(d, nameof(d));
        Bf = Positive(bf, nameof(bf));
        Tw = Positive(tw, nameof(tw));
        Tf = Positive(tf, nameof(tf));
        Require(tf < d, "A mesa deve ser mais fina que a altura total.");
        Require(tw <= bf, "A alma não pode ser mais espessa que a largura da mesa.");
    }

    public double D { get; }
    public double Bf { get; }
    public double Tw { get; }
    public double Tf { get; }

    protected override string DefaultName => $"T {F(D)} x {F(Bf)} x {F(Tw)} x {F(Tf)}";

    protected override SectionProperties Compute()
    {
        var j = (Bf * Tf * Tf * Tf + (D - Tf / 2) * Tw * Tw * Tw) / 3; // parede fina aberta
        return new CompositeArea()
            .AddRectangle(-Tw / 2, 0, Tw / 2, D - Tf)
            .AddRectangle(-Bf / 2, D - Tf, Bf / 2, D)
            .Build(j);
    }
}

/// <summary>
/// Perfil Z de cantos vivos e espessura constante t: altura total h e largura de cada mesa b
/// (medida incluindo a alma). A mesa de cima sai para a esquerda e a de baixo para a direita.
/// </summary>
public sealed class ZSection : SectionShapeBase
{
    public ZSection(double h, double b, double t, string? name = null) : base(name)
    {
        H = Positive(h, nameof(h));
        B = Positive(b, nameof(b));
        T = Positive(t, nameof(t));
        Require(2 * t < h, "As duas mesas não cabem na altura do perfil.");
        Require(t < b, "A espessura deve ser menor que a largura da mesa.");
    }

    public double H { get; }
    public double B { get; }
    public double T { get; }

    protected override string DefaultName => $"Z {F(H)} x {F(B)} x {F(T)}";

    protected override SectionProperties Compute()
    {
        var j = (2 * (B - T / 2) + (H - T)) * T * T * T / 3; // parede fina aberta
        return new CompositeArea()
            .AddRectangle(-T / 2, 0, T / 2, H)
            .AddRectangle(T / 2, 0, B - T / 2, T)
            .AddRectangle(-(B - T / 2), H - T, -T / 2, H)
            .Build(j);
    }
}
