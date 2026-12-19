using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Xunit;

namespace Reacao.Editor.Tests;

// Critérios de concreto e madeira pelo tipo de barra (mesma regra do aço, ADR 0058): só organização dos dados.
public class CriterionByMaterialTests
{
    [Fact]
    public void Link_by_role_names_the_criterion_by_material_and_skips_other_materials()
    {
        var d = ModelBridge.FromModel(SampleModels.Everything());
        var steel = d.Members.Values.First().Material;
        d = MaterialEdits.SetKind(steel, MaterialKind.Timber).Apply(d);
        var ids = d.Members.Keys.ToList();

        var next = CriterionEdits.LinkByRole(ids, [MaterialKind.CastInPlaceConcrete]).Apply(d);
        Assert.Same(d, next); // nenhuma barra de concreto

        next = CriterionEdits.LinkByRole(ids, [MaterialKind.Timber]).Apply(d);
        var linked = next.Members.Values.Where(m => m.Criterion is not null).ToList();
        Assert.NotEmpty(linked);
        Assert.All(linked, m => Assert.Equal(MaterialKind.Timber, m.Material.Kind));
        Assert.All(next.DesignCriteria, c => Assert.Equal(MaterialKind.Timber, c.Material));
        Assert.All(next.DesignCriteria, c => Assert.StartsWith("Madeira, ", c.Name));
        Assert.Equal("Aço, terça ou longarina", CriterionEdits.SteelName(MemberRole.Purlin));
        Assert.Equal("Concreto pré-moldado, pilar", CriterionEdits.Name(MaterialKind.PrecastConcrete, MemberRole.Column));
    }
}
