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

        string? warning = null;
        if (lines.Count > limit || texts.Count > limit)
            warning = $"Devolvidas {Math.Min(lines.Count, limit)} de {lines.Count} linhas e {Math.Min(texts.Count, limit)} de {texts.Count} textos. " +
                "Peça menos camadas ou uma região menor para ver o resto.";
        return info with { Linhas = lines.Take(limit).ToList(), Textos = texts.Take(limit).ToList(), Aviso = warning };
    }

    // Retângulo envolvente da linha cruza a região: barato e não perde linha que atravessa a região sem ponta dentro.
    private static bool Overlaps(Vec3 a, Vec3 b, double[] r) =>
        Math.Max(a.X, b.X) >= r[0] && Math.Min(a.X, b.X) <= r[2] && Math.Max(a.Y, b.Y) >= r[1] && Math.Min(a.Y, b.Y) <= r[3];

    // Décimo de milímetro: abaixo da tolerância de união de nós, e a saída fica curta.
    private static double R(double v) => Math.Round(v, 4);
}

/// <summary>Uma máscara: arquivo, transformação, camadas e, se pedidas, as linhas e os textos em m do modelo.</summary>
public sealed record UnderlayInfo(int Mascara, string Arquivo, double Escala, double[] Origem, bool Visivel, IReadOnlyList<LayerInfo> Camadas,
    IReadOnlyList<SegmentInfo>? Linhas = null, IReadOnlyList<TextInfo>? Textos = null, string? Aviso = null);

/// <summary>Uma camada do desenho e o que ela tem.</summary>
public sealed record LayerInfo(string Nome, int Linhas, int Textos, bool Oculta);

/// <summary>Linha do desenho em m do modelo (z é a cota da máscara).</summary>
public sealed record SegmentInfo(string Camada, double X1, double Y1, double X2, double Y2);

/// <summary>Texto do desenho no ponto de inserção, em m do modelo.</summary>
public sealed record TextInfo(string Camada, double X, double Y, string Texto);
