using Reacao.Catalogs;
using Reacao.Catalogs.Sections;
using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Detailing;
using Reacao.Codes.Design;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests.Concrete;

/// <summary>Ficha da NBR 6118 no formato do CheckSheet: cabeçalho do concreto e esforços da seção que governa.</summary>
public class ConcreteSheetTests
{
    private sealed class Forces(SectionForces[] stations) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = [new("ELU", true)];
        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) => stations;
    }

    private static StructuralModel Model(MemberRole role)
    {
        var m = new StructuralModel();
        m.AddNode(1, 0, 0, 0);
        m.AddNode(2, role == MemberRole.Column ? 0 : 5, 0, role == MemberRole.Column ? 4 : 0);
        m.AddMember(new Member(1, m.GetNode(1), m.GetNode(2), new RectangleSection(role == MemberRole.Column ? 0.30 : 0.20, role == MemberRole.Column ? 0.30 : 0.50).ToCoreSection(),
            Reacao.Catalogs.Materials.Concrete.FromFck(30).ToCoreMaterial()) { Design = new MemberDesign { Role = role } });
        return m;
    }

    [Fact]
    public void BeamSheetHasConcreteHeaderAndTheGoverningForces()
    {
        var model = Model(MemberRole.Beam);
        var r = Assert.Single(new ConcreteMemberDesigner().Check(model, new Forces([new(0, 0, 0, 150, 0, 0, 0), new(2.5, 0, 0, 0, 0, 120, 0), new(5, 0, 0, -150, 0, 0, 0)])));
        var sheet = ConcreteMemberDesigner.Sheet(model, r);
        var d = sheet.Header.Details.ToDictionary(x => x.Symbol);
        Assert.Equal(30, d["f_ck"].Value);
        Assert.Equal("II", d["CAA"].Text);
        Assert.Equal(0.03, d["c_nom"].Value!.Value, 9); // Tabela 7.2, CAA II, viga
        var asFlex = r.Checks.Single(k => k.Id == "FLEXAO").Trail.Symbols.Single(s => s.Name == "As").Value / 1e4;
        Assert.Equal(BarChoice.ForArea(asFlex, 0.20, 0.03).ToString(), d["A_s,adot"].Text);

        // A folha escolhe nas bitolas do critério, como o cálculo.
        model.SetDesignCriterion(new DesignCriterion("Vigas", MaterialKind.CastInPlaceConcrete, new MemberDesign { Role = MemberRole.Beam })
            { Options = new Dictionary<string, string> { [ConcreteCriteriaKeys.BarDiameters] = "25" } });
        model.ReplaceMember(new Member(1, model.GetNode(1), model.GetNode(2), model.GetMember(1).Section, model.GetMember(1).Material)
            { Design = new MemberDesign { Role = MemberRole.Beam }, Criterion = new CriterionLink("Vigas") });
        Assert.Contains("φ 25", ConcreteMemberDesigner.Sheet(model, r).Header.Details.Single(x => x.Symbol == "A_s,adot").Text);

        var flexure = sheet.Items.Single(i => i.Id == "FLEXAO");
        Assert.Equal(120, flexure.Where.Single(w => w.Symbol == "M_y,loc").Value);
        Assert.Equal(150, sheet.Items.Single(i => i.Id == "CORTANTE").Where.Single(w => w.Symbol == "V_z,loc").Value);
        Assert.Equal("17.2.2 e 17.3.5.2", flexure.Reference.Item);
    }

    [Fact]
    public void ColumnAdoptsEqualBars()
    {
        var model = Model(MemberRole.Column);
        var r = Assert.Single(new ConcreteMemberDesigner().Check(model, new Forces([new(0, -1200, 0, 0, 0, 60, 0), new(4, -1200, 0, 0, 0, 60, 0)])));
        var sheet = ConcreteMemberDesigner.Sheet(model, r);
        var total = r.Checks.Single().Trail.Symbols.Single(s => s.Name == "As").Value / 1e4;
        var text = sheet.Header.Details.Single(x => x.Symbol == "A_s,adot").Text!;
        var (count, phi) = (int.Parse(text.Split(' ')[0]), double.Parse(text.Split(' ')[2], System.Globalization.CultureInfo.InvariantCulture) / 1000);
        Assert.True(count >= 4 && count * Math.PI * phi * phi / 4 >= total && phi >= 0.010);
        Assert.Equal(-1200, sheet.Items.Single().Where.Single(w => w.Symbol == "N_loc").Value);
    }
}
