using Reacao.Catalogs;
using Reacao.Catalogs.Sections;
using Reacao.Codes.Concrete;
using Reacao.Codes.Design;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Codes.Tests.Concrete;

/// <summary>
/// Concreto da ponta do pilar: contato com a fundação (NBR 6118:2023, 21.2.1) e nó em piso de concreto mais fraco (Wight e MacGregor,
/// Reinforced Concrete, 6ª ed., seção 10-2, p. 471 e 472, eq. 10-1, e seção 18-9, p. 998). Contas à mão.
/// </summary>
public class ColumnEndConcreteTests
{
    private sealed class Forces(double nd) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = [new("ELU", true)];
        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) =>
            memberId > 2 ? [] : [new SectionForces(0, -nd, 0, 0, 0, 0, 0), new SectionForces(3, -nd, 0, 0, 0, 0, 0)];
    }

    private static Material C(double fck) => Reacao.Catalogs.Materials.Concrete.FromFck(fck).ToCoreMaterial();

    // Dois lances de 40 × 40 com 8 φ16, em (0; 0), e vigas de 20 × 50 para os lados pedidos no nó do meio.
    private static StructuralModel Model(double fck, double floor, params (int X, int Y)[] beams)
    {
        var m = new StructuralModel();
        var nodes = Enumerable.Range(0, 3).Select(i => m.AddNode(i + 1, 0, 0, 3 * i)).ToList();
        foreach (var i in new[] { 1, 2 })
            m.AddMember(new Member(i, nodes[i - 1], nodes[i], new RectangleSection(0.40, 0.40).ToCoreSection(), C(fck)) { Design = new MemberDesign { Role = MemberRole.Column } });
        foreach (var (x, y) in beams)
        {
            var id = m.Members.Count() + 10;
            m.AddMember(new Member(id, nodes[1], m.AddNode(id, 5 * x, 5 * y, 3), new RectangleSection(0.20, 0.50).ToCoreSection(), C(floor)) { Design = new MemberDesign { Role = MemberRole.Beam } });
        }

        m.Reinforcements = [new MemberReinforcement(1) { Longitudinal = new BarSet(8, 0.016) }, new MemberReinforcement(2) { Longitudinal = new BarSet(8, 0.016) }];
        return m;
    }

    private static MemberCheck? End(StructuralModel m, double nd, int member = 1) =>
        new ConcreteMemberDesigner().Check(m, new Forces(nd)).Single(r => r.MemberId == member).Checks.SingleOrDefault(c => c.Id == "CONCRETO_DA_PONTA");

    private static double Symbol(MemberCheck c, string name) => c.Trail.Symbols.Single(s => s.Name == name).Value;

    [Theory]
    [InlineData(34.5, 25, 3, false, 34.5)] // 5.000 sobre 3.750 psi, como no edifício da Figura 10-3: 1,33 vez, passa
    [InlineData(40, 25, 4, false, 38.75)] // 0,75·40 + 0,35·25
    [InlineData(70, 25, 4, false, 55.625)] // o do pilar conta até 2,5·25 = 62,5
    [InlineData(40, 25, 3, false, 25)]
    [InlineData(34, 25, 2, false, 25)] // canto: 1,36 passa de 1,2
    [InlineData(30, 25, 2, false, 30)]
    [InlineData(30, 25, 4, true, 25)] // parede: o menor dos dois
    [InlineData(25, 30, 4, true, 25)]
    public void Floor_concrete_in_the_joint(double column, double floor, int sides, bool wall, double expected) =>
        Assert.Equal(expected, ConcreteMemberDesigner.FloorFck(column, floor, sides, wall), 9);

    [Fact]
    public void Joint_in_weaker_floor_concrete_limits_the_column()
    {
        (int, int)[] four = [(1, 0), (-1, 0), (0, 1), (0, -1)];
        // Quatro vigas: 0,75·40 + 0,35·25 = 38,75; três: 25 MPa, nas duas pontas que se encontram no nó.
        Assert.Equal(38.75, Symbol(End(Model(40, 25, four), 2000)!, "fck,eq"), 9);
        var edge = Model(40, 25, four[..3]);
        Assert.Equal(25, Symbol(End(edge, 2000)!, "fck,eq"), 9);
        Assert.Contains("topo", End(edge, 2000)!.Title);
        Assert.Contains("pé", End(edge, 2000, 2)!.Title);
        // Centrado, C25: 0,85·25/1,4·0,16 + 16,08 cm² · 42 kN/cm² (2 ‰) = 2.429 + 675 = 3.104 kN. O C40 leva 3.886 + 675 = 4.561.
        Assert.True(End(edge, 3150)!.Utilization > 1);
        Assert.True(End(edge, 2300)!.Utilization < 1);
        var result = new ConcreteMemberDesigner().Check(edge, new Forces(3150)).Single(r => r.MemberId == 1);
        Assert.True(result.Checks.Single(c => c.Id == "FLEXO_COMPRESSAO").Utilization < 1);
        Assert.Contains(result.Notes, n => n.Id == "CONCRETO_DA_PONTA_FRACO");
        // Até 1,4 vez, ou com o piso no concreto do pilar, nada a verificar.
        Assert.Null(End(Model(35, 25, four[..3]), 2000));
        Assert.Null(End(Model(40, 40, four[..2]), 2000));

        // Laje em volta conta como viga: os quatro lados.
        var flat = Model(40, 25);
        flat.SetPlate(new Plate(1, [new(-3, -3, 3), new(3, -3, 3), new(3, 3, 3), new(-3, 3, 3)], 0.20, C(25), 0.5) { Kind = PlateKind.Slab });
        Assert.Equal(38.75, Symbol(End(flat, 2000)!, "fck,eq"), 9);
        flat.SetPlate(new Plate(1, [new(-0.2, -3, 3), new(3, -3, 3), new(3, 3, 3), new(-0.2, 3, 3)], 0.20, C(25), 0.5) { Kind = PlateKind.Slab });
        Assert.Equal(25, Symbol(End(flat, 2000)!, "fck,eq"), 9);
    }

    [Fact]
    public void Column_bears_on_the_weaker_footing_concrete()
    {
        static Foundation Footing(double a, double b, double h, double offset = 0, FoundationColumn? column = null) =>
            new(1, FoundationKind.Footing, [column ?? new FoundationColumn(1, 0.4, 0.4)], a, b, h, 0.05, 25_000) { SoilPressure = 300, OffsetX = offset };
        double Spread(Foundation f) => ConcreteMemberDesigner.BearingSpread(Model(50, 50), f, f.Columns[0]);
        // Centrado em 2 × 2: 2/0,4 = 5, limitado a 3,3. Pouca altura, 2 na horizontal para 1: (0,4 + 4·0,15)/0,4 = 2,5.
        Assert.Equal(3.3, Spread(Footing(2, 2, 0.5)), 9);
        Assert.Equal(2.5, Spread(Footing(2, 2, 0.15)), 9);
        // Na divisa não se espalha para fora; giro de 90° leva o deslocamento em X para o eixo b.
        Assert.Equal(1, Spread(Footing(1.5, 2, 0.5, 0.55)), 9);
        Assert.Equal(1 + 2 * 0.05 / 0.4, Spread(Footing(2, 1.5, 0.5, 0.50) with { Rotation = Math.PI / 2 }), 9);
        // Pilar 20 × 80, mais comprido que 2 para 1: só no lado curto, √(1/0,2) = 2,236, e o lado comprido daria 2.
        Assert.Equal(2, Spread(Footing(1, 1.6, 0.5, column: new(1, 0.2, 0.8))), 9);
        Assert.Equal(Math.Sqrt(5), Spread(Footing(1, 2.4, 0.5, column: new(1, 0.2, 0.8))), 9);
        // Piramidal: rampa de 0,4 em 0,5 m (0,8) depois de 5 cm; o alargamento desce 0,5: sai do concreto a 0,8·0,05/0,3 = 0,1333 m da face.
        Assert.Equal(1 + 2 * 0.4 / 3 / 0.4, Spread(Footing(1.5, 1.5, 0.6) with { EdgeHeight = 0.2, TopMargin = 0.05 }), 9);

        // C50 na divisa de sapata C25: FRd = Ac0·fcd = 0,16·25.000/1,4 = 2.857 kN, mais 675 das barras = 3.532; o pilar leva
        // 0,85·0,928·50.000/1,4·0,16 + 675 = 5.185.
        var m = Model(50, 50);
        m.Foundations = [Footing(1.5, 2, 0.5, 0.55)];
        var check = End(m, 3600)!;
        Assert.Equal(25, 0.85 * Symbol(check, "fck,eq"), 9);
        Assert.True(check.Utilization > 1);
        Assert.True(End(m, 2700)!.Utilization < 1);
        Assert.Equal("21.2.1", check.Reference.Item);
        // No meio da sapata o contato resiste a 3,3 vezes: não limita. A fundação trocada sem recalcular refaz a verificação.
        var forces = new Forces(3600);
        Assert.Contains(new ConcreteMemberDesigner().Check(m, forces).First().Checks, c => c.Id == "CONCRETO_DA_PONTA");
        m.Foundations = [Footing(2, 2, 0.5)];
        Assert.DoesNotContain(new ConcreteMemberDesigner().Check(m, forces).First().Checks, c => c.Id == "CONCRETO_DA_PONTA");
        // Acima de C40 o fck equivalente conta o ηc: 1,4·25 = 35 = 0,85·ηc·fck,eq.
        m.Foundations = [Footing(0.56, 0.56, 0.5)];
        var eq = Symbol(End(m, 2000)!, "fck,eq");
        Assert.Equal(35, 0.85 * new ConcreteDesignParameters(eq).EtaC * eq, 6);
    }
}
