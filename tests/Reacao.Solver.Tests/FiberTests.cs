using Reacao.Core.Model;
using Xunit;
using Xunit.Abstractions;
using static Reacao.Solver.Tests.TestModels;

namespace Reacao.Solver.Tests;

/// <summary>Seções de fibras e plasticidade distribuída em pórticos planos, contra soluções fechadas.</summary>
public class FiberTests
{
    private readonly ITestOutputHelper _out;

    public FiberTests(ITestOutputHelper output) => _out = output;

    private const double Es = 200e6, Fy = 250e3, B = 0.1, H = 0.3;

    private static FiberSection Steel(int layers = 200) => FiberSection.Rectangle(B, H, UniaxialMaterial.ElasticPlastic(Es, Fy), layers);

    /// <summary>
    /// Momento × curvatura da seção retangular elastoplástica: M/My = (3/2)·[1 − (κy/κ)²/3] para κ ≥ κy, com
    /// My = fy·b·h²/6 e Mp = 1,5·My (Hibbeler, Resistência dos Materiais, 7ª ed., seção 6.10, flexão inelástica).
    /// Com esforço normal, a seção totalmente plastificada resiste a Mp·[1 − (N/Ny)²] (Neal, The Plastic Methods of
    /// Structural Analysis, interação da seção retangular).
    /// </summary>
    [Fact]
    public void Momento_curvatura_da_secao_retangular_elastoplastica()
    {
        var section = Steel(400);
        var my = Fy * B * H * H / 6;
        var ky = 2 * Fy / (Es * H);
        Near(0.6 * my, section.Moment(0.6 * ky), relative: 1e-5);
        foreach (var ratio in new[] { 1.5, 2.0, 4.0, 10.0 })
        {
            Near(my * 1.5 * (1 - 1 / (3 * ratio * ratio)), section.Moment(ratio * ky), relative: 2e-5);
        }

        var ny = Fy * B * H;
        Near(1.5 * my * (1 - 0.4 * 0.4), section.Moment(400 * ky, -0.4 * ny), relative: 1e-3);
    }

    /// <summary>
    /// Seção de concreto armado (20 × 50, d = 45, As = 8 cm², parábola-retângulo com pico 0,85·fcd): o momento máximo
    /// do diagrama momento × curvatura confere com o cálculo do bloco parábola-retângulo no domínio 3 — resultante
    /// 0,8095·σ·b·x a 0,416·x da borda, x = As·fyd/(0,8095·σ·b) (ABNT NBR 6118:2014, itens 8.2.10.1 e 17.2.2;
    /// coeficientes 17/21 e 99/238 da integração da parábola-retângulo).
    /// </summary>
    [Fact]
    public void Momento_ultimo_de_secao_de_concreto_armado()
    {
        const double b = 0.2, h = 0.5, d = 0.45, steelArea = 8e-4, sigma = 0.85 * 25e3 / 1.4, fyd = 500e3 / 1.15;
        var concrete = UniaxialMaterial.Concrete(sigma);
        var section = FiberSection.Rectangle(b, h, concrete, 500)
            .With(new Fiber(-(d - h / 2), steelArea, UniaxialMaterial.ElasticPlastic(210e6, fyd)));
        var x = steelArea * fyd / (17.0 / 21 * sigma * b);
        var expected = steelArea * fyd * (d - 99.0 / 238 * x);
        var best = 0.0;
        for (var i = 1; i <= 400; i++)
        {
            var curvature = 0.0035 / x * i / 380;
            try
            {
                best = Math.Max(best, section.Moment(curvature));
            }
            catch (InvalidOperationException)
            {
                break;
            }
        }

        _out.WriteLine($"x = {x:F4} m; Mu = {best:F2} kN·m (bloco parábola-retângulo {expected:F2})");
        Near(expected, best, relative: 3e-3);
    }

    /// <summary>
    /// Com seções elásticas, a análise com fibras reproduz a análise linear (pórtico com carga lateral e distribuída).
    /// </summary>
    [Fact]
    public void Fibras_elasticas_reproduzem_a_analise_linear()
    {
        var model = StructuralModel.Plane();
        var n = new[] { model.AddPlaneNode(1, 0, 0), model.AddPlaneNode(2, 0, 3), model.AddPlaneNode(3, 5, 3.5), model.AddPlaneNode(4, 5, 0) };
        var mat = new Material("aço", Es);
        var sec = Section.Plane("retângulo", B * H, B * H * H * H / 12);
        var members = new[] { model.AddMember(new Member(1, n[0], n[1], sec, mat)), model.AddMember(new Member(2, n[1], n[2], sec, mat)), model.AddMember(new Member(3, n[3], n[2], sec, mat)) };
        model.AddSupport(Support.Fixed(n[0]));
        model.AddSupport(Support.Pinned(n[3]));
        var lc = new LoadCase("H + q").Add(new NodalLoad(n[1], Fx: 20, My: 5)).Add(new MemberUniformLoad(members[1], LoadDirection.GlobalZ, -8));
        var linear = LinearStaticAnalysis.Run(model, lc);
        var elastic = FiberSection.Rectangle(B, H, UniaxialMaterial.Elastic(Es), 2000);
        var fiber = FiberFrameAnalysis.Run(model, lc, members.ToDictionary(m => m, _ => elastic), new FiberFrameOptions { Steps = 1 })[^1];
        foreach (var node in n)
        {
            Near(linear.Displacement(node.Id).Ux, fiber.Displacements[node.Id].Ux, relative: 1e-5, absolute: 1e-10);
            Near(linear.Displacement(node.Id).Uz, fiber.Displacements[node.Id].Uz, relative: 1e-5, absolute: 1e-10);
            Near(linear.Displacement(node.Id).Ry, fiber.Displacements[node.Id].Ry, relative: 1e-5, absolute: 1e-10);
        }

        Near(linear.Reaction(1).My, fiber.Reactions[1].My, relative: 1e-5);
        Near(linear.Reaction(4).Fz, fiber.Reactions[4].Fz, relative: 1e-5);
    }

