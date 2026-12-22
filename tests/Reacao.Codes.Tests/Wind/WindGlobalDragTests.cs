using Reacao.Codes.Nbr;
using Reacao.Codes.Wind;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests.Wind;

/// <summary>
/// Equilíbrio global do gerador (pedido do coordenador, 22/12): a resultante dos panos de um prisma de cobertura plana,
/// dividida por ∫q dA na face de barlavento, é um coeficiente de arrasto, que deve bater com o Ca da Figura 4 da
/// ABNT NBR 6123:2023 (vento de baixa turbulência, p. 28). Pontos lidos na figura na linha h/ℓ1 = 0,5 (pé da figura):
/// as curvas 1,3, 1,2, 1,1, 0,9 e 0,8 cortam ℓ1/ℓ2 ≈ 2,8, 1,4, 0,95, 0,57 e 0,4. Interpolado em log ℓ1/ℓ2: ℓ1/ℓ2 = 1 dá
/// 1,10; 2 dá 1,25; 0,5 dá 0,86. Os Ce da Tabela 6 nas faces de barlavento e sotavento dão a soma (Cpi se cancela).
/// O método por faces pode ficar acima do global (a favor da segurança), não abaixo.
/// </summary>
public class WindGlobalDragTests
{
    private static Vector3 P(double x, double y, double z) => new(x, y, z);

    // Prisma a (ao longo de X) × b (ao longo de Y) × h, cobertura plana.
    private static StructuralModel Prism(double a, double b, double h)
    {
        var m = new StructuralModel();
        m.SetLoadPanel(new LoadPanel(1, [P(0, 0, 0), P(a, 0, 0), P(a, 0, h), P(0, 0, h)]));
        m.SetLoadPanel(new LoadPanel(2, [P(a, 0, 0), P(a, b, 0), P(a, b, h), P(a, 0, h)]));
        m.SetLoadPanel(new LoadPanel(3, [P(a, b, 0), P(0, b, 0), P(0, b, h), P(a, b, h)]));
        m.SetLoadPanel(new LoadPanel(4, [P(0, b, 0), P(0, 0, 0), P(0, 0, h), P(0, b, h)]));
        m.SetLoadPanel(new LoadPanel(5, [P(0, 0, h), P(a, 0, h), P(a, b, h), P(0, b, h)]));
        return m;
    }

    [Theory]
    [InlineData(20, 20, 10, 1.10)]   // ℓ1/ℓ2 = 1, h/ℓ1 = 0,5
    [InlineData(20, 40, 20, 1.25)]   // vento em X contra a face de 40 m: ℓ1/ℓ2 = 2, h/ℓ1 = 0,5
    [InlineData(40, 20, 10, 0.86)]   // vento em X contra a face de 20 m: ℓ1/ℓ2 = 0,5, h/ℓ1 = 0,5
    public void Resultante_dos_panos_confere_com_a_Figura_4(double a, double b, double h, double figure4)
    {
        var code = Nbr6123.Edition2023;
        var m = Prism(a, b, h);
        var g = WindCaseGenerator.Generate(m, code, 30, 1, TerrainCategory.III, BuildingClass.B, 3, [0.0], [0]);
        var fx = g.Cases.Single().Case.PanelLoads.Sum(l =>
        {
            var panel = m.FindLoadPanel(l.Panel)!;
            // a carga do pano age na normal do contorno: força = valor·normal·área
            return l.Value * PlaneGeometry.Normal(panel.Outline).X * PlaneGeometry.Area(panel.Outline);
        });
        // ∫q dA na face de barlavento (largura b, de 0 a h), q pela cota como no gerador.
        var steps = 400;
        var qa = Enumerable.Range(0, steps).Sum(i =>
        {
            var z = (i + 0.5) * h / steps;
            return code.DynamicPressure(code.CharacteristicSpeed(30, 1, code.S2(TerrainCategory.III, BuildingClass.B, z).Value, 1.0)) * b * h / steps;
        });
        var ca = Math.Abs(fx) / qa;
        Assert.True(fx > 0, "a resultante deve ir no sentido do vento (+X)");
        Assert.True(ca / figure4 is >= 0.95 and <= 1.25, $"Ca pelos panos = {ca:0.###}, Figura 4 = {figure4}");
    }
}
