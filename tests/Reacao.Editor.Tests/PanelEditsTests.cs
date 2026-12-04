using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Results;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Panos de carga pela tela e o Calcular passando pelo modelo de análise (ADR 0031). A distribuição é a do núcleo
/// (validada pelo Motor); aqui se confere o equilíbrio de corpo livre: a soma das reações verticais é q × área.
/// </summary>
public sealed class PanelEditsTests
{
    /// <summary>Quatro vigas de 4 m em quadrado a z = 3, sobre quatro pilares engastados; caso G sem peso próprio.</summary>
    private static DocumentHistory Bay()
    {
        var m = new StructuralModel();
        var c = new[] { (0.0, 0.0), (4, 0), (4, 4), (0, 4) };
        for (var i = 0; i < 4; i++)
        {
            m.AddNode(i + 1, c[i].Item1, c[i].Item2, 0);
            m.AddNode(i + 11, c[i].Item1, c[i].Item2, 3);
            m.AddMember(new Member(i + 1, m.GetNode(i + 1), m.GetNode(i + 11), SampleModels.W, SampleModels.Steel));
            m.AddSupport(Support.Fixed(m.GetNode(i + 1)));
        }

        for (var i = 0; i < 4; i++)
            m.AddMember(new Member(i + 11, m.GetNode(i + 11), m.GetNode((i + 1) % 4 + 11), SampleModels.W, SampleModels.Steel));
        m.AddLoadCase(new LoadCase("G"));
        return new DocumentHistory(ModelBridge.FromModel(m));
    }

    private static readonly Vec3[] Square = [new(0, 0, 3), new(4, 0, 3), new(4, 4, 3), new(0, 4, 3)];

    private static double VerticalReactions(ModelDocument d)
    {
        var set = AnalysisRunner.Run(d, 1);
        Assert.DoesNotContain(set.Messages, m => m.Severity == MessageSeverity.Error);
        var g = set.States.First(s => s.Name == "G").State!;
        return d.Supports.Keys.Sum(id => g.Reaction(id).Fz);
    }

    [Fact]
    public void Two_way_panel_takes_q_times_area_to_the_supports()
    {
        var h = Bay();
        var g = h.Current.LoadCases[0].Key;
        Assert.True(h.Execute(PanelEdits.Add(Square, PanelDistribution.TwoWay, null, g, -2.5)));
        var panel = Assert.Single(h.Current.LoadPanels.Values);
        Assert.Equal(16, PanelEdits.Area(panel), 9);
        Assert.Equal(-2.5, PanelEdits.LoadIn(h.Current, panel.Id, g));

        // Equilíbrio: 2,5 kN/m² × 16 m² = 40 kN para cima nos apoios.
        Assert.Equal(40, VerticalReactions(h.Current), 6);

        // Mais carga no mesmo caso soma; apagar o pano leva as cargas.
        h.Execute(PanelEdits.AddLoad(panel.Id, g, -0.5));
        Assert.Equal(48, VerticalReactions(h.Current), 6);
        Assert.True(h.Execute(PanelEdits.Delete(panel.Id)));
        Assert.Empty(h.Current.LoadPanels);
        Assert.Empty(h.Current.LoadCases[0].Loads);
    }

    [Fact]
    public void One_way_panel_needs_a_span_and_conserves_the_load()
    {
        Assert.NotEmpty(PanelEdits.Problems(Square, PanelDistribution.OneWay, null));
        Assert.NotEmpty(PanelEdits.Problems(Square, PanelDistribution.OneWay, new Vec3(0, 0, 1))); // perpendicular ao pano
        Assert.Single(PanelEdits.Problems(Square.Take(2).ToList(), PanelDistribution.TwoWay, null));

        var h = Bay();
        var g = h.Current.LoadCases[0].Key;
        h.Execute(PanelEdits.Add(Square, PanelDistribution.OneWay, new Vec3(1, 0, 0), g, -1));
        Assert.Equal(16, VerticalReactions(h.Current), 6);
    }

    [Fact]
    public void Placement_considered_in_analysis_reaches_the_solver_model()
    {
        var h = Bay();
        var placement = new SectionPlacement { LocalOffsetAtStart = new Vector3(0, 0, -0.2), LocalOffsetAtEnd = new Vector3(0, 0, -0.2), AffectsAnalysis = true };
        h.Execute(MemberDesignEdits.Set(new Dictionary<int, (MemberDesign, SectionPlacement)> { [11] = (MemberDesign.Default, placement) }));
        var (model, _, canRun) = AnalysisRunner.Prepare(h.Current);
        Assert.True(canRun);
        Assert.NotEqual(Vector3.Zero, model!.Members.First(m => m.Id == 11).OffsetAtStart);
        Assert.Equal(Vector3.Zero, ModelBridge.ToModel(h.Current).Members.First(m => m.Id == 11).OffsetAtStart); // o documento não muda
    }