    /// <summary>
    /// Cargas de colapso com plasticidade distribuída (controle de deslocamento): balanço com força na ponta,
    /// Pu = Mp/L; viga biengastada com carga uniforme, qu = 16·Mp/L² (Neal, The Plastic Methods of Structural
    /// Analysis, 3ª ed., cap. 2). O início do escoamento acontece em Py = My/L.
    /// </summary>
    [Fact]
    public void Cargas_de_colapso_com_plasticidade_distribuida()
    {
        var mp = Fy * B * H * H / 4;
        var mat = new Material("aço", Es);
        var sec = Section.Plane("retângulo", B * H, B * H * H * H / 12);

        const double length = 3;
        var cantilever = StructuralModel.Plane();
        var a = cantilever.AddPlaneNode(1, 0, 0);
        var b = cantilever.AddPlaneNode(2, length, 0);
        var beam = cantilever.AddMember(new Member(1, a, b, sec, mat));
        cantilever.AddSupport(Support.Fixed(a));
        var steps = FiberFrameAnalysis.Run(
            cantilever,
            new LoadCase("P").Add(new NodalLoad(b, Fz: -1)),
            new Dictionary<Member, FiberSection> { [beam] = Steel() },
            new FiberFrameOptions { Divisions = 96, Steps = 30, ControlNode = b, ControlComponent = 2, TargetDisplacement = -0.5 });
        var elasticTip = Math.Pow(length, 3) / (3 * Es * B * H * H * H / 12);
        // Primeiro passo elástico: flecha = P·L³/3EI.
        Near(steps[0].LoadFactor * elasticTip, -steps[0].Displacements[2].Uz, relative: 1e-4);
        _out.WriteLine($"balanço: P = {steps[^1].LoadFactor:F3} (Mp/L = {mp / length:F3}); momento no engaste {steps[^1].Sections[1][0].M:F2} (Mp = {mp:F2})");
        Near(mp / length, steps[^1].LoadFactor, relative: 5e-3);
        Near(steps[^1].LoadFactor, steps[^1].Reactions[1].Fz, relative: 1e-6);

        const double span = 6;
        var fixedBeam = StructuralModel.Plane();
        var f1 = fixedBeam.AddPlaneNode(1, 0, 0);
        var f2 = fixedBeam.AddPlaneNode(2, span / 2, 0);
        var f3 = fixedBeam.AddPlaneNode(3, span, 0);
        var m1 = fixedBeam.AddMember(new Member(1, f1, f2, sec, mat));
        var m2 = fixedBeam.AddMember(new Member(2, f2, f3, sec, mat));
        fixedBeam.AddSupport(Support.Fixed(f1));
        fixedBeam.AddSupport(Support.Fixed(f3));
        var uniform = new LoadCase("q").Add(new MemberUniformLoad(m1, LoadDirection.GlobalZ, -1)).Add(new MemberUniformLoad(m2, LoadDirection.GlobalZ, -1));
        var collapse = FiberFrameAnalysis.Run(
            fixedBeam, uniform, new Dictionary<Member, FiberSection> { [m1] = Steel(), [m2] = Steel() },
            new FiberFrameOptions { Divisions = 96, Steps = 40, ControlNode = f2, ControlComponent = 2, TargetDisplacement = -0.4 });
        _out.WriteLine($"biengastada: q = {collapse[^1].LoadFactor:F3} (16·Mp/L² = {16 * mp / (span * span):F3})");
        Near(16 * mp / (span * span), collapse[^1].LoadFactor, relative: 0.01);
        Near(collapse[^1].LoadFactor * span, collapse[^1].Reactions[1].Fz + collapse[^1].Reactions[3].Fz, relative: 1e-6);
    }

    /// <summary>
    /// Leis com descarga. Aço com encruamento cinemático: depois de plastificar na tração, volta com o módulo E e
    /// plastifica na compressão quando a tensão cai 2·fy (efeito Bauschinger; Simo e Hughes, Computational
    /// Inelasticity, 1998, cap. 1). Concreto: descarrega com o módulo inicial, fica com deformação residual e
    /// recarrega pela mesma reta até a envoltória.
    /// </summary>
    [Fact]
    public void Leis_dos_materiais_com_descarga()
    {
        const double ratio = 0.02;
        var ey = Fy / Es;
        var steel = UniaxialMaterial.ElasticPlastic(Es, Fy, ratio);
        var top = Fy + ratio * Es * 2 * ey;
        var stresses = steel.StressHistory(new[] { 3 * ey, 2 * ey, ey, 0, -2 * ey });
        Near(top, stresses[0], relative: 1e-12);
        Near(top - Es * ey, stresses[1], relative: 1e-12);
        Near(top - 2 * Es * ey, stresses[2], relative: 1e-10, absolute: 1e-6);
        // De ε = ey em diante já está escoando na compressão: a tensão segue com o módulo de encruamento.
        Near(top - 2 * Fy - ratio * Es * ey, stresses[3], relative: 1e-10);
        Near(top - 2 * Fy - ratio * Es * 3 * ey, stresses[4], relative: 1e-10);

        var perfect = UniaxialMaterial.ElasticPlastic(Es, Fy).StressHistory(new[] { 4 * ey, 4 * ey - 0.5 * ey, 0, 5 * ey });
        Near(Fy, perfect[0], relative: 1e-12);
        Near(0.5 * Fy, perfect[1], relative: 1e-12);
        Near(-Fy, perfect[2], relative: 1e-12);
        Near(Fy, perfect[3], relative: 1e-12);

        const double fc = 20e3, peak = 0.002;
        var concrete = UniaxialMaterial.Concrete(fc);
        var initial = 2 * fc / peak;
        var envelope = -fc * (1 - 0.25);
        var residual = -0.001 - envelope / initial;
        var history = concrete.StressHistory(new[] { -0.001, -0.0008, residual / 2, 0.0005, -0.0009, -0.0015 });
        Near(envelope, history[0], relative: 1e-12);
        Near(envelope + initial * 0.0002, history[1], relative: 1e-12);
        Near(0, history[2], absolute: 1e-9);
        Near(0, history[3], absolute: 1e-9);
        Near(envelope + initial * 0.0001, history[4], relative: 1e-12);
        Near(-fc * (1 - 0.0625), history[5], relative: 1e-12);
    }

