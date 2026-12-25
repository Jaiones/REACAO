using Reacao.Core.Model;

namespace Reacao.Solver.Tests;

public class ModalClusteredModesTests
{
    /// <summary>
    /// Peças repetidas têm frequências quase iguais, que travam o subespaço pequeno da iteração. Com mais de 6.000
    /// incógnitas não há solução completa para onde cair: a análise precisa convergir com o subespaço mais largo.
    /// Balanços de comprimentos próximos conferidos com ω₁ = 1,8751²·√(E·I/(m·L⁴)) (Clough e Penzien, Dynamics of
    /// Structures, 3ª ed., viga em balanço uniforme, citado de memória).
    /// </summary>
    [Fact]
    public void Frequencias_quase_iguais_convergem_sem_a_solucao_completa()
    {
        const int columns = 40, pieces = 26, modes = 12;
        const double side = 0.2;
        var steel = new Material("aço", 200e6, 0, 77e6) { MassDensity = 7.85 };
        double area = side * side, inertia = Math.Pow(side, 4) / 12;
        var section = new Section("Ret 20x20", area, inertia, inertia, 0.141 * Math.Pow(side, 4));
        var model = new StructuralModel();
        var lengths = Enumerable.Range(0, columns).Select(k => 4 * (1 + 1e-4 * k)).ToArray();
        var (node, member) = (0, 0);
        for (var k = 0; k < columns; k++)
        {
            var previous = model.AddNode(++node, 2 * k, 0, 0);
            model.AddSupport(Support.Fixed(previous));
            for (var i = 1; i <= pieces; i++)
            {
                var next = model.AddNode(++node, 2 * k, 0, lengths[k] * i / pieces);
                model.AddMember(new Member(++member, previous, next, section, steel));
                previous = next;
            }
        }

        var result = ModalAnalysis.Run(model, modes);

        // Cada balanço tem dois modos iguais (x e y); os mais longos vêm primeiro.
        var expected = lengths.OrderDescending().SelectMany(l => new[] { l, l })
            .Select(l => 1.8751041 * 1.8751041 * Math.Sqrt(200e6 * inertia / (steel.MassDensity * area * Math.Pow(l, 4)))).Take(modes);
        Assert.Equal(modes, result.Modes.Count);
        foreach (var (mode, omega) in result.Modes.Zip(expected))
        {
            Assert.InRange(mode.AngularFrequency / omega, 1 - 2e-5, 1 + 2e-5);
        }
    }
}
