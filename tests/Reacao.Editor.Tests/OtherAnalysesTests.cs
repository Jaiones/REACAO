using System.Runtime.CompilerServices;
using Reacao.Core.IO;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Reacao.Solver;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>P-Delta, modal e flambagem pela tela (pedido do consolidador): o runner do editor, com as configurações do projeto.</summary>
public sealed class OtherAnalysesTests
{
    private static ModelDocument Example([CallerFilePath] string here = "") => ModelBridge.FromModel(ModelFile.FromJson(File.ReadAllText(
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "Reacao.App", "Examples", "galpao-20x18.reacao")))));

    private static double MaxU(ResultState s, ModelDocument d) =>
        d.Nodes.Keys.Max(id => s.State!.Displacement(id) is var u ? Math.Sqrt(u.Ux * u.Ux + u.Uy * u.Uy + u.Uz * u.Uz) : 0);

    [Fact]
    public void PDelta_solves_the_combinations_in_second_order_and_reports_the_ones_that_lose_stiffness()
    {
        var d = Example();
        var linear = AnalysisRunner.Run(d, 1, TestContext.Current.CancellationToken);
        var second = AnalysisRunner.Run(d, 1, TestContext.Current.CancellationToken, secondOrder: true);

        // As que convergem saem do P-Delta: os deslocamentos mudam em relação à 1ª ordem (crescem com compressão e diminuem
        // com tração, como no vento que levanta o telhado).
        var solved = second.States.Where(s => s.Kind == ResultKind.Combination).ToList();
        Assert.NotEmpty(solved);
        foreach (var c2 in solved)
        {
            Assert.IsType<AnalysisResult>(c2.State);
            var c = linear.States.Single(s => s.Name == c2.Name);
            Assert.NotEqual(MaxU(c, d), MaxU(c2, d), 9);
        }

        // As que perdem a rigidez (o galpão de exemplo tem nós sem travamento na 2ª ordem) viram erro com o nome dela.
        var lost = linear.States.Where(s => s.Kind == ResultKind.Combination).Select(s => s.Name).Except(solved.Select(s => s.Name));
        Assert.All(lost, name => Assert.Contains(second.Messages, m => m.Severity == MessageSeverity.Error && m.Text.StartsWith(name)));
    }

    [Fact]
    public void Modal_gives_one_state_per_mode_with_frequency_and_a_drawn_shape()
    {
        var d = Example();
        var set = AnalysisRunner.RunModal(d, 1, TestContext.Current.CancellationToken);
        Assert.False(set.HasErrors, string.Join("; ", set.Messages.Select(m => m.Text)));
        Assert.Equal(d.Analysis.Modal.Modes, set.States.Count);
        Assert.All(set.States, s => Assert.Equal(ResultKind.Mode, s.Kind));
        var f = set.States.Select(s => s.Mode!.Value).ToList();
        Assert.True(f.All(x => x > 0));
        Assert.Equal(f.OrderBy(x => x), f);
        Assert.NotNull(set.States[0].Mode!.Period);

        // A forma aparece dentro das barras (não só nos nós) e o desenho tem deformada.
        var scene = Scene.SceneModel.Build(d);
        var overlay = ResultSampler.Build(scene, set.States[0], ResultSampler.AutoDeformedScale(scene, set.States[0]), DiagramQuantity.None, false);
        Assert.NotEmpty(overlay.Deformed);
        var m = d.Members.Keys.First();
        Assert.NotNull(ResultSampler.DisplacementAt(set.States[0], m, d.Members[m].Length / 2));

        // Junta com a estática do mesmo modelo; calcular de novo troca os modos.
        var stat = AnalysisRunner.Run(d, 1, TestContext.Current.CancellationToken);
        var both = stat.Append(set).Append(set);
        Assert.Equal(stat.States.Count + set.States.Count, both.States.Count);
    }

    [Fact]
    public void Buckling_uses_the_first_combination_by_default_and_gives_the_factors()
    {
        var d = Example();
        d = d with { Analysis = d.Analysis with { Buckling = d.Analysis.Buckling with { Modes = 2 } } };
        var set = AnalysisRunner.RunBuckling(d, 1, TestContext.Current.CancellationToken);
        Assert.False(set.HasErrors, string.Join("; ", set.Messages.Select(m => m.Text)));
        Assert.Equal(2, set.States.Count);
        Assert.All(set.States, s => Assert.True(s.Mode!.Value > 0));
        Assert.True(set.States[0].Mode!.Value <= set.States[1].Mode!.Value);
    }
}

/// <summary>Forma do modo dentro da barra: Hermite pelas rotações dos nós.</summary>
public sealed class ModeShapeStateTests
{
    [Fact]
    public void A_beam_with_only_end_rotations_bends_in_the_middle()
    {
        var m = new Reacao.Core.Model.StructuralModel();
        m.AddNode(1, 0, 0, 0);
        m.AddNode(2, 4, 0, 0);
        m.AddMember(new Reacao.Core.Model.Member(1, m.GetNode(1), m.GetNode(2), SampleModels.W, SampleModels.Steel));
        // Primeiro modo da biapoiada: rotações opostas nas pontas em torno de Y (deflexão em Z).
        var shape = new Dictionary<int, NodeDisplacement> { [1] = new(1, 0, 0, 0, 0, -1, 0), [2] = new(2, 0, 0, 0, 0, 1, 0) };
        var s = new ModeShapeState(shape, m);
        var (_, _, uz) = s.At(1, 2);
        Assert.Equal(1.0, Math.Abs(uz), 9); // L/4 · θ = 4/4
        Assert.Equal(0, s.At(1, 0).Uz, 12);
    }
}
