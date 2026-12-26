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

        // Prancha: por direção, uma planta e um corte no plano do vento, com cada pano rotulado pelo Ce e pela pressão Ce·q.
        var figures = ProjectMemorial.WindFigures(model);
        var directions = memorial.Panels.Select(p => p.Direction).Distinct().ToList();
        Assert.Equal(2 * directions.Count, figures.Count);
        var first = memorial.Panels.First(p => p.Direction == directions[0]);
        Assert.StartsWith("<svg", figures[0]);
        Assert.Contains($"P{first.Panel}: {first.Ce.ToString("0.00", PtBr)} · {(first.Ce * first.Q).ToString("0.00", PtBr)}", figures[0]);
        Assert.Equal(6, figures[0].Split("P", StringSplitOptions.None).Count(x => x.Length > 0 && char.IsDigit(x[0])));
        // Corte: as duas águas e as duas paredes de frente para o vento; as paralelas ficam só na planta.
        Assert.Contains("corte no plano do vento", figures[1]);
        var inCut = figures[1].Split("P", StringSplitOptions.None).Count(x => x.Length > 0 && char.IsDigit(x[0]));
        Assert.Equal(4, inCut);
        Assert.Empty(ProjectMemorial.WindFigures(ModelBridge.ToModel(d)));

        // Texto para o revisor refazer à mão: q(z), a geometria das tabelas, o Ce médio, p = q·(Ce − Cpi) e um exemplo
        // cujo número sai da própria linha da tabela de coeficientes.
        var howTo = ProjectMemorial.WindHowTo(model);
        Assert.Equal(5, howTo.Count);
        Assert.StartsWith("Como refazer à mão", howTo[0]);
        Assert.Contains("20 × 18 m", howTo[1]);
        var ex = memorial.Panels.First(t => t.Kind.StartsWith("parede", StringComparison.Ordinal) && t.Ce > 0);
        Assert.Contains($"pano {ex.Panel} a ", howTo[4]);
        Assert.Contains($"= {(ex.Q * (ex.Ce + 0.3)).ToString("0.###", PtBr)} kN/m²", howTo[4]);
        Assert.Empty(ProjectMemorial.WindHowTo(ModelBridge.ToModel(d)));
    }

    private static readonly System.Globalization.CultureInfo PtBr = System.Globalization.CultureInfo.GetCultureInfo("pt-BR");
}
