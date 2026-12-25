namespace Reacao.Codes.Nbr;

/// <summary>Categoria de rugosidade do terreno da ABNT NBR 6123 (I: mar aberto … V: centros de grandes cidades).</summary>
public enum TerrainCategory
{
    I = 1,
    II,
    III,
    IV,
    V,
}

/// <summary>Classe da edificação pela maior dimensão (A: até 20 m; B: de 20 a 50 m; C: acima de 50 m).</summary>
public enum BuildingClass
{
    A,
    B,
    C,
}

/// <summary>Um fator da velocidade característica com o valor e a origem.</summary>
public sealed record WindFactor(string Symbol, double Value, NormReference Source);

/// <summary>
/// ABNT NBR 6123 — Forças devidas ao vento em edificações: velocidade básica, fatores S1, S2 e S3, velocidade
/// característica e pressão dinâmica, como dados com origem (ADR 0041, ADR 0120). Unidades: m, m/s e kN/m².
/// Com os dados pendentes de conferência, quem gera carga deve levar o aviso <c>DADOS_A_CONFERIR</c>.
/// </summary>
public sealed class Nbr6123
{
    private static readonly Lazy<Nbr6123> Lazy1988 = new(() => new Nbr6123(EmbeddedData.Read<Data>("nbr6123-1988.json")));
    private static readonly Lazy<Nbr6123> Lazy2023 = new(() => new Nbr6123(EmbeddedData.Read<Data>("nbr6123-2023.json")));

    private readonly Data _data;

    private Nbr6123(Data data)
    {
        _data = data;
        Status = data.Conferencia == "conferida" ? DataStatus.Reviewed : DataStatus.PendingReview;
        Coefficients = new Nbr6123Coefficients(data, Ref);
    }

    /// <summary>Edição de 2023, a padrão do Reação (decisão do João, ADR 0120).</summary>
    public static Nbr6123 Edition2023 => Lazy2023.Value;

    /// <summary>Edição de 1988 (com a Errata 1 de 2013), mantida como alternativa; dados não conferidos.</summary>
    public static Nbr6123 Edition1988 => Lazy1988.Value;

    /// <summary>Identificador estável (<c>NBR6123:1988</c>).</summary>
    public string Id => _data.Id;

    public string Designation => _data.Norma;

    public string Edition => _data.Edicao;

    public string Title => _data.Titulo;

    /// <summary>Situação dos dados cadastrados.</summary>
    public DataStatus Status { get; }

    /// <summary>De onde vieram os dados e o que falta cadastrar ou conferir.</summary>
    public string DataSource => _data.Fonte;

    /// <summary>Coeficientes de pressão externa e interna.</summary>
    public Nbr6123Coefficients Coefficients { get; }

    /// <summary>Menor e maior velocidade básica do mapa de isopletas, em m/s.</summary>
    public (double Min, double Max) BasicSpeedRange => (_data.V0.Min, _data.V0.Max);

    /// <summary>
    /// V0 (m/s) lido das isopletas da Figura 1 em (longitude, latitude), em graus WGS84; nulo fora do Brasil
    /// (<see cref="Wind.WindIsopleths"/>). Só a edição de 2023 tem as curvas digitalizadas.
    /// </summary>
    public double? BasicSpeedAt(double longitude, double latitude) => Edition == "2023"
        ? Wind.WindIsopleths.Edition2023.BasicSpeedAt(longitude, latitude)
        : throw new NotSupportedException($"Isopletas não digitalizadas na {Designation}:{Edition}.");

    /// <summary>Classe pela maior dimensão horizontal ou vertical da superfície frontal, em m.</summary>
    public BuildingClass ClassFor(double largestDimension)
    {
        Positive(largestDimension, nameof(largestDimension));
        var a = _data.S2.Classes[0].MaiorDimensao!.Value;
        var b = _data.S2.Classes[1].MaiorDimensao!.Value;
        return largestDimension <= a ? BuildingClass.A : largestDimension <= b ? BuildingClass.B : BuildingClass.C;
    }

    /// <summary>S1 em terreno plano ou fracamente acidentado.</summary>
    public WindFactor S1Flat() => new("S1", _data.S1.PlanoOuFracamenteAcidentado, Ref(_data.S1.Item, null));

