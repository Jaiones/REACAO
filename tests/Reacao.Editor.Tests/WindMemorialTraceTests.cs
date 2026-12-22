using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Reports;
using Xunit;

namespace Reacao.Editor.Tests;

// Memorial rastreável do vento no memorial do projeto: o galpão com panos de ShedGeneratorTests (20 × 18 m, 6 m de pé-direito)
// traz o perfil de q pela cota e uma linha por pano e direção, os mesmos números do WindGeneration.Memorial (conferido no
// galpão do Pinheiro em WindTextbookTests).
public class WindMemorialTraceTests
{
    [Fact]
    public void Wind_chapter_gets_the_q_profile_and_the_panel_coefficients()
    {
        var w = SampleModels.Frame().Members.First();
        var d = GeneratorEdits.Shed(new Reacao.Editor.Scene.Vec3(0, 0, 0), 20, [6, 6, 6], 6, 8, 2, w.Section, w.Section, w.Section, w.Section, w.Material,
            SupportType.Fixed, loadPanels: true).Apply(ModelDocument.Empty());
        var model = ModelBridge.ToModel(d with { Wind = new WindSettings { V0 = 30, Cpi = [0.2, -0.3] } });
        var memorial = Reacao.Codes.Wind.WindCaseGenerator.Generate(model).Memorial!;

        var tables = ProjectMemorial.WindTrace(model).ToList();

        Assert.Equal(memorial.Profile.Count, tables[0].Rows.Count);
        Assert.Equal(memorial.Panels.Count, tables[1].Rows.Count);
        Assert.Equal(6 * memorial.Panels.Select(p => p.Direction).Distinct().Count(), tables[1].Rows.Count);
        Assert.Contains(tables[1].Rows, r => r[3].Contains("Tabela", StringComparison.Ordinal));
        Assert.Empty(ProjectMemorial.WindTrace(ModelBridge.ToModel(d))); // sem dados de vento, nada
    }
}
