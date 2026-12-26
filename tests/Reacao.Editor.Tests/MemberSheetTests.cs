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
/// Folha de esforços da barra: diagramas na combinação que governa, a verificação e o que está nas pontas, tirados do
/// memorial. Balanço de MemorialFiguresTests (3 m, 10 kN na ponta): momento no engaste PL = 30 kN·m
/// (Gere e Goodno, Mecânica dos Materiais, 7ª ed., Tabela G-1, caso 4).
/// </summary>
public sealed class MemberSheetTests
{
    [Fact]
    public void Sheet_gathers_diagram_check_and_the_connection_at_the_end()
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
        var set = AnalysisRunner.Run(ModelBridge.FromModel(m), 1, TestContext.Current.CancellationToken);
        MemberCheck Check(double u) => new("FLEXAO", "Flexão", new NormReference("ABNT NBR 8800", "2024", "5.4.2"), "ELU", 0, u, new CalcStep { Id = "FLEXAO", Title = "Flexão" });
        var memorial = new ApostilaDocument(ApostilaLevel.Summary, MemorialBuilder.Build(m),
        [
            new ApostilaElement("Barra 1 (W 200 x 15)", "ABNT NBR 8800", [Check(0.7)], []) { Member = 1 },
            new ApostilaElement("Base de pilar (nó 1)", "ABNT NBR 8800", [Check(0.4)], []) { Group = ProjectMemorial.ConnectionGroup, Node = 1 },
            new ApostilaElement("Ligação longe (nó 9)", "ABNT NBR 8800", [Check(0.9)], []) { Group = ProjectMemorial.ConnectionGroup, Node = 9 },
        ]);

        var html = MemberSheet.Html(m, set, memorial, 1)!;

        Assert.Contains("<h1>Barra 1 (W 200 x 15, Aço)</h1>", html, StringComparison.Ordinal);
        Assert.Contains("Combinação ELU, a que governa a verificação.", html, StringComparison.Ordinal);
        Assert.Matches(">-?30,0<", html); // momento no engaste
        Assert.Contains("Aproveitamento 0,70 (Flexão), combinação ELU; atende.", html, StringComparison.Ordinal);
        Assert.Contains("<details", html, StringComparison.Ordinal); // a verificação por extenso, mesmo vindo do resumido
        Assert.Contains("Nó 1: Base de pilar (nó 1) — aproveitamento 0,40, atende.", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Ligação longe", html, StringComparison.Ordinal);
        Assert.Null(MemberSheet.Html(m, set, memorial, 99));
    }
}
