using Reacao.Core.Model;
using Xunit;
using Xunit.Abstractions;
using static Reacao.Solver.Tests.TestModels;

namespace Reacao.Solver.Tests;

/// <summary>
/// Elementos de ligação não lineares (folga, gancho, mola por pontos, amortecedor, mola elastoplástica, isolador de
/// pêndulo com atrito) na análise estática e no histórico no tempo, contra soluções fechadas. Os Exemplos 19 e 20 do
/// manual antigo do SAP2000 (choque entre pórticos e isolamento de base) são "sample only", sem valores para
/// comparação, e por isso não foram reproduzidos.
/// </summary>
public class NonlinearLinkTests
{
    private readonly ITestOutputHelper _out;

    public NonlinearLinkTests(ITestOutputHelper output) => _out = output;

    private static readonly Vector3 X = new(1, 0, 0);
    private static readonly Vector3 Z = new(0, 0, 1);

    /// <summary>Oscilador de um grau de liberdade: barra de rigidez k = EA/L com a massa m no nó livre (direção X).</summary>
    private static (StructuralModel Model, Node Mass, double Stiffness, ModalOptions Options) Oscillator(double mass)
    {
        var model = StructuralModel.Plane();
        var n1 = model.AddPlaneNode(1, 0, 0);
        var n2 = model.AddPlaneNode(2, 2, 0);
        model.AddMember(Truss(1, n1, n2));
        model.AddSupport(Support.Pinned(n1));
        model.AddSupport(Support.RollerZ(n2));
        return (model, n2, EA / 2, new ModalOptions { NodalMasses = new[] { new NodalMass(n2, mass) }, MaterialMass = false });
    }

    /// <summary>
    /// Folga: balanço com carga na ponta e batente elástico a uma distância g abaixo dela. Até fechar a folga a flecha
    /// é P·L³/(3·E·I); depois, a carga excedente divide-se entre a viga e o batente.
    /// </summary>
    [Fact]
    public void Folga_em_balanco_com_batente()
    {
        const double length = 3, gap = 0.004, p = 60;
        var model = StructuralModel.Plane();
        var n1 = model.AddPlaneNode(1, 0, 0);
        var n2 = model.AddPlaneNode(2, length, 0);
        model.AddMember(Frame(1, n1, n2));
        model.AddSupport(Support.Fixed(n1));
        var kb = 3 * EI / Math.Pow(length, 3);
        var ks = 2.5 * kb;
        var links = new[] { new NonlinearLink(n2, null, Z, LinkLaw.Gap(ks, gap)) };
        var steps = NonlinearLinkAnalysis.RunStatic(model, new LoadCase("P").Add(new NodalLoad(n2, Fz: -p)), links, steps: 8);
        Assert.True(kb * gap < p && kb * gap > p / 8);
        foreach (var step in steps)
        {
            var load = step.LoadFactor * p;
            var expected = load <= kb * gap ? load / kb : gap + (load - kb * gap) / (kb + ks);
            Near(-expected, step.State.Displacement(2).Uz, relative: 1e-9);
            Near(load <= kb * gap ? 0 : -ks * (expected - gap), step.Links[0].Force, relative: 1e-9, absolute: 1e-9);
        }

        // Reação do engaste: a carga menos a parcela do batente.
        var last = steps[^1];
        Near(p + last.Links[0].Force, last.State.Reaction(1).Fz, relative: 1e-9);

        // Gancho: a mesma viga puxada para cima por um tirante com folga dá o resultado espelhado.
        var hook = new[] { new NonlinearLink(n2, null, Z, LinkLaw.Hook(ks, gap)) };
        var up = NonlinearLinkAnalysis.RunStatic(model, new LoadCase("P").Add(new NodalLoad(n2, Fz: p)), hook, steps: 4)[^1];
        Near(-last.State.Displacement(2).Uz, up.State.Displacement(2).Uz, relative: 1e-9);
    }

