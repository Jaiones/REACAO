using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Sections;
using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Beams;
using Reacao.Codes.Concrete.Columns;
using Reacao.Codes.Design;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests.Concrete;

/// <summary>
/// Fachada do concreto (ABNT NBR 6118:2023) conferida contra as funções de base já testadas em conta fechada: a fachada
/// só precisa levar os esforços e as dimensões certas até elas.
/// </summary>
public class ConcreteMemberDesignerTests
{
    private sealed class Forces(SectionForces[] stations) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = [new("ELU", true)];
        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) => stations;
    }

    private static StructuralModel Model(double b, double h, MemberRole role, double length = 5, string material = "C30")
    {
        var m = new StructuralModel();
        m.AddNode(1, 0, 0, 0);
        m.AddNode(2, role == MemberRole.Column ? 0 : length, 0, role == MemberRole.Column ? length : 0);
        var mat = material == "S" ? SteelGrades.A572Grade50.ToCoreMaterial() : Reacao.Catalogs.Materials.Concrete.FromFck(double.Parse(material[1..])).ToCoreMaterial();
        m.AddMember(new Member(1, m.GetNode(1), m.GetNode(2), new RectangleSection(b, h).ToCoreSection(), mat)
        {
            Design = new MemberDesign { Role = role },
        });
        return m;
    }

    [Fact]
    public void BeamMatchesFlexureAndShear()
    {
        // Viga 20 × 50, C30, CAA II: cobrimento 3 cm (Tabela 7.2) + 1,5 cm → d = 0,455 m.
        var forces = new Forces([new(0, 0, 0, 150, 0, 0, 0), new(2.5, 0, 0, 0, 0, 120, 0), new(5, 0, 0, -150, 0, 0, 0)]);
        var r = Assert.Single(new ConcreteMemberDesigner().Check(Model(0.20, 0.50, MemberRole.Beam), forces));
        var c = new ConcreteDesignParameters(30);
        var flex = RectangularBeamFlexure.Design(0.20, 0.50, 0.455, 0.045, 120, c);
        var flexure = r.Checks.Single(k => k.Id == "FLEXAO");
        Assert.Equal((flex.As + flex.AsCompression) / (0.04 * 0.1), flexure.Utilization, 9);
        Assert.Equal(2.5, flexure.X);
        var shear = r.Checks.Single(k => k.Id == "CORTANTE");
        Assert.Equal(150 / BeamShear.ModelI(0.20, 0.455, 150, c).VRd2, shear.Utilization, 9);
        Assert.Equal(CheckStatus.Ok, r.Status);
        Assert.Contains("As", flexure.Trail.ToText());
    }

    [Fact]
    public void BeamWithTorsionChecksTheStrutsWithTheShearAtTheSamePoint()
    {
        // Viga 20 × 50, C30, TSd = 15 kN·m e VSd = 80 kN na ponta (17.7.2.2).
        var forces = new Forces([new(0, 0, 0, 80, 15, 0, 0), new(2.5, 0, 0, 0, 15, 50, 0), new(5, 0, 0, -80, 15, 0, 0)]);
        var r = Assert.Single(new ConcreteMemberDesigner().Check(Model(0.20, 0.50, MemberRole.Beam), forces));
        var c = new ConcreteDesignParameters(30);
        var t = BeamTorsion.Design(0.20, 0.50, 0.045, 15, c);
        var expected = 80 / BeamShear.ModelI(0.20, 0.455, 80, c).VRd2 + 15 / t.TRd2;
        var k = r.Checks.Single(k => k.Id == "TORCAO");
        Assert.Equal(expected, k.Utilization, 9);
        Assert.Equal(0, k.X);
        Assert.DoesNotContain(r.Notes, n => n.Id == "TORCAO");
    }

    [Fact]
    public void ColumnFindsTheSteelThatBalancesTheTotalMoment()
    {
        // Pilar 30 × 30 de 4 m (λ = 46 > λ1), C30, Nd = 1200 kN e 60 kN·m em torno de y nas duas pontas.
        var forces = new Forces([new(0, -1200, 0, 0, 0, 60, 0), new(4, -1200, 0, 0, 0, 60, 0)]);
        var r = Assert.Single(new ConcreteMemberDesigner().Check(Model(0.30, 0.30, MemberRole.Column, 4), forces));
        var k = Assert.Single(r.Checks);
        Assert.Equal(CheckStatus.Ok, r.Status);
        var c = new ConcreteDesignParameters(30);
        var total = ColumnSecondOrder.Design(0.30, 0.30, 4, 1200, 60, 60, c).MdTotal;
        Assert.True(total > 60);
        // Na outra direção só o momento mínimo, também com 2ª ordem (λ > λ1).
        var other = ColumnSecondOrder.Design(0.30, 0.30, 4, 1200, 0, 0, c).MdTotal;
        var asReq = k.Utilization * 0.04 * 0.09;
        // Com a armadura achada a seção fica no limite (≤ 1), e com 10 % a menos não passa.
        RectangularColumnSection Section(double a)
        {
            var (x, y) = (0.15 - 0.045, 0.15 - 0.045);
            return new(0.30, 0.30, [new(-x, -y, a / 8), new(x, -y, a / 8), new(x, y, a / 8), new(-x, y, a / 8),
                new(0, -y, a / 8), new(0, y, a / 8), new(-x, 0, a / 8), new(x, 0, a / 8)], c);
        }
        Assert.True(Section(asReq).Utilization(1200, total, other) <= 1.0 + 1e-9);
        Assert.True(Section(0.9 * asReq).Utilization(1200, total, other) > 1.0);
    }

    [Fact]
    public void SteelMembersAndOtherSectionsAreNotChecked()
    {
        var forces = new Forces([new(0, 0, 0, 10, 0, 10, 0)]);
        var steel = Assert.Single(new ConcreteMemberDesigner().Check(Model(0.2, 0.5, MemberRole.Beam, material: "S"), forces));
        Assert.Equal(CheckStatus.NotChecked, steel.Status);
        Assert.False(ConcreteMemberDesigner.IsConcrete(SteelGrades.A572Grade50.ToCoreMaterial()));
        Assert.True(ConcreteMemberDesigner.IsConcrete(Reacao.Catalogs.Materials.Concrete.FromFck(25).ToCoreMaterial()));
    }
}
