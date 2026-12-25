using Reacao.Codes.Nbr;

namespace Reacao.Codes.Wind;

/// <summary>
/// Resposta de estrutura esbelta de seção circular ao desprendimento de vórtices (10.4): Reynolds, C e Ka0 da Tabela 34,
/// parâmetro de amortecimento K, desvio-padrão σy/d0, fator de pico gy, deslocamento de pico no topo (m) e carga estática
/// equivalente FL por metro, no terço superior (kN/m).
/// </summary>
public sealed record VortexResponse(
    double Reynolds, double C, double Ka0, double K, double SigmaOverDiameter, double PeakFactor, double PeakDisplacement, double EquivalentLoad, NormReference Source);

/// <summary>
/// Desprendimento de vórtices, Seção 10 da ABNT NBR 6123:2023 (ADR 0120): critério de esbeltez (10.2), velocidade crítica
/// e Strouhal (10.3, Tabela 33), resposta de seção circular (10.4, Tabela 34) e número de Scruton de edifício retangular
/// (10.5). Unidades: m, s, kg, kN. A frequência e a forma modal vêm da análise modal; quem chama as passa.
/// </summary>
public sealed class VortexShedding
{
    private readonly Nbr6123 _code;
    private readonly VortexData _d;
    private readonly DynamicWind _dynamic;

    public VortexShedding(Nbr6123 code)
    {
        _code = code ?? throw new ArgumentNullException(nameof(code));
        _d = code.Raw.Vortices ?? throw new NotSupportedException($"Desprendimento de vórtices não cadastrado na {code.Designation}:{code.Edition}.");
        _dynamic = new DynamicWind(code);
    }

    /// <summary>10.2: investigar quando λ = h/d0 ≥ 6 (h a maior e d0 a menor dimensão no plano perpendicular ao vento).</summary>
    public bool NeedsCheck(double height, double minorDimension) => height / minorDimension >= _d.EsbeltezMinima;

    /// <summary>Strouhal do círculo (Tabela 33).</summary>
    public double StrouhalCircle => _d.Strouhal.Circulo;

    /// <summary>Strouhal da placa (Tabela 33), com o vento paralelo ou perpendicular a ela.</summary>
    public double StrouhalPlate(bool windAlongPlate) => windAlongPlate ? _d.Strouhal.PlacaVentoParalelo : _d.Strouhal.PlacaVentoPerpendicular;

    /// <summary>
    /// Strouhal do retângulo (Tabela 33) com ℓ1 perpendicular e ℓ2 paralelo ao vento: linear entre os pontos da tabela,
    /// constante abaixo de ℓ2/ℓ1 = 0,5 e acima de 10, como no gráfico.
    /// </summary>
    public double StrouhalRectangle(double l2OverL1)
    {
        var (x, y) = (_d.Strouhal.RetanguloL2SobreL1, _d.Strouhal.RetanguloSt);
        if (!(l2OverL1 > 0)) throw new ArgumentOutOfRangeException(nameof(l2OverL1), "ℓ2/ℓ1 deve ser positivo.");
        if (l2OverL1 <= x[0]) return y[0];
        if (l2OverL1 >= x[^1]) return y[^1];
        var j = Array.FindIndex(x, v => v >= l2OverL1);
        return y[j - 1] + (y[j] - y[j - 1]) * (l2OverL1 - x[j - 1]) / (x[j] - x[j - 1]);
    }

    /// <summary>
    /// Strouhal dos perfis da Tabela 33 pela razão b/a (a = mesa, b = alma; na cantoneira de abas iguais vale um só
    /// número), linear entre os pontos. Fora da faixa da tabela não extrapola: lança, porque a norma não dá o valor.
    /// </summary>
    public double StrouhalSection(StrouhalSection section, double bOverA)
    {
        var c = _d.Strouhal.SecoesCompostas;
        var curve = section switch
        {
            Wind.StrouhalSection.IWindAlongWeb => c.IVentoAlma,
            Wind.StrouhalSection.IWindAlongFlanges => c.IVentoMesas,
            Wind.StrouhalSection.ChannelWindAlongFlanges => c.UVentoAlma,
            Wind.StrouhalSection.TeeWindAlongStem => c.TVentoAlma,
            _ => c.Cantoneira,
        };
        var (x, y) = (curve.BSobreA, curve.St);
        if (x.Length == 1) return y[0];
        if (!(bOverA >= x[0] - 1e-9 && bOverA <= x[^1] + 1e-9))
            throw new ArgumentOutOfRangeException(nameof(bOverA), $"b/a = {bOverA:0.##} fora da Tabela 33 ({x[0]:0.##} a {x[^1]:0.##}) para {section}.");
        var j = Math.Max(1, Array.FindIndex(x, v => v >= bOverA - 1e-9));
        return y[j - 1] + (y[j] - y[j - 1]) * (Math.Clamp(bOverA, x[0], x[^1]) - x[j - 1]) / (x[j] - x[j - 1]);
    }

