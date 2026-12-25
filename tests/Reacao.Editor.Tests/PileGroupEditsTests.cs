using Reacao.Core.Model;
using Reacao.Core.Validation;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>Estacas em grupo pelo Editor (formato 44, ADR 0268): molas nos nós, troca de grupo e desfazer o grupo.</summary>
public class PileGroupEditsTests
{
    private static ModelDocument FourNodes()
    {
        var d = ModelDocument.Empty();
        for (var i = 1; i <= 4; i++) d = d with { Nodes = d.Nodes.Add(i, new Node(i, 3 * i, 0, 0)) };
        return d with { Supports = d.Supports.Add(1, new Support(d.Nodes[1], [false, false, true, true, false, true])) };
    }

    [Fact]
    public void Grava_o_grupo_com_as_molas_e_desfaz()
    {
        var d = PileGroupEdits.Set(new PileGroup(1, [1, 2, 3], 0.8, 17.5, 0.78), 200_000, 35_000).Apply(FourNodes());
        Assert.All(new[] { 1, 2, 3 }, n => Assert.Equal([35_000d, 35_000, 200_000, 0, 0, 0], d.Supports[n].Springs));
        Assert.Equal([false, false, false, true, false, true], d.Supports[1].Fixes);
        Assert.DoesNotContain(ModelValidator.Validate(ModelBridge.ToModel(d)), i => i.Code == "GRUPO_DE_ESTACAS_INVALIDO");
        Assert.Equal(d.PileGroups, ModelBridge.FromModel(ModelBridge.ToModel(d)).PileGroups);

        // O nó 3 passa ao grupo 2; o grupo 1 fica com os outros dois.
        d = PileGroupEdits.Set(new PileGroup(PileGroupEdits.NextId(d), [3, 4], 0.8, 17.5, 0.78), 200_000, 0).Apply(d);
        Assert.Equal([1, 2], d.PileGroups.Single(g => g.Id == 1).Nodes);
        Assert.Equal([3, 4], d.PileGroups.Single(g => g.Id == 2).Nodes);

        d = PileGroupEdits.Remove([1, 2]).Apply(d);
        Assert.Empty(d.PileGroups);
        Assert.Equal(200_000, d.Supports[4].Springs[2]);
    }

    [Fact]
    public void Recusa_valores_errados()
    {
        Assert.Throws<ArgumentException>(() => PileGroupEdits.Set(new PileGroup(1, [1], 0.8, 17.5, 0.78), 1, 0));
        Assert.Throws<ArgumentException>(() => PileGroupEdits.Set(new PileGroup(1, [1, 2], 0.8, 17.5, 0.78), 0, 0));
        Assert.Throws<ArgumentException>(() => PileGroupEdits.Set(new PileGroup(1, [1, 9], 0.8, 17.5, 0.78), 1, 0).Apply(FourNodes()));
    }
}
