using ACadSharp.XData;
using System.Globalization;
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
/// barras, e ARC e arcos de polilinha no plano XY como barras retas de até 15° cada, juntando pontas a menos de 1 mm num nó; a camada diz a seção, pelo <c>sections</c> de quem lê (o catálogo, por
/// exemplo). Apoios, cargas e propriedades não vão no DXF: o fio é só geometria e camada.
/// </summary>
public static class DxfModel
{
    private const string TrussSuffix = " (trelica)";
    private const double Tolerance = 1e-3;

    /// <summary>Pontos de um arco no plano z = cte, de <paramref name="start"/> varrendo <paramref name="sweep"/> (rad), em trechos de até 15°.</summary>
    private static List<XYZ> ArcPoints(double cx, double cy, double radius, double start, double sweep, double z)
    {
        var n = Math.Max(1, (int)Math.Ceiling(Math.Abs(sweep) / (Math.PI / 12) - 1e-9));
        return [.. Enumerable.Range(0, n + 1).Select(k => start + sweep * k / n)
            .Select(t => new XYZ(cx + radius * Math.Cos(t), cy + radius * Math.Sin(t), z))];
    }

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

            var line = new Line(new XYZ(m.Start.X, m.Start.Y, m.Start.Z), new XYZ(m.End.X, m.End.Y, m.End.Z)) { Layer = layer };
            doc.Entities.Add(line);
            // Giro, ligação das pontas e tirante/escora em dados estendidos da linha: o AutoCAD guarda e não mostra; o Reação lê na volta.
            if (Tag(m) is { } tag)
                line.ExtendedData.Add(AppName, new ExtendedData(new ExtendedDataRecord[] { new ExtendedDataString(tag) }));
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

        var segments = new List<(XYZ A, XYZ B, string Layer, string? Tag)>();
        foreach (var e in doc.Entities)
        {
            var layer = e.Layer?.Name ?? "0";
            switch (e)
            {
                case Line l:
                    segments.Add((l.StartPoint, l.EndPoint, layer,
                        l.ExtendedData.TryGet(AppName, out var data) ? data.Records.OfType<ExtendedDataString>().FirstOrDefault()?.Value : null));
                    break;
                case LwPolyline p:
                    var lw = new List<XYZ>();
                    var count = p.Vertices.Count;
                    for (var i = 0; i < count; i++)
                    {
                        var (v, next) = (p.Vertices[i], p.Vertices[(i + 1) % count]);
                        lw.Add(new XYZ(v.Location.X, v.Location.Y, p.Elevation));
                        if (Math.Abs(v.Bulge) > 1e-9 && (i + 1 < count || p.IsClosed))
                            lw.AddRange(Bulge(v.Location, next.Location, v.Bulge, p.Elevation));
                    }

                    if (p.IsClosed && count > 2)
                        lw.Add(lw[0]);
                    Chain(lw, false, layer);
                    if (Math.Abs(p.Normal.Z - 1) > 1e-9 && p.Vertices.Any(v => Math.Abs(v.Bulge) > 1e-9))
                        warnings.Add($"Polilinha fora do plano XY na camada \"{layer}\": arcos lidos como se estivessem no plano XY.");
                    break;
                case Arc a when Math.Abs(a.Normal.Z - 1) <= 1e-9:
                    var sweep = a.EndAngle - a.StartAngle;
                    if (sweep <= 0)
                        sweep += 2 * Math.PI;
                    Chain(ArcPoints(a.Center.X, a.Center.Y, a.Radius, a.StartAngle, sweep, a.Center.Z), false, layer);
                    break;
                case Arc:
                    warnings.Add($"Arco fora do plano XY na camada \"{layer}\": pulado.");
                    break;
                case Polyline3D p:
                    Chain(p.Vertices.Select(v => v.Location).ToList(), p.IsClosed, layer);
                    break;
            }
        }

        // Arco de polilinha: bulge = tan(θ/4), θ positivo no sentido anti-horário; a corda vai de a a b.
        static IEnumerable<XYZ> Bulge(XY a, XY b, double bulge, double z)
        {
            var theta = 4 * Math.Atan(bulge);
            var (dx, dy) = (b.X - a.X, b.Y - a.Y);
            var chord = Math.Sqrt(dx * dx + dy * dy);
            var radius = chord / (2 * Math.Sin(Math.Abs(theta) / 2));
            var toCenter = chord / 2 / Math.Tan(theta / 2); // distância do meio da corda ao centro, à esquerda se positiva
            var (cx, cy) = ((a.X + b.X) / 2 - dy / chord * toCenter, (a.Y + b.Y) / 2 + dx / chord * toCenter);
            var points = ArcPoints(cx, cy, radius, Math.Atan2(a.Y - cy, a.X - cx), theta, z);
            return points.Skip(1).Take(points.Count - 2); // as pontas são os próprios vértices
        }

