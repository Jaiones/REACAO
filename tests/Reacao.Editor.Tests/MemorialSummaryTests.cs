using Reacao.Codes;
using Reacao.Codes.Design;
using Reacao.Codes.Memorial;
using Reacao.Codes.Trail;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Reports;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

// Comparação com os memoriais recebidos do galpão 10 x 20 m e da árvore de Natal (25/12): faltavam o resumo na abertura,
// as reações por apoio, os perfis utilizados e uma pendência legível quando centenas de barras têm a mesma nota.
public sealed class MemorialSummaryTests
{
    private static readonly Material Steel = new("A572", 2.0e8, 78.5, 7.7e7, 1.2e-5, 7.85) { Kind = MaterialKind.Steel };

    // Viga biapoiada de 6 m (rótula e apoio móvel em x) com q = 10 kN/m: cada apoio leva q·L/2 = 30 kN por unidade de γ.
    private static (StructuralModel Model, ResultSet Set) Beam()
    {
        var m = new StructuralModel();
        var s = new Section("viga", 0.008, 1.5e-4, 1e-5, 1e-7) { Bounds = new SectionBounds(-0.2, 0.2, -0.08, 0.08) };
        var a = m.AddNode(1, 0, 0, 0);
        var b = m.AddNode(2, 6, 0, 0);
        m.AddSupport(new Support(a, [true, true, true, true, false, false]));
        m.AddSupport(new Support(b, [false, true, true, true, false, false]));
        var member = m.AddMember(new Member(1, a, b, s, Steel));
        var g = new LoadCase("G") { Nature = LoadNature.Permanent };
        g.Add(new MemberUniformLoad(member, LoadDirection.GlobalZ, -10));
        m.AddLoadCase(g);
        return (m, AnalysisRunner.Run(ModelBridge.FromModel(m), 1, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void Support_table_gives_the_envelope_of_each_restrained_component()
    {
        var (m, _) = Beam();
        var g = m.LoadCases.Single();
        m.AddCombination(new LoadCombination("ELU 1", [(g, 1.4)]) { Kind = CombinationKind.UltimateNormal });
        m.AddCombination(new LoadCombination("ELU 2", [(g, 1.0)]) { Kind = CombinationKind.UltimateNormal });
        var set = AnalysisRunner.Run(ModelBridge.FromModel(m), 1, TestContext.Current.CancellationToken);
        var doc = ProjectMemorial.Build(m, set, ApostilaLevel.Technical);

        var table = doc.Chapters.Single(c => c.Title == "Cargas e reações").Tables.Single(t => t.Title.StartsWith("Reações de apoio", StringComparison.Ordinal));
        Assert.Equal(2, table.Rows.Count);
        // q·L/2 = 10 × 6 / 2 = 30 kN em cada apoio: 1,4 × 30 = 42 e 1,0 × 30 = 30.
        Assert.Equal("42,00 (ELU 1) / 30,00 (ELU 2)", table.Rows[0][5]);
        Assert.Equal("ux uy uz rx presos", table.Rows[0][2]);
        Assert.Equal("livre", table.Rows[1][3]); // o apoio móvel não prende x
        Assert.Equal("livre", table.Rows[0][7]); // nem a rotação em y

        var summary = Assert.Single(doc.Opening);
        Assert.Equal("Resumo dos resultados", summary.Title);
        Assert.Contains(summary.Paragraphs, p => p.Contains("Fz = 42,00 kN no apoio do nó 1 (ELU 1); nenhum apoio é arrancado.", StringComparison.Ordinal));
        var html = doc.ToHtml();
        Assert.True(html.IndexOf("Resumo dos resultados", StringComparison.Ordinal) < html.IndexOf("Pendências do projeto", StringComparison.Ordinal));
    }

    private static ApostilaElement Element(int member, double u, string combination = "ELU 1", params CriteriaIssue[] notes) =>
        new($"Barra {member}", "ABNT NBR 8800", [new MemberCheck("t", "Compressão", new NormReference("ABNT NBR 8800", "2024", "5.3"), combination, 0, u, new CalcStep { Id = "t", Title = "t" })], notes)
        { Group = ProjectMemorial.SteelGroup, Member = member };

    [Fact]
    public void Summary_counts_bands_and_names_the_worst_of_each_profile()
    {
        var (m, _) = Beam();
        var other = new Section("outro", 0.004, 1e-5, 1e-5, 1e-7);
        m.AddMember(new Member(2, m.GetNode(1), m.GetNode(2), other, Steel));
        m.AddMember(new Member(3, m.GetNode(1), m.GetNode(2), other, Steel));
        var deflection = new ApostilaElement("Barra 3", "ABNT NBR 8800", [
            new MemberCheck("c", "Compressão", new NormReference("ABNT NBR 8800", "2024", "5.3"), "ELU 1", 0, 0.6, new CalcStep { Id = "c", Title = "c" }),
            new MemberCheck("f", "Flecha total", new NormReference("ABNT NBR 8800", "2024", "Anexo B"), "ELS 1", 3, 0.8, new CalcStep { Id = "f", Title = "f" })], [])
            { Group = ProjectMemorial.SteelGroup, Member = 3 };
        var elements = new[] { Element(1, 0.2), Element(2, 0.95), deflection };

        var chapter = ProjectMemorial.Summary(m, elements, new HashSet<string> { "ELU 1" }, [], 0);

        Assert.Contains(chapter.Paragraphs, p => p.StartsWith("Barras de aço: 3 elemento(s) verificado(s) pela ABNT NBR 8800; aproveitamento máximo 0,95 (Barra 2, Compressão (5.3), ELU 1) e médio 0,65; todos atendem.", StringComparison.Ordinal));
        Assert.Equal("Conclusão: todos os elementos verificados atendem.", chapter.Paragraphs[^1]);
        var bands = chapter.Tables.Single(t => t.Title == "Elementos por faixa de aproveitamento");
        Assert.Equal(["1", "0", "0", "1", "1", "0"], bands.Rows.Select(r => r[1]));
        var profiles = chapter.Tables.Single(t => t.Title == "O mais solicitado de cada perfil");
        Assert.Equal(["Barras de aço: outro", "2", "Barra 2", "Compressão (5.3)", "ELU 1", "0,95"], profiles.Rows[0]);
        var service = chapter.Tables.Single(t => t.Title.StartsWith("Serviço", StringComparison.Ordinal));
        Assert.Equal(["Flecha total (Anexo B)", "Barra 3", "ELS 1", "0,80"], service.Rows.Single());
    }

    [Fact]
    public void Pending_line_counts_by_reason_and_cites_only_the_first_names()
    {
        var holes = new CriteriaIssue(CriteriaIssueKind.Note, "TRACAO_SEM_FUROS", "Tração com área líquida igual à bruta.");
        var (m, _) = Beam();
        var doc = new ApostilaDocument(ApostilaLevel.Summary, MemorialBuilder.Build(m), [.. Enumerable.Range(1, 12).Select(i => Element(i, 0.5, "ELU 1", holes))]);
        var line = Assert.Single(doc.PendingSummary());
        Assert.Equal("Barras de aço: 12 atendem com pendência (Barra 1, Barra 2, Barra 3, Barra 4, Barra 5, Barra 6, Barra 7, Barra 8, Barra 9, Barra 10 e mais 2). " +
            "Por motivo: 12 × Tração com área líquida igual à bruta.", line);
    }

    [Fact]
    public void Profiles_table_sums_count_length_and_mass()
    {
        var (m, _) = Beam();
        var table = ProjectMemorial.Profiles(m)!;
        // Pelo peso específico: 0,008 m² × 6 m × 78,5 kN/m³ = 3,768 kN ÷ 9,80665 m/s² = 384,2 kg.
        Assert.Equal(["viga", "A572", "1", "6,0", "384", "100,0"], table.Rows[0]);
        Assert.Equal("Total das barras", table.Rows[^1][0]);
    }
}
