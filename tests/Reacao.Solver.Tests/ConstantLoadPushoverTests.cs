using Reacao.Core.Diagnostics;
using Reacao.Core.Model;
using Xunit;
using static Reacao.Solver.Tests.TestModels;

namespace Reacao.Solver.Tests;

/// <summary>
/// Pushover com carga constante: a gravidade é aplicada antes e mantida enquanto o padrão lateral cresce (estudo com
/// o OpenSees, gap 2; o <c>loadConst</c> do OpenSees).
/// </summary>
public class ConstantLoadPushoverTests
{
    private const double L = 3, B = 0.2, H = 0.4, Fy = 250e3, Es = 200e6;

    /// <summary>
    /// Pilar em balanço de seção retangular, aço elastoplástico perfeito, 1ª ordem. Com o esforço normal N fixo, o
    /// momento de plastificação total é Mp(N) = Mp0·[1 − (N/Np)²], com Mp0 = fy·b·h²/4 e Np = fy·b·h (Neal, The Plastic
    /// Methods of Structural Analysis, 3ª ed., cap. 6, seção retangular sob flexão e força normal), e a força lateral
    /// de colapso é Mp(N)/L. Com a compressão P = 0,5·Np fixa, o colapso cai para 3/4 do sem carga; se P crescesse junto
    /// com a lateral (no mesmo padrão), o resultado seria outro.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Fibras_colapso_lateral_com_compressao_constante(bool forceBased)
    {
        double np = Fy * B * H, mp0 = Fy * B * H * H / 4, p = 0.5 * np;
        var model = StructuralModel.Plane();
        var foot = model.AddPlaneNode(1, 0, 0);
        var top = model.AddPlaneNode(2, 0, L);
        var column = model.AddMember(Frame(1, foot, top));
        model.AddSupport(Support.Fixed(foot));
        var sections = new Dictionary<Member, FiberSection> { [column] = FiberSection.Rectangle(B, H, UniaxialMaterial.ElasticPlastic(Es, Fy), 200) };
        var lateral = new LoadCase("H").Add(new NodalLoad(top, Fx: 1));
        var options = new FiberFrameOptions
        {
            ControlNode = top, ControlComponent = 0, TargetDisplacement = 0.15, Steps = 30,
            Divisions = forceBased ? 1 : 8, ForceBased = forceBased,
        };

        double Peak(FiberFrameOptions o) => FiberFrameAnalysis.Run(model, lateral, sections, o).Max(s => s.LoadFactor);

        var withoutGravity = Peak(options);
        var steps = FiberFrameAnalysis.Run(model, lateral, sections, options with { ConstantLoad = new LoadCase("G").Add(new NodalLoad(top, Fz: -p)) });
        var withGravity = steps.Max(s => s.LoadFactor);

        if (forceBased)
        {
            // Elemento em forças: equilíbrio exato, erro só da discretização em fibras (0,02% aqui).
            Near(mp0 / L, withoutGravity, relative: 1e-3);
            Near(mp0 * (1 - 0.25) / L, withGravity, relative: 1e-3);
        }
        else
        {
            // Elemento em deslocamentos (8 divisões): superestima o colapso em ~4% nos dois casos; a razão fica em 2%.
            Near(0.75, withGravity / withoutGravity, relative: 0.03);
        }

        // A carga constante está em todos os passos: reação vertical igual a P desde o primeiro, e o fator mede só a
        // lateral (reação horizontal igual a −λ).
        Assert.All(steps, s => Near(p, s.Reactions[1].Fz, relative: 1e-6));
        Assert.All(steps, s => Near(-s.LoadFactor, s.Reactions[1].Fx, relative: 1e-6, absolute: 1e-6));
        Assert.True(steps[0].Displacements[2].Uz < 0);
    }

    /// <summary>
    /// Rótula com interação N–M linear, Mp(N) = M0·(1 − |N|/Ny), no pé de um pilar em balanço: com a compressão P fixa,
    /// a força lateral de colapso é M0·(1 − P/Ny)/L (análise limite; Neal, cap. 5 e 6). O deslocamento de controle é o
    /// total e a carga constante entra como estado inicial.
    /// </summary>
    [Fact]
    public void Rotulas_colapso_lateral_com_compressao_constante()
    {
        const double m0 = 100, ny = 1000, p = 300;
        var model = StructuralModel.Plane();
        var foot = model.AddPlaneNode(1, 0, 0);
        var top = model.AddPlaneNode(2, 0, L);
        var column = model.AddMember(Frame(1, foot, top));
        model.AddSupport(Support.Fixed(foot));
        var hinge = new PlasticHinge(column, MemberEnd.Start, HingeComponent.MomentY, new[] { (0.0, m0) })
        {
            Interaction = new[] { (-ny, 0.0), (0.0, 1.0), (ny, 0.0) },
        };
        var gravity = new LoadCase("G").Add(new NodalLoad(top, Fz: -p));
        var lateral = new LoadCase("H").Add(new NodalLoad(top, Fx: 1));
        var options = new PushoverOptions { ControlNode = top, ControlComponent = 0, TargetDisplacement = 0.2 };

        var plain = PushoverAnalysis.Run(model, lateral, new[] { hinge }, options);
        var steps = PushoverAnalysis.Run(model, lateral, new[] { hinge }, options with { ConstantLoad = gravity });
        // 10⁻⁷: a rótula em patamar guarda uma rigidez residual (o mesmo desvio sem a carga constante).
        Near(m0 / L, plain[^1].LoadFactor, relative: 1e-7);
        Near(m0 * (1 - p / ny) / L, steps[^1].LoadFactor, relative: 1e-7);
        Near(0.2, steps[^1].ControlDisplacement, relative: 1e-9);
        Near(-p, steps[^1].Hinges[0].Axial, relative: 1e-9);
        Near(p, steps[^1].State.Reaction(1).Fz, relative: 1e-9);
    }

