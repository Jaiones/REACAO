using Reacao.Core.Model;
using Xunit;
using static Reacao.Solver.Tests.TestModels;

namespace Reacao.Solver.Tests;

/// <summary>
/// Caso sísmico por espectro de resposta com qualquer espectro de projeto e as direções combinadas (roteiro v0.7,
/// item 7.2c).
/// </summary>
public class SeismicCaseTests
{
    /// <summary>Espectro de teste por função, para mostrar que qualquer <see cref="IDesignSpectrum"/> serve.</summary>
    private sealed class Hyperbolic : IDesignSpectrum
    {
        public double Acceleration(double period) => 2.0 / Math.Max(period, 0.1);
    }

    /// <summary>
    /// Massa m presa por uma treliça em x (L = 2 m) e outra em y (L = 3 m), engastadas na outra ponta: dois osciladores
    /// de um grau de liberdade desacoplados, com u = Sa(T)/ω², ω = √(EA/(L·m)) (Chopra, Dynamics of Structures, 4ª ed.,
    /// seções 2.1 e 6.6). A grandeza Ux + Uy recebe ux do sismo em X e uy do sismo em Y; somadas, SRSS dá √(ux² + uy²)
    /// e a regra dos 100/30 dá o maior entre ux + 0,3·uy e uy + 0,3·ux (Rosenblueth e Contreras, 1977).
    /// </summary>
    [Theory]
    [InlineData(DirectionCombination.Srss)]
    [InlineData(DirectionCombination.Percent30)]
    public void Direcoes_somadas_conferem_com_os_osciladores(DirectionCombination rule)
    {
        const double mass = 2.0, lx = 2.0, ly = 3.0;
        var model = new StructuralModel();
        var node = model.AddNode(1, 0, 0, 0);
        var ex = model.AddNode(2, lx, 0, 0);
        var ey = model.AddNode(3, 0, ly, 0);
        model.AddSupport(Support.Fixed(ex));
        model.AddSupport(Support.Fixed(ey));
        model.AddSupport(new Support(node, new[] { false, false, true, false, false, false }));
        model.AddMember(new Member(1, node, ex, SpaceSection, Steel3D, MemberBehavior.Truss));
        model.AddMember(new Member(2, node, ey, SpaceSection, Steel3D, MemberBehavior.Truss));
        var modal = ModalAnalysis.Run(model, 2, new ModalOptions { NodalMasses = new[] { new NodalMass(node, mass) } });

        var spectrum = new Hyperbolic();
        double Oscillator(double l)
        {
            var w = Math.Sqrt(EA / l / mass);
            return spectrum.Acceleration(2 * Math.PI / w) / (w * w);
        }

        var (ux, uy) = (Oscillator(lx), Oscillator(ly));
        var r = ResponseSpectrumAnalysis.Run(modal, new SeismicCase("sismo", spectrum) { Directions = rule });

        Assert.Equal(2, r.Directions.Count);
        Near(ux, r.Displacement(1).Ux, relative: 1e-9);
        Near(uy, r.Displacement(1).Uy, relative: 1e-9);
        var both = r.Combine(a => a.Displacement(1).Ux + a.Displacement(1).Uy);
        var expected = rule == DirectionCombination.Srss
            ? Math.Sqrt(ux * ux + uy * uy)
            : Math.Max(ux + 0.3 * uy, uy + 0.3 * ux);
        Near(expected, both, relative: 1e-9);
    }

    /// <summary>Fator 0 numa direção tira a direção; fator 0,5 escala a resposta pela metade.</summary>
    [Fact]
    public void Fatores_das_direcoes()
    {
        var model = new StructuralModel();
        var node = model.AddNode(1, 0, 0, 0);
        var end = model.AddNode(2, 2, 0, 0);
        model.AddSupport(Support.Fixed(end));
        model.AddSupport(new Support(node, new[] { false, true, true, false, false, false }));
        model.AddMember(new Member(1, node, end, SpaceSection, Steel3D, MemberBehavior.Truss));
        var modal = ModalAnalysis.Run(model, 1, new ModalOptions { NodalMasses = new[] { new NodalMass(node, 1.0) } });
        var spectrum = ResponseSpectrum.Constant(3.0);

        var full = ResponseSpectrumAnalysis.Run(modal, new SeismicCase("X", spectrum) { FactorY = 0 });
        var half = ResponseSpectrumAnalysis.Run(modal, new SeismicCase("X/2", spectrum) { FactorX = 0.5, FactorY = 0 });

        Assert.Single(full.Directions);
        Near(3.0 / (EA / 2.0), full.Displacement(1).Ux, relative: 1e-9);
        Near(0.5 * full.Displacement(1).Ux, half.Displacement(1).Ux, relative: 1e-12);
        Assert.Throws<ArgumentException>(() => ResponseSpectrumAnalysis.Run(modal, new SeismicCase("nada", spectrum) { FactorX = 0, FactorY = 0 }));
    }

    /// <summary>
    /// Espectro com Cd e I nos parâmetros: os deslocamentos saem multiplicados por Cd/I (NBR 15421:2023, deslocamentos
    /// elásticos amplificados) e o esforço normal não muda. Oscilador de um grau: u = Sa/ω² (Chopra, Dynamics of
    /// Structures, 4ª ed., seção 6.6). Sem Cd, fator 1.
    /// </summary>
    [Fact]
    public void Deslocamentos_amplificados_por_Cd_sobre_I()
    {
        var model = new StructuralModel();
        var node = model.AddNode(1, 0, 0, 0);
        var end = model.AddNode(2, 2, 0, 0);
        model.AddSupport(Support.Fixed(end));
        model.AddSupport(new Support(node, new[] { false, true, true, false, false, false }));
        model.AddMember(new Member(1, node, end, SpaceSection, Steel3D, MemberBehavior.Truss));
        var modal = ModalAnalysis.Run(model, 1, new ModalOptions { NodalMasses = new[] { new NodalMass(node, 1.0) } });
        var plain = new TabulatedSpectrum([0, 4], [3, 3]);
        var norm = plain with { Source = new Dictionary<string, string> { [SpectrumParameterKeys.DisplacementAmplification] = "4", [SpectrumParameterKeys.Importance] = "1.25" } };

        var elastic = ResponseSpectrumAnalysis.Run(modal, new SeismicCase("X", plain) { FactorY = 0 });
        var amplified = ResponseSpectrumAnalysis.Run(modal, new SeismicCase("X", norm) { FactorY = 0 });

        Assert.Equal(1, elastic.DisplacementFactor);
        Near(3.0 / (EA / 2.0), elastic.Displacement(1).Ux, relative: 1e-9);
        Near(3.2 * elastic.Displacement(1).Ux, amplified.Displacement(1).Ux, relative: 1e-12);
        Near(elastic.InternalForcesAt(1, 1).N, amplified.InternalForcesAt(1, 1).N, relative: 1e-12);
    }
}
