using Reacao.Catalogs;
using Reacao.Codes.Memorial;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Reports;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Folha da viga de concreto: a armadura adotada (a do dimensionamento ou a editada no arquivo) com o detalhamento.
/// Viga biapoiada de 6 m, 20 × 50 cm, C30, q = 20 kN/m de cálculo: M = qL²/8 = 90 kN·m no meio do vão
/// (Gere e Goodno, Mecânica dos Materiais, 7ª ed., Tabela G-2, caso 1).
/// </summary>
public sealed class MemberSheetConcreteTests
{
    private static (StructuralModel Model, ResultSet Set) Beam()
    {
        var m = new StructuralModel();
        m.AddNode(1, 0, 0, 0);
        m.AddNode(2, 6, 0, 0);
        m.AddMember(new Member(1, m.GetNode(1), m.GetNode(2),
            CoreAdapters.ToCoreSection(new Reacao.Catalogs.Sections.RectangleSection(0.20, 0.50)),
            CoreAdapters.ToCoreMaterial(Reacao.Catalogs.Materials.Concrete.FromFck(30)))
        { Design = new MemberDesign { Role = MemberRole.Beam } });
        m.AddSupport(new Support(m.GetNode(1), [true, true, true, true, false, false]));
        m.AddSupport(new Support(m.GetNode(2), [false, true, true, false, false, false]));
        var q = new LoadCase("Q");
        q.Add(new MemberUniformLoad(m.GetMember(1), LoadDirection.GlobalZ, -20));
        m.AddLoadCase(q);
        m.AddCombination(new LoadCombination("ELU", [(q, 1.0)]) { Kind = CombinationKind.UltimateNormal });
        return (m, AnalysisRunner.Run(ModelBridge.FromModel(m), 1, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void Beam_sheet_shows_the_adopted_and_the_edited_reinforcement()
    {
        var (m, set) = Beam();
        var memorial = new ApostilaDocument(ApostilaLevel.Technical, Reacao.Codes.Memorial.MemorialBuilder.Build(m), []);

        var html = MemberSheet.Html(m, set, memorial, 1)!;
        Assert.Contains("<h2>Armadura adotada</h2>", html, StringComparison.Ordinal);
        Assert.Contains("Viga 20 × 50 cm", html, StringComparison.Ordinal);
        Assert.Contains("escolhida pelo dimensionamento", html, StringComparison.Ordinal);
        Assert.Matches(">-?90,0<", html); // momento no meio do vão, no diagrama
        Assert.DoesNotContain("class=\"falha\"", html, StringComparison.Ordinal);

        m.Reinforcements = [new MemberReinforcement(1) { Bottom = new BarSet(2, 0.010) }];
        var edited = MemberSheet.Html(m, set, memorial, 1)!;
        Assert.Contains("editada no arquivo: inferior 2 φ 10", edited, StringComparison.Ordinal);
        Assert.Contains("class=\"falha\"", edited, StringComparison.Ordinal); // 2 φ 10 não cobre o As da flexão
    }
}

/// <summary>Folha da laje: só as linhas da laje nas tabelas do memorial, e a armadura editada quando há.</summary>
public sealed class SlabSheetTests
{
    [Fact]
    public void Slab_sheet_keeps_only_its_rows_and_the_edited_mesh()
    {
        var m = new StructuralModel();
        var c30 = CoreAdapters.ToCoreMaterial(Reacao.Catalogs.Materials.Concrete.FromFck(30));
        m.SetPlate(new Plate(5, [new(0, 0, 0), new(4, 0, 0), new(4, 4, 0), new(0, 4, 0)], 0.12, c30, 0.5));
        var table = new MemorialTable("Flexão das lajes", ["Laje", "As (cm²/m)"], [["L5", "2,1"], ["L6", "9,9"], ["L5", "3,4"]])
        { Failing = new HashSet<int> { 2 } };
        var memorial = new ApostilaDocument(ApostilaLevel.Technical, Reacao.Codes.Memorial.MemorialBuilder.Build(m), [])
        { Chapters = [new MemorialChapter("Lajes", [], [table])] };

        var html = MemberSheet.SlabHtml(m, memorial, 5)!;
        Assert.Contains("<h1>Laje L5 (12 cm,", html, StringComparison.Ordinal);
        Assert.Contains("<td>2,1</td>", html, StringComparison.Ordinal);
        Assert.Contains("<tr class=\"falha\"><td>L5</td><td>3,4</td>", html, StringComparison.Ordinal);
        Assert.DoesNotContain("9,9", html, StringComparison.Ordinal);
        Assert.Contains("Escolhida pelo dimensionamento", html, StringComparison.Ordinal);

        m.SlabReinforcements = [new SlabReinforcement(5) { BottomX = new SlabBars(0.008, 0.15) }];
        Assert.Contains("Editada no arquivo: inferior x φ 8 c/ 15 cm.", MemberSheet.SlabHtml(m, memorial, 5)!, StringComparison.Ordinal);
        Assert.Null(MemberSheet.SlabHtml(m, memorial, 6));
    }
}
