using Reacao.Catalogs;
using Reacao.Catalogs.Sections;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Lembrança dos esforços por barra e combinação: no teto saem as barras mais antigas, não tudo (antes, esquecer tudo no meio
/// da verificação refazia as seções da barra e das vizinhas: casa de 178 barras e 1.484 combinações, 80 → 65 s).
/// </summary>
public sealed class DesignForcesMemoryTests
{
    [Fact]
    public void No_teto_saem_as_barras_mais_antigas_e_os_esforcos_nao_mudam()
    {
        // Viga contínua de 5 vãos de 6 m, carga uniforme, duas combinações.
        var m = new StructuralModel();
        var c30 = Reacao.Catalogs.Materials.Concrete.FromFck(30).ToCoreMaterial();
        var beam = new RectangleSection(0.20, 0.50).ToCoreSection();
        var nodes = Enumerable.Range(0, 6).Select(i => m.AddNode(i + 1, 6.0 * i, 0, 3)).ToList();
        m.AddSupport(new Support(nodes[0], [true, true, true, true, false, false]));
        foreach (var n in nodes.Skip(1))
            m.AddSupport(new Support(n, [false, true, true, false, false, false]));
        var g = new LoadCase("G");
        for (var i = 0; i < 5; i++)
            g.Add(new MemberUniformLoad(m.AddMember(new Member(i + 1, nodes[i], nodes[i + 1], beam, c30)), LoadDirection.GlobalZ, -10));
        m.AddLoadCase(g);
        m.AddCombination(new LoadCombination("ELU", [(g, 1.4)]) { Kind = CombinationKind.UltimateNormal });
        m.AddCombination(new LoadCombination("QP", [(g, 1.0)]) { Kind = CombinationKind.ServiceQuasiPermanent });
        var set = AnalysisRunner.Run(ModelBridge.FromModel(m), 1, TestContext.Current.CancellationToken);
        var full = new ResultDesignForces(set);
        var small = new ResultDesignForces(set) { Capacity = 4 };

        foreach (var id in Enumerable.Range(1, 5))
            foreach (var combo in new[] { "ELU", "QP" })
            {
                Assert.Equal(full.Stations(id, combo), small.Stations(id, combo));
                Assert.True(small.Stored <= 4);
            }

        // A última barra pedida segue lembrada (mesma lista), a primeira saiu e volta igual.
        Assert.Same(small.Stations(5, "QP"), small.Stations(5, "QP"));
        Assert.Equal(full.Stations(1, "ELU"), small.Stations(1, "ELU"));
    }
}
