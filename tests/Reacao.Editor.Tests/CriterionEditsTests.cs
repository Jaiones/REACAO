using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>Critérios de projeto pela tela (roadmap 4.2c; formato 14, ADR 0058). Regras de edição, sem cálculo.</summary>
public class CriterionEditsTests
{
    private static readonly MemberDesign BeamValues = MemberDesign.Default with
    {
        Role = MemberRole.Beam,
        Deflection = new DeflectionLimits { Total = new DeflectionLimit(250) },
    };

    private static (ModelDocument Doc, int A, int B) Two()
    {
        var sec = SampleModels.Frame().Members.First().Section;
        var steel = SteelGrades.MR250.ToCoreMaterial();
        var d = DrawEdits.AddMember(new Vec3(0, 0, 3), new Vec3(6, 0, 3), sec, steel).Apply(ModelDocument.Empty());
        d = DrawEdits.AddMember(new Vec3(6, 0, 3), new Vec3(12, 0, 3), sec, steel).Apply(d);
        d = d with { DesignCriteria = [new DesignCriterion("Aço, viga", MaterialKind.Steel, BeamValues)] };
        var ids = d.Members.Keys.ToList();
        return (d, ids[0], ids[1]);
    }

    [Fact]
    public void Linked_members_inherit_and_saving_one_updates_the_others()
    {
        var (d, a, b) = Two();
        d = CriterionEdits.Link([a, b], "aço, VIGA").Apply(d);
        Assert.Equal(BeamValues, CriterionEdits.Effective(d, d.Members[a]));
        Assert.Equal(2, CriterionEdits.Users(d, "Aço, viga"));

        // Barra a com L/350 só nela (a janela grava o que ficou diferente do critério como ajuste próprio).
        var own = BeamValues with { Deflection = new DeflectionLimits { Total = new DeflectionLimit(350) } };
        d = MemberDesignEdits.Set(new Dictionary<int, (MemberDesign, SectionPlacement)> { [a] = (own, new SectionPlacement()) }).Apply(d);
        Assert.Equal(["deflection.total.ratio"], d.Members[a].Criterion!.Own!);

        // Gravar a no critério: b passa a herdar L/350, e a fica sem ajustes.
        d = CriterionEdits.SaveToCriterion(a).Apply(d);
        Assert.Null(d.Members[a].Criterion!.Own);
        Assert.Equal(350, CriterionEdits.Effective(d, d.Members[b]).Deflection!.Total!.Ratio);

        // Desligar: a barra guarda o projeto que valia para ela.
        d = CriterionEdits.Link([b], null).Apply(d);
        Assert.Null(d.Members[b].Criterion);
        Assert.Equal(350, (d.Members[b].Design ?? MemberDesign.Default).Deflection!.Total!.Ratio);
    }

    [Fact]
    public void Duplicate_names_and_removal_only_when_unused()
    {
        var (d, a, _) = Two();
        var copy = CriterionEdits.CopyName(d, "Aço, viga");
        Assert.Equal("Aço, viga (2)", copy);
        d = CriterionEdits.Duplicate("Aço, viga", copy).Apply(d);
        Assert.Equal(2, d.DesignCriteria.Count);
        Assert.Throws<InvalidOperationException>(() => CriterionEdits.Duplicate("Aço, viga", "aço, viga (2)").Apply(d));

        d = CriterionEdits.Link([a], copy).Apply(d);
        Assert.Throws<InvalidOperationException>(() => CriterionEdits.Remove(copy).Apply(d));
        d = CriterionEdits.Link([a], null).Apply(d);
        d = CriterionEdits.Remove(copy).Apply(d);
        Assert.Single(d.DesignCriteria);
    }

    [Fact]
    public void Brace_positions_stay_with_the_member_when_it_is_linked()
    {
        var (d, a, _) = Two();
        var braced = BeamValues with { LateralBuckling = new LateralBuckling { Top = new FlangeBracing { BracePositions = [2, 4] } } };
        d = MemberDesignEdits.Set(new Dictionary<int, (MemberDesign, SectionPlacement)> { [a] = (braced, new SectionPlacement()) }).Apply(d);
        d = CriterionEdits.Link([a], "Aço, viga").Apply(d);
        Assert.Equal(["lateralBuckling.top"], d.Members[a].Criterion!.Own!);
        Assert.Equal([2.0, 4.0], CriterionEdits.Effective(d, d.Members[a]).LateralBuckling!.Top!.BracePositions!);
    }
}
