using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>Cargas pela seleção, entre casos e com os tipos do núcleo que a tela não lançava (ADR 0028). Só dados; o cálculo é do motor.</summary>
public sealed class LoadEditsTests
{
    private static DocumentHistory Portico(out int g, out int q)
    {
        var h = new DocumentHistory(ModelBridge.FromModel(SampleModels.Frame()));
        g = h.Current.NextLoadCaseKey;
        h.Execute(PropertyEdits.AddLoadCase("G2", LoadNature.Permanent));
        q = h.Current.NextLoadCaseKey;
        h.Execute(PropertyEdits.AddLoadCase("Q2", LoadNature.Variable));
        return h;
    }

    private static LoadCaseEntry Case(DocumentHistory h, int key) => h.Current.LoadCases.Single(c => c.Key == key);

    [Fact]
    public void Nodal_moments_prescribed_displacements_and_elongation()
    {
        var h = Portico(out var g, out _);
        Assert.True(h.Execute(LoadEdits.AddNodal(g, [2, 3], 0, 0, -10, my: 5)));
        Assert.Equal(new[] { 2, 3 }, Case(h, g).Loads.OfType<NodalLoad>().Select(l => l.Node.Id));
        Assert.All(Case(h, g).Loads.OfType<NodalLoad>(), l => Assert.Equal(5, l.My));

        // Recalque só nos nós com apoio (1 e 4); o 2 fica de fora.
        Assert.True(h.Execute(LoadEdits.AddSupportDisplacements(g, [1, 2], 0, 0, -0.01)));
        var settlement = Assert.Single(Case(h, g).Loads.OfType<SupportDisplacement>());
        Assert.Equal((1, -0.01), (settlement.Node.Id, settlement.Uz));
        Assert.False(h.Execute(LoadEdits.AddSupportDisplacements(g, [2], 0, 0, -0.01)));

        // Alongamento: a tela dá mm, o núcleo recebe m.
        h.Execute(DrawEdits.AddMemberLoads(g, [2], new MemberLoadSpec { Type = MemberLoadType.Elongation, Value = 5, Sign = 1 }));
        Assert.Equal(0.005, Assert.Single(Case(h, g).Loads.OfType<MemberElongation>()).Value, 12);

        // Tudo vai para o núcleo.
        var core = ModelBridge.ToModel(h.Current).LoadCases.Single(c => c.Name == "G2");
        Assert.Equal(2, core.NodalLoads.Count);
        Assert.Single(core.SupportDisplacements);
        Assert.Single(core.Elongations);
    }

    [Fact]
    public void Loads_on_selection_are_listed_deleted_and_copied_between_cases()
    {
        var h = Portico(out var g, out var q);
        h.Execute(DrawEdits.AddMemberLoads(g, [1, 2, 3], LoadDirection.GlobalZ, -2));
        h.Execute(DrawEdits.AddMemberLoads(q, [2], LoadDirection.GlobalZ, -3));
        h.Execute(LoadEdits.AddNodal(q, [2], 1, 0, 0));
        var beam = SelectionSet.Of(members: [2]);

        Assert.Equal(3, LoadEdits.On(h.Current, beam).Count); // G do modelo de exemplo, G2 e Q2
        Assert.Single(LoadEdits.On(h.Current, beam, g));
        Assert.Equal(2, LoadEdits.On(h.Current, SelectionSet.Of(nodes: [2])).Count); // Fx do exemplo e a de Q2

        // Copiar as cargas da viga de G para Q: somam às que já estão.
        Assert.True(h.Execute(LoadEdits.CopyTo(g, q, beam)));
        Assert.Equal(3, Case(h, q).Loads.Count);
        Assert.False(h.Execute(LoadEdits.CopyTo(g, g, beam)));

        // Apagar só no caso ativo, depois em todos.
        Assert.True(h.Execute(LoadEdits.DeleteOn(beam, q)));
        Assert.Single(Case(h, q).Loads); // sobrou a nodal no nó 2
        Assert.Equal(3, Case(h, g).Loads.Count);
        Assert.True(h.Execute(LoadEdits.DeleteOn(beam)));
        Assert.Equal(2, Case(h, g).Loads.Count);
        h.Undo();
        Assert.Equal(3, Case(h, g).Loads.Count);

        // Duplicar o caso: mesmas cargas e natureza, logo depois do original.
        h.Execute(PropertyEdits.UpdateLoadCase(g, c => c with { Description = "peso das telhas" }));
        Assert.True(h.Execute(LoadEdits.Duplicate(g, "G2 (cópia)")));
        var copy = h.Current.LoadCases[h.Current.LoadCases.FindIndex(c => c.Key == g) + 1];
        Assert.Equal(("G2 (cópia)", LoadNature.Permanent, "peso das telhas", 3), (copy.Name, copy.Nature, copy.Description, copy.Loads.Count));
        Assert.NotEqual(g, copy.Key);
    }

    [Fact]
    public void Member_point_loads_are_drawn()
    {
        var h = Portico(out var g, out _);
        h.Execute(DrawEdits.AddMemberLoads(g, [2], new MemberLoadSpec { Type = MemberLoadType.Point, Value = 10, Sign = -1, Axis = 2, Start = 0.5, RelativePositions = true }));
        var scene = SceneModel.Build(h.Current, loadCaseKey: g);
        var p = Assert.Single(scene.PointLoads);
        Assert.Equal(2, p.MemberId);
        Assert.Equal(new Vec3(2.5, 0, 3), p.At);
        Assert.Equal(new Vec3(0, 0, -10), p.Force);
    }
}