    /// <summary>S1 em vale profundo protegido de ventos de qualquer direção.</summary>
    public WindFactor S1ProtectedValley() => new("S1", _data.S1.ValeProtegido, Ref(_data.S1.Item, null));

    /// <summary>
    /// S1 no topo (ponto B) de talude ou morro, à altura <paramref name="z"/> acima do terreno, com desnível
    /// <paramref name="d"/> e inclinação média <paramref name="thetaDegrees"/>. Interpola em θ entre 3° e 6° e entre 17° e 45°.
    /// No pé do talude e longe do topo, S1 = 1.
    /// </summary>
    public WindFactor S1Slope(double z, double d, double thetaDegrees)
    {
        if (z < 0 || !double.IsFinite(z)) throw new ArgumentOutOfRangeException(nameof(z), "A altura deve ser zero ou positiva.");
        Positive(d, nameof(d));
        if (thetaDegrees < 0 || thetaDegrees > 90) throw new ArgumentOutOfRangeException(nameof(thetaDegrees), "A inclinação deve estar entre 0° e 90°.");
        var s = _data.S1;
        var k = Math.Max(0, s.AlturaRelativa - z / d);
        double Formula(double t) => 1 + k * Math.Tan((t - s.AnguloSemEfeito) * Math.PI / 180);
        var steep = 1 + k * s.TangenteTaludeIngreme;
        double value = thetaDegrees <= s.AnguloSemEfeito ? 1
            : thetaDegrees < s.AnguloInicioFormula ? Lerp(thetaDegrees, s.AnguloSemEfeito, 1, s.AnguloInicioFormula, Formula(s.AnguloInicioFormula))
            : thetaDegrees <= s.AnguloFimFormula ? Formula(thetaDegrees)
            : thetaDegrees < s.AnguloTaludeIngreme ? Lerp(thetaDegrees, s.AnguloFimFormula, Formula(s.AnguloFimFormula), s.AnguloTaludeIngreme, steep)
            : steep;
        return new("S1", Math.Max(1, value), Ref(s.Item, null));
    }

    /// <summary>
    /// S2 = b·Fr·(z/10)^p à altura <paramref name="z"/> (m), limitada à altura gradiente da categoria. Abaixo da altura
    /// mínima da tabela da edição (5 m; 10 m na categoria V, na de 2023) usa o valor dessa altura.
    /// </summary>
    public WindFactor S2(TerrainCategory category, BuildingClass buildingClass, double z)
    {
        Positive(z, nameof(z));
        var row = _data.S2.Categorias.Single(c => c.Categoria == category.ToString());
        if (z > row.Zg) throw new ArgumentOutOfRangeException(nameof(z), $"Acima da altura gradiente ({row.Zg} m) da categoria {category}.");
        z = Math.Max(z, category == TerrainCategory.V ? Math.Max(_data.S2.AlturaMinimaCategoriaV, _data.S2.AlturaMinima) : _data.S2.AlturaMinima);
        var i = (int)buildingClass;
        var fr = _data.S2.Classes[i].Fr;
        return new("S2", row.B[i] * fr * Math.Pow(z / 10, row.P[i]), Ref(_data.S2.Item, _data.S2.Tabela));
    }

    /// <summary>
    /// S2 a <paramref name="x"/> metros a sotavento de uma mudança de rugosidade (5.5), do terreno <paramref name="far"/>
    /// (mais afastado, z01) para o <paramref name="local"/> (que circunda a edificação, z02). Acima de zx vale o S2 do
    /// afastado. Para terreno mais rugoso (5.5.1), abaixo de zi vale o do local e entre zi e zx varia linearmente; para
    /// menos rugoso (5.5.2), abaixo de zx vale o do local sem passar do S2 do afastado em zx.
    /// </summary>
    public WindFactor S2AfterRoughnessChange(TerrainCategory far, TerrainCategory local, double x, BuildingClass buildingClass, double z)
    {
        Positive(x, nameof(x));
        Positive(z, nameof(z));
        var d = _data.S2.MudancaRugosidade ?? throw new NotSupportedException("Mudança de rugosidade não cadastrada nesta edição.");
        double Z0(TerrainCategory c) => _data.S2.Categorias.Single(r => r.Categoria == c.ToString()).Z0
            ?? throw new NotSupportedException("Comprimento de rugosidade não cadastrado nesta edição.");
        var (z01, z02) = (Z0(far), Z0(local));
        var source = Ref(d.Item, d.Tabela);
        double S(TerrainCategory c, double h) => S2(c, buildingClass, h).Value;
        if (far == local) return new("S2", S(local, z), source);
        var rougher = z01 < z02;
        var side = rougher ? d.ParaMaisRugoso : d.ParaMenosRugoso;
        var a = side.A[0] + side.A[1] * Math.Log(rougher ? z02 / z01 : z01 / z02);
        var zx = a * z02 * Math.Pow(x / z02, side.ExpoenteX);
        if (z >= zx) return new("S2", S(far, z), source);
        if (!rougher) return new("S2", Math.Min(S(local, z), S(far, zx)), source);
        var zi = side.Zi![0] * z02 * Math.Pow(x / z02, side.Zi[1]);
        if (z <= zi) return new("S2", S(local, z), source);
        var (si, sx) = (S(local, zi), S(far, zx));
        return new("S2", si + (sx - si) * (z - zi) / (zx - zi), source);
    }

