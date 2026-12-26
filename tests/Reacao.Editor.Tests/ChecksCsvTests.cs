using Reacao.Codes;
using Reacao.Codes.Design;
using Reacao.Codes.Memorial;
using Reacao.Codes.Trail;
using Reacao.Editor.Reports;
using Xunit;

namespace Reacao.Editor.Tests;

// Verificação em planilha (coordenador, 26/12): uma linha por elemento; pendência nunca sai como "atende".
public sealed class ChecksCsvTests
{
    private static ApostilaElement Element(int member, double u, bool pending = false) =>
        new($"Barra {member}", "ABNT NBR 8800", [new MemberCheck("t", "Compressão; flexão", new NormReference("ABNT NBR 8800", "2024", "5.3"), "ELU 1", 1.5, u, new CalcStep { Id = "t", Title = "t" })],
            pending ? [new CriteriaIssue(CriteriaIssueKind.Note, "SEM_SERVICO", "Sem combinação de serviço.")] : [])
        { Group = ProjectMemorial.SteelGroup, Member = member };

    [Fact]
    public void One_row_per_element_with_situation_and_quoted_cells()
    {
        var notChecked = new ApostilaElement("Barra 4", null, [], [new CriteriaIssue(CriteriaIssueKind.Error, "X", "Sem norma.")]) { Group = ProjectMemorial.SteelGroup };
        var doc = new ApostilaDocument(ApostilaLevel.Technical, MemorialBuilder.Build(new Reacao.Core.Model.StructuralModel()), [Element(1, 0.5), Element(2, 0.8, pending: true), Element(3, 1.2), notChecked]);

        var lines = ChecksCsv.Write(doc).TrimEnd().Split(Environment.NewLine);

        Assert.Equal(ChecksCsv.Header, lines[0]);
        Assert.Equal(5, lines.Length);
        Assert.EndsWith(";atende;", lines[1], StringComparison.Ordinal);
        Assert.Contains(";\"Compressão; flexão\";5.3;ELU 1;1,5;0,800;atende com pendência;Sem combinação de serviço.", lines[2], StringComparison.Ordinal);
        Assert.Contains(";1,200;não atende;", lines[3], StringComparison.Ordinal);
        Assert.Contains(";não verificado;", lines[4], StringComparison.Ordinal);
    }
}