    /// <summary>
    /// Flexão oblíqua da seção retangular totalmente plastificada, sem esforço normal: com a linha neutra cortando
    /// os dois lados de altura h, m1 + (3/4)·m2² = 1, com m1 = M/(fy·b·h²/4) e m2 = M_lateral/(fy·h·b²/4) (integração
    /// direta do bloco de tensões; é a superfície de interação de Chen e Atsuta, Theory of Beam-Columns, vol. 2,
    /// para a seção retangular).
    /// </summary>
    [Theory]
    [InlineData(0.3)]
    [InlineData(1.0)]
    [InlineData(2.5)]
    public void Flexao_obliqua_da_secao_retangular_plastificada(double slope)
    {
        var section = FiberSection.Rectangle(B, H, UniaxialMaterial.ElasticPlastic(Es, Fy), 120, 120);
        // Linha neutra z = −(χ/κ)·y; inclinação t = slope·(h/b) limitada a cortar os lados verticais.
        var t = Math.Min(slope, 0.999) * H / B;
        const double curvature = 5.0;
        var (m, lateral) = section.Moments(curvature, t * curvature);
        var m1 = m / (Fy * B * H * H / 4);
        var m2 = lateral / (Fy * H * B * B / 4);
        _out.WriteLine($"inclinação {slope}: m1 = {m1:F4}, m2 = {m2:F4}; m1 + 0,75·m2² = {m1 + 0.75 * m2 * m2:F4}");
        Near(1 - t * t * B * B / (3 * H * H), m1, relative: 6e-3);
        Near(2.0 / 3 * t * B / H, Math.Abs(m2), relative: 6e-3);
        Near(1.0, m1 + 0.75 * m2 * m2, relative: 2e-3);
    }

    /// <summary>
    /// Carregamento cíclico num balanço elastoplástico: depois de formar a rótula (P = Mp/L), a descarga é elástica,
    /// com a rigidez 3·E·I/L³, e deixa flecha residual δ1 − Pu·L³/(3·E·I); invertendo o deslocamento, a rótula se
    /// forma no outro sentido com a mesma carga (Neal, The Plastic Methods of Structural Analysis, 3ª ed., cap. 2;
    /// a descarga elástica é hipótese da teoria).
    /// </summary>
    [Fact]
    public void Carregamento_ciclico_em_balanco_elastoplastico()
    {
        const double length = 3, peakDisplacement = 0.12;
        var mp = Fy * B * H * H / 4;
        var inertia = B * H * H * H / 12;
        var model = StructuralModel.Plane();
        var a = model.AddPlaneNode(1, 0, 0);
        var b = model.AddPlaneNode(2, length, 0);
        var beam = model.AddMember(new Member(1, a, b, Section.Plane("retângulo", B * H, inertia), new Material("aço", Es)));
        model.AddSupport(Support.Fixed(a));
        const int steps = 12;
        var history = FiberFrameAnalysis.Run(
            model,
            new LoadCase("P").Add(new NodalLoad(b, Fz: 1)),
            new Dictionary<Member, FiberSection> { [beam] = Steel() },
            new FiberFrameOptions
            {
                Divisions = 48, Steps = steps, ControlNode = b, ControlComponent = 2,
                Path = new[] { peakDisplacement, peakDisplacement - 0.02, -peakDisplacement, 0.0 },
            });
        var loaded = history[steps - 1];
        var unloaded = history[2 * steps - 1];
        var reversed = history[3 * steps - 1];
        var stiffness = 3 * Es * inertia / Math.Pow(length, 3);
        _out.WriteLine($"P no pico {loaded.LoadFactor:F2} (Mp/L = {mp / length:F2}); depois de recuar 0,02: {unloaded.LoadFactor:F2}; no pico inverso {reversed.LoadFactor:F2}; na volta a zero {history[^1].LoadFactor:F2}");
        Near(mp / length, loaded.LoadFactor, relative: 0.01);
        // Descarga elástica: ΔP = k·Δδ.
        Near(stiffness * 0.02, loaded.LoadFactor - unloaded.LoadFactor, relative: 1e-4);
        Near(-mp / length, reversed.LoadFactor, relative: 0.01);
        // Laço de histerese: na volta a deslocamento zero a carga é positiva (a barra guarda deformação plástica).
        Assert.True(history[^1].LoadFactor > 0.5 * mp / length);
        // Flecha residual ao zerar a carga, pela reta de descarga.
        var residual = peakDisplacement - loaded.LoadFactor / stiffness;
        Near(peakDisplacement - 0.02 - unloaded.LoadFactor / stiffness, residual, relative: 1e-4);
    }

    /// <summary>
    /// Pilar em balanço no espaço com força horizontal oblíqua na ponta (flexão oblíqua na base): a carga de colapso
    /// é a que leva os momentos da base à superfície m1 + (3/4)·m2² = 1 da seção retangular (ver o teste da seção).
    /// </summary>
    [Fact]
    public void Colapso_de_pilar_em_balanco_com_flexao_obliqua()
    {
        const double height = 3;
        var model = new StructuralModel();
        var bottom = model.AddNode(1, 0, 0, 0);
        var top = model.AddNode(2, 0, 0, height);
        var column = model.AddMember(new Member(
            1, bottom, top, new Section("retângulo", B * H, B * H * H * H / 12, H * B * B * B / 12, 1e-4), new Material("aço", Es, 0, Es / 2.6)));
        model.AddSupport(Support.Fixed(bottom));
        var axes = column.LocalAxes();
        // Força com componentes locais (y, z) = (0,25; 1): o momento maior é o da flexão em z local.
        double fy = 0.25, fz = 1.0;
        var direction = new Vector3(
            fy * axes[1, 0] + fz * axes[2, 0], fy * axes[1, 1] + fz * axes[2, 1], fy * axes[1, 2] + fz * axes[2, 2]);
        var component = Math.Abs(direction.X) > Math.Abs(direction.Y) ? 0 : 1;
        var history = FiberFrameAnalysis.Run(
            model,
            new LoadCase("P").Add(new NodalLoad(top, Fx: direction.X, Fy: direction.Y)),
            new Dictionary<Member, FiberSection> { [column] = FiberSection.Rectangle(B, H, UniaxialMaterial.ElasticPlastic(Es, Fy), 40, 40) },
            new FiberFrameOptions
            {
                Divisions = 32, Steps = 20, ControlNode = top, ControlComponent = component,
                TargetDisplacement = 0.4 * Math.Sign(component == 0 ? direction.X : direction.Y),
            });
        // m1 = P·fz·L/(fy·b·h²/4) e m2 = P·fy·L/(fy·h·b²/4): raiz positiva de m1 + 0,75·m2² = 1.
        var c1 = fz * height / (Fy * B * H * H / 4);
        var c2 = fy * height / (Fy * H * B * B / 4);
        var expected = (-c1 + Math.Sqrt(c1 * c1 + 3 * c2 * c2)) / (1.5 * c2 * c2);
        Assert.True(c2 * expected < 2.0 / 3);
        var last = history[^1];
        _out.WriteLine($"P = {last.LoadFactor:F3} (superfície de interação {expected:F3}); só flexão em z: {1 / c1:F3}");
        Near(expected, last.LoadFactor, relative: 0.015);
        // O elemento é formulado em deslocamentos: o momento da seção fica um pouco abaixo do momento estático.
        Near(last.LoadFactor * fz * height, Math.Abs(last.Sections[1][0].M), relative: 0.02);
        Near(last.LoadFactor * fy * height, Math.Abs(last.LateralMoments[1][0]), relative: 0.02);
        Near(last.LoadFactor * fz * height, Math.Sqrt(Math.Pow(last.Reactions[1].Mx, 2) + Math.Pow(last.Reactions[1].My, 2) + 0) * fz / Math.Sqrt(fy * fy + fz * fz), relative: 1e-6);
    }

