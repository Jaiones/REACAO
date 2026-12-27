using ACadSharp;
using Color = ACadSharp.Color;
using ACadSharp.Entities;
using ACadSharp.IO;
using ACadSharp.Types.Units;
using Reacao.Editor.Scene;

using Reacao.Core.Model;

namespace Reacao.Editor.Underlays;

/// <summary>Linha do desenho (unidades do desenho), com a camada e a cor (0xRRGGBB) já resolvidas.</summary>
public sealed record DwgLine(Vec2 A, Vec2 B, string Layer, uint Color);

/// <summary>Arco ou círculo do desenho (centro e raio, em unidades do desenho), para os snaps de centro e tangente (5.4e).</summary>
public sealed record DwgCircle(Vec2 Center, double Radius, string Layer);

/// <summary>Texto do desenho: ponto de inserção, altura, ângulo (rad), conteúdo sem formatação, camada e cor.</summary>
public sealed record DwgText(Vec2 At, double Height, double Rotation, string Value, string Layer, uint Color);

/// <summary>Face 3D do IFC de fundo: contorno com x e y em unidades do desenho e z acima do piso do pavimento (m), camada e cor.</summary>
public sealed record DwgFace(IReadOnlyList<Vec3> Points, string Layer, uint Color);

/// <summary>
/// Desenho lido de um DWG ou DXF, em unidades do desenho (planta, z ignorado): linhas (retas, polilinhas com trechos
/// curvos, arcos, círculos, blocos explodidos, cotas, contornos de hachura), textos e as camadas.
/// </summary>
/// <param name="MetersPerUnit">Metros por unidade do desenho pelo cabeçalho ($INSUNITS), ou nulo se não declarada.</param>
public sealed record DwgDrawing(string Name, IReadOnlyList<DwgLine> Segments, double? MetersPerUnit)
{
    public IReadOnlyList<DwgText> Texts { get; init; } = [];

    /// <summary>Arcos e círculos (também já desenhados como linhas em <see cref="Segments"/>).</summary>
    public IReadOnlyList<DwgCircle> Circles { get; init; } = [];

    /// <summary>Faces 3D (só do IFC), para o fundo transparente na vista 3D.</summary>
    public IReadOnlyList<DwgFace> Faces { get; init; } = [];

