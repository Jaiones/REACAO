using System.Runtime.CompilerServices;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Formato 14 (ADR 0058) no editor: os critérios atravessam o documento, e editar o projeto de uma barra ligada a um
/// critério guarda como ajuste dela só o que ficou diferente do critério.
/// </summary>
public sealed class DesignCriteriaFileTests
{
    private static string Example([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "Reacao.App", "Examples", "galpao-20x18.reacao"));

    [Fact]
    public void Criteria_cross_the_document_and_edits_become_own_adjustments()
    {
        // Exemplo com um critério de viga e a primeira barra ligada a ele.
        var model = ModelFile.FromJson(File.ReadAllText(Example()));
        model.SetDesignCriterion(new DesignCriterion("Viga de cobertura", MaterialKind.Steel, new MemberDesign
        {
            Role = MemberRole.Beam, Deflection = new DeflectionLimits { Total = new DeflectionLimit(250) },
        }));
        var first = model.Members.First();
        model.RemoveMember(first.Id);
        model.AddMember(new Member(first.Id, first.Start, first.End, first.Section, first.Material, first.Behavior)
        {
            Design = first.Design, Placement = first.Placement, Criterion = new CriterionLink("Viga de cobertura"),
        });
        var d = ModelBridge.FromModel(model);
        Assert.Equal(model.DesignCriteria, d.DesignCriteria);

        var (id, member) = d.Members.First(kv => kv.Value.Criterion is not null);
        var criterion = d.DesignCriteria.Single(c => c.Name == member.Criterion!.Name);
        var design = (member.Design ?? MemberDesign.Default) with { BucklingZ = BucklingAxis.WithFactor(0.7) };
        d = MemberDesignEdits.Set(new Dictionary<int, (MemberDesign, SectionPlacement)> { [id] = (design, new SectionPlacement()) }).Apply(d);
        Assert.Contains("buckling.z.factor", d.Members[id].Criterion!.Own!);

        // Voltando ao valor do critério, o ajuste some.
        d = MemberDesignEdits.Set(new Dictionary<int, (MemberDesign, SectionPlacement)> { [id] = (criterion.Design, new SectionPlacement()) }).Apply(d);
        Assert.Null(d.Members[id].Criterion!.Own);

        var back = ModelBridge.ToModel(d);
        Assert.Equal(criterion.Design, back.EffectiveDesign(back.GetMember(id)));
        Assert.Equal(ModelFile.ToJson(back), ModelFile.ToJson(ModelFile.FromJson(ModelFile.ToJson(back))));
    }
}
