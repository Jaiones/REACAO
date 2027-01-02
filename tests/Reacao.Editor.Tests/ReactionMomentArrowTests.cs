using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Results;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.Editor.Tests;

// Momento de reação na vista (limitação "Reações na envoltória": só as forças eram desenhadas). Balanço engastado de
// comprimento L com carga uniforme q: reação vertical q·L e momento do engaste q·L²/2 (solução fechada de estática).
public sealed class ReactionMomentArrowTests
{
    private const double L = 4, Q = 10;
    private static readonly Section Beam = new("Viga", 4.2e-3, 6.57e-5, 7.27e-6, 1.3e-7);

    private static ModelDocument Cantilever()
    {
        var m = new StructuralModel();
        m.AddNode(1, 0, 0, 0);
        m.AddNode(2, L, 0, 0);
        m.AddMember(new Member(1, m.GetNode(1), m.GetNode(2), Beam, SampleModels.Steel));
        m.AddSupport(new Support(m.GetNode(1), [true, true, true, true, true, true]));
        var g = new LoadCase("G");
        g.Add(new MemberUniformLoad(m.GetMember(1), LoadDirection.GlobalZ, -Q));
        m.AddLoadCase(g);
        var d = ModelBridge.FromModel(m);
        d = PropertyEdits.AddCombination("C1", [new(d.LoadCases[0].Key, 1.0)]).Apply(d);
        d = PropertyEdits.AddCombination("C2", [new(d.LoadCases[0].Key, 0.5)]).Apply(d);
        return d;
    }

    private static Frame FrameOf(ModelDocument doc, int state)
    {
        var set = AnalysisRunner.Run(doc, 1, cancel: TestContext.Current.CancellationToken);
        var scene = SceneModel.Build(doc);
        var overlay = ResultSampler.Build(scene, set.States[state < 0 ? set.States.Count + state : state], 0, DiagramQuantity.None, reactions: true);
        var cam = new Camera();
        cam.SetOrientation(ViewOrientation.Isometric); // de frente, o vetor do momento em Y aponta para o olho e não aparece
        cam.Fit(scene.Bounds, 800, 600);
        return FrameBuilder.Build(scene, cam, 800, 600, new DisplayOptions { Results = overlay });
    }

    [Fact]
    public void Engaste_mostra_o_momento_em_seta_dupla()
    {
        var frame = FrameOf(Cantilever(), 0);
        var moment = Assert.Single(frame.ReactionArrows, a => a.IsMoment);
        Assert.Contains(frame.ResultLabels, l => l.Unit == "kN·m" && Math.Abs(Math.Abs(l.Value) - Q * L * L / 2) < 1e-6);
        Assert.Contains(frame.ResultLabels, l => l.Unit == "kN" && Math.Abs(l.Value - Q * L) < 1e-6);
        Assert.Equal(1, moment.ElementId);
    }

    [Fact]
    public void Envoltoria_escreve_o_menor_momento_tambem()
    {
        // Envoltória de G e 0,5·G: momento de q·L²/2 a q·L²/4, mesmo sinal: uma seta dupla com os dois valores.
        var frame = FrameOf(Cantilever(), -1);
        Assert.Single(frame.ReactionArrows, a => a.IsMoment);
        var moments = frame.ResultLabels.Where(l => l.Unit == "kN·m").Select(l => Math.Abs(l.Value)).OrderBy(v => v).ToList();
        Assert.Equal([Q * L * L / 4, Q * L * L / 2], moments, (a, b) => Math.Abs(a - b) < 1e-6);
    }
}
