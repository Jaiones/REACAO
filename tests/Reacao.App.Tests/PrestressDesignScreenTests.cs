using Reacao.Core.IO;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.App.Tests;

// Tela do concreto, aba Lajes: a faixa protendida de PrestressDesignMemorialTests (4 × 2 m, dois cabos de 150 kN sobre
// viga, ELU e frequente) mostra o ELU de flexão e o ELS-W de cada faixa e face, com as contas de SlabChecks.
public sealed class PrestressDesignScreenTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public async Task Slab_tab_shows_ultimate_and_crack_rows_of_the_prestressed_strips()
    {
        const double E = 26_838_405, L = 4, B = 2;
        var c30 = new Material("C30", E, 25, E / 2.4) { Kind = MaterialKind.CastInPlaceConcrete };
        var m = new StructuralModel();
        m.SetPlate(new Plate(1, [new Vector3(0, 0, 0), new Vector3(L, 0, 0), new Vector3(L, B, 0), new Vector3(0, B, 0)], 0.16, c30, 0.5)
        {
            Name = "L1", LocalAxisX = new Vector3(1, 0, 0),
            Tendons = [.. new[] { 0.5, 1.5 }.Select(y => new SlabTendon($"C{y}", [new(0, y, 0), new(L, y, 0)], [-0.05, -0.05], 150, "P") { Area = 1.4e-4 })],
        });
        var id = 1;
        for (var y = 0.0; y <= B + 1e-9; y += 0.5)
        {
            foreach (var x in new[] { 0.0, L })
                m.AddSupport(new Support(m.AddNode(id++, x, y, 0), [x == 0, true, true, false, false, false]));
        }

        m.AddMember(new Member(100, m.GetNode(1), m.GetNode(3), new Section("viga", 1e-4, 1e-10, 1e-10, 1e-10), c30)
            { Design = new MemberDesign { Role = MemberRole.Beam } });
        var q = new LoadCase("Q");
        q.Add(new PlatePressure(1, -10));
        m.AddLoadCase(q);
        var p = m.AddLoadCase(new LoadCase("P"));
        m.AddCombination(new LoadCombination("ELU", [(q, 1.4), (p, 1.2)]) { Kind = CombinationKind.UltimateNormal });
        m.AddCombination(new LoadCombination("FREQ", [(q, 1.0), (p, 1.0)]) { Kind = CombinationKind.ServiceFrequent });
        _s.Vm.Session.OpenJson(ModelFile.ToJson(m));
        _s.Vm.RunAnalysisNow();

        await _s.Vm.OpenConcreteChecksAsync();
        var rows = _s.Vm.ConcreteChecks!.PrestressDesignRows;
        Assert.True(_s.Vm.ConcreteChecks.HasPrestressDesign);
        Assert.Contains(rows, r => r.Check == "ELU flexão" && r.Value.Contains("cm²/m", StringComparison.Ordinal));
        Assert.Contains(rows, r => r.Check == "ELS-W fissuras" && r.Value.Contains("wk =", StringComparison.Ordinal));
    }
}
