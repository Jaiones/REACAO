using ACadSharp;
using ACadSharp.Entities;
using ACadSharp.IO;
using Layer = ACadSharp.Tables.Layer;
using ACadSharp.Types.Units;
using CSMath;
using Reacao.Core.Model;

namespace Reacao.Interop.Dxf;

/// <summary>Modelo lido de um DXF: o fio montado e os avisos (linhas puladas, unidade suposta, camadas sem seção).</summary>
public sealed record DxfImportResult(StructuralModel Model, IReadOnlyList<string> Warnings);

/// <summary>
/// O fio do modelo em DXF, ida e volta (roteiro 6.2, ADR 0152). Exporta cada barra como LINE 3D em metros, numa camada
/// com o nome da seção (com " (trelica)" no fim para barra de treliça). Importa LINE, LWPOLYLINE e POLYLINE 3D como
/// barras, juntando pontas a menos de 1 mm num nó; a camada diz a seção, pelo <c>sections</c> de quem lê (o catálogo, por
/// exemplo). Apoios, cargas e propriedades não vão no DXF: o fio é só geometria e camada.
/// </summary>
public static class DxfModel
{
    private const string TrussSuffix = " (trelica)";
    private const double Tolerance = 1e-3;

    public static string Export(StructuralModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        var doc = new CadDocument();
        doc.Header.InsUnits = UnitsType.Meters;
        var layers = new Dictionary<string, Layer>(StringComparer.OrdinalIgnoreCase);
        foreach (var m in model.Members)
        {
            var name = LayerName(m.Section.Name) + (m.Behavior == MemberBehavior.Truss ? TrussSuffix : "");
            if (!layers.TryGetValue(name, out var layer))
            {
                layer = new Layer(name);
                doc.Layers.Add(layer);
                layers[name] = layer;
            }

            doc.Entities.Add(new Line(new XYZ(m.Start.X, m.Start.Y, m.Start.Z), new XYZ(m.End.X, m.End.Y, m.End.Z)) { Layer = layer });
        }

        using var stream = new MemoryStream();
        using (var writer = new DxfWriter(stream, doc, false))
            writer.Write();
        return System.Text.Encoding.UTF8.GetString(stream.ToArray());
    }

    /// <param name="text">O DXF (ASCII).</param>
    /// <param name="sections">Seção de cada camada, pelo nome da camada sem o sufixo de treliça; nulo pula as linhas dela.</param>
    /// <param name="material">Material de todas as barras.</param>
    public static DxfImportResult Import(string text, Func<string, Section?> sections, Material material)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(sections);
        ArgumentNullException.ThrowIfNull(material);
        CadDocument doc;
        using (var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(text)))
            doc = DxfReader.Read(stream);
        var warnings = new List<string>();
        var scale = doc.Header.InsUnits switch
        {
            UnitsType.Millimeters => 0.001,
            UnitsType.Centimeters => 0.01,
            UnitsType.Meters => 1.0,
            UnitsType.Inches => 0.0254,
            UnitsType.Feet => 0.3048,
            _ => (double?)null,
        };
        if (scale is null)
            warnings.Add($"Unidade do desenho \"{doc.Header.InsUnits}\": lido como metros.");

        var segments = new List<(XYZ A, XYZ B, string Layer)>();
        foreach (var e in doc.Entities)
        {
            var layer = e.Layer?.Name ?? "0";
            switch (e)
            {
                case Line l:
                    segments.Add((l.StartPoint, l.EndPoint, layer));
                    break;
                case LwPolyline p:
                    var lw = p.Vertices.Select(v => new XYZ(v.Location.X, v.Location.Y, p.Elevation)).ToList();
                    Chain(lw, p.IsClosed, layer);
                    if (p.Vertices.Any(v => Math.Abs(v.Bulge) > 1e-9))
                        warnings.Add($"Polilinha com arco na camada \"{layer}\": os arcos viraram retas entre os vértices.");
                    break;
                case Polyline3D p:
                    Chain(p.Vertices.Select(v => v.Location).ToList(), p.IsClosed, layer);
                    break;
            }
        }

        void Chain(List<XYZ> points, bool closed, string layer)
        {
            for (var i = 0; i + 1 < points.Count; i++)
                segments.Add((points[i], points[i + 1], layer));
            if (closed && points.Count > 2)
                segments.Add((points[^1], points[0], layer));
        }

        var s = scale ?? 1.0;
        var model = new StructuralModel();
        var grid = new Dictionary<(long, long, long), Node>();
        Node NodeAt(XYZ p)
        {
            var (x, y, z) = (p.X * s, p.Y * s, p.Z * s);
            var key = ((long)Math.Round(x / Tolerance), (long)Math.Round(y / Tolerance), (long)Math.Round(z / Tolerance));
            if (!grid.TryGetValue(key, out var node))
                grid[key] = node = model.AddNode(model.Nodes.Count + 1, x, y, z);
            return node;
        }

        var missing = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        var sectionOf = new Dictionary<string, Section?>(StringComparer.OrdinalIgnoreCase);
        var pairs = new HashSet<(int, int)>();
        var skipped = 0;
        foreach (var (a, b, layer) in segments)
        {
            var truss = layer.EndsWith(TrussSuffix, StringComparison.OrdinalIgnoreCase);
            var name = truss ? layer[..^TrussSuffix.Length] : layer;
            if (!sectionOf.TryGetValue(name, out var section))
                sectionOf[name] = section = sections(name);
            if (section is null)
            {
                missing.Add(name);
                continue;
            }

            var (n1, n2) = (NodeAt(a), NodeAt(b));
            if (n1 == n2 || !pairs.Add((Math.Min(n1.Id, n2.Id), Math.Max(n1.Id, n2.Id))))
            {
                skipped++;
                continue;
            }

            model.AddMember(new Member(model.Members.Count + 1, n1, n2, section, material, truss ? MemberBehavior.Truss : MemberBehavior.Frame));
        }

        if (missing.Count > 0)
            warnings.Add($"Camadas sem seção, linhas puladas: {string.Join(", ", missing)}.");
        if (skipped > 0)
            warnings.Add($"{skipped} linha(s) de comprimento nulo ou repetidas foram puladas.");
        return new DxfImportResult(model, warnings);
    }

    /// <summary>Nome de camada aceito pelo DXF: troca os caracteres proibidos (&lt; &gt; / \ " : ; ? * | = ') por _.</summary>
    internal static string LayerName(string section) =>
        string.Concat(section.Select(c => "<>/\\\":;?*|='".Contains(c) ? '_' : c));
}