    /// <summary>
    /// Rótula plástica de comprimento definido (fibras só num trecho junto ao engaste; o resto da barra elástico).
    /// Com esforço normal de 0,4·Ny a rótula se forma em Mp·[1 − (N/Ny)²] (Neal, interação da seção retangular).
    /// Com encruamento de razão r, depois de plastificada a rótula tem rigidez r·E·I e a curva carga–flecha segue com
    /// a inclinação 1/f, f = [L³ − (L − a)³]/(3·r·E·I) + (L − a)³/(3·E·I) (trabalhos virtuais com a rigidez de cada
    /// trecho). Antes do escoamento a rigidez é a elástica, 3·E·I/L³.
    /// </summary>
    [Fact]
    public void Rotula_de_fibras_com_interacao_e_com_encruamento()
    {
        const double length = 3, zone = 0.3, ratio = 0.05;
        var mp = Fy * B * H * H / 4;
        var inertia = B * H * H * H / 12;
        (StructuralModel Model, Node Tip, Member Beam) Build()
        {
            var model = StructuralModel.Plane();
            var a = model.AddPlaneNode(1, 0, 0);
            var b = model.AddPlaneNode(2, 0, length);
            var beam = model.AddMember(new Member(1, a, b, Section.Plane("retângulo", B * H, inertia), new Material("aço", Es)));
            model.AddSupport(Support.Fixed(a));
            return (model, b, beam);
        }

        // (1) Interação N–M, patamar.
        var axial = 0.4 * Fy * B * H;
        var (column, tip, member) = Build();
        var zones = new Dictionary<Member, (double, double)> { [member] = (zone, 0) };
        var compressed = FiberFrameAnalysis.Run(
            column,
            new LoadCase("N").Add(new NodalLoad(tip, Fz: -axial)),
            new Dictionary<Member, FiberSection> { [member] = Steel() },
            new FiberFrameOptions { Divisions = 60, Steps = 2, HingeZones = zones });
        Near(-axial, compressed[^1].Sections[1][0].N, relative: 1e-9);
        // A força lateral e a normal crescem juntas, na proporção que dá N = 0,4·Ny quando M chega ao momento
        // plástico reduzido: o colapso tem de acontecer no fator de carga 1.
        var expectedMoment = mp * (1 - 0.4 * 0.4);
        var lateral = expectedMoment / length;
        var (frame, tip2, member2) = Build();
        var pushed = FiberFrameAnalysis.Run(
            frame,
            new LoadCase("H + N").Add(new NodalLoad(tip2, Fx: lateral, Fz: -axial)),
            new Dictionary<Member, FiberSection> { [member2] = Steel() },
            new FiberFrameOptions
            {
                Divisions = 60, Steps = 30, ControlNode = tip2, ControlComponent = 0, TargetDisplacement = 0.12,
                HingeZones = new Dictionary<Member, (double, double)> { [member2] = (zone, 0) },
            });
        _out.WriteLine($"rótula com N: fator de carga no colapso {pushed[^1].LoadFactor:F4} (1 se M = Mp·(1 − n²) com N = 0,4·Ny)");
        Near(1.0, pushed[^1].LoadFactor, relative: 0.015);

        // (2) Encruamento.
        var (hardening, tip3, member3) = Build();
        var steps = FiberFrameAnalysis.Run(
            hardening,
            new LoadCase("H").Add(new NodalLoad(tip3, Fx: 1)),
            new Dictionary<Member, FiberSection> { [member3] = FiberSection.Rectangle(B, H, UniaxialMaterial.ElasticPlastic(Es, Fy, ratio), 200) },
            new FiberFrameOptions
            {
                Divisions = 60, Steps = 40, ControlNode = tip3, ControlComponent = 0, Path = new[] { 0.01, 2.0 },
                HingeZones = new Dictionary<Member, (double, double)> { [member3] = (zone, 0) },
            });
        var elastic = 3 * Es * inertia / Math.Pow(length, 3);
        Near(elastic, steps[0].LoadFactor / steps[0].Displacements[2].Ux, relative: 1e-4);
        var flexibility = (Math.Pow(length, 3) - Math.Pow(length - zone, 3)) / (3 * ratio * Es * inertia) + Math.Pow(length - zone, 3) / (3 * Es * inertia);
        var slope = (steps[^1].LoadFactor - steps[^5].LoadFactor) / (steps[^1].Displacements[2].Ux - steps[^5].Displacements[2].Ux);
        _out.WriteLine($"rótula com encruamento: P final {steps[^1].LoadFactor:F1} (Mp/L = {mp / length:F1}); inclinação final {slope:F2} (teoria {1 / flexibility:F2}; elástica {elastic:F2})");
        Assert.True(steps[^1].LoadFactor > 1.2 * mp / length);
        Near(1 / flexibility, slope, relative: 0.03);
    }

