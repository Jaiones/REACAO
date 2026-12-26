using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Matriz polar e retangular, espelho que ajusta giro e disposição, e mover que funde nós (roadmap 5.4b). Geometria em
/// solução fechada: rotações de 90° e reflexão no plano x = 10.
/// </summary>
public class ArrayMirrorMergeTests
{
    private static readonly Section Sec = SampleModels.Frame().Members.First().Section;
    private static readonly Material Mat = SampleModels.Frame().Members.First().Material;

    private static ModelDocument Bar(Vec3 a, Vec3 b, ModelDocument? d = null) =>
        DrawEdits.AddMember(a, b, Sec, Mat).Apply(d ?? ModelDocument.Empty());

    private static Vec3 Z(Member m)
    {
        var axes = m.LocalAxes();
        return new Vec3(axes[2, 0], axes[2, 1], axes[2, 2]);
    }

    private static void Near(Vec3 expected, Vec3 actual) => Assert.True((expected - actual).Length < 1e-9, $"{expected} ≠ {actual}");

    [Fact]
    public void Polar_array_turns_the_copies_and_their_local_axes()
    {
        var d = Bar(new Vec3(5, 0, 0), new Vec3(5, 0, 3));
        d = DrawEdits.PolarArray(SelectionSet.Of(members: [d.Members.Keys.Single()]), Vec3.Zero, Vec3.UnitZ, Math.PI / 2, 3).Apply(d);

        Assert.Equal(4, d.Members.Count);
        Assert.Equal(8, d.Nodes.Count);
        Assert.Contains(d.Nodes.Values, n => Math.Abs(n.X) < 1e-9 && Math.Abs(n.Y - 5) < 1e-9 && n.Z == 3);
        Assert.Contains(d.Nodes.Values, n => Math.Abs(n.X + 5) < 1e-9 && Math.Abs(n.Y) < 1e-9);
        // Pilar em x = 5 tem z local = −X; girado 90° em torno de Z, a cópia em y = 5 tem z local = −Y.
        var copy = d.Members.Values.Single(m => Math.Abs(d.Nodes[m.Start.Id].Y - 5) < 1e-9);
        Near(new Vec3(0, -1, 0), Z(copy));
    }

    [Fact]
    public void Rectangular_array_fills_the_grid()
    {
        var d = Bar(new Vec3(0, 0, 0), new Vec3(0, 0, 3));
        d = DrawEdits.RectangularArray(SelectionSet.Of(members: [d.Members.Keys.Single()]), new Vec3(5, 0, 0), 3, new Vec3(0, 4, 0), 2).Apply(d);

        Assert.Equal(6, d.Members.Count);
        Assert.Contains(d.Nodes.Values, n => n.X == 10 && n.Y == 4 && n.Z == 3);
    }

    [Fact]
    public void Mirror_keeps_the_section_facing_the_mirror_image()
    {
        var d = Bar(new Vec3(0, 0, 3), new Vec3(6, 0, 3));
        var id = d.Members.Keys.Single();
        var placement = new SectionPlacement
        {
            Point = InsertionPoint.TopLeft,
            LocalOffsetAtStart = new Vector3(0, 0.1, 0.2),
            GlobalOffsetAtEnd = new Vector3(0.05, 0, 0),
        };
        d = d with { Members = d.Members.SetItem(id, d.Members[id].With(rollAngle: 0.3, placement: placement)) };
        var original = d.Members[id];

        d = DrawEdits.Mirror(SelectionSet.Of(members: [id]), new Vec3(10, 0, 0), Vec3.UnitX).Apply(d);
        var copy = d.Members.Values.Single(m => m.Id != id);

        var z = Z(original);
        Near(new Vec3(-z.X, z.Y, z.Z), Z(copy));
        Assert.Equal(InsertionPoint.TopRight, copy.Placement!.Point);
        Assert.Equal(new Vector3(0, -0.1, 0.2), copy.Placement.LocalOffsetAtStart);
        Assert.Equal(new Vector3(-0.05, 0, 0), copy.Placement.GlobalOffsetAtEnd);
    }

    [Fact]
    public void Moving_onto_a_node_merges_it_and_drops_repeated_members()
    {
        // Duas barras em L: 1–2 e 2–3; uma terceira solta 4–5 vai para cima de 2–3.
        var d = Bar(new Vec3(0, 0, 0), new Vec3(0, 0, 3));
        d = Bar(new Vec3(0, 0, 3), new Vec3(5, 0, 3), d);
        d = Bar(new Vec3(0, 2, 3), new Vec3(5, 2, 3), d);
        var loose = d.Members.Keys.Max();
        d = DrawEdits.Move(SelectionSet.Of(members: [loose]), new Vec3(0, -2, 0)).Apply(d);

        Assert.Equal(3, d.Nodes.Count);
        Assert.Equal(2, d.Members.Count);

        // Só um nó cai sobre outro: a barra passa para o nó parado.
        d = Bar(new Vec3(5, 0, 3), new Vec3(5, 4, 3), d);
        var tip = d.Nodes.Values.Single(n => n.Y == 4).Id;
        d = DrawEdits.Move(SelectionSet.Of(nodes: [tip]), new Vec3(-5, -4, -3)).Apply(d);
        Assert.Equal(3, d.Nodes.Count);
        Assert.Equal(3, d.Members.Count);
        Assert.Contains(d.Members.Values, m => (m.Start.Id, m.End.Id) is var e && d.Nodes[e.Item2].X == 0 && d.Nodes[e.Item2].Z == 0 && d.Nodes[e.Item1].X == 5);
    }

