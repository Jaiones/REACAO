using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

// Prédio de concreto de um projeto real (02/01/2027): as combinações últimas, escritas à mão, eram só
// "1,4G + 0,98Q + 1,4V" nas quatro direções. A sobrecarga nunca entrava como ação principal (NBR 8681:2025, 5.1.3.1:
// γq·Q1 + Σ γq·ψ0·Qj), e faltava a 1,4G + 1,4Q; o programa calculava sem avisar.
public class VariableNeverPrincipalTests
{
    private static StructuralModel Model(bool principal, bool serviceOnly = false)
    {
        var m = new StructuralModel();
        var steel = new Material("Aço", 200e6, 0.3, 78.5);
        var section = new Section("P", 0.01, 1e-4, 1e-4, 1e-6);
        var a = m.AddNode(1, 0, 0, 0);
        var b = m.AddNode(2, 4, 0, 0);
        m.AddMember(new Member(1, a, b, section, steel));
        m.AddSupport(new Support(a, [true, true, true, true, true, true]));
        m.AddSupport(new Support(b, [true, true, true, false, false, false]));
        // Sem natureza, como no arquivo do projeto: os nomes não dizem ao programa o que é permanente.
        var g = new LoadCase("G", includeSelfWeight: true);
        var q = new LoadCase("Q");
        var v = new LoadCase("V");
        var t = new LoadCase("T");
        foreach (var c in new[] { g, q, v, t })
        {
            c.Add(new MemberUniformLoad(m.GetMember(1), LoadDirection.GlobalZ, -1));
            m.AddLoadCase(c);
        }
        m.AddCombination(new LoadCombination("SERV G+Q", [(g, 1), (q, 1)]));
        m.AddCombination(new LoadCombination("ELU 1,4G+0,98Q+1,4V", [(g, 1.4), (q, 0.98), (v, 1.4)]));
        if (principal)
            m.AddCombination(new LoadCombination("ELU 1,4G+1,4Q+0,84V", [(g, 1.4), (q, 1.4), (v, 0.84)]));
        // O caso só numa de serviço (nome ELS) não conta como última.
        m.AddCombination(new LoadCombination("ELS G+T", [(g, 1), (t, 1)]));
        if (!serviceOnly)
            m.AddCombination(new LoadCombination("ELU 1,4G+1,2T", [(g, 1.4), (t, 1.2)]));
        return m;
    }

    [Fact]
    public void Variable_never_principal_in_hand_written_ultimate_combinations_is_flagged()
    {
        Assert.Equal([("Q", 1.0)], AnalysisRunner.VariablesNeverPrincipal(Model(principal: false)));
        var message = Assert.Single(AnalysisRunner.Verify(ModelBridge.FromModel(Model(principal: false))), x => x.Code == "VARIAVEL_NUNCA_PRINCIPAL");
        Assert.Equal(MessageSeverity.Warning, message.Severity);
        Assert.StartsWith("Caso(s) que não entram como ação principal em nenhuma combinação última: Q (no máximo 1).", message.Text);

        Assert.Empty(AnalysisRunner.VariablesNeverPrincipal(Model(principal: true)));
        Assert.Equal([("T", 0.0)], AnalysisRunner.VariablesNeverPrincipal(Model(principal: true, serviceOnly: true)));
    }
}
