using Reacao.Codes.Concrete;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>Alinhar vigas: geometria fechada, com os desvios do encontro do pilar 3 do Superleste (a ponta sem o afastamento de face).</summary>
public class AlignBeamsTests
{
    // Três vãos de 5 m em X; o afastamento em Y de cada ponta, m. O segundo nó pode sair do eixo (canto de verdade).
    private static ModelDocument Beams(double[] offsets, double corner = 0)
    {
        var m = new StructuralModel();
        var c30 = Reacao.Catalogs.CoreAdapters.ToCoreMaterial(Reacao.Catalogs.Materials.Concrete.FromFck(30));
        var beam = Reacao.Catalogs.CoreAdapters.ToCoreSection(new Reacao.Catalogs.Sections.RectangleSection(0.15, 0.30));
        var nodes = Enumerable.Range(0, 4).Select(i => m.AddNode(i + 1, 5 * i, i == 3 ? corner : 0, 3)).ToList();
        for (var i = 0; i < 3; i++)
            m.AddMember(new Member(i + 1, nodes[i], nodes[i + 1], beam, c30)
            {
                Design = new MemberDesign { Role = MemberRole.Beam },
                OffsetAtStart = new(0, offsets[2 * i], 0), OffsetAtEnd = new(0, offsets[2 * i + 1], 0),
            });
        var g = new LoadCase("G") { Nature = LoadNature.Permanent };
        g.Add(new MemberDistributedLoad(m.GetMember(2), LoadDirection.GlobalZ, -10, -10, 2, m.GetMember(2).Length));
        m.AddLoadCase(g);
        return ModelBridge.FromModel(m);
    }

    [Fact]
    public void The_line_goes_where_most_ends_already_are_and_only_offsets_change()
    {
        var d = Beams([0.063, 0.063, 0.063, -0.112, 0.063, 0]);
        var line = Assert.Single(AlignBeams.Find(d));
        Assert.Equal([1, 2, 3], line.Members);
        Assert.Equal(0.175, line.MaxShift, 9);
        Assert.Equal([(2, false), (3, false)], line.Ends.Where(e => Math.Abs(e.Off) > 1e-9).Select(e => (e.Member, e.AtStart)));

        var history = new DocumentHistory(d);
        Assert.True(history.Execute(AlignBeams.Align([1])));
        var after = history.Current;
        Assert.All(after.Members.Values, m => Assert.Equal((0.063, 0.063), (Math.Round(m.StartPoint.Y, 9), Math.Round(m.EndPoint.Y, 9))));
        Assert.Equal(d.Nodes, after.Nodes);
        Assert.Empty(AlignBeams.Find(after));
        Assert.Empty(ConcreteMemberDesigner.AlmostAlignedLines(ModelBridge.ToModel(after)));
        // A viga 2 encurta 3 mm (√(5² + 0,175²) → 5) e a carga que ia até a ponta continua indo.
        Assert.Equal(5, ((MemberDistributedLoad)after.LoadCases[0].Loads[0]).EndPosition!.Value, 9);

        history.Undo();
        Assert.Equal(-0.112, history.Current.Members[2].OffsetAtEnd.Y, 9);
    }

    [Fact]
    public void Straight_lines_and_real_corners_are_left_alone()
    {
        Assert.Empty(AlignBeams.Find(Beams([0, 0, 0, 0, 0, 0])));
        Assert.Empty(AlignBeams.Find(Beams([0, 0, 0, 0, 0, 0], corner: 0.30))); // 3,4°
        Assert.Empty(AlignBeams.Find(Beams([0, 0, 0.05, 0.05, 0, 0]))); // recuada por inteiro: paralela, sem desvio
    }

    [Fact]
    public void A_line_that_is_slanted_in_plan_stays_slanted()
    {
        // Linha inclinada de 2° com uma ponta 3 cm fora: endireita na própria inclinação, não no eixo X.
        var slope = Math.Tan(2 * Math.PI / 180);
        var y = Enumerable.Range(0, 4).Select(i => 5 * i * slope).ToArray();
        var d = Beams([y[0], y[1], y[1], y[2] + 0.03, y[2], y[3]]);
        var line = Assert.Single(AlignBeams.Find(d));
        Assert.Equal(0.03 * Math.Cos(2 * Math.PI / 180), line.MaxShift, 9);
        Assert.Equal(slope, line.Direction.Y / line.Direction.X, 9);
    }
}
