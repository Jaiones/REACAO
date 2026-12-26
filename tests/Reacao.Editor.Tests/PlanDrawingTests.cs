using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.Editor.Tests;

// Planta de concreto pela tela (26/12): a laje pelo vão fechado das vigas e a viga contínua inteira. Solução fechada:
// a geometria da própria planta (dois vãos de 4 × 3 m e um balanço de 1 m).
public sealed class PlanDrawingTests
{
    private static ModelDocument Plan()
    {
        var d = ModelDocument.Empty();
        var s = new Section("V", 0.1, 1e-3, 1e-3, 1e-3);
        var c = new Material("C25", 25e6, 0.2, 10e6);
        void Beam(double x0, double y0, double x1, double y1) =>
            d = DrawEdits.AddMember(new Vec3(x0, y0, 3), new Vec3(x1, y1, 3), s, c, MemberKind.Frame, MemberRole.Beam).Apply(d);
        Beam(0, 0, 4, 0); Beam(4, 0, 8, 0); Beam(8, 0, 9, 0); // balanço de 1 m
        Beam(0, 3, 4, 3); Beam(4, 3, 8, 3);
        Beam(0, 0, 0, 3); Beam(4, 0, 4, 3); Beam(8, 0, 8, 3);
        return d;
    }

    [Fact]
    public void Click_inside_the_beams_gives_the_bay_outline()
    {
        var d = Plan();
        var face = DrawEdits.FaceAt(d, new Vec3(5, 1, 3));
        Assert.NotNull(face);
        Assert.Equal(4, face!.Count);
        Assert.Equal((4.0, 8.0, 0.0, 3.0), (face.Min(v => v.X), face.Max(v => v.X), face.Min(v => v.Y), face.Max(v => v.Y)));
        Assert.Null(DrawEdits.FaceAt(d, new Vec3(8.5, 1, 3))); // fora de vão fechado
        Assert.Null(DrawEdits.FaceAt(d, new Vec3(5, 1, 6))); // outra cota
    }

    [Fact]
    public void Aligned_follows_the_continuous_beam_through_the_nodes()
    {
        var d = Plan();
        var first = d.Members.Values.Single(m => m.Start.X == 0 && m.End.X == 4 && m.Start.Y == 0).Id;
        var line = DrawEdits.Aligned(d, first);
        Assert.Equal(3, line.Count); // 0–4, 4–8 e o balanço 8–9; as vigas em Y ficam de fora
        Assert.All(line, id => Assert.Equal(0, d.Members[id].Start.Y));
    }
}