    /// <summary>
    /// Curva p-y em estaca curta e rígida (cabeça livre) em solo com resistência lateral última constante pu: a carga
    /// de ruptura é Hu = pu·L·(√2 − 1), com o ponto de giro a L/√2 (Broms, "Lateral resistance of piles in cohesive
    /// soils", ASCE, 1964, mecanismo de estaca curta com resistência uniforme). As molas são elastoplásticas por
    /// pontos; a análise converge abaixo de Hu e acusa o mecanismo acima.
    /// </summary>
    [Fact]
    public void Estaca_rigida_com_curvas_p_y()
    {
        const double length = 8, pu = 30;
        const int n = 40;
        var model = StructuralModel.Plane();
        var stiff = new Material("rígido", 200e6);
        var section = Section.Plane("estaca", 1.0, 10.0);
        var nodes = Enumerable.Range(0, n + 1).Select(i => model.AddPlaneNode(i + 1, 0, -length * i / n)).ToArray();
        for (var i = 0; i < n; i++)
        {
            model.AddMember(new Member(i + 1, nodes[i], nodes[i + 1], section, stiff));
        }

        model.AddSupport(new Support(nodes[^1], new[] { false, false, true, false, false, false }));
        var links = nodes.Select((node, i) =>
        {
            var tributary = length / n * (i == 0 || i == n ? 0.5 : 1.0);
            return new NonlinearLink(node, null, X, LinkLaw.MultiLinear(new[] { (0.002, pu * tributary), (1.0, pu * tributary) }));
        }).ToArray();
        var ultimate = pu * length * (Math.Sqrt(2) - 1);
        var below = NonlinearLinkAnalysis.RunStatic(model, new LoadCase("H").Add(new NodalLoad(nodes[0], Fx: 0.97 * ultimate)), links, steps: 20);
        // Perto da ruptura quase todas as molas estão no patamar e o giro fica em torno de L/√2.
        var pivot = nodes.Zip(nodes.Skip(1)).First(pair => below[^1].State.Displacement(pair.First.Id).Ux * below[^1].State.Displacement(pair.Second.Id).Ux < 0);
        _out.WriteLine($"giro entre z = {pivot.First.Z:F2} e {pivot.Second.Z:F2} (teoria {-length / Math.Sqrt(2):F2}); topo {below[^1].State.Displacement(1).Ux:E3}");
        Assert.InRange(-length / Math.Sqrt(2), pivot.Second.Z - 0.3, pivot.First.Z + 0.3);
        Near(0.97 * ultimate, below[^1].Links.Sum(l => l.Force), relative: 1e-7);
        Assert.Throws<InvalidOperationException>(() => NonlinearLinkAnalysis.RunStatic(
            model, new LoadCase("H").Add(new NodalLoad(nodes[0], Fx: 1.03 * ultimate)), links, steps: 20));
    }

    /// <summary>
    /// Amortecedor viscoso linear num oscilador com força constante aplicada de repente:
    /// u(t) = (F/k)·[1 − e^(−ζωt)·(cos ω_d·t + ζ/√(1 − ζ²)·sen ω_d·t)] (Chopra, Dynamics of Structures, 4ª ed., cap. 4,
    /// resposta ao degrau). O amortecedor entra como ligação não linear com expoente 1.
    /// </summary>
    [Fact]
    public void Amortecedor_viscoso_resposta_ao_degrau()
    {
        const double mass = 50, zeta = 0.1, force = 100;
        var (model, node, k, options) = Oscillator(mass);
        var omega = Math.Sqrt(k / mass);
        var period = 2 * Math.PI / omega;
        var c = 2 * zeta * mass * omega;
        var links = new[] { new NonlinearLink(node, null, X, LinkLaw.Damper(c)) };
        var history = NonlinearLinkAnalysis.RunTimeHistory(
            model,
            new TimeHistoryOptions { TimeStep = period / 400, Duration = 3 * period, Load = new LoadCase("F").Add(new NodalLoad(node, Fx: force)) },
            links,
            options);
        var u = history.Displacement(node, 0);
        var wd = omega * Math.Sqrt(1 - zeta * zeta);
        foreach (var i in new[] { 100, 200, 500, 900, 1200 })
        {
            var t = history.Times[i];
            var exact = force / k * (1 - Math.Exp(-zeta * omega * t) * (Math.Cos(wd * t) + zeta / Math.Sqrt(1 - zeta * zeta) * Math.Sin(wd * t)));
            Near(exact, u[i], relative: 2e-3, absolute: 2e-4 * force / k);
        }

        // Amortecedor não linear (α = 0,5): dissipa energia, e o pico fica abaixo do pico sem amortecimento (2·F/k).
        var nonlinear = NonlinearLinkAnalysis.RunTimeHistory(
            model,
            new TimeHistoryOptions { TimeStep = period / 400, Duration = 3 * period, Load = new LoadCase("F").Add(new NodalLoad(node, Fx: force)) },
            new[] { new NonlinearLink(node, null, X, LinkLaw.Damper(c * 0.05, 0.5)) },
            options);
        var peak = nonlinear.Displacement(node, 0).Max();
        Assert.InRange(peak, 1.2 * force / k, 1.999 * force / k);
    }