    /// <summary>
    /// Anexo A (A.1): S2 = bm·Fr·(z/10)^p para um intervalo de tempo <paramref name="seconds"/> qualquer, de 3 s a 1 h,
    /// com os parâmetros da Tabela A.1 interpolados linearmente entre as colunas. Mesmos limites de altura do <see cref="S2(TerrainCategory, BuildingClass, double)"/>.
    /// </summary>
    public WindFactor S2ForInterval(TerrainCategory category, double seconds, double z)
    {
        var a = _data.AnexoA ?? throw new NotSupportedException($"Anexo A não cadastrado na {Designation}:{Edition}.");
        Positive(z, nameof(z));
        var ts = a.Intervalos;
        if (!(seconds >= ts[0] && seconds <= ts[^1]))
            throw new ArgumentOutOfRangeException(nameof(seconds), $"Tabela A.1: intervalo de {ts[0]} s a {ts[^1]} s.");
        var zg = _data.S2.Categorias.Single(c => c.Categoria == category.ToString()).Zg;
        if (z > zg) throw new ArgumentOutOfRangeException(nameof(z), $"Acima da altura gradiente ({zg} m) da categoria {category}.");
        z = Math.Max(z, category == TerrainCategory.V ? Math.Max(_data.S2.AlturaMinimaCategoriaV, _data.S2.AlturaMinima) : _data.S2.AlturaMinima);
        var row = a.Categorias.Single(c => c.Categoria == category.ToString());
        var i = 0;
        while (i < ts.Count - 2 && seconds > ts[i + 1]) i++;
        var u = (seconds - ts[i]) / (ts[i + 1] - ts[i]);
        double At(IReadOnlyList<double> v) => v[i] + u * (v[i + 1] - v[i]);
        return new("S2", At(row.Bm) * At(a.Fr) * Math.Pow(z / 10, At(row.P)), Ref(a.Item, a.Tabela));
    }

    /// <summary>Se a edição traz o Anexo A (S2 por intervalo de tempo).</summary>
    public bool HasIntervalAnnex => _data.AnexoA is not null;

    /// <summary>Maior dimensão da face frontal a partir da qual o Anexo A (A.2) se aplica, em m.</summary>
    public double IntervalAnnexMinimum => _data.AnexoA?.Intervalo.DimensaoMinima ?? double.PositiveInfinity;

    /// <summary>
    /// Anexo A (A.2): intervalo de tempo t = 7,5·Lt/Vt(h), com Vt(h) = S1·S2(t, h)·V0, por aproximações sucessivas a partir
    /// de 3 s. Lt é a maior entre a altura e a largura da face frontal (Figura A.1 para juntas de dilatação); o anexo vale
    /// quando essa dimensão passa de 80 m. Devolve t (s) e o S2 correspondente no topo.
    /// </summary>
    public (double Seconds, WindFactor S2) IntervalFor(TerrainCategory category, double height, double frontalDimension, double v0, double s1)
    {
        var a = _data.AnexoA ?? throw new NotSupportedException($"Anexo A não cadastrado na {Designation}:{Edition}.");
        Positive(frontalDimension, nameof(frontalDimension));
        Positive(v0, nameof(v0));
        Positive(s1, nameof(s1));
        var t = a.Intervalos[0];
        for (var k = 0; k < 100; k++)
        {
            var next = Math.Clamp(a.Intervalo.Fator * frontalDimension / (s1 * S2ForInterval(category, t, height).Value * v0), a.Intervalos[0], a.Intervalos[^1]);
            if (Math.Abs(next - t) < 1e-6) break;
            t = next;
        }
        return (t, S2ForInterval(category, t, height) with { Source = Ref(a.Intervalo.Item, null) });
    }

