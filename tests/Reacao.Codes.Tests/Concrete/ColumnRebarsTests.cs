using Reacao.Catalogs;
using Reacao.Catalogs.Sections;
using Reacao.Codes.Concrete;
using Reacao.Codes.Design;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Codes.Tests.Concrete;

/// <summary>
/// Geometria das barras do pilar para o Revit: contas à mão com a armadura gravada (formato 26), cobrimento do critério
/// (padrão 3 cm, Tabela 7.2 da ABNT NBR 6118:2023, classe II) e estribos de 9.4.6.1 (ponta máx(5φt, 5 cm)) e
/// Tabela 9.2 (pino 3φt).
/// </summary>
public class ColumnRebarsTests
{
    private sealed class Forces : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = [new("ELU", true)];
        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) =>
            [new SectionForces(0, -800, 0, 0, 0, 0, 0), new SectionForces(3, -800, 0, 0, 0, 0, 0)];
    }

    private static StructuralModel Model(Section section)
    {
        var model = new StructuralModel();
        model.AddNode(1, 2, 5, 0);
        model.AddNode(2, 2, 5, 3);
        model.AddMember(new Member(1, model.GetNode(1), model.GetNode(2), section,
            Reacao.Catalogs.Materials.Concrete.FromFck(30).ToCoreMaterial()) { Design = new MemberDesign { Role = MemberRole.Column } });
        return model;
    }

    [Fact]
    public void Rectangular_column_bars_and_stirrups_in_global_coordinates()
    {
        var model = Model(new RectangleSection(0.20, 0.40).ToCoreSection());
        model.Reinforcements = [new MemberReinforcement(1) { Longitudinal = new BarSet(6, 0.012), Stirrups = new StirrupSet(0.005, 0.15) }];
        var r = ConcreteMemberDesigner.ColumnRebars(model, 1, new Forces())!;
        var cover = r.Cover;

        var longitudinal = r.Bars.Where(b => b.Kind == RebarKind.Longitudinal).ToList();
        Assert.Equal(6, longitudinal.Count);
        Assert.All(longitudinal, b =>
        {
            Assert.Equal(0, b.Points[0].Z, 9);
            Assert.Equal(3, b.Points[1].Z, 9); // sem pilar acima: sem espera
            Assert.Equal(b.Points[0].X, b.Points[1].X, 9);
            // Dentro da seção a c + φt + φ/2 das faces: a soma dos afastamentos ao eixo nas duas direções.
            var off = Math.Abs(b.Points[0].X - 2) + Math.Abs(b.Points[0].Y - 5);
            Assert.True(off <= 0.10 + 0.20 - 2 * (cover + 0.005 + 0.006) + 1e-9);
        });

        var s = r.Bars.Single(b => b.Kind == RebarKind.Stirrup);
        // Polígono pelo eixo: (b − 2c − φt) × (h − 2c − φt); 21 estribos (⌊3/0,15⌋ + 1) subindo em z.
        Assert.Equal(4, s.Points.Count);
        var sides = Enumerable.Range(0, 4).Select(i => (s.Points[(i + 1) % 4] - s.Points[i]).Length).Order().ToList();
        Assert.Equal(0.20 - 2 * cover - 0.005, sides[0], 9);
        Assert.Equal(0.40 - 2 * cover - 0.005, sides[3], 9);
        Assert.Equal((21, 0.15, 1.0), (s.Count, s.Spacing, s.Direction.Z));
        Assert.Equal((135, 0.05, 0.015, "CA-60"), (s.HookAngle, s.HookLength, Math.Round(s.BendDiameter, 9), s.Steel));
        Assert.All(longitudinal, b => Assert.Equal("CA-50", b.Steel));
    }

    [Fact]
    public void Circular_column_hoop_and_bars_on_circle()
    {
        var model = Model(new CircleSection(0.40).ToCoreSection());
        model.Reinforcements = [new MemberReinforcement(1) { Longitudinal = new BarSet(7, 0.012), Stirrups = new StirrupSet(0.005, 0.15) }];
        var r = ConcreteMemberDesigner.ColumnRebars(model, 1, new Forces())!;
        var radius = 0.20 - (r.Cover + 0.005 + 0.006);
        Assert.All(r.Bars.Where(b => b.Kind == RebarKind.Longitudinal),
            b => Assert.Equal(radius, Math.Sqrt(Math.Pow(b.Points[0].X - 2, 2) + Math.Pow(b.Points[0].Y - 5, 2)), 9));
        var hoop = r.Bars.Single(b => b.Kind == RebarKind.Stirrup);
        Assert.Equal(0.20 - r.Cover - 0.0025, hoop.Radius, 9);
        Assert.Equal(new Vector3(2, 5, 0), hoop.Points.Single());
    }

    [Fact]
    public void Footing_bars_from_the_saved_record()
    {
        // Sapata 2,0 × 1,5 × 0,5 m sob o nó (1; 2; 0), cobrimento 5 cm: "a" 8 φ12,5 em a (1,90 m) repetidas em b a cada
        // (1,5 − 0,10 − 0,0125)/7; "b" 10 φ10 por cima da camada "a".
        var model = new StructuralModel();
        model.AddNode(1, 1, 2, 0);
        model.Foundations = [new Foundation(1, FoundationKind.Footing, [new FoundationColumn(1, 0.2, 0.4)], 2.0, 1.5, 0.5, 0.05, 25_000)
        {
            SoilPressure = 300,
            Bars = [new FoundationBars("a", 0.0125, 8), new FoundationBars("b", 0.010, 10), new FoundationBars("outra", 0.008, 2)],
        }];
        var r = ConcreteMemberDesigner.FoundationRebars(model, 1)!;
        Assert.Equal(2, r.Bars.Count);
        var a = r.Bars[0];
        Assert.Equal(1.90, (a.Points[1] - a.Points[0]).Length, 9);
        Assert.Equal(-0.5 + 0.05 + 0.00625, a.Points[0].Z, 9);
        Assert.Equal((8, (1.5 - 0.10 - 0.0125) / 7, 1.0), (a.Count, a.Spacing, a.Direction.Y));
        Assert.Equal(2 - (1.5 - 0.10 - 0.0125) / 2, a.Points[0].Y, 9);
        var b = r.Bars[1];
        Assert.Equal(1.40, (b.Points[1] - b.Points[0]).Length, 9);
        Assert.Equal(-0.5 + 0.05 + 0.0125 + 0.005, b.Points[0].Z, 9);
        Assert.Equal(("F1.2", 10), (b.Mark, b.Count));
    }
}
