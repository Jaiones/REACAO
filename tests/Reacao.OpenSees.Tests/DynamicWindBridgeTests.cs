using Reacao.Codes.Nbr;
using Reacao.Codes.Wind;
using Reacao.Core.Model;
using Reacao.OpenSees;
using Reacao.Solver;
using Xunit;

namespace Reacao.OpenSees.Tests;

/// <summary>
/// Vento dinâmico pelo 1º modo (NBR 6123:2023, 9.4) contra o OpenSees. As forças flutuantes X̂ valem a resposta do 1º modo a
/// uma pressão flutuante de projeção Σβ·x, ampliada por ξ. Uma senoide na frequência do modo amplia a parcela estática
/// 1/(2ζ) vezes; com amplitude 2ζ·ξ, o regime permanente do histórico no tempo tem de dar os deslocamentos e esforços
/// das forças X̂. Isso confere a frequência, a forma, a projeção e a repartição das forças; o valor de ξ (Figuras 20 a 24)
/// não entra na conferência.
/// </summary>
[Trait("Category", OpenSeesAvailability.Category)]
public class DynamicWindBridgeTests(ITestOutputHelper output) : BridgeTestBase(output)
{
    [Fact]
    public async Task Forcas_do_primeiro_modo_em_ressonancia()
    {
        const double zeta = 0.02, ca = 1.2, width = 20;
        const TerrainCategory category = TerrainCategory.III;
        const int storeys = 12, steps = 60, cycles = 60;
        var (model, masses) = Frame(storeys);
        var options = new ModalOptions { Mass = MassFormulation.Lumped, MaterialMass = false, NodalMasses = masses.Select(m => new NodalMass(model.GetNode(m.Key), m.Value)).ToArray() };

        // Frequência e forma lidas do próprio OpenSees.
        var (modal, _, modes) = await CompareAsync(model, new EngineAnalysis[] { new ModalRequest(3, options) }, tolerance: 1e-6);
        Assert.True(modal.Agrees);
        var mode = modes.Results.Modals.Single().Modes[0];
        var wind = new DynamicWind(Nbr6123.Edition2023);
        var c = wind.AlongWindCase(model, 0, masses, mode.Shape.ToDictionary(s => s.Key, s => s.Value.Ux), 1 / mode.Period, 40, 1, 1, category, zeta, ca, width);

        var (p, bm) = wind.Roughness(category);
        var fluctuating = model.AddLoadCase(new LoadCase("X̂"));
        var gust = model.AddLoadCase(new LoadCase("pressão"));
        foreach (var level in c.Levels)
        {
            var nodes = model.Nodes.Where(n => Math.Abs(n.Z - level.Z) < 1e-6).ToArray();
            foreach (var n in nodes)
            {
                fluctuating.Add(new NodalLoad(n, Fx: level.Fluctuating / nodes.Length));
                gust.Add(new NodalLoad(n, Fx: 2 * zeta * c.Xi * c.ReferencePressure * bm * bm * ca * level.Area * Math.Pow(level.Z / 10, p) / nodes.Length));
            }
        }

        var dt = mode.Period / steps;
        var history = new TimeHistoryOptions
        {
            TimeStep = dt,
            Duration = dt * steps * cycles,
            Load = gust,
            LoadFunction = TimeFunction.Uniform(dt, Enumerable.Range(0, steps * cycles + 1).Select(i => Math.Sin(2 * Math.PI * i / steps)).ToArray()),
            MassProportional = 2 * zeta * 2 * Math.PI / mode.Period,
        };
        var (report, _, opensees) = await CompareAsync(model, new EngineAnalysis[] { new StaticAnalysis(fluctuating), new TimeHistoryRequest(history, options) }, tolerance: 1e-6);
        Assert.True(report.Agrees);
        var (equivalent, peak) = (opensees.Results.Statics[0], opensees.Results.Statics[1]);
        Output.WriteLine($"T1 = {mode.Period:F3} s, ξ = {c.Xi:F3}");
        foreach (var level in c.Levels)
        {
            var n = model.Nodes.First(n => Math.Abs(n.Z - level.Z) < 1e-6);
            var (a, b) = (1000 * equivalent.Displacements[n.Id].Ux, 1000 * peak.Displacements[n.Id].Ux);
            Output.WriteLine($"z = {level.Z} m: {a:F2} × {b:F2} mm");
            Assert.Equal(1, b / a, 0.02);
        }

        foreach (var foot in model.Supports.Where(s => s.Node.Z == 0).Select(s => s.Node.Id))
        {
            var (a, b) = (equivalent.Reactions[foot], peak.Reactions[foot]);
            Output.WriteLine($"apoio {foot}: My {Math.Abs(a.My):F1} × {Math.Abs(b.My):F1} kN·m, Fx {Math.Abs(a.Fx):F1} × {Math.Abs(b.Fx):F1} kN");
            Assert.Equal(1, Math.Abs(b.My / a.My), 0.02);
            Assert.Equal(1, Math.Abs(b.Fx / a.Fx), 0.02);
        }
    }

    /// <summary>Pórtico de concreto de um vão de 8 m, pilares que afinam e massas que mudam com a altura, preso fora do plano.</summary>
    private static (StructuralModel Model, Dictionary<int, double> Masses) Frame(int storeys)
    {
        var model = new StructuralModel();
        var concrete = new Material("concreto", 28e6, 0, 28e6 / 2.4);
        Section Rect(string name, double b, double h) => new(name, b * h, b * h * h * h / 12, h * b * b * b / 12, 0.2 * b * b * h);
        var (low, high, beam) = (Rect("pilar 40x90", 0.4, 0.9), Rect("pilar 40x60", 0.4, 0.6), Rect("viga 30x70", 0.3, 0.7));
        var masses = new Dictionary<int, double>();
        var below = new[] { model.AddNode(1, 0, 0, 0), model.AddNode(2, 8, 0, 0) };
        foreach (var n in below)
        {
            model.AddSupport(Support.Fixed(n));
        }

        for (var k = 1; k <= storeys; k++)
        {
            var level = new[] { model.AddNode(2 * k + 1, 0, 0, 3.0 * k), model.AddNode(2 * k + 2, 8, 0, 3.0 * k) };
            for (var i = 0; i < 2; i++)
            {
                model.AddMember(new Member(3 * k + i, below[i], level[i], k <= storeys / 2 ? low : high, concrete));
                model.AddSupport(new Support(level[i], new[] { false, true, false, true, false, true }));
                masses[level[i].Id] = k <= storeys / 2 ? 45 : 30;
            }

            model.AddMember(new Member(3 * k + 2, level[0], level[1], beam, concrete));
            below = level;
        }

        return (model, masses);
    }
}
