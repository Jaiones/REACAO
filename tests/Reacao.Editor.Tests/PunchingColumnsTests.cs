using Reacao.Catalogs;
using Reacao.Codes.Design;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Reacao.Editor.Session;
using Xunit;

namespace Reacao.Editor.Tests;

// A força que o pilar passa à laje por equilíbrio do nó, com o pilar embaixo, em cima e dos dois lados, e com a barra lançada
// nos dois sentidos: o resultado não pode depender de como o pilar foi desenhado, e força que não se acha não é zero.
public sealed class PunchingColumnsTests
{
    private const double L = 4;

    private static readonly Material C30 = new("C30", 26_838_405, 25, 26_838_405 / 2.4) { Kind = MaterialKind.CastInPlaceConcrete };

    internal static StructuralModel Slab(bool below, bool above, bool flipped, double onTop, double pressure = 10, Material? material = null, bool bounds = true)
    {
        var m = new StructuralModel();
        m.SetPlate(new Plate(1, [new(0, 0, 0), new(L, 0, 0), new(L, L, 0), new(0, L, 0)], 0.2, C30, 0.5) { LocalAxisX = new Vector3(1, 0, 0) });
        var q = new LoadCase("Q");
        q.Add(new PlatePressure(1, -pressure));
        var id = 1;
        foreach (var (x, y) in new[] { (0.0, 0.0), (L, 0.0), (L, L), (0.0, L) })
            m.AddSupport(new Support(m.AddNode(id++, x, y, 0), [true, true, true, false, false, false]));
        var node = m.AddNode(10, L / 2, L / 2, 0);
        var section = new Section("30x40", 0.12, 1.6e-3, 9e-4, 1.9e-3) { Bounds = bounds ? new SectionBounds(-0.15, 0.15, -0.2, 0.2) : null };
        void Column(int member, Node low, Node high) =>
            m.AddMember(new Member(member, flipped ? high : low, flipped ? low : high, section, material ?? C30) { Design = new MemberDesign { Role = MemberRole.Column } });
        if (below)
        {
            var foot = m.AddNode(11, L / 2, L / 2, -3);
            m.AddSupport(new Support(foot, [true, true, true, true, true, true]));
            Column(1, foot, node);
        }

        if (above)
        {
            var top = m.AddNode(12, L / 2, L / 2, 3);
            Column(2, node, top);
            q.Add(new NodalLoad(top, 5, 3, -onTop));
        }

        m.AddLoadCase(q);
        m.AddCombination("ELU", (q, 1.0));
        return m;
    }

    private static (PunchingRow Row, ResultSet Set) Check(StructuralModel m)
    {
        var set = AnalysisRunner.Run(ModelBridge.FromModel(m), 1, TestContext.Current.CancellationToken);
        return (Assert.Single(SlabChecks.PunchingChecks(m, set)), set);
    }

    // Pilar em L no meio da laje: contorno do polígono circunscrito (19.5.2.6), não o do retângulo em volta, e o mesmo com a barra
    // lançada nos dois sentidos.
    [Fact]
    public void L_shaped_column_is_checked_around_the_circumscribed_polygon()
    {
        Assert.True(Reacao.Catalogs.Profiles.ConcreteSections.TryParse("L 20x60 mesa 60x20", out var profile));
        PunchingRow Row(bool flipped)
        {
            var m = Slab(true, false, flipped, 0);
            m.ReplaceMember(m.GetMember(1).With(section: profile!.ToCoreSection()));
            return Check(m).Row;
        }

        var (up, down) = (Row(false), Row(true));
        Assert.Null(up.Error);
        Assert.Equal(PunchingPosition.Interior, up.Position);
        // u0 = 2,1657 m (PunchingTests), d = 17 cm: a força sozinha é o piso da tensão na face.
        Assert.True(up.Result.TauSdC >= up.Fsd / (2.1657 * 0.17) - 1e-6, $"{up.Result.TauSdC} {up.Fsd}");
        Assert.Equal(up.Fsd, down.Fsd, 6);
        Assert.Equal(up.Result.TauSdC1 / up.Fsd, down.Result.TauSdC1 / down.Fsd, 0.02 * up.Result.TauSdC1 / up.Fsd);
    }

