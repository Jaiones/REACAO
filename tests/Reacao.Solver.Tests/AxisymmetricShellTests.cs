using Xunit;
using static Reacao.Solver.Tests.TestModels;

namespace Reacao.Solver.Tests;

/// <summary>Casca de revolução com carga axissimétrica (lote 3 da leitura, item 13) contra soluções fechadas.</summary>
public class AxisymmetricShellTests
{
    private const double Es = 30e6, Nu = 0.2;

    private static (List<AxisymmetricNode> Nodes, List<AxisymmetricSegment> Segments) Wall(double radius, double height, double t, int parts,
        Func<double, double, double>? pressure)
    {
        // Malha mais fina perto da base, onde a perturbação de borda se concentra.
        var nodes = Enumerable.Range(0, parts + 1).Select(i => new AxisymmetricNode(radius, height * Math.Pow((double)i / parts, 1.5))).ToList();
        var segments = Enumerable.Range(0, parts).Select(i => new AxisymmetricSegment(i, i + 1, t, Es, Nu) { Pressure = pressure }).ToList();
        return (nodes, segments);
    }

    /// <summary>Cilindro livre com pressão interna: anel com N_θ = p·R e w = p·R²/(E·t), sem flexão (membrana).</summary>
    [Fact]
    public void Cilindro_livre_com_pressao_interna_e_membrana()
    {
        const double r = 5, t = 0.2, p = 50;
        var (nodes, segments) = Wall(r, 10, t, 20, (_, _) => p);
        var result = AxisymmetricShell.Run(nodes, segments, [new AxisymmetricSupport(0, false, true, false)]);
        foreach (var d in result.Displacements)
        {
            Near(p * r * r / (Es * t), d.Ur, relative: 1e-9);
        }

        var mid = result.Forces[10].Start;
        Near(p * r, mid.Ntheta, relative: 1e-9);
        Near(0, mid.Ns, absolute: 1e-6);
        Near(0, mid.Ms, absolute: 1e-6);
    }

    /// <summary>
    /// Reservatório cilíndrico engastado na base com água até o topo: M0 = (1 − 1/(β·d))·γ·a·d·t/√(12·(1 − ν²)) e
    /// Q0 = γ·a·t·(2·β·d − 1)/√(12·(1 − ν²)), com β⁴ = 3·(1 − ν²)/(a²·t²) (Timoshenko e Woinowsky-Krieger, Theory of Plates
    /// and Shells, 2ª ed., 1959, seção 117, reservatório de parede constante). Vale com β·d grande (aqui 8,1).
    /// </summary>
    [Fact]
    public void Reservatorio_engastado_com_agua_tem_o_momento_e_a_cortante_de_Timoshenko()
    {
        const double a = 5, t = 0.3, d = 8, gamma = 10;
        var (nodes, segments) = Wall(a, d, t, 80, (_, z) => gamma * Math.Max(0, d - z));
        var result = AxisymmetricShell.Run(nodes, segments, [new AxisymmetricSupport(0, true, true, true)]);
        var beta = Math.Pow(3 * (1 - Nu * Nu) / (a * a * t * t), 0.25);
        var root = Math.Sqrt(12 * (1 - Nu * Nu));
        var m0 = (1 - 1 / (beta * d)) * gamma * a * d * t / root;
        var q0 = gamma * a * t * (2 * beta * d - 1) / root;
        var reaction = result.Reactions[0];
        Near(m0, Math.Abs(reaction.M), relative: 5e-3);
        Near(q0, Math.Abs(reaction.Fr), relative: 5e-3);
        // Longe da base, anel de membrana: w = γ·(d − z)·a²/(E·t).
        var far = nodes.FindIndex(n => n.Z >= 5);
        Near(gamma * (d - nodes[far].Z) * a * a / (Es * t), result.Displacements[far].Ur, relative: 1e-2);
    }

    /// <summary>
    /// Placa circular simplesmente apoiada com pressão uniforme: flecha no centro p·a⁴·(5 + ν)/(64·D·(1 + ν))
    /// (Timoshenko e Woinowsky-Krieger, Theory of Plates and Shells, 2ª ed., seção 16). Testa o nó no eixo.
    /// </summary>
    [Fact]
    public void Placa_circular_apoiada_tem_a_flecha_de_Timoshenko()
    {
        const double a = 3, t = 0.15, p = 10;
        const int parts = 30;
        var nodes = Enumerable.Range(0, parts + 1).Select(i => new AxisymmetricNode(a * i / parts, 0)).ToList();
        var segments = Enumerable.Range(0, parts).Select(i => new AxisymmetricSegment(i, i + 1, t, Es, Nu) { Pressure = (_, _) => p }).ToList();
        var result = AxisymmetricShell.Run(nodes, segments, [new AxisymmetricSupport(parts, true, true, false)]);
        var plate = Es * t * t * t / (12 * (1 - Nu * Nu));
        Near(-p * Math.Pow(a, 4) * (5 + Nu) / (64 * plate * (1 + Nu)), result.Displacements[0].Uz, relative: 2e-3);
        // Reação no apoio: p·a/2 por metro.
        Near(p * a / 2, Math.Abs(result.Reactions[parts].Fz), relative: 1e-6);
    }
}
