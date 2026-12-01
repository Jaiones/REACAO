using Reacao.Core.Meshing;
using Reacao.Core.Model;
using Xunit;
using Xunit.Abstractions;
using static Reacao.Solver.Tests.TestModels;

namespace Reacao.Solver.Tests;

/// <summary>Não linearidade do material em cascas (seção em camadas): plastificação do aço e fissuração do concreto.</summary>
public class LayeredShellTests
{
    private readonly ITestOutputHelper _out;

    public LayeredShellTests(ITestOutputHelper output) => _out = output;

    private static Vector3 V(double x, double y, double z) => new(x, y, z);

    private static Material Iso(double e, double nu) => new("isotrópico", e, 0, e / (2 * (1 + nu)));

    private static Support Fix(Node n, bool ux = false, bool uy = false, bool uz = false, bool rx = false, bool ry = false, bool rz = false) =>
        new(n, new[] { ux, uy, uz, rx, ry, rz });

    /// <summary>
    /// Com camadas elásticas iguais ao material do elemento, a análise em camadas reproduz a análise linear (placa
    /// apoiada com pressão e força no plano).
    /// </summary>
    [Fact]
    public void Camadas_elasticas_reproduzem_a_analise_linear()
    {
        const double e = 30e6, nu = 0.2, t = 0.15;
        var model = new StructuralModel();
        var mesh = PanelMesher.Quadrilateral(model, V(0, 0, 0), V(4, 0, 0), V(4.4, 3, 0), V(0.3, 3.2, 0), 6, 5, new PanelProperties(t, Iso(e, nu)));
        foreach (var edge in new[] { 0, 3 })
        {
            foreach (var n in mesh.Edge(edge).Where(n => model.GetSupport(n.Id) is null))
            {
                model.AddSupport(Fix(n, true, true, true));
            }
        }

        var lc = new LoadCase("q + H").Add(new NodalLoad(mesh.Grid[6, 5]!, Fx: 50, Fy: -20));
        foreach (var s in mesh.Shells)
        {
            lc.Add(new ShellPressure(s, -12, ShellLoadDirection.GlobalZ));
        }

        var linear = LinearStaticAnalysis.Run(model, lc);
        var section = LayeredSection.Uniform(t, LayerMaterial.Elastic(e, nu), 400);
        var layered = LayeredShellAnalysis.Run(model, lc, mesh.Shells.ToDictionary(s => s, _ => section), new LayeredShellOptions { Steps = 2 })[^1];
        var tip = mesh.Grid[6, 5]!.Id;
        Near(linear.Displacement(tip).Uz, layered.Displacements[tip].Uz, relative: 2e-5);
        Near(linear.Displacement(tip).Ux, layered.Displacements[tip].Ux, relative: 2e-5);
        Near(linear.Shell(8).Mx, layered.Shells[8].Mx, relative: 1e-3, absolute: 1e-3);
        Near(linear.Shell(8).Nx, layered.Shells[8].Nx, relative: 1e-3, absolute: 1e-3);
    }

    /// <summary>
    /// Faixa de aço em balanço em flexão cilíndrica (deformação transversal impedida), critério de von Mises: no
    /// colapso σy = σx/2 e σx = (2/√3)·fy, de modo que o momento plástico por largura é (2/√3)·fy·t²/4 (Chakrabarty,
    /// Theory of Plasticity, 3ª ed., flexão de chapa em estado plano de deformação). O momento é constante em cada
    /// elemento, de modo que a carga converge por cima com a malha.
    /// </summary>
    [Fact]
    public void Faixa_de_aco_em_balanco_chega_ao_momento_plastico()
    {
        const double e = 200e6, fy = 250e3, t = 0.02, length = 1.0, width = 0.2;
        const int n = 40;
        var model = new StructuralModel();
        var mesh = PanelMesher.Quadrilateral(model, V(0, 0, 0), V(length, 0, 0), V(length, width, 0), V(0, width, 0), n, 1, new PanelProperties(t, Iso(e, 0)));
        foreach (var node in mesh.Nodes)
        {
            var root = node.X == 0;
            model.AddSupport(Fix(node, true, true, root, true, root, true));
        }

        var lc = new LoadCase("P");
        foreach (var node in mesh.Edge(1))
        {
            lc.Add(new NodalLoad(node, Fz: -0.5));
        }

        var section = LayeredSection.Uniform(t, LayerMaterial.VonMises(e, 0, fy), 40);
        var steps = LayeredShellAnalysis.Run(
            model, lc, mesh.Shells.ToDictionary(s => s, _ => section),
            new LayeredShellOptions { Steps = 30, ControlNode = mesh.Edge(1)[0], ControlComponent = 2, TargetDisplacement = -0.25 });
        var mp = fy * t * t / 4;
        var elastic = Math.Pow(length, 3) / (3 * e * width * t * t * t / 12);
        Near(steps[0].LoadFactor * elastic, -steps[0].Displacements[mesh.Edge(1)[0].Id].Uz, relative: 5e-3);
        _out.WriteLine($"P = {steps[^1].LoadFactor:F4} ((2/√3)·Mp·b/L = {2 / Math.Sqrt(3) * mp * width / length:F4}); momento no 1º elemento {steps[^1].Shells[1].Mx:F4} ((2/√3)·Mp = {2 / Math.Sqrt(3) * mp:F4})");
        Near(2 / Math.Sqrt(3) * mp * width / length, steps[^1].LoadFactor, relative: 0.015);
        Near(2 / Math.Sqrt(3) * mp, Math.Abs(steps[^1].Shells[1].Mx), relative: 2e-3);
    }

