using Reacao.Codes.Memorial;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Reports;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

// Leitura do memorial das obras de teste como quem assina (22/12): nomes de ferramenta da IA nas pendências, taxa de aço
// pela planta num prédio de vários pavimentos e capítulo do sismo que só falava em análise espectral.
public sealed class MemorialReviewTests
{
    private static readonly Material Steel = new("A572", 2.0e8, 78.5, 7.7e7, 1.2e-5, 7.85) { Kind = MaterialKind.Steel };
    private static readonly Material Concrete = new("C30", 2.6e7, 25, 1.1e7) { Kind = MaterialKind.CastInPlaceConcrete };

    private static (StructuralModel Model, LoadCase G) Frame()
    {
        var m = new StructuralModel();
        var beam = new Section("viga", 0.008, 1.5e-4, 1e-5, 1e-7) { Bounds = new SectionBounds(-0.2, 0.2, -0.08, 0.08) };
        var a = m.AddNode(1, 0, 0, 0);
        var b = m.AddNode(2, 6, 0, 0);
        var c = m.AddNode(3, 6, 4, 0);
        m.AddSupport(Support.Fixed(a));
        m.AddSupport(Support.Fixed(b));
        m.AddSupport(Support.Fixed(c));
        var member = m.AddMember(new Member(1, a, b, beam, Steel));
        m.AddMember(new Member(2, b, c, beam, Steel));
        var g = new LoadCase("G") { Nature = LoadNature.Permanent };
        g.Add(new MemberUniformLoad(member, LoadDirection.GlobalZ, -10));
        m.AddLoadCase(g);
        return (m, g);
    }

    [Fact]
    public void Pending_lines_leave_out_the_assistant_tool_names()
    {
        var (m, _) = Frame();
        var set = AnalysisRunner.Run(ModelBridge.FromModel(m), 1, TestContext.Current.CancellationToken);
        var doc = ProjectMemorial.Build(m, set, ApostilaLevel.Technical);
        var line = Assert.Single(doc.Outside, l => l.Contains("sem fundação gravada", StringComparison.Ordinal));
        Assert.EndsWith("as fundações não foram verificadas.", line, StringComparison.Ordinal);
        Assert.DoesNotContain(doc.Outside, l => l.Contains("reacao_", StringComparison.Ordinal));
    }

    // Duas lajes de 6 × 4 m em dois pavimentos: a taxa é por 48 m² de laje, não pelos 24 m² da planta.
    [Fact]
    public void Steel_rate_is_per_slab_area_when_the_model_has_slabs()
    {
        var (m, _) = Frame();
        Assert.Equal((12, false), ProjectMemorial.RateArea(m)); // planta: triângulo dos três nós
        foreach (var (id, z) in new[] { (1, 3.0), (2, 6.0) })
            m.SetPlate(new Plate(id, [new Vector3(0, 0, z), new Vector3(6, 0, z), new Vector3(6, 4, z), new Vector3(0, 4, z)], 0.1, Concrete, 1) { Kind = PlateKind.Slab });
        m.SetPlate(new Plate(3, [new Vector3(0, 0, 0), new Vector3(6, 0, 0), new Vector3(6, 0, 3), new Vector3(0, 0, 3)], 0.2, Concrete, 1) { Kind = PlateKind.Wall });
        var (area, slabs) = ProjectMemorial.RateArea(m);
        Assert.True(slabs);
        Assert.Equal(48, area, 9);
    }

    [Fact]
    public void Seismic_chapter_lists_the_equivalent_force_cases()
    {
        var (m, _) = Frame();
        var e = new LoadCase("Sismo X") { Nature = LoadNature.Seismic, Description = "Forças horizontais equivalentes, H = 10 kN" };
        e.Add(new NodalLoad(m.GetNode(2), Fx: 10));
        m.AddLoadCase(e);
        var set = AnalysisRunner.Run(ModelBridge.FromModel(m), 1, TestContext.Current.CancellationToken);
        var chapter = Assert.Single(ProjectMemorial.Build(m, set, ApostilaLevel.Technical).Chapters, c => c.Title == "Sismo");
        var table = Assert.Single(chapter.Tables);
        Assert.Equal("Casos de forças horizontais equivalentes", table.Title);
        Assert.Equal(["Sismo X", "Forças horizontais equivalentes, H = 10 kN"], table.Rows.Single());
        Assert.DoesNotContain(chapter.Paragraphs, p => p.Contains("espectral", StringComparison.Ordinal));
    }

    // A tabela de critérios da NBR 8681 mostrava os valores gravados ("pelo-material", "psi0", "nao") e a classe de ψ vazia.
    [Fact]
    public void Criteria_options_read_as_on_the_configuration_screen()
    {
        var (m, _) = Frame();
        m.Criteria = new ProjectCriteria { Code = "NBR8681:2025", Level = CriteriaLevel.Advanced };
        var set = AnalysisRunner.Run(ModelBridge.FromModel(m), 1, TestContext.Current.CancellationToken);
        var options = ProjectMemorial.Build(m, set, ApostilaLevel.Technical).Data.Criteria.Options;
        Assert.Contains(options, o => o.Value == "Pelo material de cada elemento");
        Assert.Contains(options, o => o.Value == "(nenhuma)");
        Assert.DoesNotContain(options, o => o.Value is "pelo-material" or "psi0" or "nao" or "auto" or "");
    }
}
