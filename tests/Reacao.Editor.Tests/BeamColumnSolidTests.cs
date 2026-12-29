using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Editor.Assistant;
using Reacao.Editor.Document;
using Reacao.Editor.Scene;
using Reacao.Editor.Session;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Sólido da viga no nó do pilar (imagens do João, 29/12): vão entre a viga e o pilar depois de editar o lance. Duas vigas
/// 15 × 40 alinhadas em x, com o nó em x = 0, z = 3 e o topo no nó; medidas à mão.
/// </summary>
public sealed class BeamColumnSolidTests
{
    private static ModelDocument Model(params ProposalOperation[] ops) => ops.Aggregate(ModelDocument.Empty(), (d, o) => o.ToEdit(d).Apply(d));

    private static AddMemberOp Beam(double x, double y, string insertion = "topo") =>
        new(0, 0, 3, x, y, 3, "Ret 15x40", "C25", Funcao: "viga", Insercao: insertion);

    private static AddMemberOp Column(double z1, double z2, string section) => new(0, 0, z1, 0, 0, z2, section, "C25", Funcao: "pilar");

    // Pilar tirado do nó, só no desenho, como na excentricidade do lance.
    private static ModelDocument Shift(ModelDocument d, double x) => d with
    {
        Members = d.Members.SetItems(d.Members.Values.Where(m => m.Start.Z != m.End.Z)
            .Select(m => KeyValuePair.Create(m.Id, m.With(placement: new SectionPlacement { GlobalOffsetAtStart = new(x, 0, 0), GlobalOffsetAtEnd = new(x, 0, 0) })))),
    };

    /// <summary>Distância do nó até a ponta do sólido de cada viga, no sentido dela (negativa: passa do nó).</summary>
    private static double[] Ends(ModelDocument d) => SceneModel.Build(d).Members.OrderBy(m => m.Id).Where(m => m.Start.Z == 3 && m.End.Z == 3)
        .Select(m => Math.Round(Vec3.Dot((m.SolidStart ?? m.Start) - m.Start, (m.End - m.Start).Normalized()), 5)).ToArray();

    [Theory]
    [InlineData(-0.10, 0.10, 0.30)] // pilar de −0,30 a 0,10
    [InlineData(-0.30, -0.10, 0.50)] // de −0,50 a −0,10: a viga da direita passa do nó para chegar a ele
    public void Beams_reach_a_column_shifted_from_the_node(double shift, double right, double left) =>
        Assert.Equal([right, left], Ends(Shift(Model(Column(0, 3, "Ret 40x40"), Beam(4, 0), Beam(-4, 0)), shift)));

    [Fact]
    public void Beams_reach_the_column_below_when_the_one_above_is_wider()
    {
        var both = Model(Column(0, 3, "Ret 20x20"), Column(3, 6, "Ret 40x40"), Beam(4, 0), Beam(-4, 0));
        Assert.Equal([0.10, 0.10], Ends(both));
        // Viga inteira acima do nó: quem a segura é o lance de cima.
        Assert.Equal([0.20, 0.20], Ends(Model(Column(0, 3, "Ret 20x20"), Column(3, 6, "Ret 40x40"), Beam(4, 0, "base"), Beam(-4, 0, "base"))));
    }

    [Fact]
    public void Beams_run_under_a_column_that_starts_on_them() =>
        Assert.Equal([0, 0], Ends(Model(Column(3, 6, "Ret 40x40"), Beam(4, 0), Beam(-4, 0))));

    [Fact]
    public void Skewed_beam_ends_with_both_corners_on_the_column()
    {
        // A 30°, o canto de fora chega à face x = 0,20 em (0,20 − 0,075·sen 30°)/cos 30°.
        var ends = Ends(Model(Column(0, 3, "Ret 40x40"), Beam(4 * Math.Cos(Math.PI / 6), 2)));
        Assert.Equal(0.18764, Assert.Single(ends), 5);
    }

    [Fact]
    public void Slightly_skewed_beam_as_wide_as_the_column_stops_at_its_face()
    {
        // 1° em planta, pilar 15 × 15: para na face x = 0,075, a menos de 2 mm; não entra no pilar.
        var ends = Ends(Model(Column(0, 3, "Ret 15x15"), Beam(4, 4 * Math.Tan(Math.PI / 180))));
        Assert.InRange(Assert.Single(ends), 0.073, 0.075);
    }

    [Fact]
    public void Edited_model_and_the_same_model_reopened_draw_alike()
    {
        var s = new DocumentSession();
        s.OpenJson(ModelFile.ToJson(ModelBridge.ToModel(Shift(Model(Column(0, 3, "Ret 20x20"), Column(3, 6, "Ret 40x40"), Beam(4, 0), Beam(-4, 0)), -0.05))));
        var before = SceneModel.Build(s.Document).Members.Select(m => (m.SolidStart, m.SolidEnd)).ToList();
        Assert.True(s.History.Execute(Reacao.Editor.Editing.ModelEdits.MoveNodes([1], 0.5, 0, 0)));
        var edited = SceneModel.Build(s.Document).Members.Select(m => (m.SolidStart, m.SolidEnd)).ToList();
        Assert.NotEqual(before, edited);
        var reopened = new DocumentSession();
        reopened.OpenJson(ModelFile.ToJson(s.BuildModel()));
        Assert.Equal(edited, SceneModel.Build(reopened.Document).Members.Select(m => (m.SolidStart, m.SolidEnd)));
    }
}
