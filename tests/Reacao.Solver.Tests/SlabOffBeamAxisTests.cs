using Reacao.Core.Model;
using Reacao.Core.Preprocessing;
using Xunit;

namespace Reacao.Solver.Tests;

/// <summary>
/// Laje e viga que não caem na mesma linha: borda a milímetros do eixo, viga torta em planta e nós quase coincidentes. A
/// referência é o mesmo modelo com tudo no esquadro (ou, na viga bem inclinada, com a malha bem mais fina).
/// </summary>
public class SlabOffBeamAxisTests
{
    private static readonly Material C40 = new("C40", 30e6, 25, 30e6 / 2.4);

    private static Section Rect(double b, double h) => new($"{b}x{h}", b * h, b * h * h * h / 12, h * b * b * b / 12, 0.2 * Math.Min(b, h) * Math.Min(b, h) * Math.Min(b, h) * Math.Max(b, h))
        { Bounds = new SectionBounds(-b / 2, b / 2, -h / 2, h / 2) };

    private static StructuralModel Frame(double lx, double ly, Section beam)
    {
        var m = new StructuralModel();
        (double X, double Y)[] at = [(0, 0), (lx, 0), (lx, ly), (0, ly)];
        for (var i = 0; i < 4; i++)
        {
            var (top, foot) = (m.AddNode(i + 1, at[i].X, at[i].Y, 0), m.AddNode(i + 11, at[i].X, at[i].Y, -3));
            m.AddSupport(Support.Fixed(foot));
            m.AddMember(new Member(i + 1, foot, top, Rect(0.4, 0.4), C40));
        }

        for (var i = 0; i < 4; i++)
            m.AddMember(new Member(i + 5, m.GetNode(i + 1), m.GetNode((i + 1) % 4 + 1), beam, C40));
        return m;
    }

    private static (AnalysisModel Analysis, AnalysisResult Result) Run(StructuralModel m)
    {
        m.AddLoadCase(new LoadCase("q")).Add(new PlatePressure(1, -10, ShellLoadDirection.GlobalZ));
        var a = AnalysisModel.Build(m);
        return (a, LinearStaticAnalysis.Run(a.Model, a.Model.LoadCases[0]));
    }

    private static double At((AnalysisModel Analysis, AnalysisResult Result) r, double x, double y) =>
        -r.Result.Displacement(r.Analysis.Model.Shells.SelectMany(s => s.Nodes).MinBy(n => Math.Pow(n.X - x, 2) + Math.Pow(n.Y - y, 2))!.Id).Uz * 1000;

    private static (AnalysisModel Analysis, AnalysisResult Result) Gap(double gap, double width = 0.2, double mesh = 0.5)
    {
        var m = Frame(6, 6, Rect(width, 0.5));
        m.SetPlate(new Plate(1, [new(gap, gap, 0), new(6 - gap, gap, 0), new(6 - gap, 6 - gap, 0), new(gap, 6 - gap, 0)], 0.12, C40, mesh));
        return Run(m);
    }

    /// <summary>Quatro vigas em volta de 6 × 6 m: borda a 3 mm do eixo saía só com os cantos ligados, 5,5 contra 1,8 mm no meio dela.</summary>
    [Theory]
    [InlineData(0.0001)]
    [InlineData(0.003)]
    [InlineData(-0.003)]
    [InlineData(0.1)] // borda na face da viga de 20 cm: ligada ao eixo por trecho rígido
    public void Slab_edge_near_the_beam_axis_stays_tied_to_it(double gap)
    {
        var (exact, near) = (Gap(0), Gap(gap));
        Assert.Equal(1, At(near, 3, 0) / At(exact, 3, 0), Math.Abs(gap) < 0.05 ? 0.005 : 0.15);
        Assert.Equal(1, At(near, 3, 3) / At(exact, 3, 3), Math.Abs(gap) < 0.05 ? 0.005 : 0.15);
        Assert.Equal(Math.Abs(gap) > 0.05, near.Analysis.Notes.Any(n => n.Contains("trechos rígidos")));
    }

