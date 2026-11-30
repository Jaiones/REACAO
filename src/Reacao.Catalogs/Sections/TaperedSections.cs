using Corner = Reacao.Catalogs.Sections.Outline.Corner;

namespace Reacao.Catalogs.Sections;

/// <summary>
/// Perfil I laminado de mesas inclinadas (padrão americano, série S): altura d, largura da mesa bf,
/// espessura da alma tw e espessura média da mesa tf, medida no meio do balanço da mesa.
/// A face interna das mesas tem inclinação <see cref="Slope"/> (1:6 por padrão, cerca de 9,5°).
/// </summary>
public sealed class TaperedISection : SectionShapeBase
{
    /// <summary>Inclinação padrão da face interna das mesas: 1:6 (16,67 %).</summary>
    public const double StandardSlope = 1.0 / 6;

    public TaperedISection(double d, double bf, double tw, double tf, double slope = StandardSlope,
        double rootRadius = 0, double toeRadius = 0, string? name = null) : base(name)
    {
        D = Positive(d, nameof(d));
        Bf = Positive(bf, nameof(bf));
        Tw = Positive(tw, nameof(tw));
        Tf = Positive(tf, nameof(tf));
        if (slope < 0) throw new ArgumentOutOfRangeException(nameof(slope), slope, "A inclinação não pode ser negativa.");
        if (rootRadius < 0 || toeRadius < 0) throw new ArgumentOutOfRangeException(nameof(rootRadius), "Os raios não podem ser negativos.");
        Slope = slope;
        RootRadius = rootRadius;
        ToeRadius = toeRadius;
        Require(tw < bf, "A alma deve ser mais fina que a largura da mesa.");
        Require(ToeThickness > 0, "Com essa inclinação a mesa fica sem espessura na ponta.");
        Require(2 * RootThickness < d, "As duas mesas não cabem na altura do perfil.");
    }

    public double D { get; }
    public double Bf { get; }
    public double Tw { get; }
    public double Tf { get; }
    public double Slope { get; }
    public double RootRadius { get; }
    public double ToeRadius { get; }

    /// <summary>Balanço da mesa, da face da alma até a ponta.</summary>
    public double Outstand => (Bf - Tw) / 2;

    /// <summary>Espessura da mesa na ponta.</summary>
    public double ToeThickness => Tf - Slope * Outstand / 2;

    /// <summary>Espessura da mesa na face da alma.</summary>
    public double RootThickness => Tf + Slope * Outstand / 2;

    protected override string DefaultName => $"I {F(D)} x {F(Bf)} x {F(Tw)} x {F(Tf)} (mesas inclinadas)";

    protected override SectionProperties Compute()
    {
        double b = Bf / 2, w = Tw / 2, t1 = ToeThickness, t2 = RootThickness, r1 = RootRadius, r2 = ToeRadius;
        // Torção por parede fina com a espessura variável da mesa: ∫t³dx/3 = c·(t1 + t2)·(t1² + t2²)/12.
        var j = 4 * Outstand * (t1 + t2) * (t1 * t1 + t2 * t2) / 12 + D * Tw * Tw * Tw / 3;
        var p = new Outline().Add(new Corner[]
        {
            new(-b, 0), new(b, 0), new(b, t1, r2), new(w, t2, r1), new(w, D - t2, r1), new(b, D - t1, r2),
            new(b, D), new(-b, D), new(-b, D - t1, r2), new(-w, D - t2, r1), new(-w, t2, r1), new(-b, t1, r2),
        }).Build(j, shearCenter: (0, D / 2));

        var h0 = D - Tf;
        return p with { Cw = p.Iy * h0 * h0 / 4 };
    }
}

/// <summary>
/// Perfil U laminado de mesas inclinadas (padrão americano, série C): altura d, largura da mesa bf
/// (incluindo a alma), espessura da alma tw e espessura média da mesa tf, medida no meio do balanço.
/// A alma fica à esquerda (abertura para +x).
/// </summary>
public sealed class TaperedChannelSection : SectionShapeBase
{
    public TaperedChannelSection(double d, double bf, double tw, double tf, double slope = TaperedISection.StandardSlope,
        double rootRadius = 0, double toeRadius = 0, string? name = null) : base(name)
    {
        D = Positive(d, nameof(d));
        Bf = Positive(bf, nameof(bf));
        Tw = Positive(tw, nameof(tw));
        Tf = Positive(tf, nameof(tf));
        if (slope < 0) throw new ArgumentOutOfRangeException(nameof(slope), slope, "A inclinação não pode ser negativa.");
        if (rootRadius < 0 || toeRadius < 0) throw new ArgumentOutOfRangeException(nameof(rootRadius), "Os raios não podem ser negativos.");
        Slope = slope;
        RootRadius = rootRadius;
        ToeRadius = toeRadius;
        Require(tw < bf, "A alma deve ser mais fina que a largura da mesa.");
        Require(ToeThickness > 0, "Com essa inclinação a mesa fica sem espessura na ponta.");
        Require(2 * RootThickness < d, "As duas mesas não cabem na altura do perfil.");
    }

    public double D { get; }
    public double Bf { get; }
    public double Tw { get; }
    public double Tf { get; }
    public double Slope { get; }
    public double RootRadius { get; }
    public double ToeRadius { get; }

    /// <summary>Balanço da mesa, da face da alma até a ponta.</summary>
    public double Outstand => Bf - Tw;

    public double ToeThickness => Tf - Slope * Outstand / 2;

    public double RootThickness => Tf + Slope * Outstand / 2;

    protected override string DefaultName => $"U {F(D)} x {F(Bf)} x {F(Tw)} x {F(Tf)} (mesas inclinadas)";

    protected override SectionProperties Compute()
    {
        double t1 = ToeThickness, t2 = RootThickness, r1 = RootRadius, r2 = ToeRadius;
        var j = 2 * Outstand * (t1 + t2) * (t1 * t1 + t2 * t2) / 12 + D * Tw * Tw * Tw / 3;
        // Centro de cisalhamento e Cw pelo U de parede fina com a espessura média da mesa.
        var (e, cw) = ChannelSection.ThinWall(D, Bf, Tw, Tf);
        return new Outline().Add(new Corner[]
        {
            new(0, 0), new(Bf, 0), new(Bf, t1, r2), new(Tw, t2, r1), new(Tw, D - t2, r1), new(Bf, D - t1, r2), new(Bf, D), new(0, D),
        }).Build(j, cw, shearCenter: (Tw / 2 - e, D / 2));
    }
}
