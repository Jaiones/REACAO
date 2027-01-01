using Reacao.Core.Model;
using Xunit;

namespace Reacao.Solver.Tests;

/// <summary>
/// Correção estática dos modos cortados na superposição modal (Cook, Malkus e Plesha, 3ª ed., seç. 13.11; Chopra,
/// Dynamics of Structures, seç. 12.12). Balanço de massa distribuída com um modo só, excitação constante e amortecimento
/// alto: no fim a resposta é a estática, que a correção recupera inteira (flecha P·L³/3EI, momento P·L, cortante na base
/// igual à massa dos graus livres vezes a aceleração); sem ela, o modo 1 leva só parte.
/// </summary>
public class ModalStaticCorrectionTests
{
    private const double E = 2e8, I = 1e-5, A = 1e-2, Rho = 7.85, L = 3;

    private static (StructuralModel Model, Node Tip) Cantilever()
    {
        var model = StructuralModel.Plane();
        var nodes = Enumerable.Range(0, 11).Select(i => model.AddPlaneNode(i + 1, L * i / 10, 0)).ToArray();
        var steel = new Material("aço", E, 0, E / 2.6) { MassDensity = Rho };
        for (var i = 0; i < 10; i++)
            model.AddMember(new Member(i + 1, nodes[i], nodes[i + 1], new Section("S", A, I, I, 1e-5), steel));
        model.AddSupport(Support.Fixed(nodes[0]));
        return (model, nodes[^1]);
    }

    private static TimeHistoryResult Run(StructuralModel model, bool correction, LoadCase? load, bool ground)
    {
        const double dt = 0.002, duration = 2;
        var flat = TimeFunction.Uniform(dt, Enumerable.Repeat(1.0, (int)(duration / dt) + 1).ToArray());
        return TimeHistoryAnalysis.RunModal(ModalAnalysis.Run(model, 1), new TimeHistoryOptions
        {
            TimeStep = dt, Duration = duration, ModalDamping = 0.9, StaticCorrection = correction,
            Load = load, LoadFunction = load is null ? null : flat,
            GroundAcceleration = ground ? flat : null, GroundDirection = GroundDirection.Z,
        });
    }

    [Fact]
    public void Tip_load_recovers_the_static_deflection_and_moment()
    {
        var (model, tip) = Cantilever();
        var load = new LoadCase("P").Add(new NodalLoad(tip, Fz: -1));
        double Last(TimeHistoryResult r, Func<AnalysisResult, double> q) => r.History(q)[^1];
        var with = Run(model, true, load, false);
        TestModels.Near(-L * L * L / (3 * E * I), Last(with, r => r.Displacement(tip.Id).Uz), relative: 1e-4);
        TestModels.Near(L, Math.Abs(Last(with, r => r.Reaction(1).My)), relative: 1e-4);
        var without = Run(model, false, load, false);
        // Sem correção, o modo 1 dá 97 % da flecha e 114 % do momento na base.
        Assert.InRange(Math.Abs(Last(without, r => r.Reaction(1).My)), 1.1 * L, 1.2 * L);
    }

    [Fact]
    public void Ground_acceleration_recovers_the_whole_mass_in_the_base_shear()
    {
        var (model, _) = Cantilever();
        // Massa que a base empurra pela estrutura: a dos graus livres (a dos nós do apoio anda com o chão).
        var modal = ModalAnalysis.Run(model, 1);
        var total = modal.DirectionalMass[2];
        var with = Run(model, true, null, true);
        TestModels.Near(total, Math.Abs(with.History(r => r.Reaction(1).Fz)[^1]), relative: 1e-4);
        var without = Run(model, false, null, true);
        TestModels.Near(modal.Modes[0].MassRatio[2] * total, Math.Abs(without.History(r => r.Reaction(1).Fz)[^1]), relative: 0.01);
    }
}
