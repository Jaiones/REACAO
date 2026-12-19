using Reacao.Editor.Results;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.Editor.Tests;

// 5.4f: exportação dos resultados em CSV, sobre a viga biapoiada de ResultsTests.
public class ResultsCsvTests
{
    [Fact]
    public void Csv_export_has_displacements_reactions_and_forces_of_cases_and_combinations()
    {
        // Viga biapoiada do caso Q: reações qL/2 = 30 kN e M = qL²/8 = 45 kN·m no meio (Gere e Goodno, Tabela G-2, caso 1).
        var doc = ResultsTests.SimpleBeam();
        var set = AnalysisRunner.Run(doc, 1, cancel: TestContext.Current.CancellationToken);
        var csv = ResultsCsv.Write(SceneModel.Build(doc), set);
        var rows = csv.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.Split(';')).ToList();
        double N(string c) => double.Parse(c, System.Globalization.CultureInfo.GetCultureInfo("pt-BR"));

        Assert.Equal(3, rows.Count(r => r[0].StartsWith('#')));
        Assert.Equal(2, rows.Count(r => r[0] == "Q" && r.Length == 8 && N(r[4]) == ResultsTests.Q * ResultsTests.L / 2)); // fz nos dois apoios
        var mid = Assert.Single(rows, r => r[0] == "Q" && r.Length == 9 && r[2] == "3");
        Assert.Equal(ResultsTests.Q * ResultsTests.L * ResultsTests.L / 8, N(mid[7]), 6);
        Assert.Contains(rows, r => r[0] == "C1"); // combinações também; a envoltória não
        Assert.DoesNotContain(rows, r => r[0] == "");
    }

    [Fact]
    public void Envelope_table_has_max_and_min_rows_and_no_displacements()
    {
        // Envoltória de C1 = G + Q e C2 = G: reação qL/2 de 1,5·Q (45 kN) a 0,5·Q (15 kN).
        var doc = ResultsTests.SimpleBeam();
        var set = AnalysisRunner.Run(doc, 1, cancel: TestContext.Current.CancellationToken);
        var scene = SceneModel.Build(doc);
        var env = set.States[^1];
        Assert.Empty(ResultTables.Rows(scene, env, ResultTable.Displacements));
        var reactions = ResultTables.Rows(scene, env, ResultTable.Reactions);
        Assert.Equal(4, reactions.Count);
        Assert.All(reactions.Where(r => r.IsMin == false), r => Assert.Equal(1.5 * ResultsTests.Q * ResultsTests.L / 2, r.Values[2], 6));
        Assert.All(reactions.Where(r => r.IsMin == true), r => Assert.Equal(0.5 * ResultsTests.Q * ResultsTests.L / 2, r.Values[2], 6));
        var mid = ResultTables.Rows(scene, env, ResultTable.Forces).Where(r => r.X == ResultsTests.L / 2).ToList();
        Assert.Equal(1.5 * ResultsTests.Q * ResultsTests.L * ResultsTests.L / 8, mid.Single(r => r.IsMin == false).Values[4], 6);
        Assert.Equal(0.5 * ResultsTests.Q * ResultsTests.L * ResultsTests.L / 8, mid.Single(r => r.IsMin == true).Values[4], 6);
    }
}
