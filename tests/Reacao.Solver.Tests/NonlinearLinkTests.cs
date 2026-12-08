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
        // A estaca é quase rígida (E·I/L³ ~ 10¹² contra molas ~ 1): o Newton para no piso de arredondamento 10⁻¹³·K·q
        // (~3·10⁻³ kN aqui), então a soma das molas confere com a carga em 10⁻⁶, não além.
        Near(0.97 * ultimate, below[^1].Links.Sum(l => l.Force), relative: 1e-6);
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

    /// <summary>
    /// Isolador de pêndulo com atrito nas duas direções e com a força normal do instante. (1) Massa empurrada na
    /// horizontal a 30°: desliza na direção da força, d = (H − μ·W)·R/W. (2) Pórtico rígido de largura b e altura h
    /// sobre dois isoladores, com força horizontal H no topo: o tombamento muda as normais para W/2 ∓ H·h/b, e a
    /// força horizontal de cada isolador é N·(d/R + μ) — proporcional à sua normal —, com o mesmo d do caso anterior
    /// (Zayas e Low, 1990; estática do corpo rígido). (3) Sem atrito, a partir do equilíbrio sob o peso, a massa
    /// oscila com T = 2π·√(R/g) e pico 2·F·R/W.
    /// </summary>
    [Fact]
    public void Isolador_de_pendulo_biaxial_com_normal_variavel()
    {
        const double weight = 1000, radius = 2.0, mu = 0.05, push = 110, gravity = 9.80665;
        var slide = (push - mu * weight) * radius / weight;

        // (1) Duas direções.
        var space = new StructuralModel();
        var anchor = space.AddNode(1, 0, 0, 0);
        var mass = space.AddNode(2, 2, 0, 0);
        space.AddMember(new Member(1, anchor, mass, PlaneSection, new Material("fio", 1e-6), MemberBehavior.Truss));
        space.AddSupport(Support.Pinned(anchor));
        double cos = Math.Cos(Math.PI / 6), sin = Math.Sin(Math.PI / 6);
        var oblique = NonlinearLinkAnalysis.RunStatic(
            space,
            new LoadCase("W + H").Add(new NodalLoad(mass, Fx: push * cos, Fy: push * sin, Fz: -weight)),
            Array.Empty<NonlinearLink>(),
            steps: 5,
            isolators: new[] { new FrictionPendulumIsolator(mass, null, radius, mu, 1e6, 1e8) })[^1];
        Near(slide * cos, oblique.State.Displacement(2).Ux, relative: 1e-3);
        Near(slide * sin, oblique.State.Displacement(2).Uy, relative: 1e-3);
        Near(weight, oblique.Isolators[0].Normal, relative: 1e-9);
        Near(push * cos, oblique.Isolators[0].Fx, relative: 1e-8);

        // (2) Tombamento.
        const double width = 4, height = 6;
        var frame = StructuralModel.Plane();
        var far = frame.AddPlaneNode(1, -10, 0);
        var a = frame.AddPlaneNode(2, 0, 0);
        var b = frame.AddPlaneNode(3, width, 0);
        var top = frame.AddPlaneNode(4, width / 2, height);
        frame.AddMember(new Member(1, far, a, PlaneSection, new Material("fio", 1e-6), MemberBehavior.Truss));
        var rigid = new Material("rígido", 1e4 * E);
        frame.AddMember(new Member(2, a, b, PlaneSection, rigid));
        frame.AddMember(new Member(3, a, top, PlaneSection, rigid));
        frame.AddMember(new Member(4, b, top, PlaneSection, rigid));
        frame.AddSupport(Support.Pinned(far));
        var rocking = NonlinearLinkAnalysis.RunStatic(
            frame,
            new LoadCase("W + H").Add(new NodalLoad(top, Fx: push, Fz: -weight)),
            Array.Empty<NonlinearLink>(),
            steps: 5,
            isolators: new[]
            {
                new FrictionPendulumIsolator(a, null, radius, mu, 1e6, 1e9),
                new FrictionPendulumIsolator(b, null, radius, mu, 1e6, 1e9),
            })[^1];
        double na = weight / 2 - push * height / width, nb = weight / 2 + push * height / width;
        _out.WriteLine($"normais {rocking.Isolators[0].Normal:F2} e {rocking.Isolators[1].Normal:F2} ({na:F2} e {nb:F2}); forças horizontais {rocking.Isolators[0].Fx:F3} e {rocking.Isolators[1].Fx:F3}; d = {rocking.Isolators[0].Dx:F5} ({slide:F5})");
        Near(na, rocking.Isolators[0].Normal, relative: 1e-5);
        Near(nb, rocking.Isolators[1].Normal, relative: 1e-5);
        Near(slide, rocking.Isolators[0].Dx, relative: 1e-3);
        Near(na * (slide / radius + mu), rocking.Isolators[0].Fx, relative: 1e-3);
        Near(nb * (slide / radius + mu), rocking.Isolators[1].Fx, relative: 1e-3);
        Near(push, rocking.Isolators[0].Fx + rocking.Isolators[1].Fx, relative: 1e-8);

        // (2b) Atrito que cai com a pressão: μ·(N/N_ref)^(−n) em cada isolador, com as normais do tombamento.
        const double exponent = 0.2;
        double mua = mu * Math.Pow(na / (weight / 2), -exponent), mub = mu * Math.Pow(nb / (weight / 2), -exponent);
        var slidePressure = (push - mua * na - mub * nb) * radius / weight;
        var pressure = NonlinearLinkAnalysis.RunStatic(
            frame,
            new LoadCase("W + H").Add(new NodalLoad(top, Fx: push, Fz: -weight)),
            Array.Empty<NonlinearLink>(),
            steps: 5,
            isolators: new[]
            {
                new FrictionPendulumIsolator(a, null, radius, mu, 1e6, 1e9) { PressureExponent = exponent, ReferenceNormal = weight / 2 },
                new FrictionPendulumIsolator(b, null, radius, mu, 1e6, 1e9) { PressureExponent = exponent, ReferenceNormal = weight / 2 },
            })[^1];
        _out.WriteLine($"atrito com a pressão: {pressure.Iterations} iterações no último passo");
        Assert.True(pressure.Iterations <= 4);
        Near(slidePressure, pressure.Isolators[0].Dx, relative: 1e-3);
        Near(na * (slidePressure / radius + mua), pressure.Isolators[0].Fx, relative: 1e-3);
        Near(nb * (slidePressure / radius + mub), pressure.Isolators[1].Fx, relative: 1e-3);

        // (3) Dinâmica a partir do peso.
        var pendulum = StructuralModel.Plane();
        var p1 = pendulum.AddPlaneNode(1, 0, 0);
        var p2 = pendulum.AddPlaneNode(2, 2, 0);
        pendulum.AddMember(new Member(1, p1, p2, PlaneSection, new Material("fio", 1e-6), MemberBehavior.Truss));
        pendulum.AddSupport(Support.Pinned(p1));
        var period = 2 * Math.PI * Math.Sqrt(radius / gravity);
        var history = NonlinearLinkAnalysis.RunTimeHistory(
            pendulum,
            new TimeHistoryOptions { TimeStep = period / 2000, Duration = 1.25 * period, Load = new LoadCase("F").Add(new NodalLoad(p2, Fx: 10)) },
            Array.Empty<NonlinearLink>(),
            new ModalOptions { NodalMasses = new[] { new NodalMass(p2, weight / gravity) }, MaterialMass = false },
            initialLoad: new LoadCase("W").Add(new NodalLoad(p2, Fz: -weight)),
            isolators: new[] { new FrictionPendulumIsolator(p2, null, radius, 0, 1e6, 1e8) });
        var u = history.Displacement(p2, 0);
        Near(2 * 10 * radius / weight, u.Max(), relative: 1e-3);
        Near(period / 2, history.Times[Array.IndexOf(u, u.Max())], relative: 5e-3);
        Near(weight, history.IsolatorStates[0][^1].Normal, relative: 1e-6);
    }

    /// <summary>
    /// Mola com degradação de resistência em paralelo com uma barra elástica, sob carga crescente: no trecho que
    /// desliza, a força da mola é Fy(p) = Fy0·[ρ + (1 − ρ)·e^(−p/δ)] com k·(u − p) = Fy(p), e o equilíbrio é
    /// K·u + Fy(p) = F (solução por bissecção no teste). O resultado não depende do número de passos.
    /// </summary>
    [Fact]
    public void Mola_com_degradacao_de_resistencia()
    {
        const double length = 2, kLink = 4000, fy0 = 80, rho = 0.4, decay = 0.2, load = 150;
        var bar = E * A / length * 1e-3; // barra de rigidez moderada, para o conjunto continuar estável no amolecimento
        var model = StructuralModel.Plane();
        var n1 = model.AddPlaneNode(1, 0, 0);
        var n2 = model.AddPlaneNode(2, length, 0);
        model.AddMember(new Member(1, n1, n2, PlaneSection, new Material("barra", E * 1e-3), MemberBehavior.Truss));
        model.AddSupport(Support.Pinned(n1));
        model.AddSupport(Support.RollerZ(n2));
        var links = new[] { new NonlinearLink(n1, n2, X, LinkLaw.Degrading(kLink, fy0, rho, decay)) };
        double Strength(double p) => fy0 * (rho + (1 - rho) * Math.Exp(-p / decay));

        // Equilíbrio no fim: K·u + Fy(p) = F e k·(u − p) = Fy(p).
        double lo = 0, hi = 1;
        for (var i = 0; i < 200; i++)
        {
            var p = 0.5 * (lo + hi);
            var u = p + Strength(p) / kLink;
            if (bar * u + Strength(p) < load)
            {
                lo = p;
            }
            else
            {
                hi = p;
            }
        }

        var plastic = 0.5 * (lo + hi);
        var expected = plastic + Strength(plastic) / kLink;
        var steps = NonlinearLinkAnalysis.RunStatic(model, new LoadCase("F").Add(new NodalLoad(n2, Fx: load)), links, steps: 30);
        _out.WriteLine($"u = {steps[^1].State.Displacement(2).Ux:E5} ({expected:E5}); força na mola {steps[^1].Links[0].Force:F3} (Fy(p) = {Strength(plastic):F3}; inicial {fy0})");
        Near(expected, steps[^1].State.Displacement(2).Ux, relative: 1e-6);
        Near(Strength(plastic), steps[^1].Links[0].Force, relative: 1e-6);
        Assert.True(steps[^1].Links[0].Force < 0.9 * fy0);
        // Com metade dos passos o resultado é o mesmo: a degradação é resolvida dentro do passo.
        var coarse = NonlinearLinkAnalysis.RunStatic(model, new LoadCase("F").Add(new NodalLoad(n2, Fx: load)), links, steps: 15);
        Near(steps[^1].State.Displacement(2).Ux, coarse[^1].State.Displacement(2).Ux, relative: 1e-7);
    }

    /// <summary>
    /// Degradação em carregamento cíclico (mola em paralelo com barra elástica). Depois de deslizar até p1, a
    /// descarga é elástica em torno de p1: com a carga zerada, u = k·p1/(K + k). Recarregando além do pico anterior,
    /// o estado é o mesmo do carregamento direto até a nova carga. Invertendo a carga, a mola desliza no outro
    /// sentido com a resistência já gasta: K·u − Fy(p + Δ) = −F e k·(u − (p − Δ)) = −Fy(p + Δ) (bissecção no teste).
    /// Com degradação de rigidez, a descarga segue com K + k(p), e não com K + k0.
    /// </summary>
    [Fact]
    public void Degradacao_em_carregamento_ciclico()
    {
        const double length = 2, kLink = 4000, fy0 = 80, rho = 0.4, decay = 0.2, load = 150;
        var bar = E * A / length * 1e-3;
        var model = StructuralModel.Plane();
        var n1 = model.AddPlaneNode(1, 0, 0);
        var n2 = model.AddPlaneNode(2, length, 0);
        model.AddMember(new Member(1, n1, n2, PlaneSection, new Material("barra", E * 1e-3), MemberBehavior.Truss));
        model.AddSupport(Support.Pinned(n1));
        model.AddSupport(Support.RollerZ(n2));
        double Strength(double p) => fy0 * (rho + (1 - rho) * Math.Exp(-p / decay));
        static double Root(Func<double, double> f, double lo, double hi)
        {
            // f decrescente... ou crescente: a bissecção só precisa da troca de sinal.
            var rising = f(hi) > f(lo);
            for (var i = 0; i < 200; i++)
            {
                var mid = 0.5 * (lo + hi);
                if ((f(mid) < 0) == rising)
                {
                    lo = mid;
                }
                else
                {
                    hi = mid;
                }
            }

            return 0.5 * (lo + hi);
        }

        double Monotonic(double force) => Root(p => bar * (p + Strength(p) / kLink) + Strength(p) - force, 0, 1);
        var p1 = Monotonic(load);
        var p3 = Monotonic(1.2 * load);
        var slip = Root(d => bar * (p3 - d - Strength(p3 + d) / kLink) - Strength(p3 + d) + load, 0, 1);

        const int steps = 20;
        var cyclic = NonlinearLinkAnalysis.RunStatic(
            model, new LoadCase("F").Add(new NodalLoad(n2, Fx: load)),
            new[] { new NonlinearLink(n1, n2, X, LinkLaw.Degrading(kLink, fy0, rho, decay)) },
            steps: steps, path: new[] { 1.0, 0.0, 1.2, -1.0 });
        double U(int leg) => cyclic[leg * steps - 1].State.Displacement(2).Ux;
        double F(int leg) => cyclic[leg * steps - 1].Links[0].Force;
        _out.WriteLine($"u: {U(1):F5}; {U(2):F5}; {U(3):F5}; {U(4):F5} — força da mola: {F(1):F2}; {F(2):F2}; {F(3):F2}; {F(4):F2}");
        Near(p1 + Strength(p1) / kLink, U(1), relative: 1e-6);
        Near(kLink * p1 / (bar + kLink), U(2), relative: 1e-6);
        Near(p3 + Strength(p3) / kLink, U(3), relative: 1e-6);
        Near(Strength(p3), F(3), relative: 1e-6);
        Near(p3 - slip - Strength(p3 + slip) / kLink, U(4), relative: 1e-6);
        Near(-Strength(p3 + slip), F(4), relative: 1e-6);
        Assert.True(Math.Abs(F(4)) < F(3));

        // Degradação de rigidez: inclinação da descarga.
        const double stiffnessRatio = 0.5;
        var soft = NonlinearLinkAnalysis.RunStatic(
            model, new LoadCase("F").Add(new NodalLoad(n2, Fx: load)),
            new[] { new NonlinearLink(n1, n2, X, LinkLaw.Degrading(kLink, fy0, rho, decay, stiffnessRatio)) },
            steps: 30, path: new[] { 1.0, 0.9 });
        var cumulative = -decay * Math.Log((soft[29].Links[0].Force / fy0 - rho) / (1 - rho));
        var degraded = kLink * (stiffnessRatio + (1 - stiffnessRatio) * Math.Exp(-cumulative / decay));
        var slope = 0.1 * load / (soft[29].State.Displacement(2).Ux - soft[^1].State.Displacement(2).Ux);
        _out.WriteLine($"inclinação da descarga: {slope:F1} (K + k(p) = {bar + degraded:F1}; K + k0 = {bar + kLink:F1})");
        Near(bar + degraded, slope, relative: 1e-6);
    }

    /// <summary>
    /// Isolador com atrito que varia com a velocidade, μ(v) = μ_rápido − (μ_rápido − μ_lento)·e^(−a·|v|)
    /// (Constantinou, Mokha e Reinhorn, 1990). Empurrado devagar (estática), vale o atrito lento:
    /// d = (H − μ_lento·W)·R/W. Com força aplicada de repente, o movimento é o da equação
    /// m·ü = F − μ(u̇)·W − W/R·u, integrada no teste por Runge-Kutta de 4ª ordem.
    /// </summary>
    [Fact]
    public void Isolador_com_atrito_dependente_da_velocidade()
    {
        const double weight = 1000, radius = 2.0, fast = 0.10, slow = 0.03, rate = 20, gravity = 9.80665, force = 300, duration = 0.5;
        var model = StructuralModel.Plane();
        var p1 = model.AddPlaneNode(1, 0, 0);
        var p2 = model.AddPlaneNode(2, 2, 0);
        model.AddMember(new Member(1, p1, p2, PlaneSection, new Material("fio", 1e-6), MemberBehavior.Truss));
        model.AddSupport(Support.Pinned(p1));
        var isolators = new[] { new FrictionPendulumIsolator(p2, null, radius, fast, 1e7, 1e8) { SlowFriction = slow, RateParameter = rate } };

        var pushed = NonlinearLinkAnalysis.RunStatic(
            model, new LoadCase("W + H").Add(new NodalLoad(p2, Fx: 110, Fz: -weight)), Array.Empty<NonlinearLink>(), steps: 5, isolators: isolators)[^1];
        Near((110 - slow * weight) * radius / weight, pushed.State.Displacement(2).Ux, relative: 1e-3);

        var mass = weight / gravity;
        const double dt = 1e-3;
        var history = NonlinearLinkAnalysis.RunTimeHistory(
            model,
            new TimeHistoryOptions { TimeStep = dt, Duration = duration, Load = new LoadCase("F").Add(new NodalLoad(p2, Fx: force)) },
            Array.Empty<NonlinearLink>(),
            new ModalOptions { NodalMasses = new[] { new NodalMass(p2, mass) }, MaterialMass = false },
            initialLoad: new LoadCase("W").Add(new NodalLoad(p2, Fz: -weight)),
            isolators: isolators);

        // Referência: Runge-Kutta com passo dez vezes menor (movimento sempre no mesmo sentido).
        double Acceleration(double u, double v) => (force - (fast - (fast - slow) * Math.Exp(-rate * Math.Abs(v))) * weight - weight / radius * u) / mass;
        double x = 0, speed = 0;
        const double h = dt / 10;
        for (var i = 0; i < (int)Math.Round(duration / h); i++)
        {
            double k1x = speed, k1v = Acceleration(x, speed);
            double k2x = speed + h / 2 * k1v, k2v = Acceleration(x + h / 2 * k1x, speed + h / 2 * k1v);
            double k3x = speed + h / 2 * k2v, k3v = Acceleration(x + h / 2 * k2x, speed + h / 2 * k2v);
            double k4x = speed + h * k3v, k4v = Acceleration(x + h * k3x, speed + h * k3v);
            x += h / 6 * (k1x + 2 * k2x + 2 * k3x + k4x);
            speed += h / 6 * (k1v + 2 * k2v + 2 * k3v + k4v);
        }

        var u = history.Displacement(p2, 0);
        // Com atrito constante igual ao rápido ou ao lento o deslocamento seria bem diferente.
        _out.WriteLine($"u(0,5 s) = {u[^1]:F5} (Runge-Kutta {x:F5}); {history.Iterations} iterações em {history.Times.Count - 1} instantes");
        Near(x, u[^1], relative: 5e-3);
        // Com a derivada dμ/dv na tangente o Newton gasta menos iterações (eram 1888 sem ela).
        Assert.True(history.Iterations <= 1810);
    }
}
