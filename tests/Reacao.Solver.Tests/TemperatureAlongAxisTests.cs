using Reacao.Core.Model;
using Xunit;
using static Reacao.Solver.Tests.TestModels;

namespace Reacao.Solver.Tests;

/// <summary>
/// Deslocamento axial dentro da barra com temperatura que varia linearmente no eixo (issue #156, roteiro v0.4,
/// item 4.5a). Barra livre para alongar: u(x) = α·∫₀ˣ ΔT(t) dt, com ΔT(t) = T₀ + (T₁ − T₀)·t/L (deformação térmica
/// livre, Gere e Goodno, Mecânica dos Materiais, 7ª ed., seção 2.5).
/// </summary>
public class TemperatureAlongAxisTests
{
    private const double L = 10, Alpha = 1.2e-5, T0 = 5, T1 = 45;

    private static (StructuralModel Model, LoadCase Case) Bar()
    {
        var model = StructuralModel.Plane();
        var a = model.AddPlaneNode(1, 0, 0);
        var b = model.AddPlaneNode(2, L, 0);
        var mat = new Material("aço", E, ThermalExpansion: Alpha);
        var m = model.AddMember(new Member(1, a, b, PlaneSection, mat));
        model.AddSupport(Support.Pinned(a));
        model.AddSupport(Support.RollerZ(b));
        var lc = model.AddLoadCase(new LoadCase("ΔT").Add(new MemberTemperatureLoad(m, T0, UniformAtEnd: T1)));
        return (model, lc);
    }

    private static double Expected(double x) => Alpha * (T0 * x + (T1 - T0) * x * x / (2 * L));

    [Theory]
    [InlineData(2.5)]
    [InlineData(5.0)]
    [InlineData(8.0)]
    public void Deslocamento_axial_segue_a_temperatura_ao_longo_da_barra(double x)
    {
        var (model, lc) = Bar();
        var r = LinearStaticAnalysis.Run(model, lc);

        Near(Expected(L), r.Displacement(2).Ux, relative: 1e-9);
        Near(Expected(x), r.DeflectionAt(1, x).Ux, relative: 1e-9);
        Near(0, r.DeflectionAt(1, x).Uz, absolute: 1e-15);
    }

    [Fact]
    public void Na_combinacao_entra_com_o_fator()
    {
        var (model, lc) = Bar();
        var combo = model.AddCombination("1,2·ΔT", (lc, 1.2));
        var r = CombinationAnalysis.Run(model, combo);

        Near(1.2 * Expected(5.0), r.DeflectionAt(1, 5.0).Ux, relative: 1e-9);
    }
}
