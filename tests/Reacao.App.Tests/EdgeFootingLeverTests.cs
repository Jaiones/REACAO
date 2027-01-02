using Reacao.App.Modules.Fundacoes;
using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Sections;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Editor.Editing;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.App.Tests;

// Casa lançada pela tela (02/01/2027) com a divisa no x = 0: a sapata de divisa pegava para a viga alavanca o pilar mais
// perto, que era o vizinho ao longo da divisa; a sapata saía excêntrica em y e continuava passando da divisa. A alavanca
// vai agora para dentro da planta, perpendicular à borda dos apoios; no canto, avisa qual é a outra possibilidade.
public sealed class EdgeFootingLeverTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    /// <summary>Seis pilares 20 × 20 de 3 m engastados, em x = 0 e 4 e y = 0, 3,5 e 6,5, com 150 kN no topo.</summary>
    private static string Plan()
    {
        var c25 = Concrete.FromFck(25).ToCoreMaterial();
        var column = new RectangleSection(0.20, 0.20).ToCoreSection();
        var m = new StructuralModel();
        var q = new LoadCase("G");
        var id = 0;
        foreach (var x in new[] { 0.0, 4 })
            foreach (var y in new[] { 0.0, 3.5, 6.5 })
            {
                var foot = m.AddNode(++id, x, y, 0);
                var top = m.AddNode(++id, x, y, 3);
                m.AddMember(new Member(id / 2, foot, top, column, c25) { Design = new MemberDesign { Role = MemberRole.Column } });
                m.AddSupport(new Support(foot, [true, true, true, true, true, true]));
                q.Add(new NodalLoad(top, 0, 0, -150));
            }

        m.AddLoadCase(q);
        m.AddCombination("ELS", (q, 1.0));
        m.AddCombination("ELU", (q, 1.4));
        return ModelFile.ToJson(m);
    }

    private FoundationsViewModel Open()
    {
        _s.Vm.Session.OpenJson(Plan());
        Assert.True(_s.Vm.Registry.Run("model.foundations"));
        _s.Vm.RunAnalysisNow();
        return _s.Vm.Foundations!;
    }

    private int NodeAt(double x, double y) => _s.Vm.Session.Document.Nodes.Values.Single(n => n.X == x && n.Y == y && n.Z == 0).Id;

    private void Edge(FoundationsViewModel f, int node)
    {
        _s.Vm.Interaction.Selection = SelectionSet.Empty with { Nodes = [node] };
        f.ChooseCardCommand.Execute(f.Cards.First(c => c.Kind == FoundationKind.EdgeFooting));
        Assert.Equal("", f.Error);
    }

    [Fact]
    public void Strap_beam_runs_into_the_plan_not_along_the_property_line()
    {
        var f = Open();
        Edge(f, NodeAt(0, 3.5));
        Assert.Equal(NodeAt(4, 3.5).ToString(), f.Node2); // o vizinho ao longo da divisa estava a 3 m; o de dentro, a 4 m
        Assert.DoesNotContain("Pilar de canto", f.Summary, StringComparison.Ordinal);
        f.SaveCommand.Execute(null);
        Assert.Equal("", f.Error);

        // Canto na mesma borda de uma divisa já gravada: segue a direção dela, sem aviso.
        Edge(f, NodeAt(0, 6.5));
        Assert.Equal(NodeAt(4, 6.5).ToString(), f.Node2);
        Assert.DoesNotContain("Pilar de canto", f.Summary, StringComparison.Ordinal);
    }

    [Fact]
    public void A_corner_without_a_saved_neighbour_says_which_face_it_assumed()
    {
        var f = Open();
        Edge(f, NodeAt(0, 0));
        var (up, right) = (NodeAt(0, 3.5), NodeAt(4, 0));
        Assert.Equal(up.ToString(), f.Node2); // dos dois para dentro, o mais perto
        Assert.Contains($"Pilar de canto: a viga alavanca vai até o pilar {up}. Se a divisa for a outra face, troque o nó do segundo pilar para {right}.", f.Summary, StringComparison.Ordinal);
    }
}
