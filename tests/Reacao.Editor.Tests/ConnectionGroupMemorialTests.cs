using Reacao.Catalogs;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Memorial;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Reports;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

// "Eu não vou repetir 300 vezes o cálculo" (João, 29/12/2026): ligações iguais têm uma conta por extenso, a da que governa,
// e uma linha cada uma no quadro.
public sealed class ConnectionGroupMemorialTests
{
    [Fact]
    public void Equal_bases_print_the_calculation_once_and_a_table_row_each()
    {
        var m = new StructuralModel();
        var steel = new Material("A572", 2.0e8, 78.5, 7.7e7, 1.2e-5, 7.85) { Kind = MaterialKind.Steel };
        var section = ProfileCatalogs.FindAll("W 200 x 26,6")[0].ToCoreSection();
        var g = new LoadCase("G") { Nature = LoadNature.Permanent };
        for (var i = 1; i <= 3; i++)
        {
            var (a, b) = (m.AddNode(2 * i - 1, 5 * i, 0, 0), m.AddNode(2 * i, 5 * i, 0, 3));
            m.AddSupport(Support.Fixed(a));
            m.AddMember(new Member(i, a, b, section, steel));
            g.Add(new NodalLoad(b, Fx: 2, Fz: -100 * i));
        }

        m.AddLoadCase(g);
        m.AddCombination("ELU", (g, 1.25));
        m.Connections = [.. Enumerable.Range(1, 3).Select(i => new ColumnBaseConnection(i, 2 * i - 1, i, 1, 4, 0.025, 0.05, 0.15, 0.05, "MR250", "ASTM A36", 25e3))];

        var doc = ProjectMemorial.Build(m, AnalysisRunner.Run(ModelBridge.FromModel(m), 1, TestContext.Current.CancellationToken), ApostilaLevel.Technical);
        var bases = doc.Elements.Where(e => e.Group == ProjectMemorial.ConnectionGroup).ToList();
        Assert.Equal(3, bases.Count);
        var lead = Assert.Single(bases, e => !e.Covered);
        Assert.Equal(bases.Max(e => e.Governing!.Utilization), lead.Governing!.Utilization);
        Assert.Contains("as ligações 1, 2.", lead.Alike, StringComparison.Ordinal);

        var html = doc.ToHtml();
        Assert.All(bases, e => Assert.Contains($"<td>{e.Name}</td>", html, StringComparison.Ordinal));
        int Titles(ApostilaElement e) => System.Text.RegularExpressions.Regex.Count(html, $"<h3>[^<]*{System.Text.RegularExpressions.Regex.Escape(e.Name)}</h3>");
        Assert.Equal(1, bases.Sum(Titles));
        Assert.Equal(1, Titles(lead));
        // A folha da barra segue com a conta da ligação dela.
        Assert.Contains("<details", doc.ElementHtml(bases.First(e => e.Covered)), StringComparison.Ordinal);
    }
}