    /// <summary>
    /// Anexo B: S3 = 0,54·[−ln(1 − Pm)/ma]^−0,157 para a probabilidade <paramref name="probability"/> de ser excedida em
    /// <paramref name="years"/> anos. O anexo proíbe ficar abaixo do S3 do grupo (Tabela 4): devolve o maior dos dois.
    /// </summary>
    public WindFactor S3Probabilistic(double probability, double years, int group)
    {
        var b = _data.AnexoB ?? throw new NotSupportedException($"Anexo B não cadastrado na {Designation}:{Edition}.");
        if (!(probability > 0 && probability < 1)) throw new ArgumentOutOfRangeException(nameof(probability), "Pm entre 0 e 1.");
        Positive(years, nameof(years));
        var value = b.Coeficiente * Math.Pow(-Math.Log(1 - probability) / years, b.Expoente);
        return new("S3", Math.Max(value, S3(group).Value), Ref(b.Item, null));
    }

    /// <summary>Altura gradiente z_g da categoria (m), limite de validade do <see cref="S2"/>.</summary>
    public double GradientHeight(TerrainCategory category) => _data.S2.Categorias.Single(c => c.Categoria == category.ToString()).Zg;

    /// <summary>S3 do grupo de 1 a 5.</summary>
    public WindFactor S3(int group)
    {
        var row = _data.S3.Grupos.SingleOrDefault(g => g.Grupo == group)
            ?? throw new ArgumentOutOfRangeException(nameof(group), "O grupo vai de 1 a 5.");
        return new("S3", row.S3, Ref(_data.S3.Item, _data.S3.Tabela));
    }

    /// <summary>
    /// S3 reduzido para o projeto de vedações (telhas, vidros, painéis): 0,92·S3, como a Nota da Tabela 4 da edição de 2023
    /// permite. Nas edições sem essa nota devolve o próprio S3.
    /// </summary>
    public WindFactor S3Cladding(int group)
    {
        var s3 = S3(group);
        return _data.S3.FatorVedacoes is { } f ? s3 with { Symbol = "0,92·S3", Value = f * s3.Value } : s3;
    }

    /// <summary>
    /// Fator de vizinhança fv de 6.4.4 entre duas edificações altas afastadas de s: nas paredes confrontantes (faces
    /// paralelas ao vento) 1,3 até s/d* = 1 e 1,0 de 3 em diante; na cobertura 1,3 até 0,5 e 1,0 de 3 em diante, com
    /// interpolação linear. d* é o menor entre o lado menor b e a semidiagonal ½·√(a² + b²).
    /// </summary>
    public WindFactor NeighborFactor(bool roof, double gap, double a, double b)
    {
        var v = _data.Vizinhanca ?? throw new NotSupportedException($"Efeito de vizinhança não cadastrado na {Designation}:{Edition}.");
        Positive(a, nameof(a));
        Positive(b, nameof(b));
        if (!(gap >= 0)) throw new ArgumentOutOfRangeException(nameof(gap), "O afastamento não pode ser negativo.");
        var dStar = Math.Min(Math.Min(a, b), 0.5 * Math.Sqrt(a * a + b * b));
        var c = roof ? v.Cobertura : v.Paredes;
        var r = gap / dStar;
        var f = r <= c.SSobreD[0] ? c.Fv[0] : r >= c.SSobreD[1] ? c.Fv[1]
            : c.Fv[0] + (c.Fv[1] - c.Fv[0]) * (r - c.SSobreD[0]) / (c.SSobreD[1] - c.SSobreD[0]);
        return new WindFactor("fv", f, Ref(v.Item, null));
    }

    /// <summary>Descrição curta (redação própria) de cada grupo de S3.</summary>
    public IReadOnlyList<(int Group, double S3, string Description)> S3Groups =>
        _data.S3.Grupos.Select(g => (g.Grupo, g.S3, g.Descricao)).ToList();

