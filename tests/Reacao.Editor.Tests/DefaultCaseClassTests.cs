using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

// Beachlife (02/01/2027): Q1, G2 e G3 sem classe levavam ψ de depósito e γg 1,5 (NBR 8681:2025, Tabelas 1 e 6) sem
// destaque, até alguém ler o memorial. Agora é pendência CLASSE_PADRAO, com os nomes dos casos.
public class DefaultCaseClassTests
{
    private static StructuralModel Model(bool classified)
    {
        var m = new StructuralModel();
        var steel = new Material("Aço", 200e6, 0.3, 78.5);
        var section = new Section("P", 0.01, 1e-4, 1e-4, 1e-6);
        var a = m.AddNode(1, 0, 0, 0);
        var b = m.AddNode(2, 4, 0, 0);
        m.AddMember(new Member(1, a, b, section, steel));
        m.AddSupport(new Support(a, [true, true, true, true, true, true]));
        m.AddSupport(new Support(b, [true, true, true, false, false, false]));
        var pp = new LoadCase("PP", includeSelfWeight: true) { Nature = LoadNature.Permanent };
        var g2 = new LoadCase("G2") { Nature = LoadNature.Permanent, GammaClass = classified ? "construtivos-gerais" : null };
        var q1 = new LoadCase("Q1") { Nature = LoadNature.Variable, PsiClass = classified ? "uso-sem-predominancia" : null };
        foreach (var c in new[] { pp, g2, q1 })
        {
            c.Add(new MemberUniformLoad(m.GetMember(1), LoadDirection.GlobalZ, -1));
            m.AddLoadCase(c);
        }
        return m;
    }

    [Fact]
    public void Cases_without_class_are_flagged_by_name()
    {
        Assert.Equal(["G2", "Q1"], AnalysisRunner.CasesWithDefaultClass(Model(false)));
        var message = Assert.Single(AnalysisRunner.Verify(ModelBridge.FromModel(Model(false))), x => x.Code == "CLASSE_PADRAO");
        Assert.Equal(MessageSeverity.Warning, message.Severity);
        Assert.StartsWith("Caso(s) sem classe própria: G2, Q1.", message.Text);

        Assert.Empty(AnalysisRunner.CasesWithDefaultClass(Model(true)));
    }
}
