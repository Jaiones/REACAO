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
/// aba superior (para a esquerda) e aba inferior (para a direita), enrijecedores de borda dobrados a
/// 90° ou a outro ângulo (45° nas terças Z45), espessura t e raio interno de dobra ri.
/// <para>
/// As larguras são as nominais da ABNT NBR 6355: medidas entre os cantos externos das dobras
/// (interseção das faces externas). Com o enrijecedor a 90°, D é a medida externa do enrijecedor.
/// </para>
/// </summary>
public sealed class ColdFormedLippedZSection : ColdFormedSectionBase
{
    public ColdFormedLippedZSection(double bw, double topFlange, double bottomFlange, double topLip, double bottomLip,
        double t, double innerRadius, double lipAngleDegrees = 90, string? name = null)
        : base(t, innerRadius, name)
    {
        Bw = Positive(bw, nameof(bw));
        TopFlange = Positive(topFlange, nameof(topFlange));
        BottomFlange = Positive(bottomFlange, nameof(bottomFlange));
        TopLip = Positive(topLip, nameof(topLip));
        BottomLip = Positive(bottomLip, nameof(bottomLip));
        if (!(lipAngleDegrees > 0 && lipAngleDegrees <= 135))
            throw new ArgumentOutOfRangeException(nameof(lipAngleDegrees), lipAngleDegrees, "O ângulo do enrijecedor deve ficar entre 0° e 135°.");
        LipAngleDegrees = lipAngleDegrees;
        var bend = t + innerRadius;
        var lipBend = bend * Math.Tan(lipAngleDegrees * Math.PI / 360);
        Require(bw >= 2 * bend && topFlange >= bend + lipBend && bottomFlange >= bend + lipBend && topLip >= lipBend && bottomLip >= lipBend,
            "As dobras não cabem nas dimensões do perfil.");
        Require((topLip + bottomLip) * Math.Sin(lipAngleDegrees * Math.PI / 180) < bw, "Os enrijecedores não cabem na altura da alma.");
    }

    /// <summary>Z enrijecido de abas e enrijecedores iguais.</summary>
    public ColdFormedLippedZSection(double bw, double bf, double lip, double t, double innerRadius,
        double lipAngleDegrees = 90, string? name = null)
        : this(bw, bf, bf, lip, lip, t, innerRadius, lipAngleDegrees, name) { }

    public double Bw { get; }
    public double TopFlange { get; }
    public double BottomFlange { get; }
    public double TopLip { get; }
    public double BottomLip { get; }

    /// <summary>Ângulo de dobra do enrijecedor em relação à aba, em graus (90 = perpendicular).</summary>
    public double LipAngleDegrees { get; }

    protected override string DefaultName =>
        $"Z {F(Bw)} x {F(TopFlange)}/{F(BottomFlange)} x {F(TopLip)}/{F(BottomLip)} x {F(T)}";

    protected override (double X, double Y)[] Centerline
    {
        get
        {
            var angle = LipAngleDegrees * Math.PI / 180;
            var k = T / 2 * Math.Tan(angle / 2); // do canto externo da dobra até o canto da linha média
            double cos = Math.Cos(angle), sin = Math.Sin(angle);
            double xb = BottomFlange - T / 2 - k, lb = BottomLip - k;
            double xt = TopFlange - T / 2 - k, lt = TopLip - k;
            return new[]
            {
                (xb + lb * cos, T / 2 + lb * sin), (xb, T / 2), (0, T / 2),
                (0, Bw - T / 2), (-xt, Bw - T / 2), (-xt - lt * cos, Bw - T / 2 - lt * sin),
            };
        }
    }
}

/// <summary>
/// Perfil cartola formado a frio: duas almas de altura bw, mesa superior de largura bf e dois
/// enrijecedores D virados para fora, na base (larguras nominais da ABNT NBR 6355), espessura t e
/// raio interno de dobra ri.
/// </summary>
public sealed class ColdFormedHatSection : ColdFormedSectionBase
{
    public ColdFormedHatSection(double bw, double bf, double d, double t, double innerRadius, string? name = null)
        : base(t, innerRadius, name)
    {
        Bw = Positive(bw, nameof(bw));
        Bf = Positive(bf, nameof(bf));
        D = Positive(d, nameof(d));
        var bend = t + innerRadius;
        Require(bw >= 2 * bend && bf >= 2 * bend && d >= bend, "As dobras não cabem nas dimensões do perfil.");
    }

    public double Bw { get; }
    public double Bf { get; }

    /// <summary>Largura nominal do enrijecedor, a partir do canto externo da dobra com a alma.</summary>
    public double D { get; }

    protected override string DefaultName => $"Cr {F(Bw)} x {F(Bf)} x {F(D)} x {F(T)}";

    protected override (double X, double Y)[] Centerline
    {
        get
        {
            double xw = Bf / 2 - T / 2, xl = Bf / 2 - T + D;
            return new[]
            {
                (-xl, T / 2), (-xw, T / 2), (-xw, Bw - T / 2), (xw, Bw - T / 2), (xw, T / 2), (xl, T / 2),
            };
        }
    }
}
