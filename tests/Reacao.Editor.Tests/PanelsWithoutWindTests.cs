using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Codes.Memorial;
using Reacao.Editor.Reports;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

// Galpão com a cumeeira fora das tabelas da norma: o gerador deixa o telhado sem vento, e a análise tem de dizer.
public class PanelsWithoutWindTests
{
    private static StructuralModel Model(bool roofLoaded)
    {
        var m = new StructuralModel();
        var steel = new Material("Aço", 200e6, 0.3, 78.5);
        var section = new Section("P", 0.01, 1e-4, 1e-4, 1e-6);
        var n = new[] { m.AddNode(1, 0, 0, 3), m.AddNode(2, 4, 0, 3), m.AddNode(3, 4, 4, 3), m.AddNode(4, 0, 4, 3) };
        for (var i = 0; i < 4; i++)
        {
            m.AddMember(new Member(i + 1, n[i], n[(i + 1) % 4], section, steel));
            m.AddSupport(new Support(n[i], [true, true, true, true, true, true]));
        }

        m.SetLoadPanel(new LoadPanel(7, n.Select(p => new Vector3(p.X, p.Y, p.Z)).ToList()));
        var wind = new LoadCase("Vento 0°") { WindOrigin = new WindCaseOrigin(0, 0.2) };
        if (roofLoaded)
            wind.Add(new PanelLoad(7, -0.5));
        else
            wind.Add(new NodalLoad(n[0], 1, 0, 0));
        m.AddLoadCase(wind);
        return m;
    }

    [Fact]
    public void Analysis_and_check_warn_about_a_panel_no_wind_case_loads()
    {
        var document = ModelBridge.FromModel(Model(roofLoaded: false));
        var check = Assert.Single(AnalysisRunner.Verify(document), m => m.Code == "PANO_SEM_VENTO");
        Assert.Equal(MessageSeverity.Warning, check.Severity);
        Assert.Contains(": P7.", check.Text);
        Assert.Contains("túnel virtual", check.Text);   // a saída oferecida: pressão à mão ou túnel
        Assert.Contains("Contra a segurança", check.Text);
        Assert.Equal([7], AnalysisRunner.UnloadedWindPanels(Model(roofLoaded: false)));
        var run = AnalysisRunner.Run(document, 0, TestContext.Current.CancellationToken);
        Assert.True(run.HasResults); // avisa, não impede o cálculo
        Assert.Contains(run.Messages, m => m.Code == "PANO_SEM_VENTO");

        Assert.DoesNotContain(AnalysisRunner.Verify(ModelBridge.FromModel(Model(roofLoaded: true))), m => m.Code == "PANO_SEM_VENTO");
    }

    [Fact]
    public void Memorial_keeps_the_panel_without_wind_as_a_pending_item()
    {
        var m = Model(roofLoaded: false);
        var run = AnalysisRunner.Run(ModelBridge.FromModel(m), 0, TestContext.Current.CancellationToken);
        var line = Assert.Single(ProjectMemorial.Build(m, run, ApostilaLevel.Technical).Outside, l => l.Contains("sem vento"));
        Assert.Contains("P7", line);
        Assert.Contains("túnel virtual", line);
    }

    [Fact]
    public void A_panel_left_out_of_the_wind_on_purpose_does_not_warn()
    {
        var m = Model(roofLoaded: false);
        m.Wind = new WindSettings { V0 = 30, Panels = [1] };
        Assert.DoesNotContain(AnalysisRunner.Verify(ModelBridge.FromModel(m)), x => x.Code == "PANO_SEM_VENTO");
    }

    [Fact]
    public void Panel_load_without_a_member_is_a_warning_not_a_note()
    {
        // Pano solto a 3 m das barras: os 0,5 · 1 · 1 kN não chegam a nenhuma e o cálculo sai sem eles.
        var m = Model(roofLoaded: true);
        m.SetLoadPanel(new LoadPanel(8, [new(10, 10, 3), new(11, 10, 3), new(11, 11, 3), new(10, 11, 3)]));
        m.LoadCases[0].Add(new PanelLoad(8, -0.5));
        var run = AnalysisRunner.Run(ModelBridge.FromModel(m), 0, TestContext.Current.CancellationToken);
        var lost = Assert.Single(run.Messages, x => x.Code == "CARGA_FORA_DO_CALCULO");
        Assert.Equal(MessageSeverity.Warning, lost.Severity);
        Assert.Contains("pano 8", lost.Text);
    }
}
