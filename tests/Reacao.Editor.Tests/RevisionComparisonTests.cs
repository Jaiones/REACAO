using Reacao.Codes;
using Reacao.Codes.Design;
using Reacao.Codes.Memorial;
using Reacao.Codes.Trail;
using Reacao.Core.Model;
using Reacao.Editor.Reports;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Comparação entre duas revisões do projeto: diferença de arquivos, sem conta de engenharia. O pórtico de SampleModels.Frame
/// muda de propósito em cada item (nó movido, perfil trocado, barra nova, apoio, caso de carga) e cada mudança tem de aparecer
/// uma vez, sem falsos positivos no que ficou igual.
/// </summary>
public sealed class RevisionComparisonTests
{
    [Fact]
    public void Same_model_has_no_change()
    {
        var c = RevisionComparison.Of(SampleModels.Frame(), SampleModels.Frame());

        Assert.Empty(c.Model);
        Assert.Empty(c.Utilization);
    }

    [Fact]
    public void Each_change_in_the_model_is_listed_once()
    {
        var before = SampleModels.Frame();
        var after = new StructuralModel();
        after.AddNode(1, 0, 0, 0);
        after.AddNode(2, 0, 0, 3.5); // subiu 0,5 m
        after.AddNode(3, 5, 0, 3);
        after.AddNode(4, 5, 0, 0);
        after.AddNode(5, 10, 0, 3); // novo
        after.AddMember(new Member(1, after.GetNode(1), after.GetNode(2), SampleModels.W, SampleModels.Steel));
        after.AddMember(new Member(2, after.GetNode(2), after.GetNode(3), SampleModels.Wsmall, SampleModels.Steel)); // perfil trocado
        after.AddMember(new Member(3, after.GetNode(3), after.GetNode(4), SampleModels.W, SampleModels.Steel));
        after.AddMember(new Member(4, after.GetNode(3), after.GetNode(5), SampleModels.W, SampleModels.Steel)); // nova
        after.AddSupport(Support.Fixed(after.GetNode(1)));
        after.AddSupport(Support.Pinned(after.GetNode(4))); // engaste virou articulação
        var g = new LoadCase("G");
        g.Add(new MemberUniformLoad(after.GetMember(2), LoadDirection.GlobalZ, -12)); // carga maior
        g.Add(new NodalLoad(after.GetNode(2), Fx: 5));
        after.AddLoadCase(g);
        after.AddLoadCase(new LoadCase("Q"));

        var c = RevisionComparison.Of(before, after);

        Assert.Contains(new RevisionChange("Nó 2", "(0; 0; 3)", "(0; 0; 3,5)"), c.Model);
        Assert.Contains(new RevisionChange("Nó 5", "—", "(10; 0; 3)"), c.Model);
        Assert.Contains(new RevisionChange("Barra 2: seção", "W 310 x 32,7", "W 200 x 15"), c.Model);
        Assert.Contains(c.Model, x => x.What == "Barra 4" && x.Before == "—" && x.After.StartsWith("nós 3–5", StringComparison.Ordinal));
        Assert.Contains(new RevisionChange("Apoio do nó 4", "Ux, Uy, Uz, Rx, Ry, Rz", "Ux, Uy, Uz"), c.Model);
        Assert.Contains(new RevisionChange("Caso de carga G", "como antes", "alterado"), c.Model);
        Assert.Contains(new RevisionChange("Caso de carga Q", "—", "novo"), c.Model);
        Assert.Contains(new RevisionChange("Seção W 200 x 15", "—", "novo"), c.Model);
        Assert.DoesNotContain(c.Model, x => x.What.StartsWith("Nó 1", StringComparison.Ordinal) || x.What.StartsWith("Barra 1", StringComparison.Ordinal)
                                            || x.What.StartsWith("Barra 3", StringComparison.Ordinal) || x.What == "Apoio do nó 1");
    }

    private static ApostilaElement Element(string name, double u) =>
        new(name, "ABNT NBR 8800", [new MemberCheck("FLEXAO", "Flexão", new NormReference("ABNT NBR 8800", "2008", "5.4.2"), "ELU 1", 0, u, new CalcStep { Id = "FLEXAO", Title = "Flexão" })], []);

    private static ApostilaDocument Doc(StructuralModel m, params ApostilaElement[] elements) => new(ApostilaLevel.Technical, MemorialBuilder.Build(m), elements);

    [Fact]
    public void Utilization_is_matched_by_element_even_when_the_profile_in_the_name_changes()
    {
        var m = SampleModels.Frame();
        var before = Doc(m, Element("Barra 1 (W 310 x 32,7)", 0.62), Element("Barra 2 (W 310 x 32,7)", 0.80), Element("Barra 3 (W 310 x 32,7)", 0.40));
        var after = Doc(m, Element("Barra 1 (W 310 x 32,7)", 0.622), Element("Barra 2 (W 200 x 15)", 1.15), Element("Barra 4 (W 310 x 32,7)", 0.30));

        var c = RevisionComparison.Of(m, m, before, after);

        // Barra 1 mudou menos que 0,005: fica de fora. A maior variação vem primeiro.
        Assert.Equal(
            [new UtilizationChange("Barra 2", 0.80, 1.15), new UtilizationChange("Barra 3", 0.40, null), new UtilizationChange("Barra 4", null, 0.30)],
            c.Utilization);

        var chapter = c.Chapter("rev-01.reacao");
        Assert.Equal("Comparação entre revisões", chapter.Title);
        Assert.Contains("rev-01.reacao", chapter.Paragraphs[0], StringComparison.Ordinal);
        var table = chapter.Tables.Single(t => t.Title == "O que mudou no aproveitamento");
        Assert.Equal(["Barra 2", "0,80", "1,15", "+0,35"], table.Rows[0]);
        Assert.Equal([0], table.Failing);
    }
}
