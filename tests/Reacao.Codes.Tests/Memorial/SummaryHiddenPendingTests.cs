using Reacao.Codes.Design;
using Reacao.Codes.Memorial;
using Reacao.Codes.Trail;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests.Memorial;

/// <summary>
/// Releitura do resumido contra o técnico (26/12): com mais de 20 elementos com pendência, os que ficam só no técnico eram
/// contados como "todos atendem", e o técnico os mostra "atende com pendência". O resumido agora diz quantos têm pendência.
/// </summary>
public class SummaryHiddenPendingTests
{
    private static ApostilaElement Element(int id, double u, bool pending) =>
        new($"Barra {id}", "ABNT NBR 8800",
            [new MemberCheck("FLEXAO", "Flexão", new NormReference("ABNT NBR 8800", "2024", "5.4.2"), "ELU", 0, u, new CalcStep { Id = "FLEXAO", Title = "Flexão" })],
            pending ? [new CriteriaIssue(CriteriaIssueKind.Note, "SEM_SERVICO", "Sem combinação de serviço.")] : []);

    private static string Html(Func<int, bool> pending) =>
        new ApostilaDocument(ApostilaLevel.Summary, MemorialBuilder.Build(new StructuralModel()),
            Enumerable.Range(1, 30).Select(i => Element(i, 0.28 + 0.02 * i, pending(i))).ToList()).ToHtml();

    [Fact]
    public void Hidden_elements_with_pending_are_not_called_all_ok()
    {
        Assert.Contains("10 de 30 elementos ficam só no quadro do memorial técnico; todos atendem com pendência, com aproveitamento até 0,48.",
            Html(_ => true), StringComparison.Ordinal);
        // 22 com pendência (barras 9 a 30) e 8 sem: ficam de fora as 8 sem pendência e as 2 menores com pendência.
        Assert.Contains("10 de 30 elementos ficam só no quadro do memorial técnico; atendem, 2 deles com pendência, com aproveitamento até 0,48.",
            Html(i => i >= 9), StringComparison.Ordinal);
    }
}
