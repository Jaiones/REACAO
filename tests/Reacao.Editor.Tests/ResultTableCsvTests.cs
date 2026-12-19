using Reacao.Core.IO;
using Reacao.Editor.Results;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Resultados em CSV, ida e volta (roteiro 6.3): o que o aplicativo exporta (5.4f) volta pelo leitor do núcleo com os
/// mesmos estados, nós, barras, seções e valores (10 algarismos significativos). Viga biapoiada de ResultsTests, com
/// M = qL²/8 no meio (Gere e Goodno, Tabela G-2, caso 1).
/// </summary>
public sealed class ResultTableCsvTests
{
    [Fact]
    public void Leitor_devolve_o_que_a_exportacao_escreveu()
    {
        var doc = ResultsTests.SimpleBeam();
        var set = AnalysisRunner.Run(doc, 1, cancel: TestContext.Current.CancellationToken);
        var scene = SceneModel.Build(doc);

        var rows = ResultTableCsv.Read(ResultsCsv.Write(scene, set), out var errors);

        Assert.Empty(errors);
        var states = set.States.Where(s => s.Kind is ResultKind.Case or ResultKind.Combination && s.State is not null).ToList();
        foreach (var table in new[] { ResultTable.Displacements, ResultTable.Reactions, ResultTable.Forces })
        {
            var expected = states.SelectMany(s => ResultTables.Rows(scene, s, table).Select(r => (s.Name, r))).ToList();
            var read = rows.Where(r => (r.X is not null) == (table == ResultTable.Forces) && r.Values.Count == 6
                && (table == ResultTable.Forces || r.Table.StartsWith(table == ResultTable.Reactions ? "Reações" : "Deslocamentos"))).ToList();
            Assert.Equal(expected.Count, read.Count);
            foreach (var ((state, e), r) in expected.Zip(read))
            {
                Assert.Equal((state, e.Id), (r.State, r.Id));
                Assert.Equal(e.X, r.X);
                foreach (var (a, b) in e.Values.Zip(r.Values))
                    Assert.Equal(a, b, Math.Max(Math.Abs(a), 1) * 1e-9);
            }
        }

        var mid = rows.Single(r => r.State == "Q" && r.Id == 1 && r.X == ResultsTests.L / 2);
        Assert.Equal(ResultsTests.Q * ResultsTests.L * ResultsTests.L / 8, mid.Values[4], 6);
    }

    [Fact]
    public void Linha_com_numero_errado_vira_erro_com_a_linha()
    {
        ResultTableCsv.Read("# Reações\nestado;no;fx\nQ;1;abc\nQ;2;3,5", out var errors);

        Assert.Equal(3, Assert.Single(errors).Line);
    }
}
