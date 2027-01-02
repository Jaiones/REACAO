using Reacao.Core.Diagnostics;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// P-Delta que perde a rigidez num nó: a mensagem diz onde o nó fica e aponta as barras do documento, porque o nó pode ser de
/// uma divisão feita só no cálculo (2ª ordem divide as barras em 2), que a tela não mostra.
/// </summary>
public sealed class PDeltaLostStiffnessMessageTests
{
    [Fact]
    public void Lost_stiffness_names_the_place_and_the_document_members()
    {
        // Passarela Warren de 28,3 m com 1,5 m de altura em tubo 100 x 100: flamba de verdade (fator 0,31 na ELU 1).
        var (doc, _, _) = LatticePropertyTests.Walkway(31);
        var set = AnalysisRunner.Run(doc, 1, TestContext.Current.CancellationToken, secondOrder: true);
        var lost = set.Messages.Where(m => m.Code == "PDELTA_PERDA_DE_RIGIDEZ").ToList();
        Assert.NotEmpty(lost);
        Assert.All(lost, m =>
        {
            Assert.Contains("O nó fica em x = ", m.Text);
            Assert.Contains("Tubo 100 x 100 x 6,35", m.Text);
            var members = m.Entities.Where(e => e.Kind == EntityKind.Member).ToList();
            Assert.NotEmpty(members);
            Assert.All(members, e => Assert.True(doc.Members.ContainsKey(e.Number), $"barra {e.Number} fora do documento"));
        });
    }
}
