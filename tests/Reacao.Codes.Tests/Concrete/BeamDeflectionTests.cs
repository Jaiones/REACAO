using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Beams;

namespace Reacao.Codes.Tests.Concrete;

/// <summary>
/// Flecha de viga retangular pela ABNT NBR 6118:2023 (17.3.1 e 17.3.2.1), resolvida à mão. Os valores de ξ conferem
/// com a Tabela 17.1 da norma (ξ = 0,68 com 1 mês, 2 acima de 70 meses) e o roteiro segue R. C. Carvalho e
/// J. R. Figueiredo Filho, <i>Cálculo e Detalhamento de Estruturas Usuais de Concreto Armado</i>, 4ª ed., EdUFSCar,
/// 2014, cap. 5.
/// </summary>
public class BeamDeflectionTests
{
    // C25 com granito: Eci = 5600·√25 = 28 000 MPa; αi = 0,8625; Ecs = 24 150 MPa.
    private const double Ecs = 24_150_000;
    private static readonly ConcreteDesignParameters C25 = new(25);

    [Fact]
    public void BransonStiffnessOfCrackedBeam()
    {
        // 20 × 50, d = 45 cm, As = 6,0 cm², Ma = 60 kN·m.
        var s = BeamDeflection.Stiffness(0.20, 0.50, 0.45, 6.0e-4, 60, C25, Ecs);
        // Mr = 1,5·2,565 MPa·Ic/(h/2) = 32,06 kN·m.
        Assert.Equal(32.06, s.Mr, 2);
        // αe = 8,696; 0,1·x² + αe·As·x − αe·As·d = 0 → x = 12,93 cm; III = 6,807·10⁻⁴ m⁴.
        Assert.Equal(0.1293, s.XII, 4);
        Assert.Equal(6.807e-4, s.III, 7);
        // (Mr/Ma)³ = 0,1526 → EI = Ecs·(0,1526·Ic + 0,8474·III) = Ecs·8,947·10⁻⁴.
        Assert.Equal(8.947e-4, s.EI / Ecs, 7);
        Assert.False(s.Uncracked);
    }

    [Fact]
    public void BelowCrackingMomentUsesGrossSection()
    {
        var s = BeamDeflection.Stiffness(0.20, 0.50, 0.45, 6.0e-4, 20, C25, Ecs);
        Assert.True(s.Uncracked);
        Assert.Equal(Ecs * 0.20 * 0.125 / 12, s.EI, 6);
    }

    [Fact]
    public void CompressionSteelRaisesCrackedInertia()
    {
        var single = BeamDeflection.Stiffness(0.20, 0.50, 0.45, 6.0e-4, 60, C25, Ecs);
        var doubled = BeamDeflection.Stiffness(0.20, 0.50, 0.45, 6.0e-4, 60, C25, Ecs, asCompression: 2.0e-4, dCompression: 0.04);
        Assert.True(doubled.III > single.III);
        Assert.True(doubled.XII < single.XII);
    }

    [Theory]
    [InlineData(0, 0.0)]
    [InlineData(0.5, 0.54)]
    [InlineData(1, 0.68)]
    [InlineData(2, 0.84)]
    [InlineData(3, 0.95)]
    [InlineData(4, 1.04)]
    [InlineData(5, 1.12)]
    [InlineData(10, 1.36)]
    [InlineData(20, 1.64)]
    [InlineData(40, 1.89)]
    [InlineData(70, 2.0)]
    [InlineData(100, 2.0)]
    public void XiMatchesTable171(double months, double xi) =>
        Assert.Equal(xi, BeamDeflection.Xi(months), 2);

    [Fact]
    public void CreepFactorClassicCase()
    {
        // Carga aos 30 dias, sem armadura de compressão: αf = 2 − 0,68 = 1,32.
        Assert.Equal(1.32, BeamDeflection.CreepFactor(1), 2);
        // ρ' = 0,5 %: divide por 1,25.
        Assert.Equal(1.3227 / 1.25, BeamDeflection.CreepFactor(1, 0.005), 3);
    }

    [Fact]
    public void TeeBeamWithoutOverhangIsTheRectangleWithAlphaOnePointTwo()
    {
        // bf = bw: a T vira o retângulo; só o α de Mr muda, 1,2 em vez de 1,5 (17.3.1).
        var c25 = new ConcreteDesignParameters(25);
        var rect = BeamDeflection.Stiffness(0.2, 0.5, 0.45, 6e-4, 80, c25, 24e6);
        var tee = BeamDeflection.TeeStiffness(0.2, 0.1, 0.2, 0.5, 0.45, 6e-4, 80, c25, 24e6, flangeCompressed: true);
        Assert.Equal(rect.Ic, tee.Ic, 12);
        Assert.Equal(rect.III, tee.III, 12);
        Assert.Equal(rect.XII, tee.XII, 12);
        Assert.Equal(rect.Mr * 1.2 / 1.5, tee.Mr, 9);
    }

    [Fact]
    public void TeeBeamNeutralAxisBelowTheFlange()
    {
        // bf = 0,8, hf = 0,05, bw = 0,2, h = 0,5, d = 0,45, As = 12 cm², αe = 210/24: x passa da mesa; a linha neutra anula o
        // momento estático (bw·x²/2 + (bf − bw)·hf·(x − hf/2) = αe·As·(d − x)) e III soma alma, abas e aço (Steiner).
        var c25 = new ConcreteDesignParameters(25);
        var (bf, hf, bw, h, d, As) = (0.8, 0.05, 0.2, 0.5, 0.45, 12e-4);
        var ae = 210.0 / 24;
        var r = BeamDeflection.TeeStiffness(bf, hf, bw, h, d, As, 200, c25, 24e6, flangeCompressed: true);
        var x = r.XII;
        Assert.True(x > hf);
        Assert.Equal(0, bw * x * x / 2 + (bf - bw) * hf * (x - hf / 2) - ae * As * (d - x), 9);
        Assert.Equal(bw * x * x * x / 3 + (bf - bw) * hf * hf * hf / 12 + (bf - bw) * hf * (x - hf / 2) * (x - hf / 2) + ae * As * (d - x) * (d - x), r.III, 12);
        // Seção bruta: centro de gravidade a 0,1587 m do topo; Mr = 1,2·fctm·Ic/(h − ycg).
        var ycg = (bf * hf * hf / 2 + bw * (h - hf) * (hf + (h - hf) / 2)) / (bf * hf + bw * (h - hf));
        var ic = bf * hf * hf * hf / 12 + bf * hf * Math.Pow(ycg - hf / 2, 2) + bw * Math.Pow(h - hf, 3) / 12 + bw * (h - hf) * Math.Pow(hf + (h - hf) / 2 - ycg, 2);
        Assert.Equal(ic, r.Ic, 12);
        Assert.Equal(1.2 * c25.Fctm * ic / (h - ycg), r.Mr, 9);
        // Mesa tracionada (apoio): alma comprimida, retângulo bw, e yt até o topo.
        var support = BeamDeflection.TeeStiffness(bf, hf, bw, h, d, As, 200, c25, 24e6, flangeCompressed: false);
        Assert.Equal(BeamDeflection.Stiffness(bw, h, d, As, 200, c25, 24e6).XII, support.XII, 12);
        Assert.Equal(1.2 * c25.Fctm * ic / ycg, support.Mr, 9);
    }
}
