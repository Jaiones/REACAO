using Reacao.Codes.Nbr;

namespace Reacao.Codes.Wind;

/// <summary>Formas de barra prismática de faces planas da Tabela 26, na ordem da tabela.</summary>
public enum FlatBarShape
{
    /// <summary>Cantoneira de abas c e c/2.</summary>
    Angle,
    /// <summary>Cantoneira de abas iguais com o vértice a sotavento.</summary>
    AngleApex,
    /// <summary>Cruz de chapas c × c.</summary>
    Cross,
    /// <summary>Duas cantoneiras costas com costas (0,45c e afastamento 0,1c).</summary>
    DoubleAngle,
    /// <summary>T de alma 1,1c.</summary>
    Tee,
    /// <summary>U de abas 0,43c.</summary>
    Channel,
    /// <summary>Dois I lado a lado (1,6c, afastados c/2).</summary>
    DoubleI,
    /// <summary>I de mesas 0,48c.</summary>
    NarrowI,
    /// <summary>I de mesas c.</summary>
    WideI,
    /// <summary>Chapa de espessura 0,1c.</summary>
    Plate,
    /// <summary>Retângulo c × 0,5c.</summary>
    Rectangle,
    /// <summary>Quadrado c × c.</summary>
    Square,
}

/// <summary>Linha da Tabela 28 que dá o fator de redução K.</summary>
public enum BarSection { FlatFaces, CircularSubcritical, CircularSupercritical }

/// <summary>Seção de torre reticulada da Figura 15.</summary>
public enum TowerSection { Square, Triangle }

/// <summary>
/// Coeficientes de força da Seção 8 da ABNT NBR 6123:2023 para barras isoladas e estruturas reticuladas (ADR 0120):
/// barras de faces planas (Tabela 26), circulares (Tabela 27), fator K de comprimento finito (Tabela 28), reticulado
/// plano (Figura 12), reticulados múltiplos (Figura 14) e torres de barras de faces planas (Figura 15). As figuras
/// entram como polilinhas lidas do gráfico. A força por metro numa barra é C·q·K·c (c = largura de referência).
/// </summary>
public sealed class MemberWind
{
    private readonly Nbr6123 _code;
    private readonly MemberWindData _d;

    public MemberWind(Nbr6123 code)
    {
        _code = code ?? throw new ArgumentNullException(nameof(code));
        _d = code.Raw.Barras ?? throw new NotSupportedException($"Coeficientes de barras não cadastrados na {code.Designation}:{code.Edition}.");
    }

    /// <summary>
    /// Cx e Cy da Tabela 26 para o ângulo α (graus) entre o vento e a referência 0° da figura, interpolados linearmente.
    /// As formas simétricas só têm 0° a 90°; acima disso a chamada é recusada.
    /// </summary>
    public (double Cx, double Cy, NormReference Source) FlatBar(FlatBarShape shape, double alphaDegrees)
    {
        var f = _d.FacesPlanas.Formas[(int)shape];
        var max = f.Angulos[^1];
        if (!(alphaDegrees >= 0 && alphaDegrees <= max))
            throw new ArgumentOutOfRangeException(nameof(alphaDegrees), $"A Tabela 26 dá esta forma de 0° a {max}°.");
        var a = f.Angulos.Select(x => (double)x).ToList();
        return (Along(a, f.Cx, alphaDegrees), Along(a, f.Cy, alphaDegrees), _code.Ref(_d.FacesPlanas.Item, _d.FacesPlanas.Tabela));
    }

    /// <summary>Número de Reynolds Re = 70 000·Vk·d (8.1.2), Vk em m/s e d em m.</summary>
    public double Reynolds(double vk, double diameter) => _d.Circular.Reynolds * vk * diameter;

    /// <summary>Ca da Tabela 27 para barra de seção circular.</summary>
    public double CircularBar(double vk, double diameter)
    {
        var re = Reynolds(vk, diameter);
        var i = _d.Circular.Limites.Count(l => re >= l);
        return _d.Circular.Ca[i];
    }

    /// <summary>Linha da Tabela 28 para barra circular: subcrítico abaixo do primeiro limite da Tabela 27.</summary>
    public BarSection CircularRegime(double vk, double diameter) =>
        Reynolds(vk, diameter) < _d.Circular.Limites[0] ? BarSection.CircularSubcritical : BarSection.CircularSupercritical;

    /// <summary>
    /// Fator de redução K da Tabela 28 para ℓ/c (ou ℓ/d). Com um extremo obstruído por placa ou parede a relação dobra;
    /// com os dois, K = 1 (8.1.3). Abaixo de 2 repete a coluna 2; acima de 100 interpola em c/ℓ até K = 1 no infinito.
    /// </summary>
    public double Reduction(BarSection section, double lengthOverWidth, int obstructedEnds = 0)
    {
        if (!(lengthOverWidth > 0)) throw new ArgumentOutOfRangeException(nameof(lengthOverWidth), "ℓ/c deve ser positivo.");
        if (obstructedEnds is < 0 or > 2) throw new ArgumentOutOfRangeException(nameof(obstructedEnds));
        if (obstructedEnds == 2 || double.IsPositiveInfinity(lengthOverWidth)) return 1.0;
        var r = obstructedEnds == 1 ? 2 * lengthOverWidth : lengthOverWidth;
        var t = _d.Reducao;
        var k = section switch
        {
            BarSection.FlatFaces => t.FacesPlanas,
            BarSection.CircularSubcritical => t.CircularSubcritico,
            _ => t.CircularAcimaCritico,
        };
        var last = t.Razoes[^1];
        if (r <= last) return Along(t.Razoes, k, r);
        // entre ℓ/c = 100 e infinito a tabela não dá pontos: linear em c/ℓ, que vai a zero.
        return k[^1] + (1 - k[^1]) * (1 - last / r);
    }