    [Fact]
    public void Mirror_turns_the_local_loads_and_copies_the_links()
    {
        var d = Bar(new Vec3(0, 0, 3), new Vec3(6, 0, 3));
        d = Bar(new Vec3(0, 4, 3), new Vec3(6, 4, 3), d);
        var (a, b) = (d.Members.Values.First(), d.Members.Values.Last());
        d = PropertyEdits.AddLoadCase("Q").Apply(d);
        d = d with
        {
            LoadCases = [d.LoadCases[0] with
            {
                Loads =
                [
                    new MemberUniformLoad(a, LoadDirection.LocalY, 2), new MemberUniformLoad(a, LoadDirection.LocalZ, -3), new MemberUniformLoad(a, LoadDirection.GlobalX, 4),
                    new MemberPointMoment(b, LoadDirection.LocalX, 5, 1), new MemberPointMoment(b, LoadDirection.LocalY, 6, 1), new MemberTemperatureLoad(b, 10, 7, 8),
                ],
            }],
            Diaphragms = [new RigidDiaphragm("D", [a.Start, a.End, b.Start, b.End])],
            BracingPairs = [new BracingPair(a.Id, b.Id)],
        };

        var m = DrawEdits.Mirror(SelectionSet.Of(members: d.Members.Keys), new Vec3(-1, 0, 0), Vec3.UnitX).Apply(d);

        Assert.Equal(
            [
                new MemberUniformLoad(m.Members[3], LoadDirection.LocalY, -2), new MemberUniformLoad(m.Members[3], LoadDirection.LocalZ, -3), new MemberUniformLoad(m.Members[3], LoadDirection.GlobalX, 4),
                new MemberPointMoment(m.Members[4], LoadDirection.LocalX, -5, 1), new MemberPointMoment(m.Members[4], LoadDirection.LocalY, 6, 1), new MemberTemperatureLoad(m.Members[4], 10, -7, 8),
            ],
            m.LoadCases[0].Loads.Skip(6));
        Assert.Equal(new BracingPair(3, 4), m.BracingPairs[1]);
        Assert.Equal(2, m.Diaphragms.Count);

        // Espelhada pela própria borda, a planta continua um diafragma só.
        var joined = DrawEdits.Mirror(SelectionSet.Of(members: d.Members.Keys), Vec3.Zero, Vec3.UnitX).Apply(d);
        Assert.Equal(6, Assert.Single(joined.Diaphragms).Nodes.Count);
    }

    [Fact]
    public void Turned_slope_panel_stays_flat()
    {
        // Água com cotas que não fecham em décimos de milímetro depois do giro: o contorno saía do plano e o cálculo recusava.
        var d = PanelEdits.Add([new(0, 0, 5), new(7.3, 0, 6.1), new(7.3, 6.7, 6.1), new(0, 6.7, 5)], PanelDistribution.TwoWay, null, null, 0).Apply(ModelDocument.Empty());
        d = DrawEdits.PolarArray(SelectionSet.Of(panels: d.LoadPanels.Keys), new Vec3(-20, 3, 0), Vec3.UnitZ, 0.37, 5).Apply(d);
        Assert.All(d.LoadPanels.Values, p => Assert.Empty(p.Validate()));
        Assert.Equal(6, d.LoadPanels.Count);
    }

    /// <summary>
    /// O apoio móvel da cópia corre na direção girada, com as molas dele. Na direção antiga, a passarela copiada a 90°
    /// ficava presa no comprimento.
    /// </summary>
    [Theory]
    [InlineData(90, false)]
    [InlineData(180, false)]
    [InlineData(37, true)]
    public void O_apoio_movel_gira_com_a_copia(double degrees, bool ownAxes)
    {
        var original = new Support(new Node(1, 0, 0, 0), [false, true, true, false, false, false], [250, 0, 0, 0, 0, 40]);
        var d = ModelDocument.Empty();
        d = d with { Nodes = d.Nodes.Add(1, original.Node), Supports = d.Supports.Add(1, original) };
        var angle = degrees * Math.PI / 180;
        d = DrawEdits.PolarArray(SelectionSet.Of(nodes: [1]), new Vec3(10, 0, 0), Vec3.UnitZ, angle, 1).Apply(d);

        var copy = d.Supports.Values.Single(s => s.Node.Id != 1);
        Assert.Equal(ownAxes, copy.Axes is not null);
        // A direção livre, com a mola de 250 kN/m, é a do X girado; a rotação em Z e a mola dela não mudam.
        var free = Enumerable.Range(0, 3).Single(i => !copy.Fixes[i]);
        var (x, y) = copy.Axes is { } a ? (a[free, 0], a[free, 1]) : (free == 0 ? 1 : 0, free == 1 ? 1 : 0);
        Assert.Equal(1, Math.Abs(x * Math.Cos(angle) + y * Math.Sin(angle)), 9);
        Assert.Equal(250, copy.Springs[free], 6);
        Assert.Equal(40, copy.Springs[5], 6);
    }

    /// <summary>Engaste, rótula e apoio só vertical não dependem do ângulo em planta: a cópia fica nos eixos globais.</summary>
    [Fact]
    public void Apoio_igual_em_planta_continua_nos_eixos_globais()
    {
        var n = new Node(1, 0, 0, 0);
        foreach (var original in new[] { Support.Fixed(n), Support.Pinned(n), Support.RollerZ(n) })
        {
            var d = ModelDocument.Empty();
            d = d with { Nodes = d.Nodes.Add(1, n), Supports = d.Supports.Add(1, original) };
            d = DrawEdits.PolarArray(SelectionSet.Of(nodes: [1]), new Vec3(10, 0, 0), Vec3.UnitZ, 0.7, 1).Apply(d);
            var copy = d.Supports.Values.Single(s => s.Node.Id != 1);
            Assert.Null(copy.Axes);
            Assert.Equal(original.Fixes, copy.Fixes);
        }
    }
}
