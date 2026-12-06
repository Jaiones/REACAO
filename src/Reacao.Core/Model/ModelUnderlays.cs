using System.Text.Json.Serialization;

namespace Reacao.Core.Model;

/// <summary>
/// Máscara de lançamento em DWG/DXF guardada no <c>.reacao</c> (formato 10, ADR 0038, revisão de 06/12). Só desenho:
/// o cálculo a ignora. O arquivo do desenho não entra no projeto; fica o caminho. Pela decisão do João, a máscara fica
/// no arquivo, como exceção à regra de deixar o estado de tela fora do modelo (a mesma das vistas, ADR 0039).
/// </summary>
/// <param name="Path">Caminho do DWG ou DXF, como foi importado.</param>
/// <param name="Scale">Metros do modelo por unidade do desenho.</param>
/// <param name="Base">Ponto (x, y) do desenho, nas unidades dele, que vai para a origem.</param>
/// <param name="Origin">Ponto (x, y, z) do modelo (m) onde fica a base; z é a cota do nível da máscara.</param>
/// <param name="Visible">Ligada ou desligada.</param>
/// <param name="HiddenLayers">Camadas do desenho escondidas; ausente = nenhuma.</param>
public sealed record ModelUnderlay(
    [property: JsonPropertyName("arquivo")] string Path,
    [property: JsonPropertyName("escala")] double Scale,
    [property: JsonPropertyName("base")] double[] Base,
    [property: JsonPropertyName("origem")] double[] Origin,
    [property: JsonPropertyName("visivel")] bool Visible = true,
    [property: JsonPropertyName("camadasOcultas")] string[]? HiddenLayers = null);
