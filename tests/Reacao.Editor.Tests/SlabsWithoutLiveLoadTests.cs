using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

// Laje esquecida sem sobrecarga (NBR 6120:2019, 6.1, Tabela 10: todo piso leva carga de uso): o cálculo tem de dizer.
public class SlabsWithoutLiveLoadTests
{
    private static StructuralModel Model(Action<StructuralModel, LoadCase> live)
    {
        var m = new StructuralModel();
        var concrete = new Material("C25", 25e6, 25, 10.4e6);
        var section = new Section("V", 0.06, 4.5e-4, 1.25e-4, 3e-4);
        var n = new[] { m.AddNode(1, 0, 0, 3), m.AddNode(2, 4, 0, 3), m.AddNode(3, 4, 4, 3), m.AddNode(4, 0, 4, 3) };
        for (var i = 0; i < 4; i++)
        {
            m.AddMember(new Member(i + 1, n[i], n[(i + 1) % 4], section, concrete));
            m.AddSupport(new Support(n[i], [true, true, true, true, true, true]));
        }

        m.SetPlate(new Plate(5, n.Select(p => new Vector3(p.X, p.Y, p.Z)).ToList(), 0.1, concrete, 0.5));
        var dead = new LoadCase("Revestimento") { Nature = LoadNature.Permanent };
        dead.Add(new PlatePressure(5, -1.0, ShellLoadDirection.GlobalZ));
        m.AddLoadCase(dead);
        var use = new LoadCase("Sobrecarga") { Nature = LoadNature.Variable };
        live(m, use);
        m.AddLoadCase(use);
        return m;
    }

    [Fact]
    public void Slab_with_no_variable_load_is_flagged()
    {
        // Só uma força no nó no caso variável: a laje L5 ficou sem os 1,5 kN/m² de dormitório.
        var bare = Model((m, c) => c.Add(new NodalLoad(m.Nodes.First(), 0, 0, -1)));
        Assert.Equal([5], AnalysisRunner.SlabsWithoutLiveLoad(bare));
        var check = Assert.Single(AnalysisRunner.Verify(ModelBridge.FromModel(bare)), x => x.Code == "LAJE_SEM_SOBRECARGA");
        Assert.Equal(MessageSeverity.Warning, check.Severity);
        Assert.Contains("L5", check.Text);

        // Pressão na laje ou pano de carga sobre ela no caso variável: sem aviso.
        Assert.Empty(AnalysisRunner.SlabsWithoutLiveLoad(Model((_, c) => c.Add(new PlatePressure(5, -1.5, ShellLoadDirection.GlobalZ)))));
        Assert.Empty(AnalysisRunner.SlabsWithoutLiveLoad(Model((m, c) =>
        {
            m.SetLoadPanel(new LoadPanel(9, m.Plates.First().Outline.ToList()));
            c.Add(new PanelLoad(9, -1.5, LoadDirection.GlobalZ));
        })));
    }
}
