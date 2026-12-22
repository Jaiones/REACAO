using System.ComponentModel;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using Reacao.Editor.Scene;
using Reacao.Editor.Underlays;

namespace Reacao.Mcp.Tools;

/// <summary>
/// Leitura da máscara DWG/DXF do modelo (formato 10, ADR 0038) para o assistente lançar sobre a planta (ADR 0095).
/// Só leitura: as coordenadas saem em metros do modelo, com a escala, a base e a origem que o usuário ajustou na
/// máscara. O assistente usa esses pontos em operações por coordenadas, que passam pela aprovação na tela.
/// </summary>
[McpServerToolType]
public sealed class UnderlayTools
{
    /// <summary>Limite padrão de linhas e de textos devolvidos por chamada.</summary>
    internal const int DefaultLimit = 2000;

    [McpServerTool(Name = "reacao_ler_mascara", ReadOnly = true, Idempotent = true)]
    [Description("Lê a máscara DWG/DXF do modelo (a planta de fundo). Sem camadas: só o resumo de cada máscara e de cada camada (quantas linhas e textos). " +
        "Com camadas (\"*\" para todas): as linhas e os textos dessas camadas, em metros do modelo (x, y; a cota z é a da máscara), opcionalmente só dentro de uma região. " +
        "Também devolve os contornos fechados (pilares, furos, mesmo encostados em outras linhas da camada) com forma, centro e medidas, para lançar pilar no centro sem deduzir. " +
        "Use os pontos em acrescentar_barra, definir_apoio etc.; a proposta continua passando pela aprovação na tela. Diga ao usuário de qual camada vieram os pontos.")]
    public static IReadOnlyList<UnderlayInfo> ReadUnderlay(
        [Description(ReadTools.PathHelp)] string? path = null,
        [Description("Camadas a devolver em detalhe; vazio = só o resumo; \"*\" = todas as visíveis")] string[]? camadas = null,
        [Description("Região [xmin, ymin, xmax, ymax] em m do modelo; vazio = a máscara inteira")] double[]? regiao = null,
        [Description("Número da máscara (1, 2, ...); vazio = todas")] int? mascara = null,
        [Description("Máximo de linhas e de textos devolvidos")] int limite = DefaultLimit)
    {
        var (document, _, file) = ReadTools.OpenWithFile(path);
        if (document.Underlays.Count == 0)
            throw new McpException("O modelo não tem máscara DWG. Importe a planta pela aba Arquivo do aplicativo (Máscara DWG).");
        if (mascara is { } m && (m < 1 || m > document.Underlays.Count))
            throw new McpException($"O modelo tem {document.Underlays.Count} máscara(s); não há a de número {m}.");
        if (regiao is not null && (regiao.Length != 4 || regiao.Any(v => !double.IsFinite(v)) || regiao[0] > regiao[2] || regiao[1] > regiao[3]))
            throw new McpException("A região precisa ser [xmin, ymin, xmax, ymax], com xmin ≤ xmax e ymin ≤ ymax.");
        if (limite < 1)
            throw new McpException("O limite precisa ser positivo.");

        var folder = file is null ? null : Path.GetDirectoryName(file);
        return document.Underlays
            .Select((model, i) => (Model: model, Number: i + 1))
            .Where(x => mascara is null || x.Number == mascara)
            .Select(x => Read(Underlay.FromModel(x.Number, x.Model, Load(x.Model.Path, folder)), camadas, regiao, limite))
            .ToList();
    }

    /// <summary>Abre o desenho como o aplicativo: o caminho gravado ou, se ele não existe, o mesmo nome na pasta do projeto.</summary>
    internal static DwgDrawing Load(string path, string? projectFolder)
    {
        var found = File.Exists(path) ? path
            : projectFolder is not null && File.Exists(Path.Combine(projectFolder, Path.GetFileName(path))) ? Path.Combine(projectFolder, Path.GetFileName(path))
            : throw new McpException($"O desenho da máscara não foi encontrado: {path}. Ponha o arquivo na pasta do projeto ou reimporte a máscara.");
        try
        {
            return DwgDrawing.Read(found);
        }
        catch (Exception e) when (e is not McpException)
        {
            throw new McpException($"Não foi possível ler o desenho {found}: {e.Message}");
        }
    }