    /// <summary>
    /// Fibras com efeitos de 2ª ordem e com deformação por cortante. (1) Pilar em balanço elástico com compressão P e
    /// força lateral H: flecha H·L³/(3·E·I)·3·(tan kL − kL)/(kL)³ (Timoshenko e Gere, Theory of Elastic Stability,
    /// 2ª ed., cap. 1). (2) Pilar elastoplástico: com a compressão, a carga lateral de colapso cai abaixo de
    /// Mp·(1 − n²)/L, porque o momento na base inclui P·δ. (3) Viga curta com área de cisalhamento: igual à análise
    /// linear com a viga de Timoshenko.
    /// </summary>
    [Fact]
    public void Fibras_com_segunda_ordem_e_com_cortante()
    {
        const double height = 3, lateral = 10;
        var inertia = B * H * H * H / 12;
        var euler = Math.PI * Math.PI * Es * inertia / (4 * height * height);
        var axial = 0.4 * euler;
        StructuralModel Column(out Node tip, out Member member)
        {
            var model = StructuralModel.Plane();
            var a = model.AddPlaneNode(1, 0, 0);
            tip = model.AddPlaneNode(2, 0, height);
            member = model.AddMember(new Member(1, a, tip, Section.Plane("retângulo", B * H, inertia), new Material("aço", Es)));
            model.AddSupport(Support.Fixed(a));
            return model;
        }

        var elastic = Column(out var tip1, out var m1);
        var fibers = FiberSection.Rectangle(B, H, UniaxialMaterial.Elastic(Es), 400);
        var second = FiberFrameAnalysis.Run(
            elastic, new LoadCase("P + H").Add(new NodalLoad(tip1, Fx: lateral, Fz: -axial)),
            new Dictionary<Member, FiberSection> { [m1] = fibers },
            new FiberFrameOptions { Divisions = 16, Steps = 4, SecondOrder = true })[^1];
        var kl = Math.Sqrt(axial / (Es * inertia)) * height;
        var exact = lateral * Math.Pow(height, 3) / (3 * Es * inertia) * 3 * (Math.Tan(kl) - kl) / Math.Pow(kl, 3);
        _out.WriteLine($"2ª ordem com fibras: {second.Displacements[2].Ux:E5} (teoria {exact:E5})");
        Near(exact, second.Displacements[2].Ux, relative: 5e-4);

        // Colapso com compressão: abaixo do valor de 1ª ordem.
        var squash = Fy * B * H;
        var n = 0.3;
        var firstOrder = Fy * B * H * H / 4 * (1 - n * n) / height;
        double Collapse(bool secondOrder)
        {
            var model = Column(out var tip, out var member);
            var steps = FiberFrameAnalysis.Run(
                model, new LoadCase("P + H").Add(new NodalLoad(tip, Fx: firstOrder, Fz: -n * squash)),
                new Dictionary<Member, FiberSection> { [member] = Steel() },
                new FiberFrameOptions { Divisions = 32, Steps = 24, ControlNode = tip, ControlComponent = 0, TargetDisplacement = 0.09, SecondOrder = secondOrder });
            return steps.Max(st => st.LoadFactor);
        }

        double without = Collapse(false), with = Collapse(true);
        _out.WriteLine($"fator de carga máximo: {without:F4} sem 2ª ordem; {with:F4} com 2ª ordem");
        Near(1.0, without, relative: 0.02);
        Assert.InRange(with, 0.80, 0.97);

        // Viga curta com cortante.
        const double span = 1.2;
        var deep = Section.Plane("alta", B * H, inertia, B * H / 1.2);
        var material = new Material("aço", Es, 0, Es / 2.6);
        var beamModel = StructuralModel.Plane();
        var b1 = beamModel.AddPlaneNode(1, 0, 0);
        var b2 = beamModel.AddPlaneNode(2, span, 0);
        var b3 = beamModel.AddPlaneNode(3, 2 * span, 0);
        var s1 = beamModel.AddMember(new Member(1, b1, b2, deep, material));
        var s2 = beamModel.AddMember(new Member(2, b2, b3, deep, material));
        beamModel.AddSupport(Support.Fixed(b1));
        beamModel.AddSupport(Support.RollerZ(b3));
        var lc = new LoadCase("q").Add(new MemberUniformLoad(s1, LoadDirection.GlobalZ, -50)).Add(new NodalLoad(b2, Fz: -80));
        var linear = LinearStaticAnalysis.Run(beamModel, lc);
        var withShear = FiberFrameAnalysis.Run(
            beamModel, lc, new Dictionary<Member, FiberSection> { [s1] = fibers, [s2] = fibers }, new FiberFrameOptions { Divisions = 8, Steps = 1 })[^1];
        Near(linear.Displacement(2).Uz, withShear.Displacements[2].Uz, relative: 1e-4);
        Near(linear.Displacement(3).Ry, withShear.Displacements[3].Ry, relative: 1e-4);
        Near(linear.Reaction(3).Fz, withShear.Reactions[3].Fz, relative: 1e-4);
        // Sem o cortante a flecha seria bem menor nesta viga curta.
        var slender = FiberFrameAnalysis.Run(
            beamModel, lc, new Dictionary<Member, FiberSection> { [s1] = fibers, [s2] = fibers },
            new FiberFrameOptions { Divisions = 8, Steps = 1 })[^1];
        Assert.Equal(withShear.Displacements[2].Uz, slender.Displacements[2].Uz);
        var euler2 = StructuralModel.Plane();
        var e1 = euler2.AddPlaneNode(1, 0, 0);
        var e2 = euler2.AddPlaneNode(2, span, 0);
        var e3 = euler2.AddPlaneNode(3, 2 * span, 0);
        var noShear = Section.Plane("alta", B * H, inertia);
        var t1 = euler2.AddMember(new Member(1, e1, e2, noShear, material));
        euler2.AddMember(new Member(2, e2, e3, noShear, material));
        euler2.AddSupport(Support.Fixed(e1));
        euler2.AddSupport(Support.RollerZ(e3));
        var bending = LinearStaticAnalysis.Run(euler2, new LoadCase("q").Add(new MemberUniformLoad(t1, LoadDirection.GlobalZ, -50)).Add(new NodalLoad(e2, Fz: -80)));
        Assert.True(Math.Abs(withShear.Displacements[2].Uz) > 1.1 * Math.Abs(bending.Displacement(2).Uz));
    }
    /// <summary>
    /// Regularização do amolecimento à tração do concreto nas fibras pela energia de fratura (Bažant e Oh, 1983;
    /// Coleman e Spacone, 2001, citados de memória): viga de concreto simples biapoiada de 3 m, 0,20 m × 0,40 m,
    /// fc = 30 MPa, ft = 3 MPa, Gf = 0,1 kN/m, com controle do deslocamento no meio até 1,2 mm. Com a deformação final
    /// de tração tirada do comprimento de cada ponto de integração, a força no fim do amolecimento quase não muda de 4
    /// para 16 elementos por barra (17,73 e 17,97 kN); com a deformação final fixa, a malha fina não acompanha o
    /// retorno brusco da curva.
    /// </summary>
    [Fact]
    public void Amolecimento_das_fibras_regularizado_pela_energia_de_fratura()
    {
        double Final(UniaxialMaterial concrete, int divisions)
        {
            var model = StructuralModel.Plane();
            var a = model.AddPlaneNode(1, 0, 0);
            var c = model.AddPlaneNode(2, 1.5, 0);
            var b = model.AddPlaneNode(3, 3, 0);
            var mat = new Material("concreto", 30e6, 0, 12.5e6);
            var sec = Section.Plane("viga", 0.08, 0.2 * Math.Pow(0.4, 3) / 12);
            var m1 = model.AddMember(new Member(1, a, c, sec, mat));
            var m2 = model.AddMember(new Member(2, c, b, sec, mat));
            model.AddSupport(new Support(a, new[] { true, false, true, false, false, false }));
            model.AddSupport(new Support(b, new[] { false, false, true, false, false, false }));
            var fibers = FiberSection.Rectangle(0.2, 0.4, concrete, 40);
            var steps = FiberFrameAnalysis.Run(model, new LoadCase("P").Add(new NodalLoad(c, Fz: -1)),
                new Dictionary<Member, FiberSection> { [m1] = fibers, [m2] = fibers },
                new FiberFrameOptions { Divisions = divisions, Steps = 120, ControlNode = c, ControlComponent = 2, TargetDisplacement = -0.0012 });
            return steps[^1].LoadFactor;
        }

        var regularized = UniaxialMaterial.ConcreteWithFractureEnergy(30e3, 3e3, 0.1);
        // Sem regularizar: a deformação final que a regularização dá na malha grossa (ponto de L/6 com L = 1,5/4 m), fixa.
        var fixedStrain = UniaxialMaterial.Concrete(30e3, tensileStrength: 3e3, tensileUltimateStrain: 2 * 0.1 / (3e3 * 1.5 / 4 / 6));
        double Safe(UniaxialMaterial c, int d) { try { return Final(c, d); } catch (InvalidOperationException) { return double.NaN; } }
        double r4 = Safe(regularized, 4), r16 = Safe(regularized, 16), f4 = Safe(fixedStrain, 4), f16 = Safe(fixedStrain, 16);
        _out.WriteLine($"força final regularizada: {r4:F2} e {r16:F2} kN; sem regularizar: {f4:F2} e {f16:F2} kN");
        Assert.True(Math.Abs(r16 / r4 - 1) < 0.03, $"Regularizada: {r4} e {r16}.");
        // Sem regularizar, a malha fina localiza a fissura num trecho curto e a resposta muda (ou a análise não
        // acompanha o retorno brusco da curva).
        Assert.True(double.IsNaN(f16) || Math.Abs(f16 / f4 - 1) > 0.03);
    }

