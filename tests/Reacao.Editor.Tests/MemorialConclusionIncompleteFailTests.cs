using Reacao.Codes;
using Reacao.Codes.Design;
using Reacao.Codes.Memorial;
using Reacao.Codes.Trail;
using Reacao.Core.Model;
using Reacao.Editor.Reports;
using Xunit;

namespace Reacao.Editor.Tests;

// Leitura do memorial do Superleste (02/01/2027): com as combinações desatualizadas a conclusão dizia só "gere as
// combinações de novo", escondendo as 2 barras que já reprovavam e a flecha da laje em vermelho.
public sealed class MemorialConclusionIncompleteFailTests
{
    private static ApostilaElement Element(int member, double u) =>
        new($"Barra {member}", "ABNT NBR 6118", [new MemberCheck("t", "Flexão", new NormReference("ABNT NBR 6118", "2023", "17"), "ELU 1", 0, u, new CalcStep { Id = "t", Title = "t" })], [])
        { Group = ProjectMemorial.ConcreteGroup, Member = member };

    private static string Conclusion(double u) =>
        Assert.Single(ProjectMemorial.Summary(new StructuralModel(), [Element(1, u)], new HashSet<string> { "ELU 1" }, [], 0,
            incomplete: "Há combinações geradas que não correspondem mais aos critérios atuais.").Paragraphs, p => p.StartsWith("Conclusão:", StringComparison.Ordinal));

    [Fact]
    public void Incompleta_com_reprovacao_diz_que_ja_reprova()
    {
        Assert.Contains("já há itens que não atendem", Conclusion(1.32), StringComparison.Ordinal);
        Assert.DoesNotContain("não atendem", Conclusion(0.8), StringComparison.Ordinal);
    }
}
