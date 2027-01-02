using Corner = Reacao.Catalogs.Sections.Outline.Corner;

namespace Reacao.Catalogs.Sections;

/// <summary>
/// Perfil I ou H duplamente simétrico de mesas paralelas: altura d, largura da mesa bf, espessura da
/// alma tw, espessura da mesa tf e raio de concordância r entre alma e mesa (zero em perfis soldados).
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
        double b = Bf / 2, w = Tw / 2;
        var p = new Outline().Add(new Corner[]
        {
            new(-b, 0), new(b, 0), new(b, Tf), new(w, Tf, R), new(w, D - Tf, R), new(b, D - Tf),
            new(b, D), new(-b, D), new(-b, D - Tf), new(-w, D - Tf, R), new(-w, Tf, R), new(-b, Tf),
        }).Build(TorsionConstant(), shearCenter: (0, D / 2));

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
/// Perfil I monossimétrico soldado (simétrico só em relação ao eixo da alma): altura d, mesa superior
/// bfs × tfs, mesa inferior bfi × tfi e alma tw, sem raios. Origem do contorno na face inferior.
/// <para>
/// Torção e empenamento pela teoria de parede fina aberta: J = Σ b·t³/3; com h0 a distância entre os
/// eixos das mesas e Is, Ii as inércias das mesas em torno do eixo da alma (t·b³/12), o centro de
/// cisalhamento fica a h0·Is/(Is + Ii) acima do eixo da mesa inferior e Cw = h0²·Is·Ii/(Is + Ii).
/// </para>
/// </summary>
public sealed class MonosymmetricISection : SectionShapeBase
{
    public MonosymmetricISection(double d, double bfs, double tfs, double bfi, double tfi, double tw, string? name = null) : base(name)
    {
        D = Positive(d, nameof(d));
        Bfs = Positive(bfs, nameof(bfs));
        Tfs = Positive(tfs, nameof(tfs));
        Bfi = Positive(bfi, nameof(bfi));
        Tfi = Positive(tfi, nameof(tfi));
        Tw = Positive(tw, nameof(tw));
        Require(tfs + tfi < d, "As duas mesas não cabem na altura do perfil.");
        Require(tw <= bfs && tw <= bfi, "A alma não pode ser mais espessa que a largura das mesas.");
    }

    public double D { get; }
    public double Bfs { get; }
    public double Tfs { get; }
    public double Bfi { get; }
    public double Tfi { get; }
    public double Tw { get; }

    protected override string DefaultName => $"I {F(D)} x {F(Bfs)} x {F(Tfs)} / {F(Bfi)} x {F(Tfi)} x {F(Tw)}";

    protected override SectionProperties Compute()
    {
        var h0 = D - Tfs / 2 - Tfi / 2; // distância entre os eixos das mesas
        var j = (Bfs * Tfs * Tfs * Tfs + Bfi * Tfi * Tfi * Tfi + h0 * Tw * Tw * Tw) / 3;
        var topInertia = Tfs * Bfs * Bfs * Bfs / 12;
        var bottomInertia = Tfi * Bfi * Bfi * Bfi / 12;
        var shearCenterY = Tfi / 2 + h0 * topInertia / (topInertia + bottomInertia);
        var cw = h0 * h0 * topInertia * bottomInertia / (topInertia + bottomInertia);

        double bs = Bfs / 2, bi = Bfi / 2, w = Tw / 2;
        return new Outline().Add(new Corner[]
        {
            new(-bi, 0), new(bi, 0), new(bi, Tfi), new(w, Tfi), new(w, D - Tfs), new(bs, D - Tfs),
            new(bs, D), new(-bs, D), new(-bs, D - Tfs), new(-w, D - Tfs), new(-w, Tfi), new(-bi, Tfi),
        }).Build(j, cw, shearCenter: (0, shearCenterY));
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
        var (e, cw) = ThinWall(D, Bf, Tw, Tf);
        return new Outline().Add(new Corner[]
        {
            new(0, 0), new(Bf, 0), new(Bf, Tf), new(Tw, Tf), new(Tw, D - Tf), new(Bf, D - Tf), new(Bf, D), new(0, D),
        }).Build(j, cw, shearCenter: (Tw / 2 - e, D / 2));
    }