    /// <summary>
    /// Oscilador elastoplástico perfeito com força constante F aplicada de repente, Ry/2 &lt; F &lt; Ry. Pelo balanço de
    /// energia, o deslocamento máximo é u_m = Ry·u_y/(2·(Ry − F)) (Biggs, Introduction to Structural Dynamics, cap. 2,
    /// sistema elastoplástico sob carga constante). A mola elastoplástica é a ligação; a barra do oscilador é muito
    /// flexível e fica em paralelo.
    /// </summary>
    [Fact]
    public void Oscilador_elastoplastico_sob_degrau()
    {
        const double mass = 20, ky = 4000, ry = 80, force = 60;
        var model = StructuralModel.Plane();
        var n1 = model.AddPlaneNode(1, 0, 0);
        var n2 = model.AddPlaneNode(2, 2, 0);
        // Barra de rigidez desprezível, só para o nó pertencer à estrutura.
        model.AddMember(new Member(1, n1, n2, PlaneSection, new Material("fio", 1e-6), MemberBehavior.Truss));
        model.AddSupport(Support.Pinned(n1));
        model.AddSupport(Support.RollerZ(n2));
        var options = new ModalOptions { NodalMasses = new[] { new NodalMass(n2, mass) }, MaterialMass = false };
        var period = 2 * Math.PI / Math.Sqrt(ky / mass);
        var history = NonlinearLinkAnalysis.RunTimeHistory(
            model,
            new TimeHistoryOptions { TimeStep = period / 2000, Duration = 2.5 * period, Load = new LoadCase("F").Add(new NodalLoad(n2, Fx: force)) },
            new[] { new NonlinearLink(n1, n2, X, LinkLaw.Plastic(ky, ry)) },
            options);
        var u = history.Displacement(n2, 0);
        var expected = ry * (ry / ky) / (2 * (ry - force));
        _out.WriteLine($"u máx = {u.Max():E5} (energia {expected:E5}); força máx na mola {history.LinkForces[0].Max():F3} (Ry = {ry})");
        Near(expected, u.Max(), relative: 2e-3);
        Near(ry, history.LinkForces[0].Max(), relative: 1e-9);
        // Depois do pico a resposta é elástica em torno do deslocamento residual: mínimo = máximo − 2·(Ry − F)/k.
        var after = u.Skip(Array.IndexOf(u, u.Max())).Min();
        Near(expected - 2 * (ry - force) / ky, after, relative: 5e-3);
    }

    /// <summary>
    /// Choque: massa empurrada por força constante contra um batente com folga g. No deslocamento máximo a energia
    /// cinética é nula: F·x = ½·k·x² + ½·k_g·(x − g)², equação do 2º grau em x.
    /// </summary>
    [Fact]
    public void Choque_contra_batente_com_folga()
    {
        const double mass = 30, force = 500;
        var (model, node, k, options) = Oscillator(mass);
        var gap = 0.8 * force / k;
        var kg = 6 * k;
        var period = 2 * Math.PI / Math.Sqrt(k / mass);
        // O batente fica do lado +X: alongamento positivo, lei de gancho no nó em relação ao terreno.
        var history = NonlinearLinkAnalysis.RunTimeHistory(
            model,
            new TimeHistoryOptions { TimeStep = period / 4000, Duration = period, Load = new LoadCase("F").Add(new NodalLoad(node, Fx: force)) },
            new[] { new NonlinearLink(node, null, X, LinkLaw.Hook(kg, gap)) },
            options);
        // (k + kg)·x² − 2·(F + kg·g)·x + kg·g² = 0.
        double a = k + kg, b = -2 * (force + kg * gap), c = kg * gap * gap;
        var expected = (-b + Math.Sqrt(b * b - 4 * a * c)) / (2 * a);
        var u = history.Displacement(node, 0);
        _out.WriteLine($"x máx = {u.Max():E5} (energia {expected:E5}); sem batente seria {2 * force / k:E5}");
        Near(expected, u.Max(), relative: 1e-3);
        Near(kg * (expected - gap), history.LinkForces[0].Max(), relative: 5e-3);
    }

