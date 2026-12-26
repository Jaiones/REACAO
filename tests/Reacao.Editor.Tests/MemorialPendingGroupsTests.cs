using Reacao.Codes;
using Reacao.Codes.Design;
using Reacao.Codes.Memorial;
using Reacao.Codes.Trail;
using Reacao.Core.Model;
using Reacao.Editor.Reports;
using Xunit;

namespace Reacao.Editor.Tests;

// Memorial: quadro curto da situação no começo e pendências iguais juntas por motivo, contra a segurança primeiro
// (coordenador, 26/12).
public sealed class MemorialPendingGroupsTests
{
    private static ApostilaElement Element(int member, double u, params string[] codes) =>
        new($"Barra {member}", "ABNT NBR 8800", [new MemberCheck("t", "Compressão", new NormReference("ABNT NBR 8800", "2024", "5.3"), "ELU 1", 0, u, new CalcStep { Id = "t", Title = "t" })],
            codes.Select(c => new CriteriaIssue(CriteriaIssueKind.Note, c, $"Nota {c}.")).ToList())
        { Group = ProjectMemorial.SteelGroup, Member = member };

    [Fact]
    public void Situation_table_first_and_pending_grouped_unsafe_first()
    {
        var elements = new[]
        {
            Element(1, 0.5), Element(2, 0.6, "SEM_SERVICO"), Element(3, 0.7, "SEM_SERVICO"), Element(4, 0.4, "SEM_SERVICO"),
            Element(5, 0.3, "FLEXAO_OBLIQUA_VIGA"), Element(6, 1.2),
            new ApostilaElement("Barra 7", null, [], [new CriteriaIssue(CriteriaIssueKind.Error, "X", "Sem norma.")]) { Group = ProjectMemorial.SteelGroup },
        };

        var chapter = ProjectMemorial.Summary(new StructuralModel(), elements, new HashSet<string> { "ELU 1" }, [], 0);

        var situation = chapter.Tables[0];
        Assert.Equal("Situação dos elementos", situation.Title);
        Assert.Equal([ProjectMemorial.SteelGroup, "1", "4", "1", "1", "7"], situation.Rows.Single());
        var pending = Assert.Single(chapter.Tables, t => t.Title.StartsWith("Pendências por motivo", StringComparison.Ordinal));
        Assert.Equal("Pendências por motivo (4 ocorrências)", pending.Title);
        Assert.Equal(["Nota FLEXAO_OBLIQUA_VIGA", "Nota SEM_SERVICO"], pending.Rows.Select(r => r[0])); // a contra a segurança antes da mais comum
        Assert.Equal("3", pending.Rows[1][1]);
        Assert.Equal("pode ser contra a segurança", pending.Rows[0][2]);
        Assert.Equal("falta um dado ou detalhe", pending.Rows[1][2]);
        Assert.Equal(PendingReasons.Of("SEM_SERVICO").Action, pending.Rows[1][3]);
        Assert.Equal([0], pending.Pending);
    }
}
