using Reacao.Codes.Nbr;
using Reacao.Codes.Wind;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests.Wind;

/// <summary>
/// Equilíbrio global do gerador (pedido do coordenador, 22/12): a resultante dos panos de um prisma de cobertura plana,
/// dividida por ∫q dA na face de barlavento, é um coeficiente de arrasto, que deve bater com o Ca da Figura 4 da
/// ABNT NBR 6123:2023 (vento de baixa turbulência, p. 28), digitalizada em <see cref="BuildingDrag"/>. A leitura à mão
/// que estava aqui (22/12) contou as curvas do pé da figura com uma a menos: as que nascem em h/ℓ1 = 0,5 são 1,2 a 0,7, e a
/// mais baixa da borda esquerda é a 1,3 (os rótulos ficam logo acima da curva). Os Ce da Tabela 6 nas faces de
/// barlavento e sotavento dão a soma (Cpi se cancela).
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
    [InlineData(20, 20, 10)]   // ℓ1/ℓ2 = 1, h/ℓ1 = 0,5
    [InlineData(20, 40, 20)]   // vento em X contra a face de 40 m: ℓ1/ℓ2 = 2, h/ℓ1 = 0,5
    [InlineData(40, 20, 10)]   // vento em X contra a face de 20 m: ℓ1/ℓ2 = 0,5, h/ℓ1 = 0,5
    public void Resultante_dos_panos_confere_com_a_Figura_4(double a, double b, double h)
    {
        var figure4 = BuildingDrag.LowTurbulence(b / a, h / b);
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
        // Prédio baixo e comprido (ℓ1/ℓ2 = 0,5): a figura dá 0,77 e as faces 1,0, 30 % acima.
        Assert.True(ca / figure4 is >= 0.95 and <= 1.35, $"Ca pelos panos = {ca:0.###}, Figura 4 = {figure4}");
    }
}