    /// <summary>Velocidade crítica Vcr = fn·L/St (10.3), m/s.</summary>
    public static double CriticalSpeed(double frequency, double dimension, double strouhal) => frequency * dimension / strouhal;

    /// <summary>Velocidade média em 600 s na cota z: V0·S1·S2(600 s)·S3, com S2 = bm·0,69·(z/10)^p (Tabela 32), m/s.</summary>
    public double MeanSpeed(double v0, double s1, double s3, TerrainCategory category, double z)
    {
        var (p, bm) = _dynamic.Roughness(category);
        var fr = _dynamic.DesignSpeed(1, 1, 1); // 0,69: o Fr de 600 s (9.2)
        return v0 * s1 * bm * fr * Math.Pow(z / 10, p) * s3;
    }

    /// <summary>10.2: dispensa a verificação quando Vcr &gt; 1,25·V0·S1·S2(600 s)·S3 na cota do desprendimento.</summary>
    public bool Exempt(double criticalSpeed, double v0, double s1, double s3, TerrainCategory category, double z) =>
        criticalSpeed > _d.FolgaVelocidade * MeanSpeed(v0, s1, s3, category, z);

    /// <summary>
    /// Resposta de seção circular (10.4), modo fundamental, 1,0 ≥ d(h)/d(0) ≥ 0,5: <paramref name="diameter"/> d0 médio do
    /// terço superior, <paramref name="massPerLength"/> mm médio do terço superior (kg/m), ζ do amortecimento estrutural.
    /// Usa a fórmula geral de σy/d0, que vale para qualquer K.
    /// </summary>
    public VortexResponse CircularResponse(double frequency, double diameter, double height, double massPerLength, double zeta, double? strouhal = null)
    {
        var c = _d.Circular;
        var st = strouhal ?? StrouhalCircle;
        var vcr = CriticalSpeed(frequency, diameter, st);
        var re = c.Reynolds * vcr * diameter;
        var k = vcr < c.VelocidadeLimite ? 0 : 1;
        var cc = Math.Round(re < c.ReynoldsLimites[0] ? c.CAbaixo[k]
            : re <= c.ReynoldsLimites[1] ? c.CMeio[k][0] + c.CMeio[k][1] * Math.Log10(re)
            : c.CAcima[k], 4); // a Tabela 34 manda considerar quatro casas decimais
        var ka0 = re < c.ReynoldsLimites[0] ? c.Ka0Abaixo[k] : c.Ka0Acima[k];
        var rho = c.MassaEspecificaAr;
        var kk = massPerLength * zeta / (rho * diameter * diameter * ka0);
        var a2 = c.AmplitudeLimite * c.AmplitudeLimite;
        var sigma = Math.Sqrt(a2 / 2 * (1 - kk) + Math.Sqrt(a2 * a2 / 4 * (1 - kk) * (1 - kk)
            + a2 * cc * cc * rho * Math.Pow(diameter, 3) / (massPerLength * height * ka0 * Math.Pow(st, 4))));
        var gy = c.FatorPico[0] + c.FatorPico[1] * Math.Atan(c.FatorPico[2] * Math.Pow(kk, 4));
        var peak = gy * sigma * diameter;
        var load = Math.Pow(2 * Math.PI * frequency, 2) * massPerLength * peak / 1000;
        return new(re, cc, ka0, kk, sigma, gy, peak, load, _code.Ref(c.Item, c.Tabela));
    }

