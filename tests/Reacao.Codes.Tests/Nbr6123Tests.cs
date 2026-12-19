using Reacao.Codes.Nbr;

namespace Reacao.Codes.Tests;

/// <summary>
/// ABNT NBR 6123:2023 (segunda edição): fatores S1, S2, S3, pressão dinâmica e coeficientes de paredes e de pressão
/// interna. Os valores esperados vêm das tabelas da norma (Tabela 3, S2 já tabelado, p. 16; Tabela 4, p. 17;
/// Tabela 6, p. 20; 6.3.2, p. 43–44) ou da conta à mão com as expressões de 4.2, 5.2 e 5.3.3, mostrada no comentário.
/// </summary>
public class Nbr6123Tests
{
    private static readonly Nbr6123 Code = Nbr6123.Edition2023;

    /// <summary>A situação dos dados é travada: mudar a situação tem de ser um ato consciente (ADR 0041).</summary>
    [Fact]
    public void DataStatusIsLocked()
    {
        Assert.Equal("NBR6123:2023", Code.Id);
        Assert.Equal(DataStatus.Reviewed, Code.Status);
        Assert.Equal("NBR6123:1988", Nbr6123.Edition1988.Id);
        Assert.Equal(DataStatus.PendingReview, Nbr6123.Edition1988.Status);
    }

    /// <summary>
    /// NBR 6123:2023, Tabela 3 (S2 tabelado, p. 16): II-A a 10 m → 1,00; IV-B a 10 m → 0,83; V-C a 10 m → 0,67;
    /// I-A a 100 m → 1,26; III-B a 30 m → 1,03; II-B até 5 m → 0,92; V-A até 5 m → 0,74 (constante até 10 m, 5.3.3).
    /// </summary>
    [Theory]
    [InlineData(TerrainCategory.II, BuildingClass.A, 10, 1.00)]
    [InlineData(TerrainCategory.IV, BuildingClass.B, 10, 0.83)]
    [InlineData(TerrainCategory.V, BuildingClass.C, 10, 0.67)]
    [InlineData(TerrainCategory.I, BuildingClass.A, 100, 1.26)]
    [InlineData(TerrainCategory.III, BuildingClass.B, 30, 1.03)]
    [InlineData(TerrainCategory.II, BuildingClass.B, 3, 0.92)]
    [InlineData(TerrainCategory.V, BuildingClass.A, 4, 0.74)]
    public void S2MatchesTabulatedValues(TerrainCategory category, BuildingClass cls, double z, double expected)
    {
        var s2 = Code.S2(category, cls, z);
        Assert.Equal(expected, s2.Value, 2);
        Assert.Equal("5.3.3", s2.Source.Item);
    }