    /// <summary>
    /// Placa quadrada de aço simplesmente apoiada com pressão uniforme, von Mises: a carga de colapso fica entre o
    /// limite inferior e o superior conhecidos, 24,86 e 26,54·Mp/a² (Hodge e Belytschko, "Numerical methods for the
    /// limit analysis of plates", Journal of Applied Mechanics, 1968); análises limite refinadas dão 25,02. As linhas
    /// de ruptura com o critério de Johansen dariam 24.
    /// </summary>
    [Fact]
    public void Placa_quadrada_apoiada_carga_de_colapso()
    {
        const double e = 200e6, nu = 0.3, fy = 250e3, t = 0.02, side = 1.0;
        const int n = 8;
        var model = new StructuralModel();
        // Um quarto da placa, com simetria em x = 0 e y = 0.
        var mesh = PanelMesher.Quadrilateral(model, V(0, 0, 0), V(side / 2, 0, 0), V(side / 2, side / 2, 0), V(0, side / 2, 0), n, n, new PanelProperties(t, Iso(e, nu)));
        foreach (var node in mesh.Nodes)
        {
            var edge = Math.Abs(node.X - side / 2) < 1e-9 || Math.Abs(node.Y - side / 2) < 1e-9;
            model.AddSupport(Fix(node, true, true, edge, node.Y == 0, node.X == 0, true));
        }

        var lc = new LoadCase("q");
        foreach (var s in mesh.Shells)
        {
            lc.Add(new ShellPressure(s, -1, ShellLoadDirection.GlobalZ));
        }

        var section = LayeredSection.Uniform(t, LayerMaterial.VonMises(e, nu, fy), 12);
        var centre = mesh.Grid[0, 0]!;
        var steps = LayeredShellAnalysis.Run(
            model, lc, mesh.Shells.ToDictionary(s => s, _ => section),
            new LayeredShellOptions { Steps = 40, ControlNode = centre, ControlComponent = 2, TargetDisplacement = -0.25 });
        var mp = fy * t * t / 4;
        var coefficient = steps[^1].LoadFactor * side * side / mp;
        _out.WriteLine($"q·a²/Mp = {coefficient:F2} (limites 24,86 e 26,54; referência 25,02); passos: {string.Join(" ", steps.Where((_, i) => i % 8 == 7).Select(s => $"{s.LoadFactor * side * side / mp:F2}"))}");
        Assert.InRange(coefficient, 24.5, 27.0);
    }

    /// <summary>
    /// Laje de concreto armado fissurada (estádio II): faixa em balanço com momento na ponta, concreto sem resistência
    /// à tração e armadura distribuída junto à face tracionada. Linha neutra x de b·x²/2 = n·As·(d − x) e curvatura
    /// κ = M/(Ec·I_II), I_II = b·x³/3 + n·As·(d − x)² (ABNT NBR 6118:2014, item 17.3.2.1.1, seção fissurada no
    /// estádio II). A rotação da ponta é κ·L.
    /// </summary>
    [Fact]
    public void Laje_de_concreto_armado_fissurada_no_estadio_II()
    {
        const double ec = 25e6, es = 210e6, t = 0.12, d = 0.095, steel = 5e-4, length = 2.0, width = 0.5, moment = 6.0;
        var model = new StructuralModel();
        var mesh = PanelMesher.Quadrilateral(model, V(0, 0, 0), V(length, 0, 0), V(length, width, 0), V(0, width, 0), 8, 1, new PanelProperties(t, Iso(ec, 0)));
        foreach (var node in mesh.Nodes)
        {
            var root = node.X == 0;
            // A raiz segura o deslocamento axial só no plano médio; a linha neutra é livre para subir.
            model.AddSupport(Fix(node, root, true, root, true, root, true));
        }

        // Momento que traciona a face de baixo (−z): na ponta, vetor em −Y... aplicado como binário de rotação Ry.
        var lc = new LoadCase("M");
        foreach (var node in mesh.Edge(1))
        {
            lc.Add(new NodalLoad(node, My: -moment * width / 2));
        }

        // Armadura a d da face de cima: z = t/2 − d (abaixo do plano médio).
        var section = LayeredSection.Uniform(t, LayerMaterial.Concrete(UniaxialMaterial.NoTension(ec)), 200)
            .With(new ShellLayer(t / 2 - d, steel, LayerMaterial.Reinforcement(UniaxialMaterial.Elastic(es))));
        var last = LayeredShellAnalysis.Run(model, lc, mesh.Shells.ToDictionary(s => s, _ => section), new LayeredShellOptions { Steps = 4 })[^1];
        var n = es / ec;
        var x = (-n * steel + Math.Sqrt(n * n * steel * steel + 2 * n * steel * d)) / 1.0;
        var inertia = x * x * x / 3 + n * steel * (d - x) * (d - x);
        var curvature = moment / (ec * inertia);
        var rotation = Math.Abs(last.Displacements[mesh.Edge(1)[0].Id].Ry);
        var gross = moment * length / (ec * t * t * t / 12);
        _out.WriteLine($"x = {x * 100:F2} cm; rotação da ponta {rotation:E4} (estádio II {curvature * length:E4}; seção bruta {gross:E4}); Mx = {last.Shells[4].Mx:F3}");
        Near(curvature * length, rotation, relative: 5e-3);
        Near(moment, Math.Abs(last.Shells[4].Mx), relative: 1e-4);
        Assert.True(rotation > 2 * gross);
    }
}