    /// <summary>
    /// Torção não linear na seção de fibras (lei agregada, sem acoplamento): eixo biengastado de comprimento L com
    /// torque T a L/3 da esquerda, lei elastoplástica perfeita com rigidez G·J e torque de plastificação Tp. Solução
    /// fechada por equilíbrio e compatibilidade (torção inelástica, Hibbeler, Resistência dos Materiais, 7ª ed., seção
    /// 5.10): em regime elástico o trecho curto leva 2T/3 e o giro no ponto é T·L/(4,5·G·J); o trecho curto plastifica
    /// com T = 1,5·Tp; depois o excedente vai todo para o trecho longo, θ = (T − Tp)·(2L/3)/(G·J), até o colapso em 2·Tp.
    /// Vale na análise de fibras e na de grandes deslocamentos (os giros são pequenos).
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Torcao_nao_linear_em_eixo_biengastado(bool largeDisplacements)
    {
        const double length = 3, gj = 5000, tp = 20;
        var model = new StructuralModel();
        var a = model.AddNode(1, 0, 0, 0);
        var c = model.AddNode(2, length / 3, 0, 0);
        var b = model.AddNode(3, length, 0, 0);
        var mat = new Material("aço", Es, 0, 80e6);
        var sec = new Section("eixo", B * H, B * H * H * H / 12, H * B * B * B / 12, gj / 80e6);
        var m1 = model.AddMember(new Member(1, a, c, sec, mat));
        var m2 = model.AddMember(new Member(2, c, b, sec, mat));
        model.AddSupport(Support.Fixed(a));
        model.AddSupport(Support.Fixed(b));
        var section = new FiberSection(FiberSection.Rectangle(B, H, UniaxialMaterial.Elastic(Es), 10, 2).Fibers) { TorsionLaw = UniaxialMaterial.ElasticPlastic(gj, tp) };
        const double load = 1.8 * tp;
        var lcT = new LoadCase("T").Add(new NodalLoad(c, Mx: load));
        var fibersT = new Dictionary<Member, FiberSection> { [m1] = section, [m2] = section };
        var steps = largeDisplacements
            ? LargeDisplacementAnalysis.Run(model, lcT, steps: 18, fibers: fibersT, fiberDivisions: 3)
                .Select(st => (st.LoadFactor, st.Displacements, st.Reactions)).ToList()
            : FiberFrameAnalysis.Run(model, lcT, fibersT, new FiberFrameOptions { Steps = 18, Divisions = 3 })
                .Select(st => (st.LoadFactor, st.Displacements, st.Reactions)).ToList();
        foreach (var step in steps)
        {
            var t = step.LoadFactor * load;
            var expected = t <= 1.5 * tp ? t * length / (4.5 * gj) : (t - tp) * (2 * length / 3) / gj;
            Near(expected, step.Displacements[2].Rx, relative: 1e-6);
        }

        _out.WriteLine($"T = 1,8·Tp: giro {steps[^1].Displacements[2].Rx:E6} (fechada {0.8 * tp * 2 * length / 3 / gj:E6}); reação à esquerda {steps[^1].Reactions[1].Mx:F4}");
        Near(-tp, steps[^1].Reactions[1].Mx, relative: 1e-6);
    }

