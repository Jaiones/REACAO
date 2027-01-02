using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

// Beachlife (02/01/2027): a caixa d'água de 6,05 a 8,85 m não tinha pano de vento e ficava sem força nenhuma, sem aviso.
public class ExposedWithoutWindTests
{
    private static StructuralModel Model(double panelTop)
    {
        var m = new StructuralModel();
        var steel = new Material("Aço", 200e6, 0.3, 78.5);
        var section = new Section("P", 0.01, 1e-4, 1e-4, 1e-6);
        var a = m.AddNode(1, 0, 0, 0);
        var b = m.AddNode(2, 0, 0, 3);
        var c = m.AddNode(3, 0, 0, 6);   // pilar da caixa acima da cobertura
        m.AddMember(new Member(1, a, b, section, steel));
        m.AddMember(new Member(2, b, c, section, steel));
        m.AddSupport(new Support(a, [true, true, true, true, true, true]));
        m.SetLoadPanel(new LoadPanel(1, [new(0, 0, 0), new(0, 4, 0), new(0, 4, panelTop), new(0, 0, panelTop)]));
        var wind = new LoadCase("Vento 0°") { WindOrigin = new WindCaseOrigin(0, 0.2) };
        wind.Add(new PanelLoad(1, -0.5));
        m.AddLoadCase(wind);
        return m;
    }

    [Fact]
    public void Members_above_the_wind_panels_are_flagged()
    {
        var x = AnalysisRunner.ExposedWithoutWind(Model(3));
        Assert.NotNull(x);
        Assert.Equal(6, x.Value.Top, 6);
        Assert.Equal(3, x.Value.PanelTop, 6);
        Assert.Equal([2], x.Value.Members);
        var message = Assert.Single(AnalysisRunner.Verify(ModelBridge.FromModel(Model(3))), m => m.Code == "VOLUME_SEM_VENTO");
        Assert.Equal(MessageSeverity.Warning, message.Severity);
        Assert.Contains("até 6 m, acima do topo dos panos de vento (3 m)", message.Text);

        Assert.Null(AnalysisRunner.ExposedWithoutWind(Model(6)));
        Assert.DoesNotContain(AnalysisRunner.Verify(ModelBridge.FromModel(Model(6))), m => m.Code == "VOLUME_SEM_VENTO");
    }

    // Fachada esquecida: com um pano só, no plano x = 0, o vento a 90° e a 270° não tem onde agir.
    [Fact]
    public void Faces_without_wind_panels_are_flagged()
    {
        var m = Model(6);
        var message = Assert.Single(AnalysisRunner.Verify(ModelBridge.FromModel(m)), x => x.Code == "FACE_SEM_VENTO");
        Assert.Equal(MessageSeverity.Warning, message.Severity);
        Assert.StartsWith("Fachada(s) sem vento: +Y sem pano; −Y sem pano.", message.Text);
        Assert.Equal(["+Y", "−Y"], AnalysisRunner.UncoveredWindFaces(m).Select(f => f.Side));
    }
}
