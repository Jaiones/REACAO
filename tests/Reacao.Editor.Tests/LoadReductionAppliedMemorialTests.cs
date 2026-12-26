using Reacao.Codes.Memorial;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Reports;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Redução da NBR 6120 aplicada (Analysis.LoadReduction, do Motor): o memorial deixa de dizer "não aplicada" e diz o que
/// mudou. Prédio de LoadReductionDesignForcesTests: cobertura no topo e cinco pisos residenciais a cada 3 m; pela Tabela 19,
/// de cima para baixo, αₙ = 1,0; 1,0; 1,0; 1,0; 0,8; 0,6 (NBR 6120:2019, 6.12; mesmos números do Nbr6120ReductionTests).
/// </summary>
public sealed class LoadReductionAppliedMemorialTests
{
    [Fact]
    public void Applied_reduction_is_explained_with_the_floors_and_is_not_a_pending_item()
    {
        var m = new StructuralModel();
        for (var k = 0; k <= 6; k++)
            m.AddNode(k + 1, 0, 0, 3 * k);
        for (var k = 0; k < 6; k++)
            m.AddMember(new Member(k + 1, m.GetNode(k + 1), m.GetNode(k + 2), SampleModels.W, SampleModels.Steel));
        m.AddSupport(Support.Fixed(m.GetNode(1)));
        var g = new LoadCase("G") { Nature = LoadNature.Permanent };
        var q = new LoadCase("Q") { Nature = LoadNature.Variable };
        for (var k = 2; k <= 7; k++)
        {
            g.Add(new NodalLoad(m.GetNode(k), Fz: -50));
            q.Add(new NodalLoad(m.GetNode(k), Fz: -100));
        }

        m.AddLoadCase(g);
        m.AddLoadCase(q);
        m.AddCombination(new LoadCombination("ELU", [(g, 1.4), (q, 1.4)]) { Kind = CombinationKind.UltimateNormal });
        m.LoadReductionFloors = [new LoadReductionFloor(18, "cobertura", false), .. Enumerable.Range(1, 5).Select(k => new LoadReductionFloor(3 * k, "residencial", true))];
        m.Analysis = m.Analysis with { LoadReduction = true };
        var set = AnalysisRunner.Run(ModelBridge.FromModel(m), 1, TestContext.Current.CancellationToken);

        var doc = ProjectMemorial.Build(m, set, ApostilaLevel.Technical);

        Assert.DoesNotContain(doc.Outside, l => l.Contains("não aplicada", StringComparison.Ordinal));
        var loads = doc.Chapters.Single(c => c.Title == "Cargas e reações");
        Assert.Contains(loads.Paragraphs, p => p.StartsWith("Redução das cargas variáveis da ABNT NBR 6120:2019 (6.12 e Tabela 19) aplicada", StringComparison.Ordinal)
                                              && p.Contains("(Q)", StringComparison.Ordinal) && p.Contains("fundações", StringComparison.Ordinal));
        var floors = loads.Tables.Single(t => t.Title.StartsWith("Pisos da redução", StringComparison.Ordinal));
        Assert.Equal(["1,00", "1,00", "1,00", "1,00", "0,80", "0,60"], floors.Rows.Select(r => r[3]));
        Assert.Equal("não", floors.Rows[0][2]); // cobertura
        // Valor aplicado por trecho: uso acumulado 500 → 480 no trecho 2 e 600 → 540 no trecho 1 (de baixo).
        var cuts = loads.Tables.Single(t => t.Title.StartsWith("Força normal tirada", StringComparison.Ordinal));
        Assert.Equal("60,00", cuts.Rows.Single(r => r[0] == "1")[3]);
        Assert.Equal("20,00", cuts.Rows.Single(r => r[0] == "2")[3]);
        Assert.Equal(2, cuts.Rows.Count);
    }
}