    /// <summary>Vk = V0·S1·S2·S3, em m/s. Avisa (exceção) se V0 estiver fora do mapa.</summary>
    public double CharacteristicSpeed(double v0, double s1, double s2, double s3)
    {
        if (v0 < _data.V0.Min || v0 > _data.V0.Max)
            throw new ArgumentOutOfRangeException(nameof(v0), $"V0 fora do mapa de isopletas ({_data.V0.Min} a {_data.V0.Max} m/s).");
        return v0 * s1 * s2 * s3;
    }

    /// <summary>q = 0,613·Vk², em kN/m² (Vk em m/s).</summary>
    public double DynamicPressure(double vk) => _data.PressaoDinamica.Constante * vk * vk / 1000;

    internal Data Raw => _data;

    internal NormReference Ref(string item, string? table) => new(_data.Norma, _data.Edicao, item, table);

    private static double Lerp(double x, double x0, double y0, double x1, double y1) => y0 + (y1 - y0) * (x - x0) / (x1 - x0);

    private static void Positive(double value, string name)
    {
        if (!(value > 0) || !double.IsFinite(value)) throw new ArgumentOutOfRangeException(name, "O valor deve ser positivo.");
    }

    internal sealed class Data
    {
        public string Id { get; set; } = string.Empty;
        public string Norma { get; set; } = string.Empty;
        public string Edicao { get; set; } = string.Empty;
        public string Titulo { get; set; } = string.Empty;
        public string Conferencia { get; set; } = string.Empty;
        public string Fonte { get; set; } = string.Empty;
        public RangeData V0 { get; set; } = new();
        public S1Data S1 { get; set; } = new();
        public S2Data S2 { get; set; } = new();
        public S3Data S3 { get; set; } = new();
        public QData PressaoDinamica { get; set; } = new();
        public WallData Paredes { get; set; } = new();
        public InternalData PressaoInterna { get; set; } = new();
        public RoofData? Telhados { get; set; }
        public DynamicData? Dinamico { get; set; }
        public AnnexAData? AnexoA { get; set; }
        public AnnexBData? AnexoB { get; set; }
        public NeighborData? Vizinhanca { get; set; }
        public PlateData? MurosEPlacas { get; set; }
        public Wind.VortexData? Vortices { get; set; }
        public Wind.MemberWindData? Barras { get; set; }
        public Wind.IsolatedRoofData? CoberturasIsoladas { get; set; }
        public Wind.BridgeWindData? Pontes { get; set; }
    }

    internal sealed class PlateData
    {
        public string Item { get; set; } = string.Empty;
        public string Tabela { get; set; } = string.Empty;
        public double AfastamentoElevado { get; set; }
        public double BidimensionalSemPlacas { get; set; }
        public double BidimensionalComPlacas { get; set; }
        public List<PlateRow> Linhas { get; set; } = new();
    }

    internal sealed class PlateRow
    {
        public double LSobreH { get; set; }
        public double E { get; set; }
        public double? AlphaObliquo { get; set; }
        public PlateCf Elevado { get; set; } = new();
        public PlateCf NoSolo { get; set; } = new();
    }

    internal sealed class PlateCf
    {
        public double Cf90 { get; set; }
        public double? CfObliquo { get; set; }
    }

    internal sealed class AnnexAData
    {
        public string Item { get; set; } = string.Empty;
        public string Tabela { get; set; } = string.Empty;
        public List<double> Intervalos { get; set; } = new();
        public List<double> Fr { get; set; } = new();
        public List<AnnexARow> Categorias { get; set; } = new();
        public IntervalData Intervalo { get; set; } = new();
    }

    internal sealed class AnnexARow
    {
        public string Categoria { get; set; } = string.Empty;
        public List<double> Bm { get; set; } = new();
        public List<double> P { get; set; } = new();
    }

    internal sealed class IntervalData
    {
        public string Item { get; set; } = string.Empty;
        public double Fator { get; set; }
        public double DimensaoMinima { get; set; }
    }

    internal sealed class NeighborData
    {
        public string Item { get; set; } = string.Empty;
        public NeighborCurve Paredes { get; set; } = new();
        public NeighborCurve Cobertura { get; set; } = new();
    }

