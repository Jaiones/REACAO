using Reacao.Core.Model;
using Xunit;
using static Reacao.Solver.Tests.TestModels;

namespace Reacao.Solver.Tests;

/// <summary>
/// Elemento de fibras formulado em forças com carga uniforme no vão (Neuenhofer e Filippou, "Evaluation of nonlinear
/// frame finite-element models", J. Struct. Eng. 123(7), 1997): os esforços da seção são b(x)·q mais a parcela
/// particular do sistema básico (viga biapoiada), e os nós recebem só as reações dessa viga.
/// </summary>
public class ForceBasedSpanLoadTests
{
    private const double L = 6, B = 0.2, H = 0.4, Es = 200e6, Fy = 250e3, W = 30;
    private static readonly double Ei = Es * B * H * H * H / 12;

    private static (StructuralModel Model, Member Beam) Beam(bool fixedEnd)
    {
        var model = StructuralModel.Plane();
        var a = model.AddPlaneNode(1, 0, 0);
        var b = model.AddPlaneNode(2, L, 0);
        var beam = model.AddMember(Frame(1, a, b));
        model.AddSupport(Support.Fixed(a));
        if (fixedEnd)
        {
            model.AddSupport(Support.Fixed(b));
        }

        return (model, beam);
    }

    /// <summary>
    /// Regime elástico, um elemento por barra (equilíbrio exato): viga biengastada com carga uniforme w, momentos
    /// M(x) = w·(6·L·x − 6·x² − L²)/12 (−wL²/12 nas pontas, wL²/24 no meio) e reações wL/2; balanço com carga uniforme,
    /// flecha na ponta w·L⁴/(8·EI) e momento no engaste w·L²/2 (Gere e Goodno, Mecânica dos Materiais, 7ª ed.,
    /// apêndice G, tabelas G-1 e G-2).
    /// </summary>
    [Fact]
    public void Elastico_com_um_elemento_e_exato()
    {
        var sections = (Member m) => new Dictionary<Member, FiberSection> { [m] = FiberSection.Rectangle(B, H, UniaxialMaterial.Elastic(Es), 40) };
        var options = new FiberFrameOptions { ForceBased = true, Divisions = 1, Steps = 1 };

        var (fixedModel, fixedBeam) = Beam(fixedEnd: true);
        var step = FiberFrameAnalysis.Run(fixedModel, new LoadCase("w").Add(new MemberUniformLoad(fixedBeam, LoadDirection.GlobalZ, -W)), sections(fixedBeam), options)[^1];
        Near(W * L / 2, step.Reactions[1].Fz, relative: 1e-9);
        Near(W * L / 2, step.Reactions[2].Fz, relative: 1e-9);
        Near(W * L * L / 12, Math.Abs(step.Reactions[1].My), relative: 1e-9);
        foreach (var (x, _, m) in step.Sections[1])
        {
            Near(W * (6 * L * x - 6 * x * x - L * L) / 12, m, relative: 1e-9, absolute: 1e-9 * W * L * L);
        }

        var (cantilever, arm) = Beam(fixedEnd: false);
        var tip = FiberFrameAnalysis.Run(cantilever, new LoadCase("w").Add(new MemberUniformLoad(arm, LoadDirection.GlobalZ, -W)), sections(arm), options)[^1];
        // Rigidez da seção em 40 camadas (regra do ponto médio): I·(1 − 1/40²).
        Near(-W * Math.Pow(L, 4) / (8 * Ei * (1 - 1.0 / 1600)), tip.Displacements[2].Uz, relative: 1e-9);
        Near(W * L * L / 2, Math.Abs(tip.Reactions[1].My), relative: 1e-9);
    }

    /// <summary>
    /// Colapso plástico da viga biengastada com carga uniforme, aço elastoplástico perfeito: rótulas nas pontas e no
    /// meio, w_u = 16·Mp/L², com Mp = fy·b·h²/4 (Neal, The Plastic Methods of Structural Analysis, 3ª ed., cap. 2).
    /// Duas barras (nó no meio, para o controle de deslocamento), um elemento em forças em cada.
    /// </summary>
    [Fact]
    public void Viga_biengastada_colapsa_na_carga_limite()
    {
        var model = StructuralModel.Plane();
        var a = model.AddPlaneNode(1, 0, 0);
        var mid = model.AddPlaneNode(2, L / 2, 0);
        var b = model.AddPlaneNode(3, L, 0);
        var left = model.AddMember(Frame(1, a, mid));
        var right = model.AddMember(Frame(2, mid, b));
        model.AddSupport(Support.Fixed(a));
        model.AddSupport(Support.Fixed(b));
        var fibers = FiberSection.Rectangle(B, H, UniaxialMaterial.ElasticPlastic(Es, Fy), 200);
        var load = new LoadCase("w").Add(new MemberUniformLoad(left, LoadDirection.GlobalZ, -1)).Add(new MemberUniformLoad(right, LoadDirection.GlobalZ, -1));
        var steps = FiberFrameAnalysis.Run(model, load, new Dictionary<Member, FiberSection> { [left] = fibers, [right] = fibers },
            new FiberFrameOptions { ForceBased = true, Divisions = 1, Steps = 60, ControlNode = mid, ControlComponent = 2, TargetDisplacement = -0.3 });

        var mp = Fy * B * H * H / 4;
        var ultimate = 16 * mp / (L * L);
        Near(ultimate, steps.Max(s => s.LoadFactor), relative: 0.01);
        Assert.True(steps.Max(s => s.LoadFactor) <= ultimate * (1 + 1e-6));

        // Equilíbrio em cada passo: a soma das reações verticais é a carga total λ·L.
        Assert.All(steps, s => Near(s.LoadFactor * L, s.Reactions[1].Fz + s.Reactions[3].Fz, relative: 1e-7));
    }
}
