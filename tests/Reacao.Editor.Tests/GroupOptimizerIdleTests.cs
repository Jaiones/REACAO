using System.Runtime.CompilerServices;
using Reacao.Codes.Design;
using Reacao.Core.IO;
using Reacao.Editor.Catalog;
using Reacao.Editor.Document;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Na troca por grupo, a barra sem esforço em nenhuma combinação (o tirante que nunca traciona) sai como SEM_ESFORCOS e
/// não segura o grupo: o grupo acha perfil pelas outras barras.
/// </summary>
public sealed class GroupOptimizerIdleTests
{
    private static string Example(string name, [CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "Reacao.App", "Examples", name));

    // Esforços da análise, com uma barra zerada em todas as combinações.
    private sealed class Idle(IDesignForces inner, int idle) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations => inner.Combinations;

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) =>
            memberId == idle ? inner.Stations(memberId, combination).Select(f => new SectionForces(f.X, 0, 0, 0, 0, 0, 0)).ToList()
            : inner.Stations(memberId, combination);
    }

    [Fact]
    public void Barra_sem_esforcos_nao_impede_o_grupo()
    {
        var doc = ModelBridge.FromModel(ModelFile.Load(Example("galpao-20x18.reacao")));
        var group = GroupOptimizer.ByRole(doc).First(g => g.Members.Count > 1);
        var idle = group.Members[0];

        var r = GroupOptimizer.Run(doc, [group], d => GroupOptimizer.Analyze(d) is { } f ? new Idle(f, idle) : null,
            cancellationToken: TestContext.Current.CancellationToken);

        var choice = Assert.Single(r.Groups);
        Assert.True(choice.Ok);
        Assert.Contains(idle, choice.Members);
    }
}