    /// <summary>Camadas que têm alguma linha ou texto, em ordem alfabética.</summary>
    public IReadOnlyList<string> Layers => Segments.Select(s => s.Layer).Concat(Texts.Select(t => t.Layer)).Distinct()
        .Order(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>Lê o arquivo (DWG, DXF ou PDF vetorial, pela extensão).</summary>
    public static DwgDrawing Read(string path)
    {
        if (Path.GetExtension(path).Equals(".pdf", StringComparison.OrdinalIgnoreCase))
            return PdfDrawing.Read(path);
        var doc = Path.GetExtension(path).Equals(".dxf", StringComparison.OrdinalIgnoreCase)
            ? DxfReader.Read(path)
            : DwgReader.Read(path);
        var reader = new Collector();
        foreach (var e in doc.Entities)
            reader.Add(e, 0, null, null);
        return new DwgDrawing(Path.GetFileNameWithoutExtension(path), reader.Lines, MetersPer(doc.Header.InsUnits)) { Texts = reader.Texts, Circles = reader.Circles };
    }

    private static double? MetersPer(UnitsType u) => u switch
    {
        UnitsType.Millimeters => 0.001,
        UnitsType.Centimeters => 0.01,
        UnitsType.Meters => 1,
        UnitsType.Inches => 0.0254,
        UnitsType.Feet => 0.3048,
        _ => null,
    };

    /// <summary>
    /// Pontos de um trecho de polilinha com bulge (tangente de 1/4 do ângulo central; positivo = anti-horário), em
    /// pedaços de no máximo 10°. Bulge zero devolve só as pontas.
    /// </summary>
    public static IReadOnlyList<Vec2> Bulge(Vec2 a, Vec2 b, double bulge)
    {
        if (Math.Abs(bulge) < 1e-9 || (b - a).Length < 1e-12)
            return [a, b];
        var theta = 4 * Math.Atan(bulge);
        var chord = (b - a).Length;
        var r = chord / (2 * Math.Sin(Math.Abs(theta) / 2));
        var mid = (a + b) * 0.5;
        var dir = (b - a) * (1 / chord);
        var left = new Vec2(-dir.Y, dir.X);
        // Centro à esquerda da corda (distância com sinal): arco anti-horário menor que meia volta fica à esquerda.
        var center = mid + left * (chord / 2 / Math.Tan(theta / 2));
        var start = Math.Atan2(a.Y - center.Y, a.X - center.X);
        var n = Math.Max(2, (int)Math.Ceiling(Math.Abs(theta) / (Math.PI / 18)));
        var pts = new List<Vec2>(n + 1);
        for (var i = 0; i <= n; i++)
        {
            var t = start + theta * i / n;
            pts.Add(new Vec2(center.X + r * Math.Cos(t), center.Y + r * Math.Sin(t)));
        }

        pts[^1] = b;
        pts[0] = a;
        return pts;
    }

    private sealed class Collector
    {
        public List<DwgLine> Lines { get; } = [];

        public List<DwgText> Texts { get; } = [];

        public List<DwgCircle> Circles { get; } = [];

        private static uint Rgb(Color c) => ((uint)c.R << 16) | ((uint)c.G << 8) | c.B;

        // Cor da entidade: da camada (ByLayer), do bloco que a contém (ByBlock) ou a própria.
        private static uint ColorOf(Entity e, uint? byBlock) =>
            e.Color.IsByLayer ? Rgb(e.Layer?.Color ?? Color.Default)
            : e.Color.IsByBlock ? byBlock ?? Rgb(Color.Default)
            : Rgb(e.Color);

        private static Vec2 V(CSMath.XYZ p) => new(p.X, p.Y);

        private static Vec2 V(CSMath.XY p) => new(p.X, p.Y);

        private void Chain(IReadOnlyList<Vec2> pts, bool closed, string layer, uint color)
        {
            for (var i = 1; i < pts.Count; i++)
                Lines.Add(new DwgLine(pts[i - 1], pts[i], layer, color));
            if (closed && pts.Count > 2)
                Lines.Add(new DwgLine(pts[^1], pts[0], layer, color));
        }

        private void BulgedChain(IReadOnlyList<(Vec2 P, double Bulge)> v, bool closed, string layer, uint color)
        {
            var n = closed ? v.Count : v.Count - 1;
            for (var i = 0; i < n; i++)
                Chain(Bulge(v[i].P, v[(i + 1) % v.Count].P, v[i].Bulge), false, layer, color);
        }

        // Na camada "0" o que está dentro de bloco fica na camada do bloco (regra do AutoCAD).
        private static string LayerOf(Entity e, string? blockLayer) =>
            blockLayer is not null && (e.Layer?.Name ?? "0") == "0" ? blockLayer : e.Layer?.Name ?? "0";

        public void Add(Entity e, int depth, string? blockLayer, uint? blockColor)
        {
            var layer = LayerOf(e, blockLayer);
            var color = ColorOf(e, blockColor);
            switch (e)
            {
                case Line l:
                    Lines.Add(new DwgLine(V(l.StartPoint), V(l.EndPoint), layer, color));
                    break;
                case LwPolyline p:
                    BulgedChain(p.Vertices.Select(v => (V(v.Location), v.Bulge)).ToList(), p.IsClosed, layer, color);
                    break;
                case IPolyline p:
                    Chain(p.Vertices.Select(v => new Vec2(v.Location[0], v.Location[1])).ToList(), p.IsClosed, layer, color);
                    break;
                case Arc a:
                    Chain(a.PolygonalVertexes(24).Select(V).ToList(), false, layer, color);
                    Circles.Add(new DwgCircle(V(a.Center), a.Radius, layer));
                    break;
                case Circle c:
                    Chain(c.PolygonalVertexes(36).Select(V).ToList(), true, layer, color);
                    Circles.Add(new DwgCircle(V(c.Center), c.Radius, layer));
                    break;
                case Solid so:
                    Chain([V(so.FirstCorner), V(so.SecondCorner), V(so.FourthCorner), V(so.ThirdCorner)], true, layer, color);
                    break;
                case TextEntity t when !string.IsNullOrWhiteSpace(t.Value):
                    Texts.Add(new DwgText(V(t.InsertPoint), t.Height, t.Rotation, t.Value, layer, color));
                    break;
                case MText m when !string.IsNullOrWhiteSpace(m.PlainText):
                    Texts.Add(new DwgText(V(m.InsertPoint), m.Height, m.Rotation, m.PlainText.Replace("\n", " ").Trim(), layer, color));
                    break;
                case Dimension d when depth < 8 && d.Block is { } b:
                    // A cota guarda o desenho pronto num bloco anônimo: linhas, setas e o texto com a medida.
                    foreach (var x in b.Entities)
                        Add(x, depth + 1, layer, color);
                    break;
                case Hatch h:
                    // Só o contorno: o padrão de preenchimento não serve à máscara e pesaria no desenho.
                    foreach (var path in h.Paths)
                    foreach (var edge in path.Edges)
                        AddEdge(edge, layer, color);
                    break;
                case Insert ins when depth < 8:
                    foreach (var x in ins.Explode())
                        Add(x, depth + 1, layer, color);
                    break;
            }
        }

        private void AddEdge(Hatch.BoundaryPath.Edge edge, string layer, uint color)
        {
            switch (edge)
            {
                case Hatch.BoundaryPath.Line l:
                    Lines.Add(new DwgLine(V(l.Start), V(l.End), layer, color));
                    break;
                case Hatch.BoundaryPath.Polyline p:
                    var bulges = p.Bulges?.ToList() ?? [];
                    BulgedChain(p.Vertices.Select((v, i) => (new Vec2(v.X, v.Y), i < bulges.Count ? bulges[i] : 0.0)).ToList(), p.IsClosed, layer, color);
                    break;
                case Hatch.BoundaryPath.Arc a:
                    var (s0, e0) = (a.StartAngle, a.EndAngle);
                    if (e0 < s0)
                        e0 += 2 * Math.PI;
                    var n = Math.Max(2, (int)Math.Ceiling((e0 - s0) / (Math.PI / 18)));
                    var sign = a.CounterClockWise ? 1 : -1;
                    Chain(Enumerable.Range(0, n + 1).Select(i =>
                    {
                        var t = sign * (s0 + (e0 - s0) * i / n);
                        return new Vec2(a.Center.X + a.Radius * Math.Cos(t), a.Center.Y + a.Radius * Math.Sin(t));
                    }).ToList(), false, layer, color);
                    break;
            }
        }
    }
}

/// <summary>
/// Máscara de lançamento: um DWG posto no modelo (ADR 0038, revisão de 06/12). O ponto <see cref="Base"/> do desenho
/// fica no ponto <see cref="Origin"/> do modelo, com a escala em metros por unidade do desenho e o desenho deitado no
/// plano horizontal da cota de <see cref="Origin"/> (o nível escolhido). Estado de tela: não vai para o cálculo.
/// </summary>
public sealed record Underlay(int Id, string Path, DwgDrawing Drawing, double Scale, Vec2 Base, Vec3 Origin, bool Visible = true)
{
    /// <summary>Camadas do desenho escondidas na máscara (o resto aparece).</summary>
    public IReadOnlySet<string> HiddenLayers { get; init; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>Esconde ou mostra uma camada do desenho.</summary>
    public Underlay WithLayer(string layer, bool visible)
    {
        var hidden = new HashSet<string>(HiddenLayers, StringComparer.OrdinalIgnoreCase);
        if (visible)
            hidden.Remove(layer);
        else
            hidden.Add(layer);
        return this with { HiddenLayers = hidden };
    }

    /// <summary>Ponto do modelo de um ponto do desenho.</summary>
    public Vec3 World(Vec2 p) => new(Origin.X + (p.X - Base.X) * Scale, Origin.Y + (p.Y - Base.Y) * Scale, Origin.Z);

    /// <summary>Ponto do desenho de um ponto do modelo (a cota é ignorada).</summary>
    public Vec2 Drawing2D(Vec3 w) => new(Base.X + (w.X - Origin.X) / Scale, Base.Y + (w.Y - Origin.Y) / Scale);

    /// <summary>Linhas e textos das camadas visíveis, no modelo.</summary>
    public UnderlayGeometry Geometry() => new(
        Drawing.Segments.Where(s => !HiddenLayers.Contains(s.Layer)).Select(s => new UnderlayLine(World(s.A), World(s.B), s.Color)).ToList(),
        Drawing.Texts.Where(t => !HiddenLayers.Contains(t.Layer)).Select(t => new UnderlayText(World(t.At), t.Height * Scale, t.Rotation, t.Value, t.Color)).ToList())
    {
        Circles = Drawing.Circles.Where(c => !HiddenLayers.Contains(c.Layer)).Select(c => new UnderlayCircle(World(c.Center), c.Radius * Scale)).ToList(),
        // A face sobe com a máscara: o piso do pavimento fica na cota da máscara.
        Faces = Drawing.Faces.Where(f => !HiddenLayers.Contains(f.Layer))
            .Select(f => new UnderlayFace([.. f.Points.Select(p => World(new Vec2(p.X, p.Y)) with { Z = Origin.Z + p.Z * Scale })], f.Color)).ToList(),
    };

    /// <summary>
    /// Escala pela medida, como no CYPE 3D: dois pontos medidos no modelo sobre o desenho e a medida real em metros.
    /// O ponto de origem não sai do lugar.
    /// </summary>
    public Underlay Measured(Vec3 a, Vec3 b, double meters)
    {
        var units = (Drawing2D(b) - Drawing2D(a)).Length;
        if (units < 1e-12 || !(meters > 0) || !double.IsFinite(meters))
            throw new ArgumentException("A medida precisa de dois pontos distintos e de um comprimento real positivo.");
        return this with { Scale = meters / units };
    }

    /// <summary>Leva o ponto do desenho que está em <paramref name="from"/> (no modelo) para <paramref name="to"/>.</summary>
    public Underlay MovedTo(Vec3 from, Vec3 to) => this with { Base = Drawing2D(from), Origin = new Vec3(to.X, to.Y, Origin.Z) };

    /// <summary>Põe o desenho na cota dada (o plano do nível).</summary>
    public Underlay AtElevation(double z) => this with { Origin = Origin with { Z = z } };

    /// <summary>Como a máscara vai para o arquivo (formato 10).</summary>
    public ModelUnderlay ToModel() => new(Path, Scale, [Base.X, Base.Y], [Origin.X, Origin.Y, Origin.Z], Visible,
        HiddenLayers.Count == 0 ? null : HiddenLayers.Order(StringComparer.OrdinalIgnoreCase).ToArray());

    /// <summary>Máscara do arquivo com o desenho já lido.</summary>
    public static Underlay FromModel(int id, ModelUnderlay m, DwgDrawing drawing) =>
        new(id, m.Path, drawing, m.Scale, new Vec2(m.Base[0], m.Base[1]), new Vec3(m.Origin[0], m.Origin[1], m.Origin[2]), m.Visible)
        {
            HiddenLayers = new HashSet<string>(m.HiddenLayers ?? [], StringComparer.OrdinalIgnoreCase),
        };

    /// <summary>Máscara nova: ponto (0, 0) do desenho na origem do modelo, escala pela unidade do arquivo (ou 1 m).</summary>
    public static Underlay Create(int id, string path, DwgDrawing drawing, double elevation) =>
        new(id, path, drawing, drawing.MetersPerUnit ?? 1, new Vec2(0, 0), new Vec3(0, 0, elevation));
}
