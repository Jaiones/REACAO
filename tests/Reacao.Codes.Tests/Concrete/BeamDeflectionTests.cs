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
}