    /// <summary>
    /// Perfil U de parede fina, pela linha média (b = bf − tw/2 e h = d − tf): distância e do centro de
    /// cisalhamento ao eixo da alma, do lado oposto às mesas, e constante de empenamento Cw.
    /// </summary>
    internal static (double E, double Cw) ThinWall(double d, double bf, double tw, double tf)
    {
        var b = bf - tw / 2;
        var h = d - tf;
        var e = 3 * b * b * tf / (6 * b * tf + h * tw);
        var cw = tf * b * b * b * h * h / 12 * (3 * b * tf + 2 * h * tw) / (6 * b * tf + h * tw);
        return (e, cw);
    }
}

/// <summary>
/// Cantoneira de cantos vivos: aba vertical a, aba horizontal b e espessura t.
/// O vértice fica no canto inferior esquerdo. Os eixos x e y são paralelos às abas;
/// os eixos principais vêm de <see cref="SectionProperties.PrincipalAngle"/>.
/// </summary>
public sealed class AngleSection : SectionShapeBase
{
    public AngleSection(double a, double b, double t, double rootRadius = 0, double toeRadius = 0, string? name = null) : base(name)
    {
        A = Positive(a, nameof(a));
        B = Positive(b, nameof(b));
        T = Positive(t, nameof(t));
        if (rootRadius < 0 || toeRadius < 0) throw new ArgumentOutOfRangeException(nameof(rootRadius), "Os raios não podem ser negativos.");
        RootRadius = rootRadius;
        ToeRadius = toeRadius;
        Require(t < Math.Min(a, b), "A espessura deve ser menor que as abas.");
        Require(toeRadius <= t, "O raio da ponta não pode passar da espessura.");
        Require(rootRadius + toeRadius <= Math.Min(a, b) - t, "Os raios de laminação não cabem na aba.");
    }

    /// <summary>Cantoneira de abas iguais.</summary>
    public AngleSection(double leg, double t, string? name = null) : this(leg, leg, t, 0, 0, name) { }

    public double A { get; }
    public double B { get; }
    public double T { get; }

    /// <summary>Raio de laminação interno, na concordância entre as abas.</summary>
    public double RootRadius { get; }

    /// <summary>Raio de laminação da borda interna da ponta de cada aba.</summary>
    public double ToeRadius { get; }

    protected override string DefaultName => $"L {F(A)} x {F(B)} x {F(T)}";

    protected override SectionProperties Compute()
    {
        var j = (A + B - T) * T * T * T / 3; // parede fina aberta
        // Empenamento secundário (ao longo da espessura) das duas abas.
        var cw = T * T * T * (Math.Pow(A - T / 2, 3) + Math.Pow(B - T / 2, 3)) / 36;
        return new Outline().Add(new Corner[]
        {
            new(0, 0), new(B, 0), new(B, T, ToeRadius), new(T, T, RootRadius), new(T, A, ToeRadius), new(0, A),
        }).Build(j, cw, shearCenter: (T / 2, T / 2));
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
        // Empenamento secundário da mesa e da alma.
        var cw = Math.Pow(Tf * Bf, 3) / 144 + Math.Pow(Tw * (D - Tf / 2), 3) / 36;
        double b = Bf / 2, w = Tw / 2;
        return new Outline().Add(new Corner[]
        {
            new(-w, 0), new(w, 0), new(w, D - Tf), new(b, D - Tf), new(b, D), new(-b, D), new(-b, D - Tf), new(-w, D - Tf),
        }).Build(j, cw, shearCenter: (0, D - Tf / 2));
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
        var e = B - T / 2;
        var line = new (double X, double Y)[] { (e, T / 2), (0, T / 2), (0, H - T / 2), (-e, H - T / 2) };
        var (sc, cw, _) = ThinWalledPath.Solve(line, T);
        return new Outline().Add(new Corner[]
        {
            new(-T / 2, 0), new(e, 0), new(e, T), new(T / 2, T), new(T / 2, H), new(-e, H), new(-e, H - T), new(-T / 2, H - T),
        }).Build(j, cw, sc);
    }
}
