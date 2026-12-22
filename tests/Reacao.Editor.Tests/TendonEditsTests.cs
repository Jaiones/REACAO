using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Editor.Scene;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Xunit;

namespace Reacao.Editor.Tests;

// Cabos lançados pela tela: parábola por vão pelas três cotas (ancoragem 0, apoio +e_a, meio do vão −e_v), conferida em
// forma fechada: e(t) = e0·(2t−1)(t−1) − e_v·4t(1−t) + e1·t(2t−1), t ∈ [0, 1] no vão.
public sealed class TendonEditsTests
{
    private static ModelDocument Slab(bool clockwise = false)
    {
        var c30 = Concrete.FromFck(30).ToCoreMaterial();
        var doc = GeneratorEdits.SpaceFrame(new Vec3(0, 0, 0), [5, 5], [8], [3], new Reacao.Catalogs.Sections.RectangleSection(0.20, 0.40).ToCoreSection(),
            new Reacao.Catalogs.Sections.RectangleSection(0.20, 0.50).ToCoreSection(), c30, SupportType.Fixed, loadPanels: false).Apply(ModelDocument.Empty());
        Vector3[] outline = [new(0, 0, 3), new(10, 0, 3), new(10, 8, 3), new(0, 8, 3)];
        if (clockwise)
            Array.Reverse(outline);
        return doc with { Plates = doc.Plates.Add(1, new Plate(1, outline, 0.20, c30, 0.5)) };
    }

    private static readonly SlabTendon Template = new("", [], [], 150, "Protensão") { Area = 0.0001, Friction = 0.07 };

    [Fact]
    public void Cables_follow_the_column_lines_with_a_parabola_per_span()
    {
        var t = TendonEdits.Lay(Slab(), 1, true, true, 2, 0.06, 0.07, 1, Template);
        var x = t.Where(c => c.Name.StartsWith('X')).ToList();
        var y = t.Where(c => c.Name.StartsWith('Y')).ToList();
        Assert.Equal([1.0, 3, 5, 7], x.Select(c => c.Path[0].Y));
        Assert.Equal([1.0, 3, 5, 7, 9], y.Select(c => c.Path[0].X));
        Assert.All(t, c => Assert.Equal(150, c.JackingForce));
        Assert.All(t, c => Assert.Equal(0.07, c.Friction));

        // Em X: dois vãos de 5 m (pilares em x = 0, 5 e 10), 6 trechos por vão.
        var c1 = x[0];
        Assert.Equal(13, c1.Path.Count);
        double At(double s) => c1.Eccentricities[c1.Path.ToList().FindIndex(p => Math.Abs(p.X - s) < 1e-9)];
        Assert.Equal(0, At(0), 9);
        Assert.Equal(-0.07, At(2.5), 9);
        Assert.Equal(0.06, At(5), 9);
        Assert.Equal(-0.07, At(7.5), 9);
        Assert.Equal(0, At(10), 9);
        // t = 1/6 no primeiro vão: −0,07·4·(1/6)(5/6) + 0,06·(1/6)(2/6 − 1) = −0,0388… − 0,00666…
        Assert.Equal(-0.07 * 4 * (1.0 / 6) * (5.0 / 6) + 0.06 * (1.0 / 6) * (2.0 / 6 - 1), At(5.0 / 6), 9);

        // Em Y: um vão só de 8 m (pilares só nas bordas), 0 → −e_v → 0.
        Assert.Equal(-0.07, y[0].Eccentricities[y[0].Path.Count / 2], 9);
        Assert.Equal(0, y[0].Eccentricities[^1], 9);
    }

    [Fact]
    public void Clockwise_outline_flips_the_sign_and_bad_input_is_refused()
    {
        var t = TendonEdits.Lay(Slab(clockwise: true), 1, true, false, 2, 0.06, 0.07, 1, Template);
        Assert.Equal(0.07, t[0].Eccentricities[3], 9);
        Assert.Throws<ArgumentException>(() => TendonEdits.Lay(Slab(), 1, true, false, 2, 0.12, 0.07, 1, Template));
        Assert.Throws<ArgumentException>(() => TendonEdits.Lay(Slab(), 1, true, false, 0, 0.06, 0.07, 1, Template));
    }

    [Fact]
    public void Setting_the_cables_creates_the_permanent_case_once_and_undoes_in_one_step()
    {
        var doc = Slab();
        var t = TendonEdits.Lay(doc, 1, true, false, 2, 0.06, 0.07, 1, Template);
        var after = TendonEdits.Set(1, t).Apply(doc);
        Assert.Equal(4, after.Plates[1].Tendons!.Count);
        Assert.Single(after.LoadCases, c => c.Name == "Protensão" && c.Nature == LoadNature.Permanent);
        var again = TendonEdits.Set(1, t).Apply(after);
        Assert.Single(again.LoadCases, c => c.Name == "Protensão");
        Assert.Null(TendonEdits.Set(1, []).Apply(again).Plates[1].Tendons);
        Assert.Empty(ModelBridge.ToModel(after).Plates.First().Tendons!.SelectMany(c => c.Validate("laje")));
    }
}
