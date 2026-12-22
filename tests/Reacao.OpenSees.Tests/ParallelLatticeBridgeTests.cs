using Reacao.Codes.Nbr;
using Reacao.Codes.Wind;
using Reacao.Core.Model;
using Reacao.OpenSees;
using Xunit;

namespace Reacao.OpenSees.Tests;

/// <summary>
/// Treliças paralelas com o vento repartido pela proteção (NBR 6123:2023, 8.4): a de barlavento leva Ca1 e as outras η·Ca1,
/// somando Can de <see cref="MemberWind.MultipleLattices"/>. Conferidas nos dois motores e pela viga equivalente.
/// </summary>
[Trait("Category", OpenSeesAvailability.Category)]
public class ParallelLatticeBridgeTests(ITestOutputHelper output) : BridgeTestBase(output)
{
    [Theory]
    [InlineData(0.2, false)]
    [InlineData(0.2, true)]
    [InlineData(0.5, false)]
    [InlineData(0.5, true)]
    public async Task Vento_em_quatro_trelicas(double phi, bool tied)
    {
        // Treliças deitadas: banzos em y = 0 e y = h, vento em y, afastadas de e em y; ligadas ou não por escoras rotuladas nos nós do vão.
        const int count = 4, panels = 12;
        const double h = 2, panel = 2, spacing = 4, q = 1;
        var wind = new MemberWind(Nbr6123.Edition2023);
        var (ca1, eta) = (wind.PlaneLattice(phi), wind.Shielding(phi, spacing / h));
        var line = q * ca1 * phi * h; // kN/m na treliça de barlavento

        var model = new StructuralModel();
        var steel = new Material("aço", 200e6, 0, 77e6);
        var (chord, web) = (new Section("banzo", 0.002, 2e-6, 2e-6, 1e-6), new Section("alma", 0.001, 1e-6, 1e-6, 1e-6));
        var load = model.AddLoadCase(new LoadCase("vento"));
        Node At(int truss, int level, int k) => model.GetNode(1000 * truss + 100 * level + k + 1);
        var id = 0;
        void Bar(Node a, Node b, Section s) => model.AddMember(new Member(++id, a, b, s, steel, behavior: MemberBehavior.Truss));
        for (var t = 0; t < count; t++)
        {
            for (var k = 0; k <= panels; k++)
            {
                for (var level = 0; level < 2; level++)
                {
                    var n = model.AddNode(1000 * t + 100 * level + k + 1, panel * k, t * spacing + level * h, 0);
                    var end = level == 0 && k is (0 or panels);
                    model.AddSupport(new Support(n, new[] { end && k == 0, end, true, true, true, true }));
                    load.Add(new NodalLoad(n, 0, line * (t == 0 ? 1 : eta) * panel * (k is 0 or panels ? 0.5 : 1) / 2, 0));
                }

                Bar(At(t, 0, k), At(t, 1, k), web);
                if (k > 0)
                {
                    Bar(At(t, 0, k - 1), At(t, 0, k), chord);
                    Bar(At(t, 1, k - 1), At(t, 1, k), chord);
                    Bar(k <= panels / 2 ? At(t, 1, k - 1) : At(t, 0, k - 1), k <= panels / 2 ? At(t, 0, k) : At(t, 1, k), web);
                }

                if (tied && t > 0 && k is > 0 and < panels)
                {
                    Bar(At(t - 1, 1, k), At(t, 0, k), chord);
                }
            }
        }

        var (report, _, opensees) = await CompareAsync(model, new EngineAnalysis[] { new StaticAnalysis(load) }, tolerance: 1e-6);
        Assert.True(report.Agrees);

        const double span = panel * panels;
        var statics = opensees.Results.Statics.Single();
        var can = MemberWind.MultipleLattices(ca1, count, eta);
        Assert.Equal(can * q * phi * h * span, -statics.Reactions.Values.Sum(r => r.Fy), 1e-6 * can * span);
        // Reação de cada treliça: soltas, a própria carga; ligadas, cada uma fica perto da média (a escora chega por um montante flexível).
        for (var t = 0; t < count; t++)
        {
            var expected = q * phi * h * span / 2 * (tied ? can / count : ca1 * (t == 0 ? 1 : eta));
            var end = -(statics.Reactions[At(t, 0, 0).Id].Fy + statics.Reactions[At(t, 0, panels).Id].Fy) / 2;
            Output.WriteLine($"φ {phi}, η {eta:F2}, {(tied ? "ligadas" : "soltas")}, treliça {t + 1}: reação {end:F2} × {expected:F2} kN");
            Assert.Equal(expected, end, (tied ? 0.15 : 1e-6) * expected);
        }
    }

    /// <summary>
    /// A torre quadrada (Figura 15) é quase um par de treliças com e/h = 1 (Figuras 12 e 14): os coeficientes, lidos de figuras
    /// diferentes, têm de ser próximos.
    /// </summary>
    [Fact]
    public void Torre_quadrada_perto_de_duas_trelicas_paralelas()
    {
        var wind = new MemberWind(Nbr6123.Edition2023);
        foreach (var phi in new[] { 0.1, 0.2, 0.3, 0.4, 0.5, 0.6 })
        {
            var pair = MemberWind.MultipleLattices(wind.PlaneLattice(phi), 2, wind.Shielding(phi, 1));
            Output.WriteLine($"φ {phi}: torre {wind.Tower(TowerSection.Square, phi):F2} × duas treliças {pair:F2}");
            Assert.InRange(pair / wind.Tower(TowerSection.Square, phi), 0.95, 1.25);
        }
    }
}
