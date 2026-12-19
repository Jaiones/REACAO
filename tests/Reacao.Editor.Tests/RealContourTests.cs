using Reacao.Catalogs;
using Reacao.Catalogs.Profiles;
using Reacao.Core.Model;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Contorno real na tela e perfil deitado (issue #25, ADR 0032). A envolvente do contorno desenhado tem que bater com o
/// <c>Section.Bounds</c> que o catálogo grava (#78), em pé e deitado: é a mesma geometria e o mesmo sentido de giro.
/// </summary>
public sealed class RealContourTests
{
    private static readonly CatalogOutlineSource Source = new();

    private static (double YMin, double YMax, double ZMin, double ZMax) Envelope(ProfileOutline o)
    {
        var pts = o.Loops.SelectMany(l => l.Points).ToList();
        return (pts.Min(p => p.U), pts.Max(p => p.U), pts.Min(p => p.V), pts.Max(p => p.V));
    }

    private static void SameAsBounds(Section section)
    {
        var outline = Source.Find(section);
        Assert.NotNull(outline);
        var b = section.Bounds!;
        var e = Envelope(outline!);
        // Mesmo contorno e mesmo centroide: tolerância de 1e-6 m (o contorno é o do catálogo, arcos já discretizados).
        Assert.Equal(b.YMin, e.YMin, 6);
        Assert.Equal(b.YMax, e.YMax, 6);
        Assert.Equal(b.ZMin, e.ZMin, 6);
        Assert.Equal(b.ZMax, e.ZMax, 6);
    }

    [Theory]
    [InlineData("W 310 x 32,7")]
    [InlineData("U 152 x 12,2")]
    [InlineData("L 50,80 x 4,76")]
    [InlineData("T 20x60 mesa 80x12")]
    [InlineData("Ret 60x120 vazada 15")]
    public void Envelope_matches_the_catalog_bounds_standing_and_lying(string name)
    {
        var profile = ProfileCatalogs.FindAll(name).First();
        SameAsBounds(profile.ToCoreSection());
        SameAsBounds(profile.ToCoreSection(BendingAxis.Y));
    }

    [Fact]
    public void The_drawing_uses_the_real_contour_with_radii_and_holes()
    {
        var w = ProfileCatalogs.FindAll("W 310 x 32,7").First();
        var outline = Source.Find(w.ToCoreSection())!;
        // Raios de laminação discretizados: muito mais que os 12 cantos do I simplificado.
        Assert.True(outline.Loops[0].Points.Count > 12);
        Assert.Equal(w.Properties.Area, outline.Area, 9);

        var box = ProfileCatalogs.FindAll("Ret 60x120 vazada 15").First();
        var boxOutline = Source.Find(box.ToCoreSection())!;
        Assert.Contains(boxOutline.Loops, l => l.IsHole);
        Assert.Equal(box.Properties.Area, boxOutline.Area, 9);
    }

    [Fact]
    public void Lying_turns_the_channel_web_from_the_left_to_the_bottom()
    {
        // U em pé: alma à esquerda (u mínimo perto da alma). Deitado, o x da seção vai no z local: a alma fica embaixo.
        var u = ProfileCatalogs.FindAll("U 152 x 12,2").First();
        var standing = Envelope(Source.Find(u.ToCoreSection())!);
        var lying = Envelope(Source.Find(u.ToCoreSection(BendingAxis.Y))!);
        Assert.Equal(standing.YMin, lying.ZMin, 9);
        Assert.Equal(standing.YMax, lying.ZMax, 9);
        Assert.Equal(-standing.ZMax, lying.YMin, 9);
        Assert.True(Math.Abs(standing.YMin) < Math.Abs(standing.YMax)); // o centroide fica perto da alma
    }

    [Fact]
    public void Sections_without_catalog_get_the_equivalent_rectangle()
    {
        // Mesma área e mesma I_y: h = √(12 · 1e-5 / 0,01) = 0,1095 m e b = 0,01 / h = 0,0913 m.
        var outline = Source.Find(new Section("Digitada", 0.01, 1e-5, 1e-5, 1e-6));
        Assert.NotNull(outline);
        Assert.True(outline.IsEquivalent);
        var pts = outline.Loops.Single().Points;
        var h = pts.Max(p => p.V) - pts.Min(p => p.V);
        var b = pts.Max(p => p.U) - pts.Min(p => p.U);
        Assert.Equal(Math.Sqrt(0.012), h, 12);
        Assert.Equal(0.01, b * h, 12);
        Assert.Equal(1e-5, b * h * h * h / 12, 15);
        Assert.Null(Source.Find(new Section("Sem área", 0, 1e-5, 1e-5, 1e-6)));
        // Designação paramétrica (ADR 0240): desenha pela forma, não pelo retângulo equivalente.
        Assert.False(Source.Find(new Section("T 20x60 mesa 80x12", 0.01, 1e-5, 1e-5, 1e-6))!.IsEquivalent);
        Assert.False(Source.Find(new Section("PS 400 x 200 x 8 x 12,5", 0.01, 1e-5, 1e-5, 1e-6))!.IsEquivalent);
    }
}