        void Chain(List<XYZ> points, bool closed, string layer)
        {
            for (var i = 0; i + 1 < points.Count; i++)
                segments.Add((points[i], points[i + 1], layer, null));
            if (closed && points.Count > 2)
                segments.Add((points[^1], points[0], layer, null));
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
        var unread = 0;
        foreach (var (a, b, layer, tag) in segments)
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

            var member = new Member(model.Members.Count + 1, n1, n2, section, material, truss ? MemberBehavior.Truss : MemberBehavior.Frame);
            if (tag is not null)
            {
                try
                {
                    member = Tagged(member, tag);
                }
                catch (FormatException)
                {
                    unread++;
                }
            }

            model.AddMember(member);
        }

        if (missing.Count > 0)
            warnings.Add($"Camadas sem seção, linhas puladas: {string.Join(", ", missing)}.");
        if (skipped > 0)
            warnings.Add($"{skipped} linha(s) de comprimento nulo ou repetidas foram puladas.");
        if (unread > 0)
            warnings.Add($"{unread} linha(s) com dados do Reação ({AppName}) que não foram lidos: giro e ligações ficaram no padrão.");
        return new DxfImportResult(model, warnings);
    }

    /// <summary>
    /// Nome de camada aceito pelo AutoCAD: a vírgula decimal vira ponto (o catálogo acha "W 310 x 38.7" como "38,7" na
    /// volta) e os demais caracteres proibidos (&lt; &gt; / \ " : ; ? * | = ' ` e a vírgula solta) viram _.
    /// </summary>
    private const string AppName = "REACAO";

    private static string Ends(EndConnection e) =>
        string.Join('/', e.Stiffnesses.Select(k => double.IsPositiveInfinity(k) ? "r" : k.ToString("R", CultureInfo.InvariantCulture)));

    private static EndConnection EndsOf(string text)
    {
        var parts = text.Split('/');
        if (parts.Length != 6)
            throw new FormatException(text);
        var k = parts.Select(p => p == "r" ? EndConnection.RigidStiffness : double.Parse(p, NumberStyles.Float, CultureInfo.InvariantCulture)).ToArray();
        return k.Any(x => x < 0 || double.IsNaN(x)) ? throw new FormatException(text) : new EndConnection(k[0], k[1], k[2], k[3], k[4], k[5]);
    }

    /// <summary>"giro=0.5;inicio=r/r/r/r/0/0;fim=...;limite=tracao", só com o que foge do padrão; nulo quando nada foge.</summary>
    private static string? Tag(Member m)
    {
        var parts = new List<string>();
        if (m.RollAngle != 0)
            parts.Add($"giro={m.RollAngle.ToString("R", CultureInfo.InvariantCulture)}");
        if (m.ConnectionAtStart != EndConnection.Rigid)
            parts.Add($"inicio={Ends(m.ConnectionAtStart)}");
        if (m.ConnectionAtEnd != EndConnection.Rigid)
            parts.Add($"fim={Ends(m.ConnectionAtEnd)}");
        if (m.AxialLimit != AxialLimit.None)
            parts.Add($"limite={(m.AxialLimit == AxialLimit.TensionOnly ? "tracao" : "compressao")}");
        return parts.Count == 0 ? null : string.Join(';', parts);
    }

    private static Member Tagged(Member m, string tag)
    {
        var (roll, start, end, limit) = (0.0, EndConnection.Rigid, EndConnection.Rigid, AxialLimit.None);
        foreach (var part in tag.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var (key, value) = part.IndexOf('=') is > 0 and var i ? (part[..i], part[(i + 1)..]) : throw new FormatException(part);
            switch (key)
            {
                case "giro": roll = double.Parse(value, NumberStyles.Float, CultureInfo.InvariantCulture); break;
                case "inicio": start = EndsOf(value); break;
                case "fim": end = EndsOf(value); break;
                case "limite": limit = value == "tracao" ? AxialLimit.TensionOnly : value == "compressao" ? AxialLimit.CompressionOnly : throw new FormatException(value); break;
                default: break; // chave de versão mais nova: ignorada
            }
        }

        if (!double.IsFinite(roll))
            throw new FormatException(tag);
        // shortcut: linha invertida no CAD (pontas trocadas) leva as ligações para a outra ponta e o giro para o eixo x trocado; raro, sem aviso.
        return new Member(m.Id, m.Start, m.End, m.Section, m.Material, m.Behavior)
        {
            RollAngle = roll,
            ConnectionAtStart = start,
            ConnectionAtEnd = end,
            AxialLimit = limit,
        };
    }

    internal static string LayerName(string section) =>
        string.Concat(section.Select((c, i) =>
            c == ',' && i > 0 && i + 1 < section.Length && char.IsDigit(section[i - 1]) && char.IsDigit(section[i + 1]) ? '.'
            : "<>/\\\":;?*|=',`".Contains(c) ? '_' : c));
}