    internal sealed class NeighborCurve
    {
        public List<double> SSobreD { get; set; } = new();
        public List<double> Fv { get; set; } = new();
    }

    internal sealed class AnnexBData
    {
        public string Item { get; set; } = string.Empty;
        public double Coeficiente { get; set; }
        public double Expoente { get; set; }
    }

    internal sealed class DynamicData
    {
        public string Item { get; set; } = string.Empty;
        public FactorData VelocidadeProjeto { get; set; } = new();
        public LimitsData Limites { get; set; } = new();
        public double AlturaReferencia { get; set; }
        public RoughnessData Rugosidade { get; set; } = new();
        public TypesData TiposDeEdificacao { get; set; } = new();
        public FactorData Transversal { get; set; } = new();
        public DynamicFactorData? FatorDinamico { get; set; }
        public C2Data? C2 { get; set; }
    }

    internal sealed class DynamicFactorData
    {
        public string Item { get; set; } = string.Empty;
        public string Figuras { get; set; } = string.Empty;
        public double ComprimentoL { get; set; }
        public string Conferencia { get; set; } = string.Empty;
        public List<double> VpSobreFL { get; set; } = new();
        public List<DynamicFactorPanel> Paineis { get; set; } = new();
        public ReducedFactorData? Reduzidas { get; set; }
    }

    internal sealed class ReducedFactorData
    {
        public double VpInicio { get; set; }
        public List<DynamicFactorPanel> Paineis { get; set; } = new();
    }

    internal sealed class DynamicFactorPanel
    {
        public string Figura { get; set; } = string.Empty;
        public string Categoria { get; set; } = string.Empty;
        public double Zeta { get; set; }
        public List<DynamicFactorCurve> Curvas { get; set; } = new();
    }

    internal sealed class DynamicFactorCurve
    {
        public double H { get; set; }
        public double L1h { get; set; }
        public List<double> Xi { get; set; } = new();
    }

    internal sealed class C2Data
    {
        public string Item { get; set; } = string.Empty;
        public string Figura { get; set; } = string.Empty;
        public string Conferencia { get; set; } = string.Empty;
        public List<double> VpSobreFL { get; set; } = new();
        public List<C2Curve> Curvas { get; set; } = new();
    }

    internal sealed class C2Curve
    {
        public double H { get; set; }
        public List<double> C2 { get; set; } = new();
    }

    internal sealed class FactorData
    {
        public string Item { get; set; } = string.Empty;
        public double Fator { get; set; }
    }

    internal sealed class LimitsData
    {
        public string Item { get; set; } = string.Empty;
        public double FrequenciaMinima { get; set; }
        public double AlturaMaxima { get; set; }
        public double PeriodoSemEfeito { get; set; }
    }

    internal sealed class RoughnessData
    {
        public string Item { get; set; } = string.Empty;
        public string Tabela { get; set; } = string.Empty;
        public List<RoughnessRow> Categorias { get; set; } = new();
    }

    internal sealed class RoughnessRow
    {
        public string Categoria { get; set; } = string.Empty;
        public double P { get; set; }
        public double Bm { get; set; }
    }

    internal sealed class TypesData
    {
        public string Item { get; set; } = string.Empty;
        public string Tabela { get; set; } = string.Empty;
        public List<TypeRow> Tipos { get; set; } = new();
    }

    internal sealed class TypeRow
    {
        public string Id { get; set; } = string.Empty;
        public string Descricao { get; set; } = string.Empty;
        public double? Gama { get; set; }
        public double Zeta { get; set; }
        public double[]? T1 { get; set; }
    }

    internal sealed class RoofData
    {
        public string Item { get; set; } = string.Empty;
        public RoofTable DuasAguas { get; set; } = new();
        public RoofTable UmaAgua { get; set; } = new();
        public RoofTable CalhaCentral { get; set; } = new();
        public RoofTable MultiplosSimetricos { get; set; } = new();
        public RoofTable MultiplosAssimetricos { get; set; } = new();
        public RoofTable MultiplosAguaVertical { get; set; } = new();
    }

    internal sealed class RoofTable
    {
        public string Tabela { get; set; } = string.Empty;
        public double? HbMax { get; set; }
        public double? IjAlongado { get; set; }
        public Dictionary<string, double>? Medio { get; set; }
        public string? Observacao { get; set; }
        public List<RoofRow> Linhas { get; set; } = new();
    }

