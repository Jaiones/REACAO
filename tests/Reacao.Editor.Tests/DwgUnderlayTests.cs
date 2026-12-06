using ACadSharp;
using ACadSharp.Entities;
using ACadSharp.IO;
using ACadSharp.Tables;
using ACadSharp.Types.Units;
using CSMath;
using Reacao.Editor.Scene;
using Reacao.Editor.Underlays;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>Máscara de lançamento em DWG/DXF (ADR 0038, revisão de 06/12). Só geometria; nenhum número de engenharia.</summary>
public sealed class DwgUnderlayTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("reacao-dwg-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    /// <summary>Planta de teste em milímetros: retângulo 6000 × 4000 (polilinha), uma reta, um círculo e um bloco.</summary>
    internal static string Sample(string dir, string ext = ".dwg")
    {
        var doc = new CadDocument();
        doc.Header.InsUnits = UnitsType.Millimeters;
        var rect = new LwPolyline { IsClosed = true };
        foreach (var (x, y) in new[] { (0.0, 0.0), (6000.0, 0.0), (6000.0, 4000.0), (0.0, 4000.0) })
            rect.Vertices.Add(new LwPolyline.Vertex(new XY(x, y)));
        doc.Entities.Add(rect);
        doc.Entities.Add(new Line(new XYZ(0, 2000, 0), new XYZ(6000, 2000, 0)));
        doc.Entities.Add(new Circle { Center = new XYZ(3000, 2000, 0), Radius = 150 });
        var block = new BlockRecord("PILAR");
        block.Entities.Add(new Line(new XYZ(-100, 0, 0), new XYZ(100, 0, 0)));
        doc.BlockRecords.Add(block);
        doc.Entities.Add(new Insert(block) { InsertPoint = new XYZ(6000, 4000, 0) });
        var path = Path.Combine(dir, "planta" + ext);
        if (ext == ".dxf")
            DxfWriter.Write(path, doc);
        else
            DwgWriter.Write(path, doc);
        return path;
    }

    [Theory]
    [InlineData(".dwg")]
    [InlineData(".dxf")]
    public void Reads_lines_polylines_circles_and_blocks_with_the_file_unit(string ext)
    {
        var d = DwgDrawing.Read(Sample(_dir, ext));
        Assert.Equal(("planta", 0.001), (d.Name, d.MetersPerUnit!.Value));
        Assert.Equal(4 + 1 + 36 + 1, d.Segments.Count); // retângulo fechado, reta, círculo em 36 trechos, bloco
        Assert.Contains(d.Segments, s => s.A == new Vec2(5900, 4000) && s.B == new Vec2(6100, 4000)); // bloco no lugar
    }

    [Fact]
    public void Scale_by_measuring_keeps_the_origin_and_moving_places_a_drawing_point_on_a_model_point()
    {
        // Sem unidade: começa com 1 m por unidade; a parede de 6000 medida diz 6 m.
        var d = DwgDrawing.Read(Sample(_dir)) with { MetersPerUnit = null };
        var u = Underlay.Create(1, "planta.dwg", d, elevation: 3) with { Base = new Vec2(0, 0), Origin = new Vec3(2, 1, 3) };
        Assert.Equal(1, u.Scale);
        var measured = u.Measured(u.World(new Vec2(0, 0)), u.World(new Vec2(6000, 0)), 6);
        Assert.Equal(0.001, measured.Scale, 12);
        Assert.Equal(new Vec3(2, 1, 3), measured.World(new Vec2(0, 0))); // a origem não se mexe
        Assert.Equal(new Vec3(8, 5, 3), measured.World(new Vec2(6000, 4000)));

        // O canto (6000, 4000) do desenho vai para o nó (20, 18) do modelo; a escala fica.
        var moved = measured.MovedTo(measured.World(new Vec2(6000, 4000)), new Vec3(20, 18, 0));
        Assert.Equal(new Vec3(20, 18, 3), moved.World(new Vec2(6000, 4000)));
        Assert.Equal(new Vec3(14, 14, 3), moved.World(new Vec2(0, 0)));
        Assert.Equal(new Vec3(14, 14, 6), moved.AtElevation(6).World(new Vec2(0, 0)));

        Assert.Throws<ArgumentException>(() => u.Measured(new Vec3(1, 1, 0), new Vec3(1, 1, 0), 5));
        Assert.Throws<ArgumentException>(() => u.Measured(new Vec3(0, 0, 0), new Vec3(1, 0, 0), 0));
    }

    [Fact]
    public void Bulge_turns_a_polyline_segment_into_an_arc()
    {
        // Bulge 1 = meia-volta: de (0,0) a (2,0) passando por (1,-1) (sentido anti-horário).
        var pts = DwgDrawing.Bulge(new Vec2(0, 0), new Vec2(2, 0), 1);
        Assert.Equal(new Vec2(0, 0), pts[0]);
        Assert.Equal(new Vec2(2, 0), pts[^1]);
        Assert.Equal(19, pts.Count); // 180° em pedaços de 10°
        Assert.All(pts, q => Assert.Equal(1, Math.Sqrt((q.X - 1) * (q.X - 1) + q.Y * q.Y), 9));
        Assert.Contains(pts, q => Math.Abs(q.X - 1) < 1e-9 && Math.Abs(q.Y + 1) < 1e-9);
        Assert.Equal(2, DwgDrawing.Bulge(new Vec2(0, 0), new Vec2(2, 0), 0).Count);
    }

    [Theory]
    [InlineData(".dwg")]
    [InlineData(".dxf")]
    public void Reads_texts_hatch_outlines_colors_and_layers_and_hides_layers(string ext)
    {
        var doc = new CadDocument();
        var cotas = new Layer("COTAS") { Color = new Color(1) }; // vermelho por camada
        var paredes = new Layer("PAREDES");
        doc.Layers.Add(cotas);
        doc.Layers.Add(paredes);
        doc.Entities.Add(new Line(new XYZ(0, 0, 0), new XYZ(1000, 0, 0)) { Layer = paredes, Color = new Color(5) });
        doc.Entities.Add(new TextEntity { Value = "P1", InsertPoint = new XYZ(10, 20, 0), Height = 150, Layer = cotas });
        doc.Entities.Add(new MText { Value = "SALA", InsertPoint = new XYZ(500, 500, 0), Height = 200, Layer = paredes });
        var hatch = new Hatch { Layer = cotas };
        var path = new Hatch.BoundaryPath();
        var outline = new Hatch.BoundaryPath.Polyline { IsClosed = true };
        foreach (var (x, y) in new[] { (0.0, 0.0), (100.0, 0.0), (100.0, 100.0), (0.0, 100.0) })
            outline.Vertices.Add(new XYZ(x, y, 0));
        path.Edges.Add(outline);
        hatch.Paths.Add(path);
        doc.Entities.Add(hatch);
        var file = Path.Combine(_dir, "camadas" + ext);
        if (ext == ".dxf")
            DxfWriter.Write(file, doc);
        else
            DwgWriter.Write(file, doc);

        var d = DwgDrawing.Read(file);
        Assert.Contains("COTAS", d.Layers);
        Assert.Contains("PAREDES", d.Layers);
        Assert.Contains(d.Texts, t => t.Value == "P1" && t.Layer == "COTAS" && t.Height == 150 && t.Color == 0xFF0000);
        Assert.Contains(d.Texts, t => t.Value == "SALA" && t.Layer == "PAREDES");
        Assert.Contains(d.Segments, s => s.Layer == "PAREDES" && s.Color == 0x0000FF);
        Assert.Equal(4, d.Segments.Count(s => s.Layer == "COTAS")); // contorno da hachura

        var u = Underlay.Create(1, file, d, elevation: 0) with { Scale = 0.001 };
        var all = u.Geometry();
        Assert.Equal(0.15, all.Texts.Single(t => t.Value == "P1").Height, 12); // altura acompanha a escala
        var hidden = u.WithLayer("cotas", visible: false).Geometry(); // nome sem diferença de maiúsculas
        Assert.Single(hidden.Lines);
        Assert.DoesNotContain(hidden.Texts, t => t.Value == "P1");
        Assert.Equal(all.Lines.Count, u.WithLayer("COTAS", false).WithLayer("COTAS", true).Geometry().Lines.Count);
    }
}
