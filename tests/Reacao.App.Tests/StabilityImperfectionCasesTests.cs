using Reacao.Codes.Imperfections;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.App.Tests;

// Aba Estabilidade global: casos de imperfeição gravados no modelo (forças nocionais nas combinações últimas) atendem a
// NBR 8800 4.10.7 como o desaprumo da análise; a tela dizia "sem imperfeição" no galpão IBLab, que tem esses casos (26/12).
public sealed class StabilityImperfectionCasesTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public async Task Imperfection_cases_count_as_initial_imperfection()
    {
        var m = new StructuralModel();
        var steel = new Material("aço", 200e6, 0, 77e6);
        var section = new Section("pilar", 0.01, 2e-4, 2e-4, 1e-6);
        m.AddNode(1, 0, 0, 0);
        m.AddNode(2, 6, 0, 0);
        m.AddNode(3, 0, 0, 3);
        m.AddNode(4, 6, 0, 3);
        m.AddMember(new Member(1, m.GetNode(1), m.GetNode(3), section, steel));
        m.AddMember(new Member(2, m.GetNode(2), m.GetNode(4), section, steel));
        m.AddMember(new Member(3, m.GetNode(3), m.GetNode(4), section, steel));
        m.AddSupport(new Support(m.GetNode(1), [true, true, true, true, true, true]));
        m.AddSupport(new Support(m.GetNode(2), [true, true, true, true, true, true]));
        var g = new LoadCase("G") { Nature = LoadNature.Permanent };
        g.Add(new NodalLoad(m.GetNode(3), Fx: 10, Fz: -100));
        g.Add(new NodalLoad(m.GetNode(4), Fz: -100));
        m.AddLoadCase(g);
        var imp = NotionalLoads.Create(m, g, 1.0 / 333, LoadDirection.GlobalX).Case;
        m.AddCombination("ELU", (g, 1.0), (imp, 1.0));
        _s.Vm.Session.OpenJson(ModelFile.ToJson(m));
        _s.Vm.RunAnalysisNow();

        Assert.True(_s.Vm.Registry.Run("analysis.gammaZ"));
        await _s.Vm.LastOperation;

        Assert.Contains("casos de imperfeição do modelo", _s.Vm.GlobalStability!.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("Sem imperfeição inicial", _s.Vm.GlobalStability.Message, StringComparison.Ordinal);
    }
}
