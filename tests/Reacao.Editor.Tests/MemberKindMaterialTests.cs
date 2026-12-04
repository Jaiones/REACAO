using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>Tipos prontos de barra e tipo do material (ADR 0027). Só edição de dados; o cálculo das barras só tração é do motor.</summary>
public sealed class MemberKindMaterialTests
{
    [Fact]
    public void Member_kinds_set_behavior_and_axial_limit_together()
    {
        var h = new DocumentHistory(ModelBridge.FromModel(SampleModels.Frame()));
        Assert.True(h.Execute(MemberKinds.Set([1, 3], MemberKind.Strut)));
        var m = h.Current.Members[1];
        Assert.Equal((MemberBehavior.Truss, AxialLimit.CompressionOnly), (m.Behavior, m.AxialLimit));
        Assert.False(h.Execute(MemberKinds.Set([1, 3], MemberKind.Strut))); // nada muda, nada no histórico

        // Mudar a seção não perde o limite axial.
        h.Execute(ModelEdits.SetSection([1], SampleModels.Wsmall));
        Assert.Equal(AxialLimit.CompressionOnly, h.Current.Members[1].AxialLimit);
        Assert.Equal(MemberKind.Frame, MemberKinds.KindOf(h.Current.Members[2]));

        // Pórtico só tração não tem nome: fica fora dos tipos prontos.
        h.Execute(PropertyEdits.SetMembers([2], new MemberChanges { AxialLimit = AxialLimit.TensionOnly }));
        Assert.Null(MemberKinds.KindOf(h.Current.Members[2]));
        Assert.Equal(AxialLimit.TensionOnly, ModelBridge.ToModel(h.Current).Members.First(x => x.Id == 2).AxialLimit);
    }

    [Fact]
    public void Material_kind_replaces_the_material_everywhere_with_undo()
    {
        var h = new DocumentHistory(ModelBridge.FromModel(SampleModels.Everything()));
        var steel = h.Current.MaterialsInUse.First(x => x.Name == SampleModels.Steel.Name);
        var (members, _, _) = MaterialEdits.Usage(h.Current, steel);
        Assert.True(members > 0);
        Assert.Equal(MaterialKind.Steel, MaterialEdits.Suggest(new Material("ASTM A572 Grau 50", 200e6, 77)));
        Assert.Equal(MaterialKind.CastInPlaceConcrete, MaterialEdits.Suggest(SampleModels.Concrete));

        Assert.True(h.Execute(MaterialEdits.SetKind(steel, MaterialKind.Steel)));
        Assert.Equal(members, h.Current.Members.Values.Count(x => x.Material == steel with { Kind = MaterialKind.Steel }));
        Assert.DoesNotContain(h.Current.MaterialsInUse, x => x == steel);
        Assert.Equal(MaterialKind.Steel, ModelBridge.ToModel(h.Current).Members.First(x => x.Material.Name == steel.Name).Material.Kind);
        h.Undo();
        Assert.Contains(h.Current.MaterialsInUse, x => x == steel);
    }
}
