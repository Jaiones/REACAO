using Reacao.Core.IO;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.App.Tests;

// 4.1c: tela da redução de cargas da NBR 6120. Mesmo prédio do teste do Reacao.Codes (NBR 6120:2019, 6.12 e Tabela 19):
// pilar de 6 trechos de 3 m, 100 kN de carga variável em cada piso; cobertura (z = 18) não redutível e cinco pisos
// residenciais. De cima para baixo αₙ = 1; 1; 1; 1; 0,8; 0,6 e, na fundação, 540 kN em vez de 600.
public sealed class LoadReductionTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    private static string Building()
    {
        var m = new StructuralModel();
        var steel = new Material("aço", 200e6, 0, 77e6);
        var s = new Section("P", 1e-2, 1e-4, 1e-4, 1e-6);
        for (var k = 0; k <= 6; k++)
            m.AddNode(k + 1, 0, 0, 3 * k);
        for (var k = 0; k < 6; k++)
            m.AddMember(new Member(k + 1, m.GetNode(k + 1), m.GetNode(k + 2), s, steel));
        m.AddSupport(new Support(m.GetNode(1), [true, true, true, true, true, true]));
        var q = new LoadCase("Q");
        for (var k = 1; k <= 6; k++)
            q.Add(new NodalLoad(m.GetNode(k + 1), Fz: -100));
        m.AddLoadCase(q);
        return ModelFile.ToJson(m);
    }

    [Fact]
    public void Reduced_axial_follows_table_19_and_the_floor_uses()
    {
        _s.Vm.Session.OpenJson(Building());
        _s.Vm.RunAnalysisNow();
        Assert.True(_s.Vm.Registry.Run("results.loadReduction"));
        var r = _s.Vm.LoadReduction!;
        Assert.Equal("Q", r.SelectedCase);
        Assert.Equal(new[] { 18.0, 15, 12, 9, 6, 3 }, r.Floors.Select(f => f.Elevation));
        Assert.False(r.Floors[0].Reducible); // o piso mais alto começa como cobertura
        Assert.Equal(new[] { 1.0, 1, 1, 1, 0.8, 0.6 }, r.Rows.Select(x => x.Multiplier));
        Assert.Equal(-600, r.Rows[^1].Axial, 6);
        Assert.Equal(-540, r.Rows[^1].Reduced, 6);

        // Tudo não redutível: sem redução.
        foreach (var f in r.Floors)
            f.Reducible = false;
        Assert.Equal(-600, r.Rows[^1].Reduced, 6);
    }
}
