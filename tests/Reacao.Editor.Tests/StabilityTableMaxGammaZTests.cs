using Reacao.Core.Loading;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Reports;
using Reacao.Codes.Memorial;
using Reacao.Codes.Stability;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

// O texto da estabilidade diz "γz (até …)"; a linha do maior γz de cada direção tem de estar no quadro. No Beachlife de 02/01/2027 o texto dizia
// 8,412 e nenhuma linha tinha esse valor, porque a pior da direção era escolhida pelo B2.
public sealed class StabilityTableMaxGammaZTests
{
    [Fact]
    public void The_largest_gamma_z_of_each_direction_is_a_row_of_the_table()
    {
        var culture = System.Globalization.CultureInfo.GetCultureInfo("pt-BR");
        var (m, g, w) = ProjectMemorialStabilityTests.Frame(gravity: 600);
        // Vento contrário no 1º andar: E1 tem o maior B2 e E2 o maior γz; as duas têm a mesma observação, e só a primeira
        // ficava no quadro por ela.
        var low = new LoadCase("V2") { Nature = LoadNature.Wind };
        foreach (var n in m.Nodes.Where(n => n.Z == 3))
            low.Add(new NodalLoad(n, Fx: -5));
        m.AddLoadCase(low);
        m.AddCombination("E1", (g, 1.4), (w, 1.0), (low, 0.9));
        m.AddCombination("E2", (g, 1.4), (w, 1.4));
        var set = AnalysisRunner.Run(ModelBridge.FromModel(m), 1, TestContext.Current.CancellationToken, secondOrder: true);
        var chapter = Assert.Single(ProjectMemorial.Build(m, set, ApostilaLevel.Technical).Chapters, c => c.Title == "Estabilidade global");
        var table = chapter.Tables[0];
        foreach (var axis in new[] { 0, 1 })
        {
            var largest = set.States.Where(st => st.State is not null && m.Combinations.Any(c => c.Name == st.Name))
                .Select(st => StoreyBuilder.For(set, axis)(st.Name, st.State!) is { } input ? GlobalStability.GammaZ(input.Storeys).GammaZ : double.NaN)
                .Where(double.IsFinite).DefaultIfEmpty(double.NaN).Max();
            if (double.IsNaN(largest))
                continue; // o vento do teste é só em X
            Assert.True(table.Rows.Any(r => r[1] == (axis == 0 ? "X" : "Y") && r[2] == largest.ToString("0.000", culture)),
                largest + "\n" + string.Join("\n", table.Rows.Select(r => string.Join(" | ", r))));
        }
    }
}