    [Fact]
    public void L_shaped_column_near_the_edge_of_the_slab()
    {
        // A laje acaba a 50 cm do nó: a 12 cm da caixa da seção, menos que 2d.
        Assert.True(Reacao.Catalogs.Profiles.ConcreteSections.TryParse("L 20x60 mesa 60x20", out var profile));
        const double end = L / 2 + 0.5;
        var m = new StructuralModel();
        m.SetPlate(new Plate(1, [new(0, 0, 0), new(end, 0, 0), new(end, L, 0), new(0, L, 0)], 0.2, C30, 0.5) { LocalAxisX = new Vector3(1, 0, 0) });
        var (node, foot) = (m.AddNode(10, L / 2, L / 2, 0), m.AddNode(11, L / 2, L / 2, -3));
        m.AddSupport(new Support(foot, [true, true, true, true, true, true]));
        m.AddSupport(new Support(m.AddNode(1, 0, 0, 0), [true, true, true, false, false, false]));
        m.AddSupport(new Support(m.AddNode(2, 0, L, 0), [true, true, true, false, false, false]));
        m.AddMember(new Member(1, foot, node, profile!.ToCoreSection(), C30) { Design = new MemberDesign { Role = MemberRole.Column } });
        var q = new LoadCase("Q");
        q.Add(new PlatePressure(1, -10));
        m.AddLoadCase(q);
        m.AddCombination("ELU", (q, 1.0));

        var row = Check(m).Row;
        Assert.Null(row.Error);
        Assert.Equal(PunchingPosition.Edge, row.Position);
        // O contorno de borda é menor que o inteiro, u = 2,1657 + 4π·0,17 = 4,302 m.
        Assert.True(row.Result.TauSdC1 > row.Fsd / (4.302 * 0.17));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void The_force_does_not_depend_on_how_the_column_was_drawn(bool below, bool above)
    {
        var (up, set) = Check(Slab(below, above, false, 300));
        var (down, _) = Check(Slab(below, above, true, 300));
        Assert.Null(up.Error);

        // Equilíbrio do nó, pelas reações: o que o pilar de baixo sobe menos os 300 kN que o de cima desce.
        var foot = below ? set.States.Single(s => s.Name == "ELU").State!.Reaction(11).Fz : 0;
        Assert.Equal(Math.Abs(foot - (above ? 300 : 0)), up.Fsd, 4);
        Assert.True(up.Fsd > 1);
        Assert.Equal(up.Fsd, down.Fsd, 6);
        Assert.Equal(up.Msd1, down.Msd1, 6);
        Assert.Equal(up.Msd2, down.Msd2, 6);
        Assert.Equal(up.Utilization, down.Utilization, 6);
        if (above && !below)
        {
            // 5 kN em x e 3 kN em y a 3 m de altura.
            Assert.Equal(15, Math.Max(up.Msd1, up.Msd2), 3);
            Assert.Equal(9, Math.Min(up.Msd1, up.Msd2), 3);
        }
    }

    // Transição: o pilar de cima desce mais do que o de baixo sobe. Antes a diferença negativa virava força zero, "atende".
    [Fact]
    public void A_transfer_slab_pushed_down_by_the_upper_column_is_not_zero()
    {
        var m = Slab(true, true, false, 1000);
        // Pilar de baixo dez vezes mais curto de rigidez: um E baixo deixa a laje levar parte dos 1000 kN.
        var soft = new Material("C30", 26_838_405 / 2000, 0, 26_838_405 / 4800) { Kind = MaterialKind.CastInPlaceConcrete };
        var old = m.GetMember(1);
        var n = new StructuralModel();
        foreach (var x in m.Nodes) n.AddNode(x.Id, x.X, x.Y, x.Z);
        n.SetPlate(m.Plates.Single());
        n.AddMember(new Member(1, n.GetNode(11), n.GetNode(10), old.Section, soft) { Design = old.Design });
        n.AddMember(new Member(2, n.GetNode(10), n.GetNode(12), old.Section, C30) { Design = old.Design });
        foreach (var s in m.Supports) n.AddSupport(new Support(n.GetNode(s.Node.Id), s.Fixes));
        var q = new LoadCase("Q");
        q.Add(new NodalLoad(n.GetNode(12), 0, 0, -1000));
        n.AddLoadCase(q);
        n.AddCombination("ELU", (q, 1.0));

        var (row, set) = Check(n);
        var foot = set.States.Single(s => s.Name == "ELU").State!.Reaction(11).Fz;
        Assert.InRange(foot, 0, 900);
        Assert.Equal(1000 - foot, row.Fsd, 3);
    }

    [Fact]
    public void What_cannot_be_read_is_not_verified()
    {
        var steel = new Material("ASTM A572 Gr. 50", 200e6, 77, 77e6) { Kind = MaterialKind.Steel };
        var (row, _) = Check(Slab(true, false, false, 0, material: steel));
        Assert.NotNull(row.Error);
        Assert.False(row.Ok);

        (row, _) = Check(Slab(true, false, false, 0, bounds: false));
        Assert.NotNull(row.Error);

        // Resultado que não tem o pilar: o modelo mudou depois do cálculo.
        var set = AnalysisRunner.Run(ModelBridge.FromModel(Slab(true, false, false, 0)), 1, TestContext.Current.CancellationToken);
        var changed = Assert.Single(SlabChecks.PunchingChecks(Slab(true, true, false, 300), set));
        Assert.Contains("ELU", changed.Error);
        Assert.False(changed.Ok);
    }

    // Arquivo gravado antes da correção (até o formato 44) com pilar que nasce na laje ou desenhado de cima para baixo.
    [Theory]
    [InlineData(true, false, false, 40, false)] // pilar embaixo, lançado de baixo para cima: a conta já era certa
    [InlineData(true, false, true, 40, true)]
    [InlineData(false, true, false, 40, true)]
    [InlineData(false, true, false, 0, false)] // formato atual: sem aviso
    public void An_old_file_asks_to_check_punching_again(bool below, bool above, bool flipped, int format, bool expected)
    {
        var path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName() + ".reacao");
        try
        {
            ModelFile.Save(Slab(below, above, flipped, 300), path);
            if (format > 0)
            {
                var json = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!.AsObject();
                json["format"] = format;
                File.WriteAllText(path, json.ToJsonString());
            }

            var session = new DocumentSession();
            session.Open(path);
            Assert.Equal(expected, session.RecheckPunching);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
