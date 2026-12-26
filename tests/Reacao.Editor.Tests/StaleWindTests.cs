using Reacao.Codes.Memorial;
using Reacao.Codes.Wind;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Reports;
using Reacao.Editor.Results;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Vento gerado por um gerador mais antigo (a torção do prédio e o canto reentrante mudaram em 26/12, por exemplo): além do
/// aviso ao abrir o arquivo e no "O que falta", a conferência, o resultado e o memorial dizem quais casos gerar de novo.
/// </summary>
public class StaleWindTests
{
    private static StructuralModel Shed()
    {
        var w = SampleModels.Frame().Members.First();
        var d = GeneratorEdits.Shed(new Vec3(0, 0, 0), 20, [6, 6, 6], 6, 8, 2, w.Section, w.Section, w.Section, w.Section, w.Material,
            SupportType.Fixed, loadPanels: true).Apply(ModelDocument.Empty());
        var m = ModelBridge.ToModel(d with { Wind = new WindSettings { V0 = 30, Cpi = [0.2, -0.3] } });
        foreach (var c in WindCaseGenerator.Generate(m).Cases)
            m.AddLoadCase(c.Case);
        return m;
    }

    [Fact]
    public void Wind_from_an_older_generator_is_a_pending_item_in_results_and_memorial()
    {
        var fresh = Shed();
        Assert.Empty(AnalysisRunner.StaleWindCases(fresh));
        Assert.DoesNotContain(AnalysisRunner.Verify(ModelBridge.FromModel(fresh)), x => x.Code == "VENTO_DESATUALIZADO");

        // O gerador antigo: um pano do primeiro caso com outro valor.
        var doc = ModelBridge.FromModel(Shed());
        var first = doc.LoadCases.First(c => c.WindOrigin is not null);
        var i = first.Loads.FindIndex(l => l is PanelLoad);
        doc = PropertyEdits.SetLoad(first.Key, i, ((PanelLoad)first.Loads[i]) with { Value = ((PanelLoad)first.Loads[i]).Value + 0.1 }).Apply(doc);
        var old = ModelBridge.ToModel(doc);
        Assert.Equal([first.Name], AnalysisRunner.StaleWindCases(old));
        Assert.Equal([first.Name], WindEdits.StaleCases(doc));

        var check = Assert.Single(AnalysisRunner.Verify(doc), x => x.Code == "VENTO_DESATUALIZADO");
        Assert.Equal(MessageSeverity.Warning, check.Severity);
        Assert.Contains(first.Name, check.Text);
        var run = AnalysisRunner.Run(doc, 0, TestContext.Current.CancellationToken);
        Assert.True(run.HasResults); // avisa, não impede o cálculo
        Assert.Contains(ProjectMemorial.Build(old, run, ApostilaLevel.Technical).Outside, l => l.Contains("Vento desatualizado") && l.Contains(first.Name));
    }
}
