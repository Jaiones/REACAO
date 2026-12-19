using Reacao.Editor.Results;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.Editor.Tests;

// Tabelas e CSV de resultados nas unidades de exibição: a viga biapoiada de ResultsTests (reação qL/2 e M = qL²/8 no meio,
// Gere e Goodno, Tabela G-2, caso 1) em tf, cm e mm; 1 tf = 9,80665 kN.
public class ResultsUnitsTests
{
    private static readonly DisplayUnits Tf = new(ForceUnit.TonneForce, LengthUnit.Centimeter, LengthUnit.Millimeter);

    [Fact]
    public void Csv_in_display_units_converts_values_positions_and_titles()
    {
        var doc = ResultsTests.SimpleBeam();
        var set = AnalysisRunner.Run(doc, 1, cancel: TestContext.Current.CancellationToken);
        var csv = ResultsCsv.Write(SceneModel.Build(doc), set, Tf);
        var rows = csv.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.Split(';')).ToList();
        double N(string c) => double.Parse(c, System.Globalization.CultureInfo.GetCultureInfo("pt-BR"));

        Assert.Contains("# Deslocamentos dos nós (mm, rad)", csv);
        Assert.Contains("# Reações de apoio (tf, tf·cm)", csv);
        Assert.Contains("# Esforços nas barras (tf, tf·cm), eixos locais", csv);
        var qL2 = ResultsTests.Q * ResultsTests.L / 2 / DisplayUnits.StandardGravity;
        Assert.Equal(2, rows.Count(r => r[0] == "Q" && r.Length == 8 && r[1] != "" && Math.Abs(N(r[4]) - qL2) < 1e-9));
        var mid = Assert.Single(rows, r => r[0] == "Q" && r.Length == 9 && r[2] == "300"); // x = 3 m = 300 cm
        Assert.Equal(ResultsTests.Q * ResultsTests.L * ResultsTests.L / 8 / DisplayUnits.StandardGravity * 100, N(mid[7]), 6);
    }

    [Fact]
    public void Rotations_stay_in_radians()
    {
        Assert.Equal("rad", ResultTables.Unit(ResultTable.Displacements, 4, Tf));
        Assert.Equal("mm", ResultTables.Unit(ResultTable.Displacements, 2, Tf));
        Assert.Equal(new[] { 1000, 0, 0, 0.5, 0, 0 }, ResultTables.Convert(ResultTable.Displacements, [1, 0, 0, 0.5, 0, 0], Tf));
    }
}
