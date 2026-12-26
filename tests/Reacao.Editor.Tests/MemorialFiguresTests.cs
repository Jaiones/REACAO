using System.Text.RegularExpressions;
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

/// <summary>
/// Figuras do memorial: vista, deformada e diagramas. Balanço de 3 m (W 200 x 15, Iy = 1,3e-5 m⁴, E = 200 GPa, sem
/// deformação por cortante) com 10 kN na ponta: flecha PL³/(3EI) = 34,6 mm e momento no engaste PL = 30 kN·m
/// (Gere e Goodno, Mecânica dos Materiais, 7ª ed., Tabela G-1, caso 4).
/// </summary>
public sealed class MemorialFiguresTests
{
    private static (StructuralModel Model, ResultSet Set) Cantilever()
    {
        var m = new StructuralModel();
        m.AddNode(1, 0, 0, 0);
        m.AddNode(2, 3, 0, 0);
        m.AddMember(new Member(1, m.GetNode(1), m.GetNode(2), SampleModels.Wsmall, SampleModels.Steel));
        m.AddSupport(Support.Fixed(m.GetNode(1)));
        var p = new LoadCase("P");
        p.Add(new NodalLoad(m.GetNode(2), Fz: -10));
        m.AddLoadCase(p);
        m.AddCombination(new LoadCombination("ELU", [(p, 1.0)]) { Kind = CombinationKind.UltimateNormal });
        m.AddCombination(new LoadCombination("ELS", [(p, 1.0)]) { Kind = CombinationKind.ServiceRare });
        return (m, AnalysisRunner.Run(ModelBridge.FromModel(m), 1, TestContext.Current.CancellationToken));
    }

    private static ApostilaElement Element(int member, double u) =>
        new($"Barra {member} (W 200 x 15)", "ABNT NBR 8800",
            [new MemberCheck("FLEXAO", "Flexão", new NormReference("ABNT NBR 8800", "2008", "5.4.2"), "ELU", 0, u, new CalcStep { Id = "FLEXAO", Title = "Flexão" })], [])
        { Member = member };

    // Números dos atributos sempre com ponto (o PDF e os navegadores não leem "12,5").
    private static void AttributesWithDot(string svg) => Assert.DoesNotMatch(new Regex("=\"[^\"]*\\d,\\d[^\"]*\""), Regex.Replace(svg, "points=\"[^\"]*\"", ""));

    [Fact]
    public void Deformed_shape_gives_the_cantilever_tip_deflection()
    {
        var (m, set) = Cantilever();

        var svg = MemorialFigures.Deformed(m, set)!;

        Assert.Contains("combinação ELS", svg, StringComparison.Ordinal); // a de serviço, não a última
        Assert.Contains("maior deslocamento 34,6 mm (nó 2)", svg, StringComparison.Ordinal);
        Assert.Contains("elevação XZ", svg, StringComparison.Ordinal);
        AttributesWithDot(svg);
    }

    [Fact]
    public void Diagram_of_the_most_stressed_member_shows_the_fixed_end_moment()
    {
        var (m, set) = Cantilever();

        var svg = Assert.Single(MemorialFigures.Diagrams(m, set, [Element(1, 0.7)]));

        Assert.Contains("Viga de Aço de maior aproveitamento: Barra 1 (W 200 x 15)", svg, StringComparison.Ordinal);
        Assert.Matches(">-?30,0<", svg); // momento no engaste
        Assert.Matches(">-?10,0<", svg); // cortante constante
        AttributesWithDot(svg);
    }

    [Fact]
    public void Memorial_has_the_figures_chapter_with_view_deformed_and_diagrams()
    {
        var (m, set) = Cantilever();

        var doc = ProjectMemorial.Build(m, set, ApostilaLevel.Technical);

        var chapter = doc.Chapters.Single(c => c.Title == "Figuras do modelo e dos resultados");
        Assert.StartsWith("<svg", chapter.Figures[0], StringComparison.Ordinal);
        Assert.Contains("vista do modelo (elevação XZ), 1 barra(s), 1 apoio(s)", chapter.Figures[0], StringComparison.Ordinal);
        Assert.Contains(" m (elevação XZ)", chapter.Figures[0], StringComparison.Ordinal); // barra de escala
        Assert.Contains(chapter.Figures, f => f.Contains("deformada da combinação ELS", StringComparison.Ordinal));
        Assert.All(chapter.Figures, AttributesWithDot);
    }
}