    internal static UnderlayInfo Read(Underlay u, string[]? layers, double[]? region, int limit)
    {
        var summary = u.Drawing.Layers.Select(l => new LayerInfo(l,
            u.Drawing.Segments.Count(s => s.Layer == l), u.Drawing.Texts.Count(t => t.Layer == l), u.HiddenLayers.Contains(l))).ToList();
        var info = new UnderlayInfo(u.Id, u.Path, u.Scale, [u.Origin.X, u.Origin.Y, u.Origin.Z], u.Visible, summary);
        if (layers is null || layers.Length == 0)
            return info;

        // "*" = as camadas visíveis; uma camada oculta só entra se for pedida pelo nome.
        var all = layers.Contains("*");
        bool Wanted(string layer) => layers.Contains(layer, StringComparer.OrdinalIgnoreCase) || (all && !u.HiddenLayers.Contains(layer));
        bool InRegion(Vec3 p) => region is null || (p.X >= region[0] && p.X <= region[2] && p.Y >= region[1] && p.Y <= region[3]);

        var lines = u.Drawing.Segments.Where(s => Wanted(s.Layer))
            .Select(s => (s.Layer, A: u.World(s.A), B: u.World(s.B)))
            .Where(s => region is null || Overlaps(s.A, s.B, region))
            .Select(s => new SegmentInfo(s.Layer, R(s.A.X), R(s.A.Y), R(s.B.X), R(s.B.Y)))
            .ToList();
        var texts = u.Drawing.Texts.Where(t => Wanted(t.Layer))
            .Select(t => (t, At: u.World(t.At)))
            .Where(x => InRegion(x.At))
            .Select(x => new TextInfo(x.t.Layer, R(x.At.X), R(x.At.Y), x.t.Value))
            .ToList();

        var contours = Contours(u.Drawing.Segments.Where(s => Wanted(s.Layer)))
            .Select(c => (c, At: u.World(c.Center)))
            .Where(x => InRegion(x.At))
            .Select(x => new ContourInfo(x.c.Layer, x.c.Shape, R(x.At.X), R(x.At.Y), R(x.c.Width * u.Scale), R(x.c.Height * u.Scale),
                x.c.Diameter is { } dm ? R(dm * u.Scale) : null))
            .ToList();

        string? warning = null;
        if (lines.Count > limit || texts.Count > limit || contours.Count > limit)
            warning = $"Devolvidas {Math.Min(lines.Count, limit)} de {lines.Count} linhas, {Math.Min(texts.Count, limit)} de {texts.Count} textos e " +
                $"{Math.Min(contours.Count, limit)} de {contours.Count} contornos. Peça menos camadas ou uma região menor para ver o resto.";
        return info with
        {
            Linhas = lines.Take(limit).ToList(), Textos = texts.Take(limit).ToList(), Contornos = contours.Take(limit).ToList(), Aviso = warning,
        };
    }

    /// <summary>Contorno fechado no desenho: forma, centro (unidades do desenho), largura e altura em X e Y, diâmetro do círculo.</summary>
    internal readonly record struct Contour(string Layer, string Shape, Vec2 Center, double Width, double Height, double? Diameter);

    /// <summary>
    /// Contornos fechados de cada camada (pilar, furo, círculo): as faces internas do desenho, com as linhas unidas pelas
    /// pontas coincidentes. Cada face é percorrida virando sempre para a próxima linha no sentido horário em cada ponto
    /// (faces de um grafo plano), então o contorno que encosta numa parede ou num eixo da mesma camada também sai; a
    /// linha solta que só encosta fica fora. Centro pelo centroide de área (fórmula do polígono).
    /// </summary>
    internal static IEnumerable<Contour> Contours(IEnumerable<DwgLine> segments)
    {
        foreach (var layer in segments.GroupBy(s => s.Layer))
        {
            // Pontas iguais vêm da mesma entidade (polilinha, círculo), com os mesmos números: arredondar só tira o ruído.
            static (double, double) Key(Vec2 p) => (Math.Round(p.X, 6), Math.Round(p.Y, 6));
            var points = new Dictionary<(double, double), Vec2>();
            var next = new Dictionary<(double, double), List<(double, double)>>();
            foreach (var s in layer)
            {
                var (a, b) = (Key(s.A), Key(s.B));
                if (a == b || (next.TryGetValue(a, out var known) && known.Contains(b)))
                    continue;
                points[a] = s.A;
                points[b] = s.B;
                (next.TryGetValue(a, out var la) ? la : next[a] = []).Add(b);
                (next.TryGetValue(b, out var lb) ? lb : next[b] = []).Add(a);
            }

            double Angle((double, double) from, (double, double) to) => Math.Atan2(to.Item2 - from.Item2, to.Item1 - from.Item1);
            foreach (var (k, list) in next)
                list.Sort((x, y) => Angle(k, x).CompareTo(Angle(k, y)));

            var used = new HashSet<((double, double), (double, double))>();
            foreach (var (start, list) in next)
            {
                foreach (var first in list)
                {
                    if (!used.Add((start, first)))
                        continue;
                    var face = new List<(double, double)> { start };
                    var (prev, at) = (start, first);
                    while (at != start && face.Count <= next.Count)
                    {
                        face.Add(at);
                        // Próxima linha: a primeira no sentido horário a partir da que chegou (anterior na ordem por ângulo).
                        var around = next[at];
                        var to = around[(around.IndexOf(prev) - 1 + around.Count) % around.Count];
                        if (!used.Add((at, to)))
                            break;
                        (prev, at) = (at, to);
                    }

                    // Face interna fechada e simples: anti-horária (a externa sai horária) e sem passar duas vezes no mesmo ponto.
                    if (at != start || face.Count < 3 || face.Distinct().Count() != face.Count)
                        continue;
                    var loop = face.Select(f => points[f]).ToList();
                    if (SignedArea(loop) > 0 && Describe(layer.Key, loop) is { } c)
                        yield return c;
                }
            }
        }
    }