    [Fact]
    public void Drawn_beam_loads_follow_the_same_distribution_and_add_up_to_q_times_area()
    {
        var h = Bay();
        var g = h.Current.LoadCases[0].Key;
        h.Execute(PanelEdits.Add(Square, PanelDistribution.TwoWay, null, g, -2.5));
        var scene = SceneModel.Build(h.Current, loadCaseKey: g);
        Assert.Equal(4, scene.PanelBeamLoads.Count); // as quatro vigas, nenhum pilar
        var total = scene.PanelBeamLoads.Sum(l => l.Values.Sum() * (l.B - l.A).Length / l.Values.Count);
        Assert.Equal(-40, total, 1); // perfil amostrado em 25 pontos por barra: 0,1 kN de tolerância
        // Duas direções num quadrado: triângulo em cada viga, máximo no meio (q · L/2 = 5 kN/m).
        var beam = scene.PanelBeamLoads[0].Values;
        Assert.Equal(5, beam.Select(Math.Abs).Max(), 0);
        Assert.True(Math.Abs(beam[0]) < Math.Abs(beam[12]));

        // Sem caso, ou caso sem carga de pano, não há perfil.
        Assert.Empty(SceneModel.Build(h.Current).PanelBeamLoads);
    }

    [Fact]
    public void Panels_are_selected_picked_and_deleted_with_the_selection()
    {
        var h = Bay();
        var g = h.Current.LoadCases[0].Key;
        h.Execute(PanelEdits.Add(Square, PanelDistribution.TwoWay, null, g, -1));
        var sel = SelectionSet.Of(members: [11], panels: [1]);
        Assert.Equal(2, sel.Count);
        Assert.Equal([1], SelectionSet.All(h.Current).Panels);
        Assert.Empty(sel.Filter(ElementKinds.Members).Panels);
        Assert.Single(LoadEdits.On(h.Current, SelectionSet.Of(panels: [1])));

        // Clique dentro do pano, vista de cima, longe das barras.
        var camera = new Camera { Projection = Projection.Orthographic, ViewHeight = 6 };
        camera.SetOrientation(ViewOrientation.Top);
        camera.Target = new Vec3(2, 2, 3);
        var frame = FrameBuilder.Build(SceneModel.Build(h.Current), camera, 800, 600);
        var center = camera.Project(new Vec3(2, 2, 3), 800, 600).Screen;
        Assert.Equal(new PickHit(PickKind.Panel, 1), frame.Pick(center));

        Assert.True(h.Execute(ModelEdits.DeleteSelection(sel)));
        Assert.Empty(h.Current.LoadPanels);
        Assert.Empty(h.Current.LoadCases[0].Loads);
        Assert.False(h.Current.Members.ContainsKey(11));
        Assert.Empty(sel.Prune(h.Current).Panels);
    }

    [Fact]
    public void Inspector_edits_change_distribution_and_replace_the_case_load()
    {
        var h = Bay();
        var g = h.Current.LoadCases[0].Key;
        h.Execute(PanelEdits.Add(Square, PanelDistribution.TwoWay, null, g, -1));
        h.Execute(PanelEdits.AddLoad(1, g, -1));
        Assert.True(h.Execute(PanelEdits.SetLoad([1], g, -3)));
        Assert.Single(h.Current.LoadCases[0].Loads);
        Assert.Equal(-3, PanelEdits.LoadIn(h.Current, 1, g));
        Assert.True(h.Execute(PanelEdits.SetDistribution([1], PanelDistribution.OneWay, new Vec3(1, 0, 0))));
        Assert.Equal(PanelDistribution.OneWay, h.Current.LoadPanels[1].Distribution);
        Assert.Throws<InvalidOperationException>(() => h.Execute(PanelEdits.SetDistribution([1], PanelDistribution.OneWay, new Vec3(0, 0, 1))));
        Assert.Equal(48, VerticalReactions(h.Current), 6);
        Assert.True(h.Execute(PanelEdits.SetLoad([1], g, 0)));
        Assert.Empty(h.Current.LoadCases[0].Loads);
    }
}