    /// <summary>Viga de 60 cm com a borda da laje na face e malha de 30 cm: a borda a mais de meia malha do eixo ficava solta dela.</summary>
    [Fact]
    public void Slab_edge_on_the_face_of_a_wide_beam_is_tied_with_a_fine_mesh()
    {
        var (exact, near) = (Gap(0, 0.6, 0.3), Gap(0.3, 0.6, 0.3));
        Assert.Equal(1, At(near, 3, 0) / At(exact, 3, 0), 0.25);
        Assert.Contains(near.Analysis.Notes, n => n.Contains("trechos rígidos"));
    }

    private static (AnalysisModel Analysis, AnalysisResult Result) Tilt(double off, double mesh = 0.5)
    {
        // Laje de 8 × 6 m com uma viga no meio, de borda a borda; a ponta de cima sai off da linha.
        var m = Frame(8, 6, Rect(0.2, 0.6));
        var (a, b) = (m.AddNode(20, 4, 0, 0), m.AddNode(21, 4 + off, 6, 0));
        m.AddMember(new Member(20, a, b, Rect(0.2, 0.6), C40));
        m.SetPlate(new Plate(1, [new(0, 0, 0), new(8, 0, 0), new(8, 6, 0), new(0, 6, 0)], 0.12, C40, mesh));
        return Run(m);
    }

    [Theory]
    [InlineData(0.02, 0.5, 0.02)]
    [InlineData(1.0, 0.1, 0.10)]
    [InlineData(3.0, 0.1, 0.10)]
    public void Beam_out_of_square_in_plan_still_carries_the_slab(double off, double reference, double tolerance)
    {
        var (exact, tilted) = (off < 0.05 ? Tilt(0) : Tilt(off, reference), Tilt(off));
        foreach (var (x, y) in new[] { (2.0, 3.0), (6.0, 3.0), (4.0 + off / 2, 3.0) })
            Assert.Equal(1, At(tilted, x, y) / At(exact, x, y), tolerance);
        Assert.Contains(tilted.Analysis.Notes, n => n.Contains("trechos rígidos") && n.EndsWith(": 20."));
    }

    /// <summary>Pórtico de 8 m com viga 30 × 120: um nó a menos de 2 mm da ponta da viga dava "mecanismo" ou perda de precisão.</summary>
    [Theory]
    [InlineData(5e-6)]
    [InlineData(1e-3)]
    [InlineData(2e-3)]
    public void Node_next_to_the_beam_end_is_not_a_mechanism(double near)
    {
        (AnalysisModel Analysis, AnalysisResult Result) At(double d)
        {
            var m = Frame(8, 6, Rect(0.3, 1.2));
            m.SetPlate(new Plate(1, [new(0, 0, 0), new(8, 0, 0), new(8, 6, 0), new(0, 6, 0)], 0.12, C40, 0.5));
            if (d > 0)
                m.AddNode(30, d, 0, 0);
            return Run(m);
        }

        var (exact, close) = (At(0), At(near));
        Assert.DoesNotContain(close.Result.Diagnostics, n => n.Code == "MAL_CONDICIONADO");
        Assert.Equal(1, SlabOffBeamAxisTests.At(close, 4, 3) / SlabOffBeamAxisTests.At(exact, 4, 3), 0.005);
    }

    private static (AnalysisModel Analysis, AnalysisResult Result) TwoRows(double off)
    {
        // Laje de 12 × 8 m com um pilar na viga de x = 4 e outro na de x = 8, a off m de ficarem na mesma linha.
        var m = Frame(12, 8, Rect(0.2, 0.5));
        foreach (var (x, y, id) in new[] { (4.0, 3.0, 20), (8.0, 3.0 + off, 30) })
        {
            var (bottom, top, middle, foot) = (m.AddNode(id, x, 0, 0), m.AddNode(id + 1, x, 8, 0), m.AddNode(id + 2, x, y, 0), m.AddNode(id + 3, x, y, -3));
            m.AddSupport(Support.Fixed(foot));
            m.AddMember(new Member(id, foot, middle, Rect(0.2, 0.3), C40));
            m.AddMember(new Member(id + 1, bottom, middle, Rect(0.15, 0.5), C40));
            m.AddMember(new Member(id + 2, middle, top, Rect(0.15, 0.5), C40));
        }

        m.SetPlate(new Plate(1, [new(0, 0, 0), new(12, 0, 0), new(12, 8, 0), new(0, 8, 0)], 0.12, C40, 0.8));
        return Run(m);
    }

