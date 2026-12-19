using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Columns;

namespace Reacao.Codes.Tests.Concrete;

/// <summary>
/// Flexão composta normal e oblíqua de seção retangular (ABNT NBR 6118:2023, 17.2.2 e 8.2.10.1), conferida em conta
/// fechada (compressão centrada, flexão simples com o retângulo equivalente) e por simetria, no roteiro de
/// J. M. Araújo, <i>Curso de Concreto Armado</i>, vol. 3, 4ª ed., Dunas, 2014 (flexão composta e oblíqua).
/// </summary>
public class RectangularColumnSectionTests
{
    private static readonly ConcreteDesignParameters C25 = new(25);
    private const double Phi20 = 3.14159e-4;

    // 20 × 40 cm, 4 φ 20 nos cantos a 4 cm das faces.
    private static RectangularColumnSection Corners() => new(0.20, 0.40,
        [new(-0.06, -0.16, Phi20), new(0.06, -0.16, Phi20), new(-0.06, 0.16, Phi20), new(0.06, 0.16, Phi20)], C25);

    [Fact]
    public void PureCompressionIsConcretePlusSteelAtEpsC2()
    {
        // 0,85·17 857·0,08 + 4·3,1416e-4·(210 GPa·0,002 = 420 MPa) = 1214,3 + 527,8 = 1742,1 kN.
        Assert.Equal(1742.06, Corners().MaxCompression, 0);
        Assert.Equal(-4 * Phi20 * 434_783, Corners().MaxTension, 0);
    }

    [Fact]
    public void SimpleBendingMatchesEquivalentRectangle()
    {
        // Só as duas barras de baixo (d = 36 cm), Nd = 0: x = 2·3,1416e-4·434 783/(0,8·0,2·0,85·17 857) = 11,25 cm
        // (domínio 3); MRd = 273,18·(0,36 − 0,4·0,1125) = 86,0 kN·m. Parábola-retângulo e retângulo diferem menos de 1 %.
        var s = new RectangularColumnSection(0.20, 0.40, [new(-0.06, -0.16, Phi20), new(0.06, -0.16, Phi20)], C25);
        var r = s.Resistance(0, Math.PI / 2)!.Value;
        var asFyd = 2 * Phi20 * 500_000 / 1.15;
        var x = asFyd / (0.8 * 0.20 * 0.85 * 25_000 / 1.4);
        var mRect = asFyd * (0.36 - 0.4 * x);
        Assert.Equal(mRect, r.Mx, mRect * 0.01);
        Assert.Equal(0, r.My, 1e-6);
    }

    [Fact]
    public void EnvelopeIsSymmetricAndUtilizationScales()
    {
        var s = Corners();
        var up = s.Resistance(800, Math.PI / 2)!.Value;
        var down = s.Resistance(800, -Math.PI / 2)!.Value;
        Assert.Equal(up.Mx, -down.Mx, 1e-3);
        Assert.True(up.Mx > 0);

        // Solicitação pela metade de um ponto da envoltória a 30°: aproveitamento perto de 0,5.
        var p = s.Resistance(800, Math.PI / 6)!.Value;
        Assert.Equal(0.5, s.Utilization(800, p.Mx / 2, p.My / 2), 2);
        Assert.Equal(800 / s.MaxCompression, s.Utilization(800, 0, 0), 9);
        Assert.Equal(double.PositiveInfinity, s.Utilization(2000, 10, 0));
    }
}
