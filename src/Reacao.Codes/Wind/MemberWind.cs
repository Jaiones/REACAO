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
/// Incidência do vento na torre reticulada, nos desenhos da Tabela 30: quadrada perpendicular à face I ou na diagonal;
/// triangular contra a face I, paralela à face II, ou contra o vértice entre I e II (perpendicular à face III).
/// </summary>
public enum TowerWind { SquareFace, SquareDiagonal, TriangleFace, TriangleAlongFace, TriangleVertex }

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
    /// Ca de reticulado plano isolado de barras de seção circular (Figura 13) pelo índice de área exposta φ e pelo
    /// Reynolds das barras, Re = 70 000·Vk·d (<see cref="Reynolds"/>). φ abaixo de 0,1 usa a curva de 0,1; acima de 0,6
    /// e Re acima de 2·10⁶ ficam fora da figura.
    /// </summary>
    public double CircularPlaneLattice(double phi, double reynolds) => FromFigure(CircularData.Reticulado, phi, reynolds);

    /// <summary>
    /// Ca de torre reticulada de barras de seção circular (8.5): seção quadrada com vento perpendicular a duas faces
    /// (Figura 16) ou segundo uma diagonal (Figura 17), e triangular equilátera com vento de qualquer direção (Figura 18,
    /// qualquer valor triangular de <paramref name="wind"/>). φ abaixo da menor curva usa ela; acima de 0,6 e Re acima de
    /// 2·10⁶ ficam fora da figura.
    /// </summary>
    public double CircularTower(TowerWind wind, double phi, double reynolds)
    {
        var t = CircularData.Torres;
        return FromFigure(wind switch { TowerWind.SquareFace => t.QuadradaFace, TowerWind.SquareDiagonal => t.QuadradaDiagonal, _ => t.Triangular }, phi, reynolds);
    }

    private (MemberWindData.CircularFigureData Reticulado, MemberWindData.CircularTowersData Torres) CircularData =>
        (_d.ReticuladoCircular ?? throw new NotSupportedException("Figura 13 não cadastrada nesta edição."),
         _d.TorresCirculares ?? throw new NotSupportedException("Figuras 16 a 18 não cadastradas nesta edição."));

    // Cada curva é reta por trechos em log Re; entre as curvas, linear em φ.
    private static double FromFigure(MemberWindData.CircularFigureData f, double phi, double reynolds)
    {
        if (!(phi >= 0 && phi <= f.Phi[^1] + 1e-12)) throw new ArgumentOutOfRangeException(nameof(phi), $"{f.Figura}: φ de 0 a {f.Phi[^1]}.");
        if (!(reynolds > 0 && reynolds <= f.Curvas[0].Re[^1] * (1 + 1e-9)))
            throw new ArgumentOutOfRangeException(nameof(reynolds), $"{f.Figura}: Re = {reynolds:0.##E+0} fora da figura (até {f.Curvas[0].Re[^1]:0.#E+0}); informe o Ca.");
        var x = Math.Log10(reynolds);
        var ca = f.Curvas.Select(c => Along(c.Re.Select(Math.Log10).ToList(), c.Ca, x)).ToList();
        return Along(f.Phi, ca, phi);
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

    /// <summary>
    /// Ca de fio liso ou moderadamente liso (galvanizado ou pintado), Tabela 29, com ℓ/d &gt; 60: 1,2 até Re = 2,5·10⁵,
    /// 0,5 ou 0,7 a partir de 4,2·10⁵, linear entre os dois. Re = 70 000·Vk·d.
    /// </summary>
    public double Wire(bool moderatelySmooth, double vk, double diameter)
    {
        var f = Cables.Fios;
        return Along(f.Re, moderatelySmooth ? f.ModeradamenteLiso : f.Liso, Reynolds(vk, diameter));
    }

    /// <summary>
    /// Ca de cabo torcido (Tabela 29), ℓ/d &gt; 60: <paramref name="strandRadiusOverDiameter"/> é r'/d (raio dos fios da
    /// camada externa sobre o diâmetro do cabo); de fios finos até 1/30, grossos a partir de 1/25, linear entre os dois e
    /// em Re entre 2,5·10⁴ e 4,2·10⁴.
    /// </summary>
    public double StrandedCable(double strandRadiusOverDiameter, double vk, double diameter)
    {
        var t = Cables.Torcidos;
        var re = Reynolds(vk, diameter);
        var (fine, thick) = (Along(t.Re, t.Finos, re), Along(t.Re, t.Grossos, re));
        return Along([t.RSobreDFinos, t.RSobreDGrossos], [fine, thick], strandRadiusOverDiameter);
    }

    /// <summary>
    /// Força por metro num fio ou cabo (8.2), kN/m: Fa = Ca·q·d perpendicular ao vento; com o vento a α da corda, a
    /// componente perpendicular à corda é Fa·sen²α (a da corda se despreza).
    /// </summary>
    public static double CableForce(double ca, double q, double diameter, double alphaDegrees = 90)
    {
        var s = Math.Sin(alphaDegrees * Math.PI / 180);
        return ca * q * diameter * s * s;
    }

    /// <summary>
    /// Repartição da força de arrasto Fa da torre nas faces (Tabela 30): componentes n (perpendicular) e t (paralela) de
    /// cada face como fração de Fa, na ordem das faces I, II, III e IV da tabela. η é o fator de proteção (Figura 14), usado
    /// só na torre quadrada com vento perpendicular à face I.
    /// </summary>
    public (IReadOnlyList<double> Normal, IReadOnlyList<double> Tangential, NormReference Source) TowerFaces(TowerWind wind, double eta = 0)
    {
        var f = _d.Torres.Faces ?? throw new NotSupportedException("Tabela 30 não cadastrada nesta edição.");
        var shares = wind switch
        {
            TowerWind.SquareFace => f.QuadradaPerpendicular,
            TowerWind.SquareDiagonal => f.QuadradaDiagonal,
            TowerWind.TriangleFace => f.TriangularContraFace,
            TowerWind.TriangleAlongFace => f.TriangularParalelaFace,
            _ => f.TriangularContraVertice,
        };
        if (wind == TowerWind.SquareFace && !(eta is >= 0 and <= 1)) throw new ArgumentOutOfRangeException(nameof(eta), "η vai de 0 a 1.");
        // Quadrada com vento na face I: a face I leva 1/(1 + η) e a de trás (III), protegida, η/(1 + η).
        var n = shares.N.Select((v, i) => v ?? (i == 0 ? 1 / (1 + eta) : eta / (1 + eta))).ToList();
        return (n, shares.T, _code.Ref(_d.Torres.Item, f.Tabela));
    }

    private MemberWindData.CablesData Cables => _d.Cabos ?? throw new NotSupportedException("Fios e cabos (Tabela 29) não cadastrados nesta edição.");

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
    public CablesData? Cabos { get; set; }
    public CircularFigureData? ReticuladoCircular { get; set; }
    public CircularTowersData? TorresCirculares { get; set; }

    internal sealed class CircularFigureData
    {
        public string Figura { get; set; } = string.Empty;
        public List<double> Phi { get; set; } = new();
        public List<CircularCurve> Curvas { get; set; } = new();
    }

    internal sealed class CircularCurve
    {
        public List<double> Re { get; set; } = new();
        public List<double> Ca { get; set; } = new();
    }

    internal sealed class CircularTowersData
    {
        public CircularFigureData QuadradaFace { get; set; } = new();
        public CircularFigureData QuadradaDiagonal { get; set; } = new();
        public CircularFigureData Triangular { get; set; } = new();
    }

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
        public string Item { get; set; } = string.Empty;
        public CurveData Quadrada { get; set; } = new();
        public CurveData Triangular { get; set; } = new();
        public double AnguloDivisor { get; set; }
        public double AnguloLimite { get; set; }
        public FacesData? Faces { get; set; }
    }

    internal sealed class FacesData
    {
        public string Tabela { get; set; } = string.Empty;
        public FaceShares QuadradaPerpendicular { get; set; } = new();
        public FaceShares QuadradaDiagonal { get; set; } = new();
        public FaceShares TriangularContraFace { get; set; } = new();
        public FaceShares TriangularParalelaFace { get; set; } = new();
        public FaceShares TriangularContraVertice { get; set; } = new();
    }

    internal sealed class FaceShares
    {
        public List<double?> N { get; set; } = new();
        public List<double> T { get; set; } = new();
    }

    internal sealed class CablesData
    {
        public string Item { get; set; } = string.Empty;
        public string Tabela { get; set; } = string.Empty;
        public StrandedData Torcidos { get; set; } = new();
        public WiresData Fios { get; set; } = new();
    }

    internal sealed class StrandedData
    {
        public List<double> Re { get; set; } = new();
        public List<double> Finos { get; set; } = new();
        public List<double> Grossos { get; set; } = new();
        public double RSobreDFinos { get; set; }
        public double RSobreDGrossos { get; set; }
    }

    internal sealed class WiresData
    {
        public List<double> Re { get; set; } = new();
        public List<double> Liso { get; set; } = new();
        public List<double> ModeradamenteLiso { get; set; } = new();
    }
}
