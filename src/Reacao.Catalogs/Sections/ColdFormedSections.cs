namespace Reacao.Catalogs.Sections;

/// <summary>
/// Base dos perfis formados a frio: uma chapa de espessura t dobrada com raio interno ri.
/// A área, as inércias e os módulos saem do contorno real, com as dobras arredondadas. A torção
/// (J = L·t³/3, com L o comprimento desenvolvido), o centro de cisalhamento e Cw saem da linha média.
/// </summary>
public abstract class ColdFormedSectionBase : SectionShapeBase
{
    protected ColdFormedSectionBase(double t, double innerRadius, string? name) : base(name)
    {
        T = Positive(t, nameof(t));
        if (innerRadius < 0) throw new ArgumentOutOfRangeException(nameof(innerRadius), innerRadius, "O raio não pode ser negativo.");
        InnerRadius = innerRadius;
    }

    /// <summary>Espessura da chapa.</summary>
    public double T { get; }

    /// <summary>Raio interno de dobra.</summary>
    public double InnerRadius { get; }

    /// <summary>Linha média da chapa, com cantos vivos.</summary>
    protected abstract (double X, double Y)[] Centerline { get; }

    /// <summary>Comprimento desenvolvido da chapa (largura da tira antes da dobra).</summary>
    public double DevelopedLength => Outline.DevelopedLength(Centerline, T, InnerRadius);

    protected override SectionProperties Compute()
    {
        var line = Centerline;
        var j = DevelopedLength * T * T * T / 3;
        var (sc, cw) = ThinWalledPath.Solve(line, T);
        return new Outline().AddBentPlate(line, T, InnerRadius).Build(j, cw, sc);
    }
}

/// <summary>
/// Perfil U simples formado a frio: alma bw e mesa bf (medidas externas), espessura t e raio interno
/// de dobra ri. A alma fica à esquerda (abertura para +x).
/// </summary>
public sealed class ColdFormedChannelSection : ColdFormedSectionBase
{
    public ColdFormedChannelSection(double bw, double bf, double t, double innerRadius, string? name = null)
        : base(t, innerRadius, name)
    {
        Bw = Positive(bw, nameof(bw));
        Bf = Positive(bf, nameof(bf));
        Require(bw >= 2 * (t + innerRadius) && bf >= t + innerRadius, "As dobras não cabem nas dimensões do perfil.");
    }

    public double Bw { get; }
    public double Bf { get; }

    protected override string DefaultName => $"U {F(Bw)} x {F(Bf)} x {F(T)}";

    protected override (double X, double Y)[] Centerline => new[]
    {
        (Bf, T / 2), (T / 2, T / 2), (T / 2, Bw - T / 2), (Bf, Bw - T / 2),
    };
}

/// <summary>
/// Perfil U enrijecido formado a frio: alma bw, mesa bf e enrijecedor de borda D (medidas externas),
/// espessura t e raio interno de dobra ri. A alma fica à esquerda (abertura para +x).
/// </summary>
public sealed class ColdFormedLippedChannelSection : ColdFormedSectionBase
{
    public ColdFormedLippedChannelSection(double bw, double bf, double d, double t, double innerRadius, string? name = null)
        : base(t, innerRadius, name)
    {
        Bw = Positive(bw, nameof(bw));
        Bf = Positive(bf, nameof(bf));
        D = Positive(d, nameof(d));
        Require(bw >= 2 * (t + innerRadius) && bf >= 2 * (t + innerRadius) && d >= t + innerRadius,
            "As dobras não cabem nas dimensões do perfil.");
        Require(2 * d < bw, "Os dois enrijecedores não cabem na altura da alma.");
    }

    public double Bw { get; }
    public double Bf { get; }

    /// <summary>Largura do enrijecedor de borda, medida externa.</summary>
    public double D { get; }

    protected override string DefaultName => $"UE {F(Bw)} x {F(Bf)} x {F(D)} x {F(T)}";

    protected override (double X, double Y)[] Centerline => new[]
    {
        (Bf - T / 2, D), (Bf - T / 2, T / 2), (T / 2, T / 2), (T / 2, Bw - T / 2), (Bf - T / 2, Bw - T / 2), (Bf - T / 2, Bw - D),
    };
}

/// <summary>
/// Cantoneira formada a frio: aba vertical a e aba horizontal b (medidas externas), espessura t e
/// raio interno de dobra ri. O vértice fica no canto inferior esquerdo.
/// </summary>
public sealed class ColdFormedAngleSection : ColdFormedSectionBase
{
    public ColdFormedAngleSection(double a, double b, double t, double innerRadius, string? name = null)
        : base(t, innerRadius, name)
    {
        A = Positive(a, nameof(a));
        B = Positive(b, nameof(b));
        Require(a >= t + innerRadius && b >= t + innerRadius, "A dobra não cabe nas abas.");
    }

    public double A { get; }
    public double B { get; }

    protected override string DefaultName => $"L {F(A)} x {F(B)} x {F(T)} (dobrada)";

    protected override (double X, double Y)[] Centerline => new[]
    {
        (B, T / 2), (T / 2, T / 2), (T / 2, A),
    };
}

/// <summary>
/// Perfil Z enrijecido formado a frio, com abas e enrijecedores que podem ser desiguais: altura bw,
/// aba superior (para a esquerda) e aba inferior (para a direita), enrijecedores de borda a 90°
/// (medidas externas), espessura t e raio interno de dobra ri. Usado em terças.
/// </summary>
public sealed class ColdFormedLippedZSection : ColdFormedSectionBase
{
    public ColdFormedLippedZSection(double bw, double topFlange, double bottomFlange, double topLip, double bottomLip,
        double t, double innerRadius, string? name = null)
        : base(t, innerRadius, name)
    {
        Bw = Positive(bw, nameof(bw));
        TopFlange = Positive(topFlange, nameof(topFlange));
        BottomFlange = Positive(bottomFlange, nameof(bottomFlange));
        TopLip = Positive(topLip, nameof(topLip));
        BottomLip = Positive(bottomLip, nameof(bottomLip));
        var bend = t + innerRadius;
        Require(bw >= 2 * bend && topFlange >= 2 * bend && bottomFlange >= 2 * bend && topLip >= bend && bottomLip >= bend,
            "As dobras não cabem nas dimensões do perfil.");
        Require(topLip + bottomLip < bw, "Os enrijecedores não cabem na altura da alma.");
    }

    /// <summary>Z enrijecido de abas e enrijecedores iguais.</summary>
    public ColdFormedLippedZSection(double bw, double bf, double lip, double t, double innerRadius, string? name = null)
        : this(bw, bf, bf, lip, lip, t, innerRadius, name) { }

    public double Bw { get; }
    public double TopFlange { get; }
    public double BottomFlange { get; }
    public double TopLip { get; }
    public double BottomLip { get; }

    protected override string DefaultName =>
        $"Z {F(Bw)} x {F(TopFlange)}/{F(BottomFlange)} x {F(TopLip)}/{F(BottomLip)} x {F(T)}";

    protected override (double X, double Y)[] Centerline => new[]
    {
        (BottomFlange - T, BottomLip), (BottomFlange - T, T / 2), (0, T / 2),
        (0, Bw - T / 2), (-(TopFlange - T), Bw - T / 2), (-(TopFlange - T), Bw - TopLip),
    };
}