    /// <summary>
    /// Isolador de pêndulo com atrito (Zayas e Low, 1990): empurrado devagar, a força é μ·W + W/R·d; sem atrito, a
    /// massa oscila com o período do pêndulo, T = 2π·√(R/g), qualquer que seja a massa.
    /// </summary>
    [Fact]
    public void Isolador_de_pendulo_com_atrito()
    {
        const double weight = 1000, radius = 2.0, mu = 0.05, gravity = 9.80665;
        var model = StructuralModel.Plane();
        var n1 = model.AddPlaneNode(1, 0, 0);
        var n2 = model.AddPlaneNode(2, 2, 0);
        model.AddMember(new Member(1, n1, n2, PlaneSection, new Material("fio", 1e-6), MemberBehavior.Truss));
        model.AddSupport(Support.Pinned(n1));
        model.AddSupport(Support.RollerZ(n2));
        var isolator = new[] { new NonlinearLink(n2, null, X, LinkLaw.FrictionPendulum(weight, radius, mu, 1e6)) };
        const double push = 110;
        var steps = NonlinearLinkAnalysis.RunStatic(model, new LoadCase("H").Add(new NodalLoad(n2, Fx: push)), isolator, steps: 11);
        // Abaixo de μ·W = 50 quase não desliza; acima, d = (H − μ·W)·R/W.
        Assert.True(steps[3].State.Displacement(2).Ux < 1e-4);
        Near((push - mu * weight) * radius / weight, steps[^1].State.Displacement(2).Ux, relative: 1e-3);

        var free = new[] { new NonlinearLink(n2, null, X, LinkLaw.FrictionPendulum(weight, radius, 0, 1e6)) };
        var period = 2 * Math.PI * Math.Sqrt(radius / gravity);
        var history = NonlinearLinkAnalysis.RunTimeHistory(
            model,
            new TimeHistoryOptions { TimeStep = period / 2000, Duration = 1.25 * period, Load = new LoadCase("F").Add(new NodalLoad(n2, Fx: 10)) },
            free,
            new ModalOptions { NodalMasses = new[] { new NodalMass(n2, weight / gravity) }, MaterialMass = false });
        var u = history.Displacement(n2, 0);
        // Degrau sem amortecimento: pico 2·F·R/W em t = T/2 e volta a zero em t = T.
        Near(2 * 10 * radius / weight, u.Max(), relative: 1e-3);
        Near(period / 2, history.Times[Array.IndexOf(u, u.Max())], relative: 5e-3);
        Assert.True(Math.Abs(u[2000]) < 1e-3 * u.Max());
    }

    /// <summary>
    /// Histórico não linear a partir do equilíbrio estático: oscilador elastoplástico já carregado por W (parado em
    /// u0 = W/k) recebe de repente a força F, com W + F &lt; Ry &lt; W + 2F. Pelo balanço de energia entre u0 e o pico,
    /// (W + F)·(u_m − u0) = (Ry² − W²)/(2k) + Ry·(u_m − u_y) (Biggs, Introduction to Structural Dynamics, cap. 2,
    /// sistema elastoplástico sob carga constante, com o estado inicial carregado). Sem a força dinâmica, a estrutura
    /// fica parada em u0.
    /// </summary>
    [Fact]
    public void Historico_nao_linear_a_partir_do_equilibrio_estatico()
    {
        const double mass = 20, ky = 4000, ry = 80, weight = 30, force = 40;
        var model = StructuralModel.Plane();
        var n1 = model.AddPlaneNode(1, 0, 0);
        var n2 = model.AddPlaneNode(2, 2, 0);
        model.AddMember(new Member(1, n1, n2, PlaneSection, new Material("fio", 1e-6), MemberBehavior.Truss));
        model.AddSupport(Support.Pinned(n1));
        model.AddSupport(Support.RollerZ(n2));
        var options = new ModalOptions { NodalMasses = new[] { new NodalMass(n2, mass) }, MaterialMass = false };
        var period = 2 * Math.PI / Math.Sqrt(ky / mass);
        var links = new[] { new NonlinearLink(n1, n2, X, LinkLaw.Plastic(ky, ry)) };
        var permanent = new LoadCase("W").Add(new NodalLoad(n2, Fx: weight));

        var rest = NonlinearLinkAnalysis.RunTimeHistory(
            model, new TimeHistoryOptions { TimeStep = period / 200, Duration = period }, links, options, initialLoad: permanent);
        var still = rest.Displacement(n2, 0);
        Near(weight / ky, still[0], relative: 1e-9);
        Near(weight / ky, still[^1], relative: 1e-9);
        Near(weight, rest.LinkForces[0][^1], relative: 1e-9);

        var history = NonlinearLinkAnalysis.RunTimeHistory(
            model,
            new TimeHistoryOptions { TimeStep = period / 2000, Duration = 2.5 * period, Load = new LoadCase("F").Add(new NodalLoad(n2, Fx: force)) },
            links,
            options,
            initialLoad: permanent);
        var u = history.Displacement(n2, 0);
        var expected = (weight * weight / 2 + force * weight - ry * ry / 2) / (ky * (weight + force - ry));
        Near(weight / ky, u[0], relative: 1e-9);
        Near(expected, u.Max(), relative: 2e-3);
        Near(ry, history.LinkForces[0].Max(), relative: 1e-9);
    }
}
