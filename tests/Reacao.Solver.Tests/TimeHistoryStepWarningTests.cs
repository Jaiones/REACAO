using Reacao.Core.Model;
using Xunit;

namespace Reacao.Solver.Tests;

/// <summary>
/// Aviso de passo grande na integração direta (Chopra, Dynamics of Structures, seç. 5.3: Δt ≤ T/10; Logan, 4ª ed.,
/// seç. 16.3). Balanço sem massa própria com massa na ponta: T = 2π·√(m·L³/(3EI)).
/// </summary>
public class TimeHistoryStepWarningTests
{
    private const double E = 2e8, I = 1e-5, L = 3, Mass = 1;

    private static (StructuralModel Model, ModalOptions Masses, double Period) Cantilever()
    {
        var model = StructuralModel.Plane();
        Node a = model.AddPlaneNode(1, 0, 0), b = model.AddPlaneNode(2, L, 0);
        model.AddMember(new Member(1, a, b, new Section("S", 1e-2, I, I, 1e-5), new Material("aço", E, 0, E / 2.6)));
        model.AddSupport(Support.Fixed(a));
        var masses = new ModalOptions { NodalMasses = [new NodalMass(b, Mass) { X = 0, Y = 0, Z = 1 }], MaterialMass = false };
        return (model, masses, 2 * Math.PI * Math.Sqrt(Mass * L * L * L / (3 * E * I)));
    }

    private static IReadOnlyList<string> Codes(double dtOverT, double recordOverT)
    {
        var (model, masses, t) = Cantilever();
        var dt = dtOverT * t;
        var record = recordOverT * t;
        var count = (int)Math.Round(4 * t / record);
        var r = TimeHistoryAnalysis.RunDirect(model, new TimeHistoryOptions
        {
            TimeStep = dt,
            Duration = dt * Math.Round(4 * t / dt),
            GroundAcceleration = TimeFunction.Uniform(record, Enumerable.Range(0, count + 1).Select(i => Math.Sin(2 * Math.PI * i * record / t)).ToArray()),
            GroundDirection = GroundDirection.Z,
        }, masses);
        return r.Diagnostics.Select(d => d.Code).ToList();
    }

    [Fact]
    public void Step_above_a_tenth_of_the_period_warns() =>
        Assert.Contains("HISTORICO_PASSO_GRANDE", Codes(0.25, 0.25));

    [Fact]
    public void Fine_step_gives_no_warning() =>
        Assert.Empty(Codes(0.02, 0.02));

    [Fact]
    public void Record_finer_than_the_step_warns()
    {
        var codes = Codes(0.05, 0.01);
        Assert.Contains("HISTORICO_PASSO_MAIOR_QUE_REGISTRO", codes);
        Assert.DoesNotContain("HISTORICO_PASSO_GRANDE", codes);
    }
}
