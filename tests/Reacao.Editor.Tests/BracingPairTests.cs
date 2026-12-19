using System.Runtime.CompilerServices;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>Pares de contraventamento na ponte do editor (issue #101): o par criado pela API não se perde ao editar.</summary>
public sealed class BracingPairTests
{
    /// <summary>Galpão de exemplo, sem os pares das diagonais dele, com as duas primeiras barras viradas tirante (treliça só de tração).</summary>
    private static ModelDocument Example([CallerFilePath] string here = "")
    {
        var d = ModelBridge.FromModel(ModelFile.FromJson(File.ReadAllText(
            Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "Reacao.App", "Examples", "galpao-20x18.reacao")))));
        d = d with { BracingPairs = [] };
        return MemberKinds.Set(d.Members.Keys.Take(2).ToList(), MemberKind.Bracing).Apply(d);
    }

    private static (int A, int B) Ties(ModelDocument d)
    {
        var ties = d.Members.Values.Where(m => m.Behavior == MemberBehavior.Truss && m.AxialLimit != AxialLimit.None).Select(m => m.Id).ToList();
        return (ties[0], ties[1]);
    }

    [Fact]
    public void A_pair_from_the_api_survives_editing_on_screen()
    {
        var model = ModelBridge.ToModel(Example());
        var (a, b) = Ties(Example());
        model.AddBracingPair(a, b);

        // Abre na tela, edita outra coisa e volta para o modelo: o par continua.
        var d = ModelBridge.FromModel(model);
        Assert.Single(d.BracingPairs);
        var other = d.Members.Keys.First(id => id != a && id != b);
        d = PropertyEdits.SetMembers([other], new MemberChanges { RollAngle = 0.1 }).Apply(d);
        Assert.Equal(new BracingPair(Math.Min(a, b), Math.Max(a, b)), ModelBridge.ToModel(d).BracingPairs.Single());
    }

    [Fact]
    public void Pairs_are_declared_undone_and_follow_the_members()
    {
        var d0 = Example();
        var (a, b) = Ties(d0);
        var h = new DocumentHistory(d0);
        Assert.True(h.Execute(BracingEdits.Pair(a, b)));
        Assert.NotNull(BracingEdits.PairOf(h.Current, a));
        Assert.False(h.Execute(BracingEdits.Pair(b, a))); // o mesmo par de novo: nada muda

        // Uma barra que deixa de ser tirante tira o par do modelo de análise (fica guardado no documento).
        var frame = MemberKinds.Set([a], MemberKind.Frame).Apply(h.Current);
        Assert.Null(BracingEdits.PairOf(frame, a));
        Assert.Empty(ModelBridge.ToModel(frame).BracingPairs);

        // Apagar a barra apaga o par; desfazer volta.
        Assert.True(h.Execute(ModelEdits.DeleteMembers([b])));
        Assert.Empty(h.Current.BracingPairs);
        h.Undo();
        Assert.Single(h.Current.BracingPairs);
        Assert.True(h.Execute(BracingEdits.Unpair([a])));
        Assert.Empty(h.Current.BracingPairs);

        // Barra de pórtico não forma par.
        var notTie = d0.Members.Values.First(m => m.Behavior != MemberBehavior.Truss).Id;
        Assert.Throws<InvalidOperationException>(() => BracingEdits.Pair(a, notTie).Apply(d0));
    }

    [Fact]
    public void A_pair_declared_on_screen_is_saved_in_format_12_and_comes_back()
    {
        var d = Example();
        var (a, b) = Ties(d);
        d = BracingEdits.Pair(a, b).Apply(d);
        var json = ModelFile.ToJson(ModelBridge.ToModel(d));
        Assert.Contains("bracingPairs", json);
        var back = ModelBridge.FromModel(ModelFile.FromJson(json));
        Assert.NotNull(BracingEdits.PairOf(back, a));
    }
}