    internal sealed class RoofRow
    {
        public double? HbMax { get; set; }
        public double? Theta { get; set; }
        public double? Alpha { get; set; }
        public double? Ab { get; set; }
        public double? HpMax { get; set; }
        public bool ThetaAte { get; set; }
        public Dictionary<string, double> Ce { get; set; } = new();
        public Dictionary<string, double>? Medio { get; set; }
    }

    internal sealed class RangeData
    {
        public double Min { get; set; }
        public double Max { get; set; }
    }

    internal sealed class S1Data
    {
        public string Item { get; set; } = string.Empty;
        public double PlanoOuFracamenteAcidentado { get; set; }
        public double ValeProtegido { get; set; }
        public double AnguloSemEfeito { get; set; }
        public double AnguloInicioFormula { get; set; }
        public double AnguloFimFormula { get; set; }
        public double AnguloTaludeIngreme { get; set; }
        public double TangenteTaludeIngreme { get; set; }
        public double AlturaRelativa { get; set; }
    }

    internal sealed class S2Data
    {
        public string Item { get; set; } = string.Empty;
        public string Tabela { get; set; } = string.Empty;
        public List<ClassRow> Classes { get; set; } = new();
        public List<CategoryRow> Categorias { get; set; } = new();
        public double AlturaMinima { get; set; }
        public double AlturaMinimaCategoriaV { get; set; }
        public RoughnessChangeData? MudancaRugosidade { get; set; }
    }

    internal sealed class RoughnessChangeData
    {
        public string Item { get; set; } = string.Empty;
        public string Tabela { get; set; } = string.Empty;
        public RoughnessSide ParaMaisRugoso { get; set; } = new();
        public RoughnessSide ParaMenosRugoso { get; set; } = new();
    }

    internal sealed class RoughnessSide
    {
        public double[] A { get; set; } = [];
        public double ExpoenteX { get; set; }
        public double[]? Zi { get; set; }
    }

    internal sealed class ClassRow
    {
        public string Classe { get; set; } = string.Empty;
        public double? MaiorDimensao { get; set; }
        public double Intervalo { get; set; }
        public double Fr { get; set; }
    }

    internal sealed class CategoryRow
    {
        public string Categoria { get; set; } = string.Empty;
        public double Zg { get; set; }
        public double? Z0 { get; set; }
        public double[] B { get; set; } = [];
        public double[] P { get; set; } = [];
    }

    internal sealed class S3Data
    {
        public string Item { get; set; } = string.Empty;
        public string Tabela { get; set; } = string.Empty;
        public List<S3Row> Grupos { get; set; } = new();
        public double? FatorVedacoes { get; set; }
    }

    internal sealed class S3Row
    {
        public int Grupo { get; set; }
        public double S3 { get; set; }
        public string Descricao { get; set; } = string.Empty;
    }

    internal sealed class QData
    {
        public string Item { get; set; } = string.Empty;
        public double Constante { get; set; }
    }

    internal sealed class WallData
    {
        public string Item { get; set; } = string.Empty;
        public string Tabela { get; set; } = string.Empty;
        public List<WallRow> Linhas { get; set; } = new();
        public double? A3b3Alongado { get; set; }
    }

    internal sealed class WallRow
    {
        public double HbMax { get; set; }
        public double AbMin { get; set; }
        public double AbMax { get; set; }
        public double[] Cpe { get; set; } = [];
        public double Medio { get; set; }
    }

    internal sealed class InternalData
    {
        public string Item { get; set; } = string.Empty;
        public OppositeFaces DuasFacesOpostas { get; set; } = new();
        public double[] QuatroFaces { get; set; } = [];
        public List<RatioRow> AberturaDominanteBarlavento { get; set; } = new();
        public List<RatioRow> AberturaDominanteAltaSuccao { get; set; } = new();
        public double[] Estanque { get; set; } = [];
    }

    internal sealed class OppositeFaces
    {
        public double Barlavento { get; set; }
        public double Sotavento { get; set; }
    }

    internal sealed class RatioRow
    {
        public double Razao { get; set; }
        public double Cpi { get; set; }
    }
}
