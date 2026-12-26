using Reacao.Codes.Concrete;
using Reacao.Core.Model;
using Reacao.Editor.Reports;
using Xunit;

namespace Reacao.Editor.Tests;

// Capítulo "Espaçamento livre das barras": o encontro entre duas vigas vem das duas e sai uma vez; nó ou emenda (até
// 0,5 m da ponta) separado do aperto no vão (coordenador, 26/12, prédio de Paiva).
public sealed class BarSpacingMemorialTests
{
    [Fact]
    public void Each_encounter_is_counted_once_and_joints_are_apart_from_spans()
    {
        var m = new StructuralModel();
        m.AddNode(1, 0, 0, 0);
        m.AddNode(2, 5, 0, 0);
        m.AddNode(3, 10, 0, 0);
        var section = new Section("v", 0.12, 1e-3, 1e-3, 1e-3);
        var concrete = new Material("C30", 30e6, 25, 12e6);
        m.AddMember(new Member(1, m.GetNode(1), m.GetNode(2), section, concrete));
        m.AddMember(new Member(2, m.GetNode(2), m.GetNode(3), section, concrete));
        IReadOnlyList<SpacingIssue> issues =
        [
            new(1, "N3", 2, "N4", 4.6, 0.8, 0.009, 0.02),   // emenda sobre o apoio, vista da viga 1
            new(2, "N4", 1, "N3", -0.4, 0.8, 0.009, 0.02),  // a mesma, vista da viga 2
            new(1, "N1", 99, "N1", 0.0, 0.3, 0.010, 0.0228), // contra a barra de um pilar (fora das vigas)
            new(2, "N1", 2, "N2", 1.0, 2.0, 0.016, 0.0228),  // no vão
        ];
        var chapter = Assert.IsType<Reacao.Codes.Memorial.MemorialChapter>(ProjectMemorial.BarSpacing(m, issues));
        Assert.Contains("3 encontros", chapter.Paragraphs[0]);
        Assert.Contains("2 em nó ou emenda", chapter.Paragraphs[0]);
        Assert.Contains("1 no vão", chapter.Paragraphs[0]);
        Assert.Equal([2, 1], chapter.Tables.Select(t => t.Rows.Count));
    }
}