    /// <summary>
    /// Cortante não linear na seção de fibras: viga biengastada muito rígida à flexão (só o cortante deforma), com
    /// carga P a L/3 da esquerda e lei elastoplástica perfeita G·As e Vu. Mesma solução fechada do eixo à torção: o
    /// trecho curto leva 2P/3 e plastifica com P = 1,5·Vu; depois w = (P − Vu)·(2L/3)/(G·As), colapso em 2·Vu.
    /// Vale na análise de fibras (elementos em deslocamentos e em forças) e na de grandes deslocamentos (na
    /// corrotacional, γ é condensado em cada barra).
    /// </summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void Cortante_nao_linear_em_viga_biengastada(bool largeDisplacements, bool forceBased)
    {
        const double length = 3, ga = 2e5, vu = 50, stiff = 1e12;
        var model = StructuralModel.Plane();
        var a = model.AddPlaneNode(1, 0, 0);
        var c = model.AddPlaneNode(2, length / 3, 0);
        var b = model.AddPlaneNode(3, length, 0);
        var mat = new Material("rígido", stiff, 0, stiff / 2.5);
        var sec = Section.Plane("viga", B * H, B * H * H * H / 12);
        var m1 = model.AddMember(new Member(1, a, c, sec, mat));
        var m2 = model.AddMember(new Member(2, c, b, sec, mat));
        model.AddSupport(Support.Fixed(a));
        // Em B o deslocamento axial fica livre: com grandes deslocamentos, a viga presa nas duas pontas criaria tração.
        model.AddSupport(new Support(b, new[] { false, true, true, true, true, true }));
        var section = new FiberSection(FiberSection.Rectangle(B, H, UniaxialMaterial.Elastic(stiff), 10).Fibers)
        {
            ShearLawZ = UniaxialMaterial.ElasticPlastic(ga, vu),
        };
        const double load = 1.8 * vu;
        var lcP = new LoadCase("P").Add(new NodalLoad(c, Fz: -load));
        var fibersP = new Dictionary<Member, FiberSection> { [m1] = section, [m2] = section };
        var steps = largeDisplacements
            ? LargeDisplacementAnalysis.Run(model, lcP, steps: 18, fibers: fibersP, fiberDivisions: 3)
                .Select(st => (st.LoadFactor, st.Displacements, st.Reactions)).ToList()
            : FiberFrameAnalysis.Run(model, lcP, fibersP, new FiberFrameOptions { Steps = 18, Divisions = 3, ForceBased = forceBased })
                .Select(st => (st.LoadFactor, st.Displacements, st.Reactions)).ToList();
        foreach (var step in steps)
        {
            var p = step.LoadFactor * load;
            var expected = p <= 1.5 * vu ? p * length / (4.5 * ga) : (p - vu) * (2 * length / 3) / ga;
            Near(-expected, step.Displacements[2].Uz, relative: 1e-3);
        }

        _out.WriteLine($"P = 1,8·Vu: flecha {steps[^1].Displacements[2].Uz:E6} (fechada {-0.8 * vu * 2 * length / 3 / ga:E6}); reação à esquerda {steps[^1].Reactions[1].Fz:F4}");
        Near(vu, steps[^1].Reactions[1].Fz, relative: 1e-4);
    }

    /// <summary>
    /// Cortante não linear no elemento em forças com carga no vão: balanço muito rígido à flexão (só o cortante
    /// deforma) com carga uniforme w, V(x) = w·(L − x) pelo equilíbrio, lei bilinear G·As, Vu e encruamento r·G·As. A
    /// flecha na ponta é ∫γ dx = (L/V0)·∫₀^V0 γ(V) dV, com V0 = w·L (integração da distorção ao longo da barra,
    /// Timoshenko e Gere, Mecânica dos Sólidos, vol. 1, deformação por cortante). Com V0 = 2·Vu o escoamento chega a
    /// L/2, que é nó entre elementos: os pontos de Gauss–Lobatto integram γ linear por trecho sem erro.
    /// </summary>
    [Fact]
    public void Cortante_nao_linear_no_elemento_em_forcas_com_carga_no_vao()
    {
        const double length = 3, ga = 2e5, vu = 50, r = 0.1, stiff = 1e12;
        var model = StructuralModel.Plane();
        var a = model.AddPlaneNode(1, 0, 0);
        var b = model.AddPlaneNode(2, length, 0);
        var m = model.AddMember(new Member(1, a, b, Section.Plane("viga", B * H, B * H * H * H / 12), new Material("rígido", stiff, 0, stiff / 2.5)));
        model.AddSupport(Support.Fixed(a));
        var section = new FiberSection(FiberSection.Rectangle(B, H, UniaxialMaterial.Elastic(stiff), 10).Fibers)
        {
            ShearLawZ = UniaxialMaterial.ElasticPlastic(ga, vu, r),
        };
        const double w = 2 * vu / length;
        var steps = FiberFrameAnalysis.Run(model, new LoadCase("w").Add(new MemberUniformLoad(m, LoadDirection.GlobalZ, -w)),
            new Dictionary<Member, FiberSection> { [m] = section },
            new FiberFrameOptions { ForceBased = true, Divisions = 4, IntegrationPoints = 4, Steps = 20 });

        // Flexão das fibras (pequena, mas acima da tolerância): w·L⁴/(8·EI) com a inércia discreta das camadas.
        var ei = stiff * section.Fibers.Sum(f => f.Area * f.Z * f.Z);
        double Tip(double v0) => v0 * Math.Pow(length, 3) / (8 * ei) + (v0 <= vu
            ? v0 * length / (2 * ga)
            : length / v0 * (vu * vu / (2 * ga) + vu / ga * (v0 - vu) + (v0 - vu) * (v0 - vu) / (2 * r * ga)));
        foreach (var step in steps.Where(st => st.LoadFactor * w * length <= vu))
        {
            Near(-Tip(step.LoadFactor * w * length), step.Displacements[b.Id].Uz, relative: 1e-3);
        }

        _out.WriteLine($"V0 = 2·Vu: flecha {steps[^1].Displacements[b.Id].Uz:E6} (fechada {-Tip(2 * vu):E6})");
        Near(1, steps[^1].LoadFactor, relative: 1e-12);
        Near(-Tip(2 * vu), steps[^1].Displacements[b.Id].Uz, relative: 1e-3);
        Near(2 * vu, steps[^1].Reactions[a.Id].Fz, relative: 1e-9);
    }

