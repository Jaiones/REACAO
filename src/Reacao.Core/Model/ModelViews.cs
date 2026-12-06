using System.Text.Json.Serialization;

namespace Reacao.Core.Model;

/// <summary>Tipo de uma vista guardada (formato 9, ADR 0039). Os nomes no arquivo são os do issue #95.</summary>
public enum ModelViewKind
{
    /// <summary>Vista 3D: o modelo todo ou só os <see cref="ModelView.Elements"/>.</summary>
    [JsonStringEnumMemberName("3d")]
    ThreeD,

    /// <summary>Planta: plano horizontal na cota <see cref="ModelView.Plane"/> (ausente = todos os níveis).</summary>
    [JsonStringEnumMemberName("planta")]
    Plan,

    /// <summary>Elevação: plano vertical em Y = <see cref="ModelView.Plane"/>.</summary>
    [JsonStringEnumMemberName("elevacao")]
    Elevation,

    /// <summary>Corte: plano vertical em X = <see cref="ModelView.Plane"/> ou pela <see cref="ModelView.CutLine"/>.</summary>
    [JsonStringEnumMemberName("corte")]
    Section,

    /// <summary>Plano qualquer por três pontos (<see cref="ModelView.Points"/>): pórtico, fachada, água do telhado.</summary>
    [JsonStringEnumMemberName("plano")]
    Plane,
}

/// <summary>Linha de corte desenhada na planta, de (x1, y1) a (x2, y2), e a profundidade da faixa do corte (m).</summary>
public sealed record CutLine(
    [property: JsonPropertyName("x1")] double X1,
    [property: JsonPropertyName("y1")] double Y1,
    [property: JsonPropertyName("x2")] double X2,
    [property: JsonPropertyName("y2")] double Y2,
    [property: JsonPropertyName("profundidade")] double Depth);

/// <summary>Câmera guardada: alvo (x, y, z), azimute e elevação em graus, altura visível (m) e projeção.</summary>
public sealed record ViewCamera(
    [property: JsonPropertyName("alvo")] double[] Target,
    [property: JsonPropertyName("azimute")] double Azimuth,
    [property: JsonPropertyName("elevacao")] double Elevation,
    [property: JsonPropertyName("altura")] double Height,
    [property: JsonPropertyName("perspectiva")] bool Perspective = false);

/// <summary>Elementos de uma vista 3D da seleção, pelos números.</summary>
public sealed record ViewElements(
    [property: JsonPropertyName("nos")] int[]? Nodes = null,
    [property: JsonPropertyName("barras")] int[]? Members = null,
    [property: JsonPropertyName("lajes")] int[]? Plates = null,
    [property: JsonPropertyName("panos")] int[]? LoadPanels = null);

/// <summary>
/// Vista com nome guardada no <c>.reacao</c> (formato 9, ADR 0039). Só desenho: o cálculo a ignora. Pela decisão do
/// João, as vistas ficam no próprio arquivo do projeto, como exceção à regra de deixar o estado de tela fora do modelo.
/// </summary>
/// <param name="Name">Nome, único no modelo (sem diferenciar maiúsculas).</param>
/// <param name="Kind">Tipo da vista.</param>
/// <param name="Plane">Cota da planta, Y da elevação ou X do corte (m); ausente = todos os planos.</param>
/// <param name="CutLine">Linha de corte em qualquer direção, desenhada na planta.</param>
/// <param name="Points">Três pontos (x, y, z) do plano, no tipo <see cref="ModelViewKind.Plane"/>.</param>
/// <param name="Elements">Elementos mostrados, na vista 3D da seleção; ausente = o modelo todo.</param>
/// <param name="Camera">Câmera guardada; ausente = enquadrar tudo.</param>
/// <param name="Depth">Profundidade (m) das vistas 2D sem linha de corte (planta, elevação, corte num plano, plano por
/// três pontos): além do plano, mostra o que está até essa distância atrás dele. No corte por linha, vale a da linha.</param>
public sealed record ModelView(
    [property: JsonPropertyName("nome")] string Name,
    [property: JsonPropertyName("tipo")] ModelViewKind Kind,
    [property: JsonPropertyName("plano")] double? Plane = null,
    [property: JsonPropertyName("linhaDeCorte")] CutLine? CutLine = null,
    [property: JsonPropertyName("pontos")] double[][]? Points = null,
    [property: JsonPropertyName("elementos")] ViewElements? Elements = null,
    [property: JsonPropertyName("camera")] ViewCamera? Camera = null,
    [property: JsonPropertyName("profundidade")] double? Depth = null)
{
    /// <summary>Números da vista que não são finitos (para a mensagem de erro); vazio quando está tudo certo.</summary>
    internal IEnumerable<double> Numbers()
    {
        if (Plane is { } p)
            yield return p;
        if (Depth is { } depth)
            yield return depth;
        if (CutLine is { } c)
        {
            yield return c.X1;
            yield return c.Y1;
            yield return c.X2;
            yield return c.Y2;
            yield return c.Depth;
        }

        foreach (var v in Points ?? [])
        foreach (var x in v)
            yield return x;
        if (Camera is { } cam)
        {
            foreach (var x in cam.Target ?? [])
                yield return x;
            yield return cam.Azimuth;
            yield return cam.Elevation;
            yield return cam.Height;
        }
    }
}