    /// <summary>Número de Scruton Sc = 4π·me·ζ/(ρ·ℓ1²) (10.5); abaixo de <see cref="ScrutonMinimum"/> pede estudo especial.</summary>
    public double Scruton(double equivalentMass, double zeta, double width) =>
        4 * Math.PI * equivalentMass * zeta / (_d.Circular.MassaEspecificaAr * width * width);

    /// <summary>Scruton mínimo de 10.5 (20).</summary>
    public double ScrutonMinimum => _d.Scruton.Minimo;

    /// <summary>Massa equivalente me = ∫m·x² dz / ∫x² dz (10.5) pelos trapézios entre as cotas dadas (z crescente).</summary>
    public static double EquivalentMass(IReadOnlyList<(double Z, double Mass, double Mode)> points)
    {
        if (points.Count < 2) throw new ArgumentException("Informe ao menos duas cotas.", nameof(points));
        double num = 0, den = 0;
        for (var i = 1; i < points.Count; i++)
        {
            var (a, b) = (points[i - 1], points[i]);
            var dz = b.Z - a.Z;
            if (!(dz > 0)) throw new ArgumentException("As cotas devem crescer.", nameof(points));
            num += dz / 2 * (a.Mass * a.Mode * a.Mode + b.Mass * b.Mode * b.Mode);
            den += dz / 2 * (a.Mode * a.Mode + b.Mode * b.Mode);
        }
        return num / den;
    }
}

/// <summary>Perfis da Tabela 33 além de círculo, placa e retângulo; a direção do vento é a do desenho da tabela.</summary>
public enum StrouhalSection
{
    /// <summary>Perfil I com o vento ao longo da alma (b/a 1 a 2).</summary>
    IWindAlongWeb,
    /// <summary>Perfil I com o vento ao longo das mesas (b/a 2 a 4).</summary>
    IWindAlongFlanges,
    /// <summary>Perfil U com o vento ao longo das mesas (b/a 2 a 4).</summary>
    ChannelWindAlongFlanges,
    /// <summary>Perfil T com o vento ao longo da alma, batendo na mesa (b/a 0,5 a 2).</summary>
    TeeWindAlongStem,
    /// <summary>Cantoneira de abas iguais.</summary>
    EqualAngle,
}

internal sealed class VortexData
{
    public string Item { get; set; } = "";
    public double EsbeltezMinima { get; set; }
    public double FolgaVelocidade { get; set; }
    public StrouhalData Strouhal { get; set; } = new();
    public CircularData Circular { get; set; } = new();
    public ScrutonData Scruton { get; set; } = new();

    internal sealed class StrouhalData
    {
        public string Tabela { get; set; } = "";
        public double Circulo { get; set; }
        public double PlacaVentoParalelo { get; set; }
        public double PlacaVentoPerpendicular { get; set; }
        public double[] RetanguloL2SobreL1 { get; set; } = [];
        public double[] RetanguloSt { get; set; } = [];
        public CompoundData SecoesCompostas { get; set; } = new();
    }

    internal sealed class CompoundData
    {
        public Curve IVentoAlma { get; set; } = new();
        public Curve IVentoMesas { get; set; } = new();
        public Curve UVentoAlma { get; set; } = new();
        public Curve TVentoAlma { get; set; } = new();
        public Curve Cantoneira { get; set; } = new();
    }

    internal sealed class Curve
    {
        public double[] BSobreA { get; set; } = [];
        public double[] St { get; set; } = [];
    }

    internal sealed class CircularData
    {
        public string Item { get; set; } = "";
        public string Tabela { get; set; } = "";
        public double AmplitudeLimite { get; set; }
        public double MassaEspecificaAr { get; set; }
        public double Reynolds { get; set; }
        public double VelocidadeLimite { get; set; }
        public double[] ReynoldsLimites { get; set; } = [];
        public double[] CAbaixo { get; set; } = [];
        public double[][] CMeio { get; set; } = [];
        public double[] CAcima { get; set; } = [];
        public double[] Ka0Abaixo { get; set; } = [];
        public double[] Ka0Acima { get; set; } = [];
        public double[] FatorPico { get; set; } = [];
    }

    internal sealed class ScrutonData
    {
        public string Item { get; set; } = "";
        public double Minimo { get; set; }
    }
}
