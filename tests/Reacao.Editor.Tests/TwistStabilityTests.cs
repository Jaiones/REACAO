using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Reacao.Solver;
using Xunit;

namespace Reacao.Editor.Tests;

// Wight e MacGregor, Reinforced Concrete, 6ª ed., 12-9, p. 627: Q_T = ΣP·r²·θ/(T·h). Um andar com diafragma, h = 4 m: quatro
// pilares engastados a (±c; ±c) do centro e quatro bielas (articuladas nas pontas) a (±6; ±6), com P em cada topo.
// k = 3EI/h³ por pilar e direção; K_θ = 4·k·2c² + 4·GJ/h; ΣP·r² = 4P·2c² + 4P·72; α = K_θ·h/ΣP·r².
// À translação, α_x = 4k·h/8P não depende de c.
public sealed class TwistStabilityTests
{
    private const double E = 25e6, I = 2e-3, J = 1e-6, H = 4;

    private static ModelDocument Building(double c, double p)
    {
        var m = new StructuralModel();
        var concrete = new Material("C30", E, 0, E / 2.4) { Kind = MaterialKind.CastInPlaceConcrete };
        var section = new Section("pilar", 0.25, I, I, J);
        var lc = new LoadCase("G");
        var tops = new List<Node>();
        var id = 0;
        foreach (var r in new[] { c, 6 })
            foreach (var (x, y) in new[] { (r, r), (-r, r), (-r, -r), (r, -r) })
            {
                var (low, high) = (m.AddNode(++id, x, y, 0), m.AddNode(100 + id, x, y, H));
                m.AddMember(new Member(id, low, high, section, concrete, r < 6 ? MemberBehavior.Frame : MemberBehavior.Truss)
                {
                    Design = new MemberDesign { Role = MemberRole.Column },
                });
                m.AddSupport(new Support(low, [true, true, true, true, true, true]));
                tops.Add(high);
                lc.Add(new NodalLoad(high, Fz: -p));
            }

        m.AddDiaphragm("piso", [.. tops]);
        m.AddLevel(new Level("piso", H));
        m.AddLoadCase(lc);
        m.AddCombination("ELU", (lc, 1.0));
        return ModelBridge.FromModel(m);
    }

    [Theory]
    [InlineData(1, 500, 0.507)]
    [InlineData(5, 500, 7.68)]
    [InlineData(5, 100, 38.4)]
    public void Factor_matches_the_hand_calculation(double c, double p, double byHand)
    {
        var k = 3 * E * I / (H * H * H);
        var g = E / 2.4;
        var expected = (4 * k * 2 * c * c + 4 * g * J / H) * H / (4 * p * 2 * c * c + 4 * p * 72);
        Assert.Equal(byHand, expected, 0.01 * byHand);
        var set = AnalysisRunner.Run(Building(c, p), 1, TestContext.Current.CancellationToken);
        Assert.NotNull(set.TwistFactor);
        Assert.Equal(expected, set.TwistFactor!.Value, 0.005 * expected);
        Assert.Equal(expected < 11, set.Messages.Any(m => m.Code == "GIRO_EM_PLANTA_2A_ORDEM"));
    }

    // Quatro andares com P no topo de cada pilar em cada piso: o quociente de Rayleigh da forma do torque contra a flambagem
    // do modelo, cujo 1º modo é o giro (pilares a 1 m do centro, bielas a 6 m).
    [Fact]
    public void Several_storeys_match_the_first_buckling_mode()
    {
        var m = new StructuralModel();
        var concrete = new Material("C30", E, 0, E / 2.4) { Kind = MaterialKind.CastInPlaceConcrete };
        var section = new Section("pilar", 0.25, I, I, J);
        var lc = new LoadCase("G");
        var id = 0;
        for (var i = 1; i <= 8; i++)
        {
            var r = i <= 4 ? 1.0 : 6.0;
            var (x, y) = (i % 4) switch { 0 => (r, r), 1 => (-r, r), 2 => (-r, -r), _ => (r, -r) };
            var low = m.AddNode(i, x, y, 0);
            m.AddSupport(new Support(low, [true, true, true, true, true, true]));
            for (var k = 1; k <= 4; k++)
            {
                var high = m.AddNode(100 * k + i, x, y, k * H);
                m.AddMember(new Member(++id, low, high, section, concrete, r < 6 ? MemberBehavior.Frame : MemberBehavior.Truss));
                lc.Add(new NodalLoad(high, Fz: -1));
                low = high;
            }
        }

        for (var k = 1; k <= 4; k++)
        {
            m.AddDiaphragm("piso " + k, [.. Enumerable.Range(1, 8).Select(i => m.GetNode(100 * k + i))]);
            m.AddLevel(new Level("piso " + k, k * H));
        }

        m.AddLoadCase(lc);
        var buckling = BucklingAnalysis.RunAxialOnly(m, lc).Modes[0].Factor;
        var factor = TwistStability.CriticalFactor(m, LinearStaticAnalysis.Run(m, lc))!.Value;
        Assert.InRange(factor / buckling, 1, 1.05);
    }
}