    /// <summary>
    /// Rótula com 2ª ordem (lote 3, item 6): pilar em balanço com a compressão P fixa e a força lateral H no topo, rótula
    /// plástica perfeita no pé. Até a rótula, o topo anda δ = H·f, com f = L³/(3EI)·3(tan u − u)/u³ e u = L·√(P/EI)
    /// (viga-coluna em balanço; Timoshenko e Gere, Theory of Elastic Stability, 2ª ed., 1961, cap. 1); a rótula forma
    /// quando H·L + P·δ = Mp, e depois disso a rigidez cai a −P/L: a carga limite é Mp/(L + P·f). Em 1ª ordem seria
    /// Mp/L.
    /// </summary>
    [Fact]
    public void Rotula_com_segunda_ordem_colapsa_antes_pelo_P_delta()
    {
        const double mp = 100, parts = 8;
        var p = 0.2 * Math.PI * Math.PI * EI / (4 * L * L);
        var model = StructuralModel.Plane();
        var nodes = Enumerable.Range(0, (int)parts + 1).Select(i => model.AddPlaneNode(i + 1, 0, L * i / parts)).ToArray();
        var members = Enumerable.Range(0, (int)parts).Select(i => model.AddMember(Frame(i + 1, nodes[i], nodes[i + 1]))).ToArray();
        model.AddSupport(Support.Fixed(nodes[0]));
        var top = nodes[^1];
        var hinge = new PlasticHinge(members[0], MemberEnd.Start, HingeComponent.MomentY, new[] { (0.0, mp) });
        var options = new PushoverOptions
        {
            ControlNode = top, ControlComponent = 0, TargetDisplacement = 0.3,
            ConstantLoad = new LoadCase("G").Add(new NodalLoad(top, Fz: -p)), SecondOrder = true,
        };
        var lateral = new LoadCase("H").Add(new NodalLoad(top, Fx: 1));

        var steps = PushoverAnalysis.Run(model, lateral, new[] { hinge }, options);
        var first = PushoverAnalysis.Run(model, lateral, new[] { hinge }, options with { SecondOrder = false });

        var u = L * Math.Sqrt(p / EI);
        var f = L * L * L / (3 * EI) * 3 * (Math.Tan(u) - u) / (u * u * u);
        Near(mp / (L + p * f), steps.Max(s => s.LoadFactor), relative: 2e-3);
        Near(mp / L, first.Max(s => s.LoadFactor), relative: 1e-6);
    }

    /// <summary>Rótula que a carga constante já plastifica: a análise de rótulas recusa e indica a de fibras.</summary>
    [Fact]
    public void Rotula_plastificada_pela_carga_constante_e_recusada()
    {
        const double span = 6, w = 20;
        var model = StructuralModel.Plane();
        var a = model.AddPlaneNode(1, 0, 0);
        var b = model.AddPlaneNode(2, span, 0);
        var beam = model.AddMember(Frame(1, a, b));
        model.AddSupport(Support.Fixed(a));
        model.AddSupport(Support.Fixed(b));
        var hinge = new PlasticHinge(beam, MemberEnd.Start, HingeComponent.MomentY, new[] { (0.0, 0.5 * w * span * span / 12) });
        var error = Assert.Throws<NotSupportedException>(() => PushoverAnalysis.Run(
            model, new LoadCase("P").Add(new NodalLoad(b, Fz: -1)), new[] { hinge },
            new PushoverOptions
            {
                ControlNode = b, ControlComponent = 2, TargetDisplacement = -0.01,
                ConstantLoad = new LoadCase("G").Add(new MemberUniformLoad(beam, LoadDirection.GlobalZ, -w)),
            }));
        Assert.Equal("PUSHOVER_CARGA_CONSTANTE_PLASTIFICA", error.GetDiagnostic().Code);
    }
}
