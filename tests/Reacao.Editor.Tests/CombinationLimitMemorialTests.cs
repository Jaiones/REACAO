using Reacao.Codes.Memorial;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Reports;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

// Galpão com ponte rolante (25/12): a NBR 8681 passa do limite de combinações, nada é verificado e a tela e o memorial
// mostravam só "calcule com uma combinação última" ou um memorial sem barras, sem o motivo.
public sealed class CombinationLimitMemorialTests
{
    private static readonly Material Steel = new("A572", 2.0e8, 78.5, 7.7e7, 1.2e-5, 7.85) { Kind = MaterialKind.Steel };

    // Permanente e duas variáveis com limite de 2 combinações nos critérios: a geração passa do limite.
    private static StructuralModel Beam(string limit)
    {
        var m = new StructuralModel
        {
            Criteria = new ProjectCriteria { Code = "NBR8681:2025", Level = CriteriaLevel.Advanced },
        };
        m.Criteria.Options["limite"] = limit;
        var s = new Section("viga", 0.008, 1.5e-4, 1e-5, 1e-7);
        var a = m.AddNode(1, 0, 0, 0);
        var b = m.AddNode(2, 6, 0, 0);
        m.AddSupport(Support.Fixed(a));
        m.AddSupport(Support.Fixed(b));
        var member = m.AddMember(new Member(1, a, b, s, Steel));
        foreach (var (name, nature) in new[] { ("G", LoadNature.Permanent), ("Q", LoadNature.Variable), ("V", LoadNature.Wind) })
        {
            var c = new LoadCase(name) { Nature = nature };
            c.Add(new MemberUniformLoad(member, LoadDirection.GlobalZ, -1));
            m.AddLoadCase(c);
        }

        return m;
    }

    [Fact]
    public void Over_the_limit_the_analysis_says_why_nothing_is_checked()
    {
        var m = Beam("2");
        var set = AnalysisRunner.Run(ModelBridge.FromModel(m), 1, TestContext.Current.CancellationToken);
        var message = Assert.Single(set.Messages, x => x.Code == AnalysisRunner.CombinationsMissingCode);
        Assert.Equal(MessageSeverity.Error, message.Severity);
        Assert.Contains("passou de 2 combinações", message.Text, StringComparison.Ordinal);
        Assert.True(set.HasResults); // os casos saem; só a verificação fica de fora

        var doc = ProjectMemorial.Build(m, set, ApostilaLevel.Technical);
        Assert.StartsWith("Nada foi verificado (barras, ligações e fundações)", doc.Outside[0], StringComparison.Ordinal);
        Assert.DoesNotContain(doc.Outside, l => l.StartsWith("Cálculo: Nada foi verificado", StringComparison.Ordinal)); // uma vez só
        Assert.StartsWith("Conclusão: Nada foi verificado", doc.Opening[0].Paragraphs[^1], StringComparison.Ordinal);
    }

    [Fact]
    public void Within_the_limit_there_is_no_message()
    {
        var set = AnalysisRunner.Run(ModelBridge.FromModel(Beam("2000")), 1, TestContext.Current.CancellationToken);
        Assert.DoesNotContain(set.Messages, x => x.Code == AnalysisRunner.CombinationsMissingCode);
    }
}