    /// <summary>
    /// Elemento de fibras formulado em forças no regime elástico: balanço espacial de comprimento L com cargas na ponta
    /// nas duas direções transversais e axial. Um elemento por barra dá a solução fechada da viga de Timoshenko
    /// (Timoshenko e Gere, Mecânica dos Sólidos, vol. 1): w = P·L³/(3·E·I) + P·L/(G·As), giro P·L²/(2·E·I) e
    /// alongamento N·L/(E·A), com 3 a 7 pontos de Gauss–Lobatto.
    /// </summary>
    [Theory]
    [InlineData(3)]
    [InlineData(5)]
    [InlineData(7)]
    public void Elemento_em_forcas_elastico_igual_a_viga_de_Timoshenko(int points)
    {
        const double length = 2.5, width = 0.3, height = 0.5, pz = 40, py = 15, n = 100;
        var model = new StructuralModel();
        var a = model.AddNode(1, 0, 0, 0);
        var b = model.AddNode(2, length, 0, 0);
        var g = Es / 2.6;
        var area = width * height;
        var iy = width * Math.Pow(height, 3) / 12;
        var iz = height * Math.Pow(width, 3) / 12;
        var m = model.AddMember(new Member(1, a, b, new Section("viga", area, iy, iz, 1e-3, 5.0 / 6 * area, 5.0 / 6 * area), new Material("aço", Es, 0, g)));
        model.AddSupport(Support.Fixed(a));
        var fibers = FiberSection.Rectangle(width, height, UniaxialMaterial.Elastic(Es), 200, 200);
        var step = FiberFrameAnalysis.Run(model, new LoadCase("P").Add(new NodalLoad(b, Fx: n, Fy: py, Fz: -pz)),
            new Dictionary<Member, FiberSection> { [m] = fibers },
            new FiberFrameOptions { ForceBased = true, IntegrationPoints = points, Divisions = 1, Steps = 1 })[^1];
        var d = step.Displacements[b.Id];
        // Inércias das fibras (soma discreta) para isolar o erro da formulação do da discretização da seção.
        var fiy = fibers.Fibers.Sum(f => f.Area * f.Z * f.Z);
        var fiz = fibers.Fibers.Sum(f => f.Area * f.Y * f.Y);
        var shearArea = 5.0 / 6 * area;
        _out.WriteLine($"{points} pontos: w = {d.Uz:E8} (fechada {-(pz * Math.Pow(length, 3) / (3 * Es * fiy) + pz * length / (g * shearArea)):E8})");
        Near(-(pz * Math.Pow(length, 3) / (3 * Es * fiy) + pz * length / (g * shearArea)), d.Uz, relative: 1e-9);
        Near(py * Math.Pow(length, 3) / (3 * Es * fiz) + py * length / (g * shearArea), d.Uy, relative: 1e-9);
        Near(pz * length * length / (2 * Es * fiy), d.Ry, relative: 1e-9);
        Near(n * length / (Es * area), d.Ux, relative: 1e-9);
        Near(-pz * length, step.Reactions[a.Id].My, relative: 1e-9);
    }

    /// <summary>
    /// Rótula de comprimento físico no elemento formulado em forças (Scott e Fenves, J. Struct. Eng., 2006; Coleman e
    /// Spacone, J. Struct. Eng., 2001): balanço de concreto simples com carga na ponta, fibras só na rótula do engaste
    /// (amolecimento regularizado por lp) e interior elástico. A integração de Radau é exata para a parte elástica, e
    /// o deslocamento da ponta é δ = M·L²/(3·E·I) + lp·L·(κ − M/(E·I)), com M(κ) da seção da rótula seguida em
    /// curvatura com N = 0 (solução da rótula). A curva toda, inclusive o ramo descendente, depende só de lp, que é
    /// dado físico, e não de divisões nem de pesos numéricos.
    /// </summary>
    [Theory]
    [InlineData(0.1)]
    [InlineData(0.2)]
    public void Rotula_de_comprimento_fisico_no_elemento_em_forcas(double lp)
    {
        const double length = 2, width = 0.2, height = 0.4, fc = 30e3, ft = 3e3, gf = 0.3, target = 2.5e-3;
        var e = 2 * fc / 0.002;
        var concrete = UniaxialMaterial.ConcreteWithFractureEnergy(fc, ft, gf);
        var section = FiberSection.Rectangle(width, height, concrete, 80);
        var inertia = section.Fibers.Sum(f => f.Area * f.Z * f.Z);
        var model = StructuralModel.Plane();
        var a = model.AddPlaneNode(1, 0, 0);
        var b = model.AddPlaneNode(2, length, 0);
        var m = model.AddMember(new Member(1, a, b, Section.Plane("viga", width * height, inertia), new Material("concreto", e, 0, 12.5e6)));
        model.AddSupport(Support.Fixed(a));
        var steps = FiberFrameAnalysis.Run(model, new LoadCase("P").Add(new NodalLoad(b, Fz: -1)),
            new Dictionary<Member, FiberSection> { [m] = section },
            new FiberFrameOptions { ForceBased = true, HingeLength = lp, Divisions = 1, Steps = 100, ControlNode = b, ControlComponent = 2, TargetDisplacement = -target });

        // Seção da rótula com o amolecimento regularizado por lp: ε_tu = 2·Gf/(ft·lp) (Bažant e Oh, 1983). Curva de
        // referência pela curvatura da rótula, crescente no balanço com deslocamento crescente, seguindo a história
        // de cada fibra (a linha neutra sobe e fibras fissuradas descarregam): em cada κ, ε0 com N = 0 por Newton.
        var hinge = FiberSection.Rectangle(width, height, UniaxialMaterial.Concrete(fc, tensileStrength: ft, tensileUltimateStrain: 2 * gf / (ft * lp)), 80);
        var committed = new FiberState[hinge.Fibers.Count];
        var trial = new FiberState[hinge.Fibers.Count];
        var axial = 0.0;
        var curve = new List<(double Delta, double Force)> { (0, 0) };
        for (var i = 1; i <= 6000; i++)
        {
            var kappa = 3e-2 * i / 6000;
            for (var it = 0; it < 100; it++)
            {
                var (f, d) = hinge.Evaluate(axial, kappa, 0, committed, trial);
                if (Math.Abs(f[0]) < 1e-12 * e * width * height * 1e-4)
                {
                    break;
                }

                axial -= f[0] / d[0, 0];
            }

            var moment = hinge.Evaluate(axial, kappa, 0, committed, trial).Forces[1];
            trial.CopyTo(committed, 0);
            var delta = moment * length * length / (3 * e * inertia) + lp * length * (kappa - moment / (e * inertia));
            Assert.True(delta > curve[^1].Delta, "A referência voltou (snap-back); escolha outros dados.");
            curve.Add((delta, moment / length));
            if (delta > 1.1 * target)
            {
                break;
            }
        }

        double Reference(double delta)
        {
            var j = curve.FindIndex(c => c.Delta >= delta);
            var (d0, f0) = curve[j - 1];
            var (d1, f1) = curve[j];
            return f0 + (f1 - f0) * (delta - d0) / (d1 - d0);
        }

        var peakReference = curve.Max(c => c.Force);
        foreach (var step in steps)
        {
            Near(Reference(-step.Displacements[b.Id].Uz), step.LoadFactor, absolute: 1e-3 * peakReference);
        }

        var checkedPoints = steps.Count;
        var peak = steps.Max(s => s.LoadFactor);
        _out.WriteLine($"lp = {lp}: pico {peak:F3} kN, força final {steps[^1].LoadFactor:F3} kN, {checkedPoints} pontos conferidos");
        Assert.True(checkedPoints > 50);
        Assert.True(steps[^1].LoadFactor < 0.6 * peak, "O balanço deveria estar no ramo descendente.");
    }
}
