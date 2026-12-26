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
    /// A casca que ainda não escoou é calculada pela seção, sem o laço das camadas: dá os mesmos números que camada por
    /// camada (forçada por um encruamento de 10⁻⁶ kN/m² numa delas), no trecho elástico e com parte da chapa escoada.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Casca_ainda_elastica_da_o_mesmo_que_camada_por_camada(bool triangles)
    {
        const double e = 200e6, nu = 0.3, fy = 250e3, t = 0.02;
        var model = new StructuralModel();
        var mesh = PanelMesher.Quadrilateral(model, V(0, 0, 0), V(0.5, 0, 0), V(0.55, 0.2, 0), V(0, 0.2, 0), 10, 4, new PanelProperties(t, Iso(e, nu)));
        if (triangles)
        {
            var flat = new StructuralModel();
            foreach (var n in model.Nodes)
            {
                flat.AddNode(n.Id, n.X, n.Y, n.Z);
            }

            foreach (var q in mesh.Shells)
            {
                Node N(int i) => flat.GetNode(q.Nodes[i].Id);
                flat.AddShell(new ShellElement(2 * q.Id, N(0), N(1), N(2), t, q.Material));
                flat.AddShell(new ShellElement(2 * q.Id + 1, N(0), N(2), N(3), t, q.Material));
            }

            model = flat;
        }

        foreach (var n in mesh.Edge(3))
        {
            model.AddSupport(Fix(model.GetNode(n.Id), true, true, true, true, true, true));
        }

        var lc = new LoadCase("flexão + tração").Add(new NodalLoad(model.GetNode(mesh.Grid[10, 2]!.Id), Fx: 100, Fy: 30, Fz: -9));
        LayeredShellStep[] Run(double extra)
        {
            var steel = LayeredSection.Uniform(t, LayerMaterial.VonMises(e, nu, fy, e / 999), 5);
            var section = steel with { Layers = [steel.Layers[0] with { Material = LayerMaterial.VonMises(e, nu, fy, e / 999 + extra) }, .. steel.Layers.Skip(1)] };
            return [.. LayeredShellAnalysis.Run(model, lc, model.Shells.ToDictionary(s => s, _ => section), new LayeredShellOptions { Steps = 4, Tolerance = 1e-10 })];
        }

        var (quick, full) = (Run(0), Run(1e-6));
        Assert.Equal(0, quick[0].PlasticStrain.Values.Max());
        Assert.InRange(quick[^1].PlasticStrain.Values.Count(p => p > 0), 1, model.Shells.Count - 1);
        foreach (var (a, b) in quick.Zip(full))
        {
            var tip = mesh.Grid[10, 2]!.Id;
            Near(b.Displacements[tip].Uz, a.Displacements[tip].Uz, relative: 1e-8);
            foreach (var s in model.Shells)
            {
                Near(b.VonMises[s.Id], a.VonMises[s.Id], relative: 1e-7);
                Near(b.Shells[s.Id].Mx, a.Shells[s.Id].Mx, relative: 1e-7, absolute: 1e-6);
                Near(b.Shells[s.Id].Qx, a.Shells[s.Id].Qx, relative: 1e-7, absolute: 1e-6);
                Near(b.Shells[s.Id].Nxy, a.Shells[s.Id].Nxy, relative: 1e-7, absolute: 1e-6);
            }
        }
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
    /// Faixa grossa em cisalhamento transversal puro: todas as rotações presas, w livre na ponta, logo curvatura
    /// nula, momento nulo e γxz constante. No regime elástico w = P·L/(κ·G·b·t) com κ = 5/6 (Reddy, Theory and
    /// Analysis of Elastic Plates and Shells, 2ª ed., §6.2); com von Mises perfeitamente plástico cada camada escoa
    /// em τ = fy/√3 (cisalhamento puro, Chen e Han, Plasticity for Structural Engineers, cap. 5). A distorção das
    /// camadas é κ·γ, igual em todas, e a cortante é ∫τ dz, logo com a seção escoada V = b·t·fy/√3, a área cheia
    /// (como o LayeredShell do OpenSees). Sem τxz no critério as camadas ficariam elásticas e a força cresceria sem limite.
    /// </summary>
    [Fact]
    public void Cortante_transversal_escoa_as_camadas_de_von_Mises()
    {
        const double e = 200e6, nu = 0.3, fy = 250e3, t = 0.05, length = 0.2, width = 0.1;
        var g = e / (2 * (1 + nu));
        var model = new StructuralModel();
        var mesh = PanelMesher.Quadrilateral(model, V(0, 0, 0), V(length, 0, 0), V(length, width, 0), V(0, width, 0), 4, 1, new PanelProperties(t, Iso(e, nu)));
        foreach (var node in mesh.Nodes)
        {
            model.AddSupport(Fix(node, true, true, node.X == 0, true, true, true));
        }

        var lc = new LoadCase("V");
        foreach (var node in mesh.Edge(1))
        {
            lc.Add(new NodalLoad(node, Fz: -0.5));
        }

        var tip = mesh.Edge(1)[0];
        var steps = LayeredShellAnalysis.Run(
            model, lc, mesh.Shells.ToDictionary(s => s, _ => LayeredSection.Uniform(t, LayerMaterial.VonMises(e, nu, fy), 20)),
            new LayeredShellOptions { Steps = 100, ControlNode = tip, ControlComponent = 2, TargetDisplacement = -0.1 * length });
        var elastic = length / (5.0 / 6 * g * width * t);
        Near(steps[0].LoadFactor * elastic, -steps[0].Displacements[tip.Id].Uz, relative: 1e-3);
        var plastic = width * t * fy / Math.Sqrt(3);
        _out.WriteLine($"V = {steps[^1].LoadFactor:F3} (b·t·fy/√3 = {plastic:F3})");
        Near(plastic, steps[^1].LoadFactor, relative: 5e-3);
    }

    /// <summary>
    /// A mesma faixa em balanço, com controle de carga até 1,5 vez a carga de colapso (2/√3)·Mp·b/L (Lubliner,
    /// Plasticity Theory, estado plano de deformação): com <see cref="LayeredShellOptions.StopAtFailure"/> a análise
    /// devolve os passos convergidos, todos abaixo do colapso, em vez de lançar.
    /// </summary>
    [Fact]
    public void Passo_que_nao_converge_encerra_com_os_passos_convergidos()
    {
        const double e = 200e6, fy = 250e3, t = 0.02, length = 1.0, width = 0.2;
        var model = new StructuralModel();
        var mesh = PanelMesher.Quadrilateral(model, V(0, 0, 0), V(length, 0, 0), V(length, width, 0), V(0, width, 0), 10, 1, new PanelProperties(t, Iso(e, 0)));
        foreach (var node in mesh.Nodes)
        {
            var root = node.X == 0;
            model.AddSupport(Fix(node, true, true, root, true, root, true));
        }

        var collapse = 2 / Math.Sqrt(3) * fy * t * t / 4 * width / length;
        var lc = new LoadCase("P");
        foreach (var node in mesh.Edge(1))
        {
            lc.Add(new NodalLoad(node, Fz: -0.75 * collapse));
        }

        var sections = mesh.Shells.ToDictionary(s => s, _ => LayeredSection.Uniform(t, LayerMaterial.VonMises(e, 0, fy), 20));
        Assert.Throws<InvalidOperationException>(() => LayeredShellAnalysis.Run(model, lc, sections, new LayeredShellOptions { Steps = 6 }));
        var steps = LayeredShellAnalysis.Run(model, lc, sections, new LayeredShellOptions { Steps = 6, StopAtFailure = true });
        Assert.InRange(steps.Count, 1, 5);
        Assert.All(steps, s => Assert.True(s.LoadFactor * 1.5 * collapse <= 1.02 * collapse));
    }

    /// <summary>
    /// A mesma faixa com 1,5 vez a carga de colapso e <see cref="LayeredShellOptions.StopAtPlasticStrain"/>: a análise
    /// para no primeiro trecho convergido em que a deformação plástica passa do limite, abaixo da carga toda, em vez de
    /// rastejar até não convergir.
    /// </summary>
    [Fact]
    public void Para_quando_a_deformacao_plastica_passa_do_limite()
    {
        const double e = 200e6, fy = 250e3, t = 0.02, length = 1.0, width = 0.2;
        var model = new StructuralModel();
        var mesh = PanelMesher.Quadrilateral(model, V(0, 0, 0), V(length, 0, 0), V(length, width, 0), V(0, width, 0), 10, 1, new PanelProperties(t, Iso(e, 0)));
        foreach (var node in mesh.Nodes)
        {
            var root = node.X == 0;
            model.AddSupport(Fix(node, true, true, root, true, root, true));
        }

        var collapse = 2 / Math.Sqrt(3) * fy * t * t / 4 * width / length;
        var lc = new LoadCase("P");
        foreach (var node in mesh.Edge(1))
        {
            lc.Add(new NodalLoad(node, Fz: -0.75 * collapse));
        }

        var sections = mesh.Shells.ToDictionary(s => s, _ => LayeredSection.Uniform(t, LayerMaterial.VonMises(e, 0, fy, e / 999), 20));
        var steps = LayeredShellAnalysis.Run(model, lc, sections, new LayeredShellOptions { Steps = 6, StopAtPlasticStrain = 0.01 });
        Assert.True(steps[^1].LoadFactor < 1);
        Assert.True(steps[^1].PlasticStrain.Values.Max() > 0.01);
        Assert.All(steps.SkipLast(1), s => Assert.True(s.PlasticStrain.Values.DefaultIfEmpty(0).Max() <= 0.01));
    }

    /// <summary>
    /// Chapa de aço em tração uniaxial além do escoamento, von Mises com encruamento isotrópico linear de módulo
    /// plástico H (zero = perfeitamente plástico): com a deformação total ε imposta, σ = fy + H·εp e εp = ε − σ/E,
    /// logo σ = (fy + H·ε)/(1 + H/E); na tração uniaxial a deformação plástica equivalente √(2/3·εp:εp) é a própria
    /// εp_x (εp_y = εp_z = −εp_x/2, fluxo sem variação de volume; Chen e Han, Plasticity for Structural Engineers,
    /// cap. 5). H = E/999 dá o trecho plástico com inclinação E/1000 (aço bilinear da EN 1993-1-5, anexo C.6).
    /// </summary>
    [Theory]
    [InlineData(0.0)]
    [InlineData(200e6 / 999)]
    public void Chapa_tracionada_da_deformacao_plastica_equivalente_e_von_Mises(double hardening)
    {
        const double e = 200e6, nu = 0.3, fy = 250e3, t = 0.01, length = 1.0, width = 0.2, strain = 0.01;
        var model = new StructuralModel();
        var mesh = PanelMesher.Quadrilateral(model, V(0, 0, 0), V(length, 0, 0), V(length, width, 0), V(0, width, 0), 4, 1, new PanelProperties(t, Iso(e, nu)));
        foreach (var node in mesh.Nodes)
        {
            model.AddSupport(Fix(node, node.X == 0, node.X == 0 && node.Y == 0, true, true, true, true));
        }

        var lc = new LoadCase("N");
        foreach (var node in mesh.Edge(1))
        {
            lc.Add(new NodalLoad(node, Fx: 1));
        }

        var steps = LayeredShellAnalysis.Run(
            model, lc, mesh.Shells.ToDictionary(s => s, _ => LayeredSection.Uniform(t, LayerMaterial.VonMises(e, nu, fy, hardening), 4)),
            new LayeredShellOptions { Steps = 10, ControlNode = mesh.Edge(1)[0], ControlComponent = 0, TargetDisplacement = strain * length });

        var stress = (fy + hardening * strain) / (1 + hardening / e);
        Assert.Equal(0, steps[0].PlasticStrain.Values.Max()); // ε = 0,1% < fy/E = 0,125%
        Assert.All(mesh.Shells, s => Near(strain - stress / e, steps[^1].PlasticStrain[s.Id], relative: 1e-6));
        Assert.All(mesh.Shells, s => Near(stress, steps[^1].VonMises[s.Id], relative: 1e-9));
        Near(stress * width * t, steps[^1].LoadFactor * mesh.Edge(1).Count, relative: 1e-6);
    }

    /// <summary>
    /// Tangente consistente do von Mises com encruamento: confere com a derivada numérica das tensões num estado
    /// biaxial com cisalhamento, a partir de um estado já plastificado (Simo e Taylor, IJNME, 1986).
    /// </summary>
    [Theory]
    [InlineData(0.0)]
    [InlineData(200e6 / 999)]
    [InlineData(20e6)]
    public void Tangente_do_von_Mises_confere_com_a_derivada_numerica(double hardening)
    {
        var material = LayerMaterial.VonMises(200e6, 0.3, 250e3, hardening);
        var committed = new double[4];
        material.Update([0.002, 0.0005, 0.001], new double[4], committed); // estado plastificado
        double[] strain = [0.004, -0.001, 0.003];
        var (_, tangent) = material.Update(strain, committed, new double[4]);
        for (var j = 0; j < 3; j++)
        {
            const double h = 1e-9;
            var plus = (double[])strain.Clone();
            var minus = (double[])strain.Clone();
            plus[j] += h;
            minus[j] -= h;
            var sp = material.Update(plus, committed, new double[4]).Stress;
            var sm = material.Update(minus, committed, new double[4]).Stress;
            for (var i = 0; i < 3; i++)
            {
                Near((sp[i] - sm[i]) / (2 * h), tangent[i, j], relative: 1e-4, absolute: 1e-6 * 200e6);
            }
        }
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

    /// <summary>Faixa de cascas ao longo de X (uma fileira de quadriláteros ou de pares de triângulos).</summary>
    private static (Node[,] Nodes, List<ShellElement> Shells) Strip(
        StructuralModel model, double length, double width, int n, double t, Material mat, bool triangles, Vector3? direction = null)
    {
        var nodes = new Node[n + 1, 2];
        for (var i = 0; i <= n; i++)
        {
            for (var j = 0; j < 2; j++)
            {
                nodes[i, j] = model.AddNode(10 * i + j + 1, length * i / n, j * width, 0);
            }
        }

        var shells = new List<ShellElement>();
        for (var i = 0; i < n; i++)
        {
            if (triangles)
            {
                shells.Add(model.AddShell(new ShellElement(2 * i + 1, nodes[i, 0], nodes[i + 1, 0], nodes[i + 1, 1], t, mat) { MaterialDirection = direction }));
                shells.Add(model.AddShell(new ShellElement(2 * i + 2, nodes[i, 0], nodes[i + 1, 1], nodes[i, 1], t, mat) { MaterialDirection = direction }));
            }
            else
            {
                shells.Add(model.AddShell(new ShellElement(i + 1, nodes[i, 0], nodes[i + 1, 0], nodes[i + 1, 1], nodes[i, 1], t, mat) { MaterialDirection = direction }));
            }
        }

        return (nodes, shells);
    }

    /// <summary>
    /// Carga e descarga com história por camada: faixa em balanço com momento na
    /// ponta e camadas de lei uniaxial elastoplástica na direção do vão (flexão de viga). Com M = 1,35·My a curvatura é κ = κy/√(3 − 2·M/My) (Hibbeler,
    /// Resistência dos Materiais, 7ª ed., seção 6.10); retirado o momento, a descarga é elástica e fica a curvatura
    /// κ − M/EI. O giro da ponta é κ·L.
    /// </summary>
    [Fact]
    public void Flexao_elastoplastica_com_descarga()
    {
        const bool triangles = false;
        const double e = 200e6, fy = 250e3, t = 0.02, length = 1.0, width = 0.2, ratio = 1.35;
        var model = new StructuralModel();
        var (nodes, shells) = Strip(model, length, width, 6, t, Iso(e, 0), triangles);
        foreach (var node in model.Nodes)
        {
            var root = node.X == 0;
            model.AddSupport(Fix(node, root, true, root, true, root, true));
        }

        var yieldMoment = fy * t * t / 6 * width;
        var lc = new LoadCase("M").Add(new NodalLoad(nodes[6, 0], My: -ratio * yieldMoment / 2)).Add(new NodalLoad(nodes[6, 1], My: -ratio * yieldMoment / 2));
        // Camadas que só trabalham na direção x (lei uniaxial elastoplástica): a flexão é a da viga.
        var section = LayeredSection.Uniform(t, LayerMaterial.Reinforcement(UniaxialMaterial.ElasticPlastic(e, fy)), 400);
        var steps = LayeredShellAnalysis.Run(
            model, lc, shells.ToDictionary(sh => sh, _ => section), new LayeredShellOptions { Steps = 5, Path = new[] { 1.0, 0.0, -0.4 } });

        var yieldCurvature = 2 * fy / (e * t);
        var curvature = yieldCurvature / Math.Sqrt(3 - 2 * ratio);
        var residual = curvature - ratio * yieldCurvature;
        double Turn(int step) => Math.Abs(steps[step].Displacements[nodes[6, 0].Id].Ry);
        _out.WriteLine($"{(triangles ? "triângulos" : "quadriláteros")}: giro {Turn(4):E5} ({curvature * length:E5}); depois da descarga {Turn(9):E5} ({residual * length:E5})");
        // Primeiro passo (27% do momento de escoamento): elástico.
        Near(ratio / 5 * yieldCurvature * length, Turn(0), relative: 2e-5);
        Near(curvature * length, Turn(4), relative: 2e-4);
        Near(ratio * yieldMoment / width, Math.Abs(steps[4].Shells[shells[2].Id].Mx), relative: 1e-6);
        Near(residual * length, Turn(9), relative: 5e-4);
        Near(0, steps[9].Shells[shells[2].Id].Mx, absolute: 1e-6 * yieldMoment);
        // Recarga no sentido contrário até 40% do momento: ainda elástica a partir do estado descarregado (a fibra
        // extrema ficou com −0,35·fy de tensão residual e recebe mais −0,54·fy).
        Near(residual * length - 0.4 * ratio * yieldCurvature * length, steps[14].Displacements[nodes[6, 0].Id].Ry * Math.Sign(steps[4].Displacements[nodes[6, 0].Id].Ry), relative: 1e-3);
    }

    /// <summary>
    /// A mesma faixa de aço em flexão cilíndrica com triângulos (curvatura constante em cada um): o colapso fica no
    /// mesmo momento plástico (2/√3)·fy·t²/4 por largura, e a descarga a partir dele é elástica.
    /// </summary>
    [Fact]
    public void Faixa_de_aco_em_triangulos_chega_ao_momento_plastico_e_descarrega()
    {
        const double e = 200e6, fy = 250e3, t = 0.02, length = 1.0, width = 0.2;
        const int n = 40;
        var model = new StructuralModel();
        var (nodes, shells) = Strip(model, length, width, n, t, Iso(e, 0), triangles: true);
        foreach (var node in model.Nodes)
        {
            var root = node.X == 0;
            model.AddSupport(Fix(node, true, true, root, true, root, true));
        }

        var lc = new LoadCase("P").Add(new NodalLoad(nodes[n, 0], Fz: -0.5)).Add(new NodalLoad(nodes[n, 1], Fz: -0.5));
        var section = LayeredSection.Uniform(t, LayerMaterial.VonMises(e, 0, fy), 40);
        var steps = LayeredShellAnalysis.Run(
            model, lc, shells.ToDictionary(sh => sh, _ => section),
            new LayeredShellOptions { Steps = 30, ControlNode = nodes[n, 0], ControlComponent = 2, Path = new[] { -0.25, -0.24 } });
        var mp = fy * t * t / 4;
        var collapse = 2 / Math.Sqrt(3) * mp * width / length;
        var elastic = Math.Pow(length, 3) / (3 * e * width * t * t * t / 12);
        var loaded = steps[29];
        var unloaded = steps[^1];
        var stiffness = (loaded.LoadFactor - unloaded.LoadFactor) / 0.01;
        _out.WriteLine($"triângulos: P = {loaded.LoadFactor:F4} ((2/√3)·Mp·b/L = {collapse:F4}); rigidez na descarga {stiffness:F3} (elástica {1 / elastic:F3})");
        Near(collapse, loaded.LoadFactor, relative: 0.03);
        Near(1 / elastic, stiffness, relative: 0.02);
    }

    /// <summary>
    /// História do aço com o critério de von Mises (estado plano de tensões, ν = 0,3): chapa tracionada numa direção,
    /// com a outra livre, por controle de deslocamento. Até 2·εy a tensão para em fy; voltando a 1,5·εy a descarga é
    /// elástica, σ = fy − E·0,5·εy = fy/2; indo a −0,5·εy a tensão seria −1,5·fy e o aço escoa na compressão, σ = −fy.
    /// A deformação lateral soma a parcela elástica −ν·σ/E com a plástica, −εp/2 (escoamento a volume constante).
    /// </summary>
    [Fact]
    public void Chapa_de_aco_com_von_Mises_em_ciclo_de_tracao_e_compressao()
    {
        const double e = 200e6, nu = 0.3, fy = 250e3, t = 0.01, length = 1.0, width = 0.2;
        var model = new StructuralModel();
        var (nodes, shells) = Strip(model, length, width, 3, t, Iso(e, nu), triangles: false);
        foreach (var node in model.Nodes)
        {
            model.AddSupport(Fix(node, node.X == 0, node.Y == 0, true, true, true, true));
        }

        var lc = new LoadCase("N").Add(new NodalLoad(nodes[3, 0], Fx: 0.5)).Add(new NodalLoad(nodes[3, 1], Fx: 0.5));
        var section = LayeredSection.Uniform(t, LayerMaterial.VonMises(e, nu, fy), 2);
        var yieldStrain = fy / e;
        var steps = LayeredShellAnalysis.Run(
            model, lc, shells.ToDictionary(sh => sh, _ => section),
            new LayeredShellOptions
            {
                Steps = 4, ControlNode = nodes[3, 0], ControlComponent = 0,
                Path = new[] { 2 * yieldStrain * length, 1.5 * yieldStrain * length, -0.5 * yieldStrain * length },
            });
        double Stress(int step) => steps[step].LoadFactor / (width * t);
        double Lateral(int step) => steps[step].Displacements[nodes[3, 1].Id].Uy / width;
        _out.WriteLine($"von Mises em ciclo: σ/fy = {Stress(3) / fy:F6}; {Stress(7) / fy:F6}; {Stress(11) / fy:F6}; lateral {Lateral(3):E5} ({-nu * yieldStrain - yieldStrain / 2:E5})");
        Near(fy, Stress(3), relative: 1e-6);
        Near(-nu * yieldStrain - yieldStrain / 2, Lateral(3), relative: 1e-5);
        Near(fy / 2, Stress(7), relative: 1e-6);
        Near(-nu * yieldStrain / 2 - yieldStrain / 2, Lateral(7), relative: 1e-5);
        Near(-fy, Stress(11), relative: 1e-6);
        // Plástica: +εy na ida e −0,5·εy na volta; total 0,5·εy de alongamento plástico.
        Near(nu * yieldStrain - 0.5 * yieldStrain / 2, Lateral(11), relative: 1e-5);
    }

    /// <summary>
    /// Modelo misto: laje em balanço (cascas em camadas) com uma viga de bordo, um tirante na ponta e dois nós presos
    /// um ao outro. (1) Com camadas elásticas o resultado é o da análise linear do mesmo modelo. (2) Com aço
    /// elastoplástico e controle de deslocamento, depois de a laje e nada mais plastificar o acréscimo de carga vai
    /// todo para as partes elásticas: a inclinação da curva carga-deslocamento passa a ser a rigidez delas.
    /// </summary>
    [Fact]
    public void Modelo_misto_de_cascas_em_camadas_com_barras_e_restricoes()
    {
        const double e = 200e6, fy = 250e3, t = 0.02, length = 1.0, width = 0.2, drop = 0.5, tieArea = 2e-6;
        const int n = 20;
        StructuralModel Build(out Node[,] nodes, out List<ShellElement> shells, bool beam)
        {
            var model = new StructuralModel();
            var mat = Iso(e, 0);
            (nodes, shells) = Strip(model, length, width, n, t, mat, triangles: false);
            foreach (var node in model.Nodes)
            {
                var root = node.X == 0;
                model.AddSupport(Fix(node, true, true, root, true, root, true));
            }

            // Tirante vertical na ponta, até um apoio abaixo, e os dois nós da ponta com o mesmo Uz.
            var ground = model.AddNode(1000, length, 0, -drop);
            model.AddSupport(Fix(ground, true, true, true, true, true, true));
            model.AddMember(new Member(1, nodes[n, 0], ground, new Section("tirante", tieArea, 1e-10, 1e-10, 1e-10), mat, MemberBehavior.Truss));
            model.AddEqualConstraint("ponta", new[] { false, false, true, false, false, false }, nodes[n, 0], nodes[n, 1]);
            if (beam)
            {
                for (var i = 0; i < n; i++)
                {
                    model.AddMember(new Member(10 + i, nodes[i, 1], nodes[i + 1, 1], new Section("viga", 1e-4, 2e-9, 2e-9, 1e-9), mat));
                }
            }

            return model;
        }

        // (1) Camadas elásticas, com viga de bordo.
        var elasticModel = Build(out var en, out var es, beam: true);
        var lc = new LoadCase("P").Add(new NodalLoad(en[n, 0], Fz: -1));
        var linear = LinearStaticAnalysis.Run(elasticModel, lc);
        var same = LayeredShellAnalysis.Run(
            elasticModel, lc, es.ToDictionary(sh => sh, _ => LayeredSection.Uniform(t, LayerMaterial.Elastic(e, 0), 400)), new LayeredShellOptions { Steps = 1 })[^1];
        Near(linear.Displacement(en[n, 0].Id).Uz, same.Displacements[en[n, 0].Id].Uz, relative: 2e-5);
        Near(linear.Displacement(en[n, 1].Id).Uz, same.Displacements[en[n, 1].Id].Uz, relative: 2e-5);
        Near(linear.Reaction(1000).Fz, same.Reactions[1000].Fz, relative: 2e-5);

        // (2) Laje plástica com o tirante elástico.
        var model = Build(out var nodes, out var shells, beam: false);
        var load = new LoadCase("P").Add(new NodalLoad(nodes[n, 0], Fz: -1));
        var steps = LayeredShellAnalysis.Run(
            model, load, shells.ToDictionary(sh => sh, _ => LayeredSection.Uniform(t, LayerMaterial.VonMises(e, 0, fy), 40)),
            new LayeredShellOptions { Steps = 30, ControlNode = nodes[n, 0], ControlComponent = 2, TargetDisplacement = -0.3 });
        var tie = e * tieArea / drop;
        var a = steps[^6];
        var b = steps[^1];
        var slope = (b.LoadFactor - a.LoadFactor) / (a.Displacements[nodes[n, 0].Id].Uz - b.Displacements[nodes[n, 0].Id].Uz);
        _out.WriteLine($"misto: inclinação final {slope:F4} (rigidez do tirante {tie:F4}); carga {b.LoadFactor:F4}; reação do tirante {b.Reactions[1000].Fz:F4}");
        Near(tie, slope, relative: 0.02);
        Near(tie * 0.3, b.Reactions[1000].Fz, relative: 1e-6);
        Near(b.LoadFactor, model.Supports.Sum(s => b.Reactions[s.Node.Id].Fz), relative: 1e-6);
    }

    /// <summary>
    /// Amolecimento do concreto à tração num tirante de concreto armado (membrana): força por largura
    /// N(ε) = as·Es·ε + t·σc(ε), com σc elástico até ft, caindo em linha reta até zero em ε_tu e voltando em linha reta
    /// à origem na descarga (contribuição do concreto entre fissuras; ABNT NBR 6118:2023, item 17.3.2.1.1, cita o
    /// efeito; a lei linear é a mais simples das usuais). Pontos conferidos: no ramo descendente, na descarga a partir
    /// dele, depois de ε_tu (só o aço) e na descarga final.
    /// </summary>
    [Fact]
    public void Tirante_de_concreto_armado_com_amolecimento_a_tracao()
    {
        const double ec = 25e6, es = 210e6, t = 0.1, steel = 2e-3, ft = 2500, ultimate = 0.002, length = 1.0, width = 0.2;
        var model = new StructuralModel();
        var (nodes, shells) = Strip(model, length, width, 4, t, Iso(ec, 0), triangles: false);
        foreach (var node in model.Nodes)
        {
            model.AddSupport(Fix(node, node.X == 0, true, true, true, true, true));
        }

        var lc = new LoadCase("N").Add(new NodalLoad(nodes[4, 0], Fx: width / 2)).Add(new NodalLoad(nodes[4, 1], Fx: width / 2));
        var cracking = ft / ec;
        double Concrete(double strain) => strain <= cracking ? ec * strain : strain < ultimate ? ft * (ultimate - strain) / (ultimate - cracking) : 0;
        double Force(double strain) => steel * es * strain + t * Concrete(strain);
        const double first = 0.0008, second = 0.003;
        var secant = Concrete(first) / first;
        var back = 0.5 * Force(first);
        var section = LayeredSection.Uniform(t, LayerMaterial.Concrete(UniaxialMaterial.Concrete(30e3, tensileStrength: ft, tensileUltimateStrain: ultimate)), 2)
            .With(new ShellLayer(0, steel, LayerMaterial.Reinforcement(UniaxialMaterial.Elastic(es))));
        // A lei parábola-retângulo tem módulo inicial 2·fc/ε_c2 = 30 GPa; o tirante usa esse módulo na tração.
        const double initial = 2 * 30e3 / 0.002;
        double Law(double strain) => strain <= ft / initial ? initial * strain : strain < ultimate ? ft * (ultimate - strain) / (ultimate - ft / initial) : 0;
        double Total(double strain) => steel * es * strain + t * Law(strain);
        var lawSecant = Law(first) / first;
        var steps = LayeredShellAnalysis.Run(
            model, lc, shells.ToDictionary(sh => sh, _ => section),
            new LayeredShellOptions { Steps = 8, Path = new[] { Total(first), 0.5 * Total(first), Total(second), 0.5 * Total(second) } });
        double Strain(int step) => steps[step].Displacements[nodes[4, 0].Id].Ux / length;
        _out.WriteLine($"tirante: ε = {Strain(7):E5} ({first:E5}); {Strain(15):E5} ({0.5 * Total(first) / (steel * es + t * lawSecant):E5}); {Strain(23):E5} ({second:E5}); {Strain(31):E5} ({0.5 * Total(second) / (steel * es):E5})");
        Assert.True(secant > 0 && back > 0 && Law(first) < ft && Law(first) > 0.3 * ft);
        Near(first, Strain(7), relative: 1e-6);
        Near(0.5 * Total(first) / (steel * es + t * lawSecant), Strain(15), relative: 1e-6);
        Near(second, Strain(23), relative: 1e-6);
        Near(0.5 * Total(second) / (steel * es), Strain(31), relative: 1e-6);
        Near(Total(second), steps[23].Shells[shells[1].Id].Nx, relative: 1e-6);
    }

    /// <summary>
    /// Cortante transversal com resistência limitada (o mecanismo da punção): faixa em balanço com força na ponta,
    /// camadas elásticas e resistência v_R por unidade de largura. O cortante é constante ao longo da faixa, de modo
    /// que a carga para em P = v_R·b; com ruptura frágil (resistência residual de 40%), a carga cai para 0,4·v_R·b. Vale
    /// em quadriláteros e em triângulos (cortante MITC3 nos três pontos do meio dos lados); nos triângulos só o patamar
    /// (a ruptura frágil localiza num ponto e o ramo descendente volta para trás).
    /// </summary>
    [Theory]
    [InlineData(1.0, false)]
    [InlineData(0.4, false)]
    [InlineData(1.0, true)]
    public void Cortante_transversal_com_resistencia_limitada(double residual, bool triangles)
    {
        const double e = 30e6, t = 0.2, length = 0.2, width = 0.5, strength = 120;
        const int n = 4;
        var model = new StructuralModel();
        var mat = Iso(e, 0);
        var (nodes, shells) = Strip(model, length, width, n, t, mat, triangles);
        foreach (var node in model.Nodes)
        {
            var root = node.X == 0;
            model.AddSupport(Fix(node, true, true, root, true, root, true));
        }

        var lc = new LoadCase("P").Add(new NodalLoad(nodes[n, 0], Fz: -0.5)).Add(new NodalLoad(nodes[n, 1], Fz: -0.5));
        var rigidity = 5.0 / 6 * e / 2 * t;
        var section = LayeredSection.Uniform(t, LayerMaterial.Elastic(e, 0), 20) with
        {
            ShearStrength = strength, ShearResidual = residual, ShearSofteningDistortion = 8 * strength / rigidity,
        };
        // Flecha elástica por unidade de carga: viga com cortante (quadriláteros) ou a análise linear da mesma malha
        // (a faixa de triângulos é um pouco mais rígida).
        var elastic = triangles
            ? -LinearStaticAnalysis.Run(model, lc).Displacement(nodes[n, 0].Id).Uz
            : Math.Pow(length, 3) / (3 * e * width * t * t * t / 12) + length / (rigidity * width);
        var capacity = strength * width;
        var steps = LayeredShellAnalysis.Run(
            model, lc, shells.ToDictionary(sh => sh, _ => section),
            new LayeredShellOptions { Steps = triangles ? 160 : 40, ControlNode = nodes[n, 0], ControlComponent = 2, TargetDisplacement = -8 * capacity * elastic });
        var peak = steps.Max(s => s.LoadFactor);
        _out.WriteLine($"cortante limitado (resíduo {residual}, triângulos {triangles}): carga máxima {peak:F4} (v_R·b = {capacity:F4}); final {steps[^1].LoadFactor:F4} ({residual * capacity:F4}); cortante no 1º elemento {steps[^1].Shells[1].Qx:F3}");
        // Primeiro passo (20% da capacidade): elástico, com a parcela de cortante na flecha.
        Near(steps[0].LoadFactor * elastic, -steps[0].Displacements[nodes[n, 0].Id].Uz, relative: 2e-2);
        // O pico cai entre dois passos do controle de deslocamento quando a ruptura é frágil.
        Assert.True(peak <= capacity * (1 + 1e-5));
        Near(capacity, peak, relative: residual < 1 ? 0.01 : 1e-6);
        Near(residual * capacity, steps[^1].LoadFactor, relative: 1e-6);
        Near(steps[^1].LoadFactor, model.Supports.Sum(s => steps[^1].Reactions[s.Node.Id].Fz), relative: 1e-6);
    }

    /// <summary>
    /// Ruptura frágil por cortante regularizada pela energia: faixa em balanço com força na ponta e um elemento junto ao
    /// engaste 10% mais fraco no cortante, resistência residual de 40% e energia de ruptura G. A distorção de
    /// amolecimento de cada elemento é 2·G/((1 − r)·v_R·h); a parcela do deslocamento da ponta que vem da distorção
    /// plástica é κ·h, que não depende de h. O tamanho h do elemento é a raiz da área, então a faixa tem largura igual
    /// ao lado do elemento (elementos quadrados) e a força é comparada por metro de largura. Com 4 e com 8 elementos, a
    /// carga no mesmo deslocamento do ramo descendente é a mesma.
    /// Em triângulos (cada quadrado dividido em dois; h = √(2·área) é o lado), com o amolecimento regularizado, o
    /// resultado é o mesmo dos quadriláteros: sem a energia, a ruptura localiza num ponto MITC3 e o ramo volta para trás.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Ruptura_por_cortante_regularizada_nao_depende_da_malha(bool triangles)
    {
        const double e = 30e6, t = 0.2, length = 0.4, strength = 120, residual = 0.4, energy = 0.02;
        var finals = new List<double>();
        foreach (var n in new[] { 4, 8 })
        {
            var width = length / n;
            var model = new StructuralModel();
            var (nodes, shells) = Strip(model, length, width, n, t, Iso(e, 0), triangles);
            foreach (var node in model.Nodes)
            {
                var root = node.X == 0;
                model.AddSupport(Fix(node, true, true, root, true, root, true));
            }

            var lc = new LoadCase("P").Add(new NodalLoad(nodes[n, 0], Fz: -0.5 * width)).Add(new NodalLoad(nodes[n, 1], Fz: -0.5 * width));
            LayeredSection Section(double v) => LayeredSection.Uniform(t, LayerMaterial.Elastic(e, 0), 20) with
            {
                ShearStrength = v, ShearResidual = residual, ShearFractureEnergy = energy,
            };
            var weak = triangles ? new[] { 1, 2 } : new[] { 1 };
            var sections = shells.ToDictionary(sh => sh, sh => Section(weak.Contains(sh.Id) ? 0.9 * strength : strength));
            var steps = LayeredShellAnalysis.Run(model, lc, sections,
                new LayeredShellOptions { Steps = 60, ControlNode = nodes[n, 0], ControlComponent = 2, TargetDisplacement = -3e-4, MaxIterations = 200 });
            _out.WriteLine($"{n} elementos ({(triangles ? "triângulos" : "quadriláteros")}): carga máxima {steps.Max(s => s.LoadFactor):F3}, final {steps[^1].LoadFactor:F3} kN/m");
            finals.Add(steps[^1].LoadFactor);
        }

        Assert.InRange(finals[0], 0.9 * strength * residual * 1.05, 0.9 * strength * 0.95);
        Near(finals[0], finals[1], relative: 0.02);
    }

    /// <summary>
    /// Amolecimento regularizado pela energia de fratura: tirante de concreto simples (membrana, ν = 0) com um
    /// elemento um pouco mais fraco, onde a fissura se concentra. Com a deformação final 2·Gf/(ft·h) no elemento de
    /// tamanho h, o deslocamento da ponta no ramo descendente é u = (L − h)·σ/E + h·ε(σ), e o termo em h some:
    /// σ = (u − 2·Gf/ft)/(L/E − 2·Gf/ft²), igual para qualquer malha (Bažant e Oh, 1983, citado de memória). Malhas de
    /// 4 e de 10 elementos quadrados.
    /// </summary>
    [Theory]
    [InlineData(4)]
    [InlineData(10)]
    public void Amolecimento_regularizado_nao_depende_da_malha(int n)
    {
        const double fc = 30e3, ft = 3000, gf = 0.3, length = 1.0, t = 0.1, weaker = 0.9;
        var model = new StructuralModel();
        var e = 2 * fc / 0.002;
        var (nodes, shells) = Strip(model, length, length / n, n, t, Iso(e, 0), triangles: false);
        foreach (var node in model.Nodes)
        {
            model.AddSupport(Fix(node, node.X == 0, node.Y == 0, true, true, true, true));
        }

        model.AddEqualConstraint("ponta", new[] { true, false, false, false, false, false }, nodes[n, 0], nodes[n, 1]);
        var lc = new LoadCase("N").Add(new NodalLoad(nodes[n, 0], Fx: 0.5)).Add(new NodalLoad(nodes[n, 1], Fx: 0.5));
        LayeredSection Section(double strength) =>
            LayeredSection.Uniform(t, LayerMaterial.Concrete(UniaxialMaterial.ConcreteWithFractureEnergy(fc, strength, gf)), 1);
        var sections = shells.ToDictionary(sh => sh, sh => Section(sh.Id == 1 ? weaker * ft : ft));
        const double target = 1.6e-4;
        var steps = LayeredShellAnalysis.Run(
            model, lc, sections, new LayeredShellOptions { Steps = 64, ControlNode = nodes[n, 0], ControlComponent = 0, TargetDisplacement = target, MaxIterations = 200 });

        var weak = weaker * ft;
        double Stress(double u) => (u - 2 * gf / weak) / (length / e - 2 * gf / (weak * weak));
        var width = length / n;
        var area = width * t;
        foreach (var step in steps.Where(s => s.Displacements[nodes[n, 0].Id].Ux > 1.2 * length * weak / e))
        {
            var u = step.Displacements[nodes[n, 0].Id].Ux;
            Near(Stress(u), step.LoadFactor / area, relative: 1e-5, absolute: 1e-6 * ft);
        }

        _out.WriteLine($"{n} elementos: tensão no fim {steps[^1].LoadFactor / area:F2} (fórmula {Stress(target):F2}); pico {steps.Max(s => s.LoadFactor) / area:F1}");
        Assert.True(Stress(target) > 0.1 * ft && Stress(target) < 0.6 * ft);
    }

    /// <summary>
    /// Laje de concreto armado toda fissurada, em triângulos e em quadriláteros: chapa tracionada nas duas direções
    /// com concreto sem resistência à tração e armadura nas duas direções. Depois de fissurar, só o aço trabalha:
    /// a deformação em cada direção é N/(as·Es) (Leonhardt e Mönnig, Construções de Concreto, vol. 1, estádio II,
    /// citado de memória). Nos triângulos o eixo x local muda de elemento para elemento: a armadura segue a direção
    /// global dada na casca (<c>MaterialDirection</c>).
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Laje_toda_fissurada_em_triangulos_e_quadrilateros(bool triangles)
    {
        const double ec = 25e6, es = 210e6, t = 0.12, steel = 6e-4, side = 1.0, nx = 30, ny = 20;
        var model = new StructuralModel();
        var (nodes, shells) = Strip(model, side, side, 4, t, Iso(ec, 0), triangles, new Vector3(1, 0, 0));
        foreach (var node in model.Nodes)
        {
            model.AddSupport(Fix(node, node.X == 0, node.Y == 0, true, true, true, true));
        }

        model.AddEqualConstraint("ponta x", new[] { true, false, false, false, false, false }, nodes[4, 0], nodes[4, 1]);
        model.AddEqualConstraint("borda y", new[] { false, true, false, false, false, false }, Enumerable.Range(0, 5).Select(i => nodes[i, 1]).ToArray());
        var lc = new LoadCase("N").Add(new NodalLoad(nodes[4, 0], Fx: nx * side / 2)).Add(new NodalLoad(nodes[4, 1], Fx: nx * side / 2));
        foreach (var i in Enumerable.Range(0, 5))
        {
            lc.Add(new NodalLoad(nodes[i, 1], Fy: ny * side / 4 * (i == 0 || i == 4 ? 0.5 : 1)));
        }

        var section = LayeredSection.Uniform(t, LayerMaterial.Concrete(UniaxialMaterial.NoTension(ec)), 4)
            .With(new ShellLayer(0, steel, LayerMaterial.Reinforcement(UniaxialMaterial.Elastic(es))),
                  new ShellLayer(0, steel, LayerMaterial.Reinforcement(UniaxialMaterial.Elastic(es), Math.PI / 2)));
        var last = LayeredShellAnalysis.Run(model, lc, shells.ToDictionary(sh => sh, _ => section), new LayeredShellOptions { Steps = 2 })[^1];
        var ex = last.Displacements[nodes[4, 0].Id].Ux / side;
        var ey = last.Displacements[nodes[0, 1].Id].Uy / side;
        _out.WriteLine($"{(triangles ? "triângulos" : "quadriláteros")}: εx = {ex:E5} ({nx / (steel * es):E5}); εy = {ey:E5} ({ny / (steel * es):E5})");
        Near(nx / (steel * es), ex, relative: 1e-6);
        Near(ny / (steel * es), ey, relative: 1e-6);
    }

    /// <summary>
    /// Resistência à punção calculada pela ABNT NBR 6118:2014, item 19.5.3.2 (sem armadura de punção):
    /// τ_Rd1 = 0,13·(1 + √(20/d))·(100·ρ·fck)^(1/3), d em cm. Para d = 15 cm, ρ = 1% e fck = 30 MPa,
    /// τ_Rd1 = 0,8704 MPa e v_R = 130,6 kN/m; com protensão de 2 MPa, mais 0,10·2 MPa. Usada como resistência ao
    /// cortante da casca, a faixa em balanço para em P = v_R·b.
    /// </summary>
    [Fact]
    public void Resistencia_a_puncao_pela_norma()
    {
        var expected = 0.13 * (1 + Math.Sqrt(20.0 / 15)) * Math.Cbrt(100 * 0.01 * 30) * 1000 * 0.15;
        Near(130.56, LayeredSection.PunchingStrength(0.15, 0.01, 30e3), relative: 1e-4);
        Near(expected, LayeredSection.PunchingStrength(0.15, 0.01, 30e3), relative: 1e-12);
        Near(expected + 0.10 * 2 * 1000 * 0.15, LayeredSection.PunchingStrength(0.15, 0.01, 30e3, 2e3), relative: 1e-12);

        const double e = 30e6, t = 0.18, length = 0.2, width = 0.5;
        var strength = LayeredSection.PunchingStrength(0.15, 0.01, 30e3);
        var model = new StructuralModel();
        var (nodes, shells) = Strip(model, length, width, 4, t, Iso(e, 0), triangles: false);
        foreach (var node in model.Nodes)
        {
            var root = node.X == 0;
            model.AddSupport(Fix(node, true, true, root, true, root, true));
        }

        var lc = new LoadCase("P").Add(new NodalLoad(nodes[4, 0], Fz: -0.5)).Add(new NodalLoad(nodes[4, 1], Fz: -0.5));
        var section = LayeredSection.Uniform(t, LayerMaterial.Elastic(e, 0), 10) with { ShearStrength = strength };
        var steps = LayeredShellAnalysis.Run(
            model, lc, shells.ToDictionary(sh => sh, _ => section),
            new LayeredShellOptions { Steps = 20, ControlNode = nodes[4, 0], ControlComponent = 2, TargetDisplacement = -0.002 });
        _out.WriteLine($"punção pela norma: v_R = {strength:F2} kN/m; carga máxima {steps.Max(s => s.LoadFactor):F3} (v_R·b = {strength * width:F3})");
        Near(strength * width, steps[^1].LoadFactor, relative: 1e-6);
    }

    /// <summary>
    /// Punção na análise não linear pelo perímetro de controle: laje de concreto armado de 6 × 6 m e 0,2 m, bordas
    /// apoiadas e pilar pontual no centro, com fissuração do concreto e armaduras nas duas faces e nas duas direções.
    /// O cortante que atravessa contornos quadrados a 0,6 e 1,2 m do pilar, tirado das cascas fissuradas, fecha com o
    /// equilíbrio (reação do pilar menos a carga dentro do contorno) e quase não muda entre as malhas de 16 e 24
    /// divisões, ao contrário do cortante no elemento junto ao pilar, que cresce com o refino.
    /// </summary>
    [Fact]
    public void Puncao_pelo_perimetro_de_controle_na_laje_fissurada()
    {
        const double side = 6, t = 0.2, q = 40, ec = 30e6, es = 210e6, steel = 8e-4, cover = 0.07;
        var totals = new List<double>();
        var nearColumn = new List<double>();
        foreach (var divisions in new[] { 16, 24 })
        {
            var model = new StructuralModel();
            var mesh = PanelMesher.Quadrilateral(model, V(0, 0, 0), V(side, 0, 0), V(side, side, 0), V(0, side, 0), divisions, divisions,
                new PanelProperties(t, Iso(ec, 0.2)));
            Node? columnNode = null;
            foreach (var n in mesh.Nodes)
            {
                var edge = n.X < 1e-9 || n.Y < 1e-9 || n.X > side - 1e-9 || n.Y > side - 1e-9;
                var column = Math.Abs(n.X - side / 2) < 1e-9 && Math.Abs(n.Y - side / 2) < 1e-9;
                columnNode = column ? n : columnNode;
                if (edge || column)
                {
                    model.AddSupport(new Support(n, new[] { edge || column, edge || column, true, false, false, edge || column }));
                }
            }

            var lc = new LoadCase("q");
            foreach (var shell in mesh.Shells)
            {
                lc.Add(new ShellPressure(shell, -q, ShellLoadDirection.GlobalZ));
            }

            var concrete = LayerMaterial.Concrete(UniaxialMaterial.Concrete(30e3, tensileStrength: 2e3, tensileUltimateStrain: 1e-3));
            var section = LayeredSection.Uniform(t, concrete, 10).With(
                new ShellLayer(t / 2 - cover, steel, LayerMaterial.Reinforcement(UniaxialMaterial.ElasticPlastic(es, 500e3))),
                new ShellLayer(t / 2 - cover, steel, LayerMaterial.Reinforcement(UniaxialMaterial.ElasticPlastic(es, 500e3), Math.PI / 2)),
                new ShellLayer(-t / 2 + cover, steel, LayerMaterial.Reinforcement(UniaxialMaterial.ElasticPlastic(es, 500e3))),
                new ShellLayer(-t / 2 + cover, steel, LayerMaterial.Reinforcement(UniaxialMaterial.ElasticPlastic(es, 500e3), Math.PI / 2)));
            var last = LayeredShellAnalysis.Run(model, lc, mesh.Shells.ToDictionary(sh => sh, _ => section), new LayeredShellOptions { Steps = 4 })[^1];
            var reaction = last.Reactions[columnNode!.Id].Fz;
            foreach (var h in new[] { 0.6, 1.2 })
            {
                var square = new[] { V(3 - h, 3 - h, 0), V(3 + h, 3 - h, 0), V(3 + h, 3 + h, 0), V(3 - h, 3 + h, 0) };
                var (total, _, _) = last.ShearAcrossPerimeter(model, square, 0.02);
                var expected = reaction - q * 4 * h * h;
                _out.WriteLine($"{divisions} divisões, contorno a {h} m: {Math.Abs(total):F2} kN (equilíbrio {expected:F2}; reação {reaction:F2})");
                Assert.True(Math.Abs(Math.Abs(total) - expected) < 0.03 * expected, $"Contorno a {h} m: {total} contra {expected}.");
                if (h == 1.2)
                {
                    totals.Add(Math.Abs(total));
                }
            }

            nearColumn.Add(mesh.Shells.Where(e => e.Nodes.Contains(columnNode)).Max(e => Math.Sqrt(last.Shells[e.Id].Qx * last.Shells[e.Id].Qx + last.Shells[e.Id].Qy * last.Shells[e.Id].Qy)));
        }

        _out.WriteLine($"cortante junto ao pilar: {nearColumn[0]:F1} → {nearColumn[1]:F1} kN/m; no contorno a 1,2 m: {totals[0]:F1} → {totals[1]:F1} kN");
        Near(totals[0], totals[1], relative: 0.03);
        Assert.True(nearColumn[1] > 1.15 * nearColumn[0]);
    }

    /// <summary>
    /// Casca em camadas no histórico no tempo: faixa sem massa tracionada por uma força em degrau com a massa na ponta,
    /// camadas elastoplásticas perfeitas (Von Mises, ν = 0, tensão uniaxial uniforme), logo um oscilador elastoplástico
    /// de rigidez k = E·t·b/L e resistência R = fy·t·b. Sob degrau F0 o deslocamento máximo é 2·F0/k se F0 ≤ R/2 e
    /// u_y·R/(2·(R − F0)) se R/2 &lt; F0 &lt; R (balanço de energia; Biggs, Introduction to Structural Dynamics, 1964,
    /// cap. 2; Chopra, Dynamics of Structures, cap. 7). A massa só na direção da força: na transversal, a inércia
    /// resistiria à contração do fluxo plástico e criaria tensão biaxial.
    /// </summary>
    [Theory]
    [InlineData(0.4)]
    [InlineData(0.75)]
    public void Casca_em_camadas_no_historico_no_tempo(double ratio)
    {
        const double e = 200e6, t = 0.01, width = 0.5, length = 1, fy = 250e3, mass = 1000;
        // Um elemento só: com nós internos sem massa, o patamar perfeito deixaria a posição deles indeterminada.
        const int n = 1;
        var model = new StructuralModel();
        var (nodes, shells) = Strip(model, length, width, n, t, Iso(e, 0), triangles: false);
        foreach (var node in model.Nodes)
        {
            // No engaste só Ux (e Uy num nó): a contração lateral do fluxo plástico fica livre e a tensão é uniaxial.
            var root = node.X == 0;
            model.AddSupport(Fix(node, root, root && node == nodes[0, 0], true, true, true, true));
        }

        var k = e * t * width / length;
        var resistance = fy * t * width;
        var yieldDisplacement = resistance / k;
        var load = ratio * resistance;
        var lc = new LoadCase("F").Add(new NodalLoad(nodes[n, 0], Fx: load / 2)).Add(new NodalLoad(nodes[n, 1], Fx: load / 2));
        var period = 2 * Math.PI * Math.Sqrt(mass / k);
        var section = LayeredSection.Uniform(t, LayerMaterial.VonMises(e, 0, fy), 2);
        var history = NonlinearLinkAnalysis.RunTimeHistory(
            model, new TimeHistoryOptions { TimeStep = period / 400, Duration = 1.5 * period, Load = lc },
            Array.Empty<NonlinearLink>(),
            new ModalOptions { MaterialMass = false, NodalMasses = new[] { new NodalMass(nodes[n, 0], mass / 2) { Y = 0 }, new NodalMass(nodes[n, 1], mass / 2) { Y = 0 } } },
            layeredSections: shells.ToDictionary(sh => sh, _ => section));
        var peak = history.Displacement(nodes[n, 0], 0).Max();
        var expected = ratio <= 0.5 ? 2 * load / k : yieldDisplacement * resistance / (2 * (resistance - load));
        _out.WriteLine($"F0 = {ratio}·R: deslocamento máximo {peak:E5} (fechada {expected:E5}); Nx no 1º elemento no fim {history.LayeredShells[^1][shells[0].Id].Nx:F1} (R/b = {resistance / width:F1})");
        Near(expected, peak, relative: 5e-3);
        Assert.Equal(history.Times.Count, history.LayeredShells.Count);
    }

    /// <summary>
    /// Casca em camadas com grandes deslocamentos (casca corrotacional com a resposta local das camadas). (1) Camadas
    /// elásticas iguais ao material: o mesmo que a casca homogênea com grandes deslocamentos. (2) Faixa em balanço de
    /// aço elastoplástico (Von Mises, ν = 0) com momento na ponta M = 1,3·My: o momento é o mesmo em todas as seções
    /// qualquer que seja a deformada, então a curvatura é a da análise de pequenos deslocamentos com as mesmas camadas,
    /// e a faixa vira um arco de círculo: giro θ = κ·L de quase 2 rad, Ux = L·sen θ/θ − L e Uz = L·(1 − cos θ)/θ. A
    /// curvatura fica cerca de 3% abaixo da de viga, M/My = 1,5·[1 − (κy/κ)²/3] (Hibbeler, Resistência dos Materiais,
    /// 7ª ed., seção 6.10): na placa, a contração transversal do fluxo plástico não é linear na espessura e cria
    /// tensão σy entre as camadas.
    /// </summary>
    [Fact]
    public void Casca_em_camadas_com_grandes_deslocamentos()
    {
        const double e = 20e6, fy = 250e3, t = 0.02, width = 0.1, length = 1;
        const int n = 20;
        var model = new StructuralModel();
        var (nodes, shells) = Strip(model, length, width, n, t, Iso(e, 0), triangles: false);
        foreach (var node in model.Nodes)
        {
            // Contração lateral e curvatura transversal livres (flexão uniaxial): no engaste só Ux, Uz e Ry, e um nó
            // trava o resto do movimento de corpo rígido.
            var root = node.X == 0;
            var anchor = node == nodes[0, 0];
            model.AddSupport(Fix(node, root, anchor, root, anchor, root, anchor));
        }

        var my = fy * width * t * t / 6;
        var moment = 1.3 * my;
        var lc = new LoadCase("M").Add(new NodalLoad(nodes[n, 0], My: moment / 2)).Add(new NodalLoad(nodes[n, 1], My: moment / 2));

        // (1) Camadas elásticas.
        var homogeneous = LargeDisplacementAnalysis.Run(model, lc, steps: 10)[^1];
        var elastic = LargeDisplacementAnalysis.Run(model, lc, steps: 10,
            layeredSections: shells.ToDictionary(sh => sh, _ => LayeredSection.Uniform(t, LayerMaterial.Elastic(e, 0), 200)))[^1];
        _out.WriteLine($"camadas elásticas: ponta Uz {elastic.Displacements[nodes[n, 0].Id].Uz:F6} (homogênea {homogeneous.Displacements[nodes[n, 0].Id].Uz:F6})");
        // Com 200 camadas a inércia integrada pelo ponto médio fica 1/(4·200²) abaixo da exata.
        Near(homogeneous.Displacements[nodes[n, 0].Id].Uz, elastic.Displacements[nodes[n, 0].Id].Uz, relative: 2e-4);
        Near(homogeneous.Displacements[nodes[n, 0].Id].Ux, elastic.Displacements[nodes[n, 0].Id].Ux, relative: 2e-4);

        // (2) Elastoplástica.
        var plasticSection = shells.ToDictionary(sh => sh, _ => LayeredSection.Uniform(t, LayerMaterial.VonMises(e, 0, fy), 200));
        var plastic = LargeDisplacementAnalysis.Run(model, lc, steps: 26, layeredSections: plasticSection)[^1];
        var small = LayeredShellAnalysis.Run(model, lc, plasticSection, new LayeredShellOptions { Steps = 26 })[^1];
        var ky = 2 * fy / (e * t);
        var beamTheory = ky / Math.Sqrt(3 - 2 * moment / my) * length;
        var tip = plastic.Displacements[nodes[n, 0].Id];
        var theta = Math.Abs(small.Displacements[nodes[n, 0].Id].Ry);
        var ux = length * Math.Sin(theta) / theta - length;
        var uz = length * (1 - Math.Cos(theta)) / theta;
        var elasticRotation = moment * length / (e * width * t * t * t / 12);
        _out.WriteLine($"elastoplástica: giro {tip.Ry:F4} (pequenos deslocamentos {theta:F4}; viga {beamTheory:F4}; elástica {elasticRotation:F4}); Ux {tip.Ux:F5} ({ux:F5}); Uz {tip.Uz:F5} (±{uz:F5})");
        Assert.True(theta > 1.15 * elasticRotation, "A plastificação precisa aumentar o giro.");
        Near(theta, Math.Abs(tip.Ry), relative: 5e-3);
        Near(ux, tip.Ux, relative: 1e-2);
        Near(uz, Math.Abs(tip.Uz), relative: 1e-2);
        Near(beamTheory, theta, relative: 0.05);
    }

    /// <summary>
    /// Cascas em camadas na análise em etapas com grandes deslocamentos: a faixa elastoplástica do teste anterior recebe
    /// o momento em duas etapas (0,6·My e mais 0,7·My) e depois o perde (etapa com −1,3·My). Carregar em duas etapas dá o
    /// mesmo que numa só (o caminho é monotônico); a descarga é elástica e o giro residual é o giro carregado menos o
    /// elástico, θ − M·L/(E·I) (Hibbeler, Resistência dos Materiais, 7ª ed., seção 6.10).
    /// </summary>
    [Fact]
    public void Casca_em_camadas_em_etapas_com_descarga()
    {
        const double e = 20e6, fy = 250e3, t = 0.02, width = 0.1, length = 1;
        const int n = 20;
        var model = new StructuralModel();
        var (nodes, shells) = Strip(model, length, width, n, t, Iso(e, 0), triangles: false);
        foreach (var node in model.Nodes)
        {
            var root = node.X == 0;
            var anchor = node == nodes[0, 0];
            model.AddSupport(Fix(node, root, anchor, root, anchor, root, anchor));
        }

        var my = fy * width * t * t / 6;
        LoadCase Moment(double value, string name) =>
            new LoadCase(name).Add(new NodalLoad(nodes[n, 0], My: value / 2)).Add(new NodalLoad(nodes[n, 1], My: value / 2));
        var sections = shells.ToDictionary(sh => sh, _ => LayeredSection.Uniform(t, LayerMaterial.VonMises(e, 0, fy), 200));
        var single = LargeDisplacementAnalysis.Run(model, Moment(1.3 * my, "M"), steps: 26, layeredSections: sections)[^1];
        var staged = LargeDisplacementAnalysis.RunStaged(
            model,
            new[]
            {
                new ConstructionStage("1") { Loads = Moment(0.6 * my, "1") },
                new ConstructionStage("2") { Loads = Moment(0.7 * my, "2") },
                new ConstructionStage("descarga") { Loads = Moment(-1.3 * my, "3") },
            },
            stepsPerStage: 14, layeredSections: sections);
        var loaded = staged[1].Displacements[nodes[n, 0].Id].Ry;
        var residual = staged[2].Displacements[nodes[n, 0].Id].Ry;
        var elastic = 1.3 * my * length / (e * width * t * t * t / 12);
        _out.WriteLine($"giro numa etapa {single.Displacements[nodes[n, 0].Id].Ry:F5}; em duas {loaded:F5}; residual {residual:F5} (θ − ML/EI = {loaded - Math.Sign(loaded) * elastic:F5})");
        Near(single.Displacements[nodes[n, 0].Id].Ry, loaded, relative: 1e-4);
        Near(loaded - Math.Sign(loaded) * elastic, residual, relative: 2e-3);
    }

    /// <summary>
    /// Chapa em balanço fletida no próprio plano por um binário na ponta (achado da comparação com o OpenSees): com o
    /// momento constante, o giro da ponta é κ·L, e a seção retangular elastoplástica tem M = Mp·(1 − (κy/κ)²/3)
    /// (Horne, Plastic Theory of Structures, 2ª ed., seção 2.3; encruamento E/999 desprezível). A 0,95·Mp,
    /// κ = κy/√(3·0,05) e o giro é 0,0516 rad. Antes dos modos incompatíveis na parte em camadas, o giro trocava
    /// de sinal perto do colapso (rigidez negativa na flexão no plano) e a análise dizia ter convergido.
    /// </summary>
    [Fact]
    public void Chapa_fletida_no_plano_segue_o_momento_curvatura_plastico()
    {
        const int nz = 8, nx = 8 * nz;
        const double length = 1.6, h = 0.2, t = 0.01, e = 200e6, fy = 250e3;
        var model = new StructuralModel();
        var steel = new Material("aço", e, ShearModulus: e / 2.6);
        var n = new Node[nx + 1, nz + 1];
        var id = 0;
        for (var i = 0; i <= nx; i++)
        {
            for (var k = 0; k <= nz; k++)
            {
                n[i, k] = model.AddNode(++id, length * i / nx, 0, h * k / nz);
                if (i < nx || k == 0)
                {
                    model.AddSupport(new Support(n[i, k], new[] { i == 0, true, i == 0, true, i == 0, true }));
                }
            }
        }

        for (var i = 0; i < nx; i++)
        {
            for (var k = 0; k < nz; k++)
            {
                model.AddShell(new ShellElement(i * nz + k + 1, n[i, k], n[i + 1, k], n[i + 1, k + 1], n[i, k + 1], t, steel));
            }
        }

        var mp = fy * t * h * h / 4;
        var load = model.AddLoadCase(new LoadCase("M").Add(new NodalLoad(n[nx, 0], Fx: -0.95 * mp / h)).Add(new NodalLoad(n[nx, nz], Fx: 0.95 * mp / h)));
        model.AddRigidBody("ponta", Enumerable.Range(0, nz + 1).Select(k => n[nx, k]).ToArray());
        var sections = model.Shells.ToDictionary(s => s, _ => LayeredSection.Uniform(t, LayerMaterial.VonMises(e, 0.3, fy, e / 999), 5));
        var steps = LayeredShellAnalysis.Run(model, load, sections, new LayeredShellOptions { Steps = 19 });

        var rotations = steps.Select(s => s.Displacements[n[nx, 0].Id].Ry).ToList();
        Assert.All(rotations.Zip(rotations.Skip(1)), pair => Assert.True(pair.Second > pair.First, "o giro cresce com o momento"));
        var kappaY = (2.0 / 3 * mp) / (e * t * h * h * h / 12);
        var expected = kappaY / Math.Sqrt(3 * 0.05) * length;
        _out.WriteLine($"giro {rotations[^1]:E4} (fechado {expected:E4})");
        Near(expected, rotations[^1], relative: 0.03);
    }
}
