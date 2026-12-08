using Reacao.Catalogs.Sections;
using static Reacao.Catalogs.Tests.Check;

namespace Reacao.Catalogs.Tests;

/// <summary>
/// Torção de Saint-Venant pela função de Prandtl contra as soluções exatas de Timoshenko e Goodier, Teoria da
/// Elasticidade, cap. 10: círculo (πd⁴/32), triângulo equilátero (a⁴√3/80) e retângulo (série, já no catálogo).
/// </summary>
public class SaintVenantTests
{
    private static IReadOnlyList<(double X, double Y)>[] Loop(params (double, double)[] p) => [p];

    [Fact]
    public void Solucoes_exatas()
    {
        Near(RectangleSection.TorsionConstant(0.2, 0.5), SaintVenantTorsion.Of(Loop((0, 0), (0.2, 0), (0.2, 0.5), (0, 0.5))), 0.01);
        Near(RectangleSection.TorsionConstant(0.3, 0.3), SaintVenantTorsion.Of(Loop((0, 0), (0.3, 0), (0.3, 0.3), (0, 0.3))), 0.01);
        var circle = new CircleSection(0.4).Properties.Contour!.Loops.Select(l => l.Points).ToArray();
        Near(Math.PI * Math.Pow(0.4, 4) / 32, SaintVenantTorsion.Of(circle), 0.01);
        const double a = 0.3;
        Near(Math.Pow(a, 4) * Math.Sqrt(3) / 80, SaintVenantTorsion.Of(Loop((0, 0), (a, 0), (a / 2, a * Math.Sqrt(3) / 2))), 0.02);
    }
}
