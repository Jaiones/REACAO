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
}