    /// <summary>Ca de reticulado plano isolado de barras de faces planas (Figura 12) pelo índice de área exposta φ.</summary>
    public double PlaneLattice(double phi) => Along(_d.ReticuladoPlano.Phi, _d.ReticuladoPlano.Ca, CheckPhi(phi));

    /// <summary>
    /// Fator de proteção η da Figura 14: reta de η = 1,1 em φ = 0 até o patamar em φ = 0,6, limitada a 1, e patamar
    /// constante depois; entre os afastamentos e/h da figura interpola o patamar. e/h ≤ 0,5 usa a curva de 0,5.
    /// </summary>
    public double Shielding(double phi, double spacingOverHeight)
    {
        CheckPhi(phi);
        if (!(spacingOverHeight > 0)) throw new ArgumentOutOfRangeException(nameof(spacingOverHeight), "e/h deve ser positivo.");
        var p = _d.Protecao;
        var plateau = Along(p.ESobreH, p.Patamar, spacingOverHeight);
        if (phi >= p.PhiPatamar) return plateau;
        return Math.Min(1.0, p.EtaOrigem - (p.EtaOrigem - plateau) * phi / p.PhiPatamar);
    }

    /// <summary>Can = Ca1·[1 + (n − 1)·η] para n reticulados iguais e igualmente afastados (8.4).</summary>
    public static double MultipleLattices(double ca1, int count, double eta)
    {
        if (count < 1) throw new ArgumentOutOfRangeException(nameof(count));
        return ca1 * (1 + (count - 1) * eta);
    }

    /// <summary>Ca de torre reticulada de barras de faces planas com faces iguais (Figura 15), vento perpendicular a uma face.</summary>
    public double Tower(TowerSection section, double phi)
    {
        var c = section == TowerSection.Square ? _d.Torres.Quadrada : _d.Torres.Triangular;
        return Along(c.Phi, c.Ca, CheckPhi(phi));
    }

    /// <summary>
    /// Kα da torre quadrada com vento a α graus da perpendicular à face (8.5): 1 + α/125 até 20° e 1,16 de 20° a 45°.
    /// Na torre triangular a força é a mesma em qualquer direção (Kα = 1).
    /// </summary>
    public double TowerAngleFactor(TowerSection section, double alphaDegrees)
    {
        if (section == TowerSection.Triangle) return 1.0;
        var a = Math.Abs(alphaDegrees) % 90;
        if (a > 45) a = 90 - a;
        return Math.Min(1 + a / _d.Torres.AnguloDivisor, _d.Torres.AnguloLimite);
    }

    private static double CheckPhi(double phi) =>
        phi is >= 0 and <= 1 ? phi : throw new ArgumentOutOfRangeException(nameof(phi), "O índice de área exposta φ vai de 0 a 1.");

    /// <summary>Interpolação linear por trechos; fora dos nós repete a ponta.</summary>
    private static double Along(IReadOnlyList<double> xs, IReadOnlyList<double> ys, double x)
    {
        if (x <= xs[0]) return ys[0];
        for (var i = 1; i < xs.Count; i++)
            if (x <= xs[i]) return ys[i - 1] + (ys[i] - ys[i - 1]) * (x - xs[i - 1]) / (xs[i] - xs[i - 1]);
        return ys[^1];
    }
}

internal sealed class MemberWindData
{
    public string Item { get; set; } = string.Empty;
    public FlatBarsData FacesPlanas { get; set; } = new();
    public CircularData Circular { get; set; } = new();
    public ReductionData Reducao { get; set; } = new();
    public CurveData ReticuladoPlano { get; set; } = new();
    public ShieldingData Protecao { get; set; } = new();
    public TowerData Torres { get; set; } = new();

    internal sealed class FlatBarsData
    {
        public string Item { get; set; } = string.Empty;
        public string Tabela { get; set; } = string.Empty;
        public List<FlatShapeData> Formas { get; set; } = new();
    }

    internal sealed class FlatShapeData
    {
        public string Id { get; set; } = string.Empty;
        public List<int> Angulos { get; set; } = new();
        public List<double> Cx { get; set; } = new();
        public List<double> Cy { get; set; } = new();
    }

    internal sealed class CircularData
    {
        public double Reynolds { get; set; }
        public List<double> Limites { get; set; } = new();
        public List<double> Ca { get; set; } = new();
    }

    internal sealed class ReductionData
    {
        public List<double> Razoes { get; set; } = new();
        public List<double> CircularSubcritico { get; set; } = new();
        public List<double> CircularAcimaCritico { get; set; } = new();
        public List<double> FacesPlanas { get; set; } = new();
    }

    internal sealed class CurveData
    {
        public List<double> Phi { get; set; } = new();
        public List<double> Ca { get; set; } = new();
    }

    internal sealed class ShieldingData
    {
        public double PhiPatamar { get; set; }
        public double EtaOrigem { get; set; }
        public List<double> ESobreH { get; set; } = new();
        public List<double> Patamar { get; set; } = new();
    }

    internal sealed class TowerData
    {
        public CurveData Quadrada { get; set; } = new();
        public CurveData Triangular { get; set; } = new();
        public double AnguloDivisor { get; set; }
        public double AnguloLimite { get; set; }
    }
}