    /// <summary>Pilares de 1 a 5 cm fora de alinhamento punham na laje inteira uma tira dessa largura, e com ela uma cortante falsa na viga. Os nós ficam onde estão.</summary>
    [Theory]
    [InlineData(0.01)]
    [InlineData(-0.02)]
    [InlineData(0.05)]
    public void Columns_almost_in_line_do_not_leave_a_strip_in_the_slab(double off)
    {
        static double Side((AnalysisModel Analysis, AnalysisResult Result) r) => r.Analysis.Model.Shells.Min(s => Enumerable.Range(0, s.Nodes.Count)
            .Min(i => Math.Sqrt(Math.Pow(s.Nodes[i].X - s.Nodes[(i + 1) % s.Nodes.Count].X, 2) + Math.Pow(s.Nodes[i].Y - s.Nodes[(i + 1) % s.Nodes.Count].Y, 2))));
        static double Column((AnalysisModel Analysis, AnalysisResult Result) r, int id) => r.Result.Reaction(id + 3).Fz;
        var (exact, near) = (TwoRows(0), TwoRows(off));
        Assert.Equal(Side(exact), Side(near), Math.Abs(off) + 0.001);
        Assert.Equal(exact.Analysis.Model.Shells.Count, near.Analysis.Model.Shells.Count);
        Assert.Contains(near.Analysis.Model.Shells.SelectMany(s => s.Nodes), n => n.Id == 32);
        foreach (var id in new[] { 20, 30 })
            Assert.Equal(1, Column(near, id) / Column(exact, id), 0.02);
        foreach (var (x, y) in new[] { (2.0, 4.0), (6.0, 4.0), (10.0, 4.0) })
            Assert.Equal(1, At(near, x, y) / At(exact, x, y), 0.02);
    }

    [Fact]
    public void Mechanism_message_names_the_very_short_bar()
    {
        var m = new StructuralModel();
        var (a, b, c, d) = (m.AddNode(1, 0, 0, 0), m.AddNode(2, 0, 0, 3), m.AddNode(3, 2e-6, 0, 3), m.AddNode(4, 8, 0, 3));
        m.AddSupport(Support.Fixed(a));
        m.AddMember(new Member(1, a, b, Rect(0.3, 0.3), C40));
        m.AddMember(new Member(2, b, c, Rect(0.3, 1.2), C40));
        m.AddMember(new Member(3, c, d, Rect(0.3, 1.2), C40));
        m.AddLoadCase(new LoadCase("P")).Add(new NodalLoad(d, 0, 0, -1));
        var e = Assert.Throws<MechanismException>(() => LinearStaticAnalysis.Run(m, m.LoadCases[0]));
        Assert.Contains("A barra 2 (nós 2 e 3) tem só 0,002 mm", e.Message);
    }

    [Theory]
    [InlineData(1e-30, false)]
    [InlineData(2.5, true)]
    public void Only_a_real_moment_on_a_free_rotation_is_reported(double moment, bool reported)
    {
        var m = new StructuralModel();
        var (a, b, c) = (m.AddNode(1, 0, 0, 0), m.AddNode(2, 4, 0, 0), m.AddNode(3, 2, 0, 2));
        m.AddSupport(new Support(a, [true, true, true, true, true, true]));
        m.AddSupport(new Support(b, [true, true, true, true, true, true]));
        m.AddSupport(new Support(c, [false, true, false, false, false, false]));
        m.AddMember(new Member(1, a, c, Rect(0.1, 0.1), C40, MemberBehavior.Truss));
        m.AddMember(new Member(2, b, c, Rect(0.1, 0.1), C40, MemberBehavior.Truss));
        m.AddLoadCase(new LoadCase("P")).Add(new NodalLoad(c, 0, 0, -10, 0, moment, 0));
        var note = LinearStaticAnalysis.Run(m, m.LoadCases[0]).Diagnostics.FirstOrDefault(n => n.Code == "MOMENTO_IGNORADO");
        Assert.Equal(reported, note is not null);
        if (reported)
            Assert.Contains("2,5 kN·m", note!.Message);
    }
}
