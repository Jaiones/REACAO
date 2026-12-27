using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Codes.Concrete;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>Concreto e cobrimento por pavimento (<see cref="ConcreteLevelEdits"/>).</summary>
public sealed class ConcreteLevelEditsTests
{
    private static readonly Material C25 = Concrete.FromFck(25).ToCoreMaterial();

    private static ModelDocument Building()
    {
        var m = new StructuralModel();
        var s = new Section("20x50", 0.1, 0.2 * 0.5 * 0.5 * 0.5 / 12, 0.5 * 0.2 * 0.2 * 0.2 / 12, 1e-3);
        var beam = new MemberDesign { Role = MemberRole.Beam };
        var column = new MemberDesign { Role = MemberRole.Column };
        for (var i = 0; i < 3; i++)
        {
            m.AddNode(10 * i + 1, 0, 0, 3 * i);
            m.AddNode(10 * i + 2, 5, 0, 3 * i);
        }

        for (var i = 1; i < 3; i++)
        {
            m.AddMember(new Member(10 * i + 1, m.GetNode(10 * i - 9), m.GetNode(10 * i + 1), s, C25) { Design = column });
            m.AddMember(new Member(10 * i + 2, m.GetNode(10 * i - 8), m.GetNode(10 * i + 2), s, C25) { Design = column });
            m.AddMember(new Member(10 * i + 3, m.GetNode(10 * i + 1), m.GetNode(10 * i + 2), s, C25) { Design = beam });
            m.SetPlate(new Plate(i, [new(0, 0, 3 * i), new(5, 0, 3 * i), new(5, 4, 3 * i), new(0, 4, 3 * i)], 0.12, C25, 0.5));
        }

        m.AddSupport(new Support(m.GetNode(1), [true, true, true, true, true, true]));
        m.AddSupport(new Support(m.GetNode(2), [true, true, true, true, true, true]));
        m.AddLevel(new Level("Tipo", 3));
        m.AddLevel(new Level("Cobertura", 6));
        var d = ModelBridge.FromModel(m);
        return CriterionEdits.LinkByRole([.. d.Members.Keys], [MaterialKind.CastInPlaceConcrete]).Apply(d);
    }

    [Fact]
    public void Each_piece_belongs_to_one_level()
    {
        var levels = ConcreteLevelEdits.Levels(Building());
        Assert.Equal(["Tipo", "Cobertura"], levels.Select(l => l.Name));
        Assert.Equal([[13], [23]], levels.Select(l => l.Beams.ToArray()));
        Assert.Equal([[11, 12], [21, 22]], levels.Select(l => l.Columns.ToArray()));
        Assert.Equal([[1], [2]], levels.Select(l => l.Slabs.ToArray()));
    }

    [Fact]
    public void Concrete_and_cover_change_only_on_the_level_and_survive_the_file()
    {
        var d = Building();
        var first = ConcreteLevelEdits.Levels(d)[0];
        var next = ConcreteLevelEdits.Set([new(first) { ColumnFck = 40, SlabFck = 30, BeamCover = 0.035 }]).Apply(d);
        next = ModelBridge.FromModel(ModelFile.FromJson(ModelFile.ToJson(ModelBridge.ToModel(next))));

        Assert.Equal(Concrete.FromFck(40).ToCoreMaterial(), next.Members[11].Material);
        Assert.Equal(C25, next.Members[13].Material);
        Assert.Equal(C25, next.Members[21].Material);
        Assert.Equal((30.0, 25.0), (ConcreteMemberDesigner.FckOf(next.Plates[1].Material), ConcreteMemberDesigner.FckOf(next.Plates[2].Material)));
        // O dimensionamento lê o cobrimento do pavimento.
        var model = ModelBridge.ToModel(next);
        Assert.Equal(0.035, ConcreteCriteria.For(model, model.Members.Single(m => m.Id == 13)).Cover);
        Assert.Null(ConcreteCriteria.For(model, model.Members.Single(m => m.Id == 23)).Cover);

        var back = ConcreteLevelEdits.Set([new(ConcreteLevelEdits.Levels(next)[0]) { BeamCover = 0 }]).Apply(next);
        Assert.Null(back.Members[13].Criterion!.Options);
    }

    [Fact]
    public void Slab_cover_follows_the_level()
    {
        var d = Building();
        var levels = ConcreteLevelEdits.Levels(d);
        var next = ConcreteLevelEdits.Set([new(levels[0]) { SlabCover = 0.035 }]).Apply(d);
        var model = ModelFile.FromJson(ModelFile.ToJson(ModelBridge.ToModel(next)));
        double Cover(int plate) => ConcreteCriteria.ForSlab(model, model.Plates.Single(p => p.Id == plate)).NominalCover(ConcreteKind.Reinforced, CoverElement.Slab);
        Assert.Equal(0.035, Cover(1));
        Assert.Equal(ConcreteCriteria.ForSlabs(model).NominalCover(ConcreteKind.Reinforced, CoverElement.Slab), Cover(2));
        Assert.NotEqual(0.035, Cover(2));
        // As barras geradas respeitam o cobrimento do pavimento.
        double Lowest(int plate) => ConcreteMemberDesigner.SlabRebars(model, plate, (2e-4, 2e-4, 0, 0))!.Bars.Min(b => b.Points.Min(p => p.Z) - b.Diameter / 2) - 3 * plate + 0.06;
        Assert.Equal(Cover(1), Lowest(1), 6);
        Assert.Equal(Cover(2), Lowest(2), 6);
        Assert.Equal(0.035, ConcreteLevelEdits.SlabCover(next, levels[0], out var mixed));
        Assert.False(mixed);
        Assert.Null(ConcreteLevelEdits.SlabCover(next, levels[1], out _));
        // Zero volta ao geral e não deixa a chave para trás.
        var back = ConcreteLevelEdits.Set([new(levels[0]) { SlabCover = 0 }]).Apply(next);
        Assert.All(back.DesignCriteria, c => Assert.False(c.Options?.ContainsKey(ConcreteCriteriaKeys.SlabLevelCovers) ?? false));
        Assert.Throws<FormatException>(() => ConcreteCriteria.FromOptions(new Dictionary<string, string> { [ConcreteCriteriaKeys.SlabLevelCovers] = "3" }));
    }

    [Fact]
    public void Edited_modulus_keeps_its_proportion()
    {
        var d = Building();
        var basalt = C25 with { ElasticModulus = 1.2 * C25.ElasticModulus, ShearModulus = 1.2 * C25.ShearModulus };
        d = d with { Members = d.Members.SetItem(13, d.Members[13].With(material: basalt)) };
        var next = ConcreteLevelEdits.Set([new(ConcreteLevelEdits.Levels(d)[0]) { BeamFck = 35 }]).Apply(d);
        Assert.Equal(1.2 * Concrete.FromFck(35).SecantModulus, next.Members[13].Material.ElasticModulus, 1);
        Assert.Null(ConcreteLevelEdits.Fck([next.Members[13].Material, next.Members[23].Material]));
    }
}