    private static double SignedArea(List<Vec2> v) =>
        Enumerable.Range(0, v.Count).Sum(i => v[i].X * v[(i + 1) % v.Count].Y - v[(i + 1) % v.Count].X * v[i].Y) / 2;

    private static Contour? Describe(string layer, List<Vec2> v)
    {
        double area = 0, cx = 0, cy = 0;
        for (var i = 0; i < v.Count; i++)
        {
            var (p, q) = (v[i], v[(i + 1) % v.Count]);
            var cross = p.X * q.Y - q.X * p.Y;
            area += cross;
            cx += (p.X + q.X) * cross;
            cy += (p.Y + q.Y) * cross;
        }

        area /= 2;
        if (Math.Abs(area) < 1e-12)
            return null;
        var center = new Vec2(cx / (6 * area), cy / (6 * area));
        double w = v.Max(p => p.X) - v.Min(p => p.X), h = v.Max(p => p.Y) - v.Min(p => p.Y);
        var radii = v.Select(p => Math.Sqrt((p.X - center.X) * (p.X - center.X) + (p.Y - center.Y) * (p.Y - center.Y))).ToList();
        if (v.Count >= 12 && radii.Max() - radii.Min() <= 0.01 * radii.Average())
            return new Contour(layer, "circulo", center, w, h, 2 * radii.Average());
        var shape = v.Count == 4 && Math.Abs(Math.Abs(area) - w * h) <= 1e-3 * w * h ? "retangulo" : "poligono";
        return new Contour(layer, shape, center, w, h, null);
    }

    // Retângulo envolvente da linha cruza a região: barato e não perde linha que atravessa a região sem ponta dentro.
    private static bool Overlaps(Vec3 a, Vec3 b, double[] r) =>
        Math.Max(a.X, b.X) >= r[0] && Math.Min(a.X, b.X) <= r[2] && Math.Max(a.Y, b.Y) >= r[1] && Math.Min(a.Y, b.Y) <= r[3];

    // Décimo de milímetro: abaixo da tolerância de união de nós, e a saída fica curta.
    private static double R(double v) => Math.Round(v, 4);
}

/// <summary>Uma máscara: arquivo, transformação, camadas e, se pedidas, as linhas e os textos em m do modelo.</summary>
public sealed record UnderlayInfo(int Mascara, string Arquivo, double Escala, double[] Origem, bool Visivel, IReadOnlyList<LayerInfo> Camadas,
    IReadOnlyList<SegmentInfo>? Linhas = null, IReadOnlyList<TextInfo>? Textos = null, string? Aviso = null,
    IReadOnlyList<ContourInfo>? Contornos = null);

/// <summary>
/// Contorno fechado (pilar, furo): forma (retangulo, circulo, poligono), centro em m do modelo, largura e altura
/// em X e Y (m) e, no círculo, o diâmetro (m). Medidas da planta pela escala da máscara: geometria, não cálculo.
/// </summary>
public sealed record ContourInfo(string Camada, string Forma, double X, double Y, double Largura, double Altura, double? Diametro);

/// <summary>Uma camada do desenho e o que ela tem.</summary>
public sealed record LayerInfo(string Nome, int Linhas, int Textos, bool Oculta);

/// <summary>Linha do desenho em m do modelo (z é a cota da máscara).</summary>
public sealed record SegmentInfo(string Camada, double X1, double Y1, double X2, double Y2);

/// <summary>Texto do desenho no ponto de inserção, em m do modelo.</summary>
public sealed record TextInfo(string Camada, double X, double Y, string Texto);