    [Fact]
    public void S2RejectsHeightAboveGradient() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => Code.S2(TerrainCategory.I, BuildingClass.A, 251));

    /// <summary>Classe pela maior dimensão (5.3.2): 20 m é A, 20,1 m é B, 50 m é B, 51 m é C.</summary>
    [Fact]
    public void ClassByLargestDimension()
    {
        Assert.Equal(BuildingClass.A, Code.ClassFor(20));
        Assert.Equal(BuildingClass.B, Code.ClassFor(20.1));
        Assert.Equal(BuildingClass.B, Code.ClassFor(50));
        Assert.Equal(BuildingClass.C, Code.ClassFor(51));
    }

    /// <summary>
    /// S1 no topo do talude (5.2): z = 10 m, d = 20 m, θ = 10° →
    /// 1 + (2,5 − 0,5)·tg 7° = 1 + 2·0,12278 = 1,2456. θ = 45° → 1 + 2·0,31 = 1,62. θ ≤ 3° → 1.
    /// Entre 17° e 45°: θ = 31° fica no meio, (1 + 2·tg 14°) e 1,62 → (1,49867 + 1,62)/2 = 1,55934.
    /// </summary>
    [Fact]
    public void S1OnSlope()
    {
        Assert.Equal(1.2456, Code.S1Slope(10, 20, 10).Value, 4);
        Assert.Equal(1.62, Code.S1Slope(10, 20, 45).Value, 4);
        Assert.Equal(1.0, Code.S1Slope(10, 20, 2).Value);
        Assert.Equal(1.55934, Code.S1Slope(10, 20, 31).Value, 4);
        Assert.Equal(1.0, Code.S1Slope(60, 20, 30).Value);
        Assert.Equal(0.9, Code.S1ProtectedValley().Value);
    }

    /// <summary>NBR 6123:2023, Tabela 4 (p. 17): grupos 1 a 5 → 1,11; 1,06; 1,00; 0,95; 0,83.</summary>
    [Fact]
    public void S3Groups()
    {
        Assert.Equal(new[] { 1.11, 1.06, 1.00, 0.95, 0.83 }, Enumerable.Range(1, 5).Select(g => Code.S3(g).Value));
        Assert.Throws<ArgumentOutOfRangeException>(() => Code.S3(6));
    }

    /// <summary>
    /// 4.2: V0 = 30 m/s, S1 = 1, categoria IV, classe B, z = 10 m, grupo 3 (S3 = 1,00) →
    /// Vk = 30·1·0,833·1 = 24,99 m/s; q = 0,613·24,99² = 382,8 N/m² = 0,3828 kN/m².
    /// </summary>
    [Fact]
    public void CharacteristicSpeedAndDynamicPressure()
    {
        var vk = Code.CharacteristicSpeed(30, 1, Code.S2(TerrainCategory.IV, BuildingClass.B, 10).Value, Code.S3(3).Value);
        Assert.Equal(24.99, vk, 2);
        Assert.Equal(0.3828, Code.DynamicPressure(vk), 4);
        Assert.Throws<ArgumentOutOfRangeException>(() => Code.CharacteristicSpeed(55, 1, 1, 1));
    }

    /// <summary>
    /// Tabela 6 (p. 20): galpão 10 × 30 m com 6 m de altura (h/b = 0,6; a/b = 3) → linha 1/2 &lt; h/b ≤ 3/2, a/b de 2 a 4:
    /// α = 0°: −0,9 / −0,4 / +0,7 / −0,3; α = 90°: +0,7 / −0,6 / −0,9 / −0,5; Cpe médio −1,1.
    /// </summary>
    [Fact]
    public void WallsOfRectangularBuilding()
    {
        var c = Code.Coefficients.Walls(6, 10, 30);
        Assert.Equal(new[] { -0.9, -0.4, 0.7, -0.3, 0.7, -0.6, -0.9, -0.5 }, new[] { c.A1B1, c.A2B2, c.C0, c.D0, c.A90, c.B90, c.C1D1, c.C2D2 });
        Assert.Equal(-1.1, c.LocalMean);
        Assert.Equal(-0.2, c.A3B3);
        Assert.Equal("Tabela 6", c.Source.Table);
    }

    /// <summary>
    /// Tabela 6, Nota 2: a/b = 1,75 com h/b ≤ 1/2, D a 0° interpola −0,4 e −0,3 → −0,35; Cpe médio −0,95.
    /// Nota 3: A3 e B3 entre A2/B2 (−0,45 interpolado) em a/b = 1 e −0,2 em a/b = 2 → −0,45 + 0,75·0,25 = −0,2625.
    /// Em a/b = 1, A3 e B3 = A2 e B2 = −0,5.
    /// </summary>
    [Fact]
    public void WallsInterpolateBetweenAspectRatios()
    {
        var c = Code.Coefficients.Walls(4, 10, 17.5);
        Assert.Equal(-0.35, c.D0, 3);
        Assert.Equal(-0.95, c.LocalMean, 3);
        Assert.Equal(-0.2625, c.A3B3!.Value, 6);
        Assert.Equal(-0.5, Code.Coefficients.Walls(4, 10, 10).A3B3);
        Assert.Throws<ArgumentOutOfRangeException>(() => Code.Coefficients.Walls(70, 10, 20));
    }

    /// <summary>
    /// 6.3.2.1 e 6.3.2.2 (p. 43–44): duas faces opostas permeáveis → +0,2 e −0,3; quatro faces → −0,3 e 0; abertura dominante a barlavento
    /// com razão 2 → +0,5 e razão 2,5 → (0,5 + 0,6)/2 = +0,55; razão 8 → +0,8; a sotavento, o Ce da face; em zona de alta sucção com razão 1 → −0,7 e 2,25 → (−0,8 − 0,9)/2 = −0,85;
    /// estanque → −0,2 e 0.
    /// </summary>
    [Fact]
    public void InternalPressure()
    {
        var c = Code.Coefficients;
        Assert.Equal(new[] { 0.2, -0.3 }, c.InternalPressure(Permeability.TwoOppositeFaces));
        Assert.Equal(new[] { -0.3, 0.0 }, c.InternalPressure(Permeability.FourFaces));
        Assert.Equal(new[] { 0.5 }, c.InternalPressure(Permeability.DominantOpeningWindward, 2));
        Assert.Equal(new[] { 0.55 }, c.InternalPressure(Permeability.DominantOpeningWindward, 2.5));
        Assert.Equal(new[] { 0.8 }, c.InternalPressure(Permeability.DominantOpeningWindward, 8));
        Assert.Equal(new[] { -0.9 }, c.InternalPressure(Permeability.DominantOpeningSuction, zoneCe: -0.9));
        Assert.Equal(new[] { -0.7 }, c.InternalPressure(Permeability.DominantOpeningHighSuction, 1));
        Assert.Equal(new[] { -0.85 }, c.InternalPressure(Permeability.DominantOpeningHighSuction, 2.25));
        Assert.Equal(new[] { -0.2, 0.0 }, c.InternalPressure(Permeability.Sealed));
        Assert.Throws<NotSupportedException>(() => Nbr6123.Edition1988.Coefficients.InternalPressure(Permeability.Sealed));
    }

    /// <summary>
    /// Tabela 7 (p. 21), h/b ≤ 1/2, θ = 10°: 90° EFI −1,2 e GHJ −0,4; 0° EG −0,8 e FH −0,6; médios −1,4 / −1,4 / −1,2.
    /// θ = 12,5° (meio de 10° e 15°): EFI (−1,2 − 1,0)/2 = −1,1; médio hachurado −1,4, tracejado −1,3; listrado não existe
    /// nas duas linhas. Nota 3, a/b = 3: IJ = −0,2.
    /// </summary>
    [Fact]
    public void TwoSlopeRoof()
    {
        var r = Code.Coefficients.TwoSlopeRoof(5, 12, 36, 10);
        Assert.Equal(-1.2, r.Ce["90:EFI"]);
        Assert.Equal(-0.6, r.Ce["0:FH"]);
        Assert.Equal(-0.2, r.Ce["0:IJ"]);
        Assert.Equal(-1.2, r.LocalMean["pontilhado"]);
        Assert.Equal("Tabela 7", r.Source.Table);
        var m = Code.Coefficients.TwoSlopeRoof(5, 12, 12, 12.5);
        Assert.Equal(-1.1, m.Ce["90:EFI"], 6);
        Assert.Equal(-1.3, m.LocalMean["tracejado"], 6);
        Assert.False(m.LocalMean.ContainsKey("listrado"));
        Assert.Equal(-0.6, m.Ce["0:IJ"], 6);
        Assert.Throws<ArgumentOutOfRangeException>(() => Code.Coefficients.TwoSlopeRoof(5, 12, 12, 65));
    }

    /// <summary>Tabela 7, 3/2 &lt; h/b ≤ 6, θ = 40°: EFI −0,2, GHJ −0,5, EG −0,8, FH −0,7; médio hachurado −1,0.</summary>
    [Fact]
    public void TwoSlopeRoofTallBuilding()
    {
        var r = Code.Coefficients.TwoSlopeRoof(20, 10, 20, 40);
        Assert.Equal(new[] { -0.2, -0.5, -0.8, -0.7 }, new[] { r.Ce["90:EFI"], r.Ce["90:GHJ"], r.Ce["0:EG"], r.Ce["0:FH"] });
        Assert.Equal(-1.0, r.LocalMean["hachurado"]);
    }

    /// <summary>
    /// Tabela 8 (p. 22), θ = 15°: 90° H e I −0,9, L e J −0,5; −90° H e I −0,3; médio H2 −0,9. h/b ≥ 2 e θ &lt; 5° ficam fora.
    /// </summary>
    [Fact]
    public void OneSlopeRoof()
    {
        var r = Code.Coefficients.OneSlopeRoof(4, 10, 20, 15);
        Assert.Equal(-0.9, r.Ce["90:HI"]);
        Assert.Equal(-0.5, r.Ce["90:LJ"]);
        Assert.Equal(-0.3, r.Ce["-90:HI"]);
        Assert.Equal(-0.9, r.LocalMean["H2"]);
        Assert.Equal(-0.2, r.Ce["0:IJ"]);
        Assert.Throws<ArgumentOutOfRangeException>(() => Code.Coefficients.OneSlopeRoof(20, 10, 20, 15));
        Assert.Throws<ArgumentOutOfRangeException>(() => Code.Coefficients.OneSlopeRoof(4, 10, 20, 2));
    }

    /// <summary>Tabela 9 (p. 23): a/b = 2, h'p/h = 0,15 → EF −0,8, GH −0,5, EG −0,5, FH +0,2.</summary>
    [Fact]
    public void CentralGutterRoof()
    {
        var r = Code.Coefficients.CentralGutterRoof(2, 0.15);
        Assert.Equal(new[] { -0.8, -0.5, -0.5, 0.2 }, new[] { r.Ce["90:EF"], r.Ce["90:GH"], r.Ce["0:EG"], r.Ce["0:FH"] });
        Assert.Equal(-0.7, Code.Coefficients.CentralGutterRoof(1, 0.03).Ce["0:EG"]);
        Assert.Throws<ArgumentOutOfRangeException>(() => Code.Coefficients.CentralGutterRoof(1, 0.08));
    }

    /// <summary>
    /// Tabelas 10 a 12 (p. 24–26): simétrico θ = 10° a*: −1,1; θ = 15° interpola 10° e 20° → (−1,1 − 0,7)/2 = −0,9;
    /// α = 90° b1 −0,8; assimétrico 180° n* −0,6; água vertical 30° 0° a* +0,7 e 90° b1 −0,9; médios −1,5 e −2,0.
    /// </summary>
    [Fact]
    public void MultiSpanRoofs()
    {
        var c = Code.Coefficients;
        Assert.Equal(-1.1, c.MultiSpan(MultiSpanRoof.Symmetric, 10, 0).Ce["a*"]);
        Assert.Equal(-0.9, c.MultiSpan(MultiSpanRoof.Symmetric, 15, 0).Ce["a*"], 6);
        Assert.Equal(-0.8, c.MultiSpan(MultiSpanRoof.Symmetric, 30, 90).Ce["b1"]);
        Assert.Equal(-0.6, c.MultiSpan(MultiSpanRoof.Asymmetric, 60, 180).Ce["n*"]);
        Assert.Equal(0.7, c.MultiSpan(MultiSpanRoof.VerticalFace, 30, 0).Ce["a*"]);
        Assert.Equal(-0.9, c.MultiSpan(MultiSpanRoof.VerticalFace, 30, 90).Ce["b1"]);
        Assert.Equal(-2.0, c.MultiSpan(MultiSpanRoof.Symmetric, 5, 0).LocalMean["tracejado"]);
        Assert.Throws<ArgumentOutOfRangeException>(() => c.MultiSpan(MultiSpanRoof.Symmetric, 10, 180));
        Assert.Throws<ArgumentOutOfRangeException>(() => c.MultiSpan(MultiSpanRoof.Asymmetric, 45, 0));
    }

    /// <summary>Tabela 4, Nota: vedações com 0,92·S3 → grupo 3: 0,92; grupo 1: 0,92·1,11 = 1,0212. Na de 1988 não há a nota.</summary>
    [Fact]
    public void S3ForCladding()
    {
        Assert.Equal(0.92, Code.S3Cladding(3).Value, 6);
        Assert.Equal(1.0212, Code.S3Cladding(1).Value, 6);
        Assert.Equal(1.0, Nbr6123.Edition1988.S3Cladding(2).Value);
    }
}
