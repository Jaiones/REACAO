using Reacao.Catalogs;
using Reacao.Core.Model;
using Reacao.Editor.Editing;
using Reacao.Editor.Session;
using Xunit;

namespace Reacao.Editor.Tests;

// Pilar 15 × 30 sobre a sapata: ap e bp seguem a orientação real da seção (eixos locais e giro), não (maior, menor).
// Achado da comparação com outro programa numa casa (26/12): 16 de 21 sapatas giradas, tensão no solo 1,41 contra
// 1,51 kgf/cm² numa sapata de 0,75 × 0,95 m (contra a segurança).
public sealed class FootingColumnSidesTests
{
    private static Member Column(double roll)
    {
        var concrete = CoreAdapters.ToCoreMaterial(Reacao.Catalogs.Materials.Concrete.FromFck(25));
        return new Member(1, new Node(1, 0, 0, 0), new Node(2, 0, 0, 3), CoreAdapters.ToCoreSection(new Reacao.Catalogs.Sections.RectangleSection(0.15, 0.30)), concrete)
        { RollAngle = roll, Design = new MemberDesign { Role = MemberRole.Column } };
    }

    // Extensão da seção ao longo de u, pelos quatro cantos levados aos eixos globais (independente da fórmula do código).
    private static double Extent(Member c, Vector3 u)
    {
        var a = c.LocalAxes();
        var (ey, ez) = (new Vector3(a[1, 0], a[1, 1], a[1, 2]), new Vector3(a[2, 0], a[2, 1], a[2, 2]));
        var r = c.Section.Bounds!;
        var d = new[] { (r.YMin, r.ZMin), (r.YMin, r.ZMax), (r.YMax, r.ZMin), (r.YMax, r.ZMax) }.Select(p => Vector3.Dot(ey * p.Item1 + ez * p.Item2, u)).ToList();
        return d.Max() - d.Min();
    }

    [Fact]
    public void Sides_follow_the_column_orientation()
    {
        foreach (var roll in new[] { 0.0, Math.PI / 2 })
        {
            var c = Column(roll);
            var (ap, bp) = PropertyEdits.ColumnSides(c)!.Value;
            Assert.Equal(Extent(c, new Vector3(1, 0, 0)), ap, 6);
            Assert.Equal(Extent(c, new Vector3(0, 1, 0)), bp, 6);
            // Sapata girada de 90°: a passa a ser o Y global.
            var (ar, br) = PropertyEdits.ColumnSides(c, Math.PI / 2)!.Value;
            Assert.Equal((bp, ap), (ar, br));
        }

        Assert.Equal(PropertyEdits.ColumnSides(Column(0))!.Value, (PropertyEdits.ColumnSides(Column(Math.PI / 2))!.Value.Bp, PropertyEdits.ColumnSides(Column(Math.PI / 2))!.Value.Ap));
    }

    [Fact]
    public void A_footing_with_the_column_sides_swapped_gets_the_warning()
    {
        var c = Column(0);
        var (ap, bp) = PropertyEdits.ColumnSides(c)!.Value;
        var model = new StructuralModel();
        model.AddNode(1, 0, 0, 0);
        model.AddNode(2, 0, 0, 3);
        model.AddMember(new Member(1, model.GetNode(1), model.GetNode(2), c.Section, c.Material) { Design = c.Design });
        var fix = SafetyFixes.All.Single(f => f.Redo.StartsWith("sapatas com pilar retangular", StringComparison.Ordinal));
        model.Foundations = [new Foundation(1, FoundationKind.Footing, [new(1, bp, ap)], 0.95, 0.75, 0.4, 0.04, 25_000)];
        Assert.Single(fix.Targets(model));
        model.Foundations = [new Foundation(1, FoundationKind.Footing, [new(1, ap, bp)], 0.95, 0.75, 0.4, 0.04, 25_000)];
        Assert.Empty(fix.Targets(model));
    }
}
