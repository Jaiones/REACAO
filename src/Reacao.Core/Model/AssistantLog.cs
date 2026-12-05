using System.Text.Json.Serialization;

namespace Reacao.Core.Model;

/// <summary>Uma linha aprovada de uma proposta do assistente: o alvo, o valor de antes e o de depois (texto da tela).</summary>
public sealed record AssistantChange(
    [property: JsonPropertyName("alvo")] string Target,
    [property: JsonPropertyName("antes")] string Before,
    [property: JsonPropertyName("depois")] string After);

/// <summary>
/// Registro de uma proposta do assistente aplicada ao modelo, inteira ou em parte (formato 8, ADR 0092, decisão 2).
/// Só as linhas aprovadas entram. Os nomes no arquivo são os da ADR 0092.
/// </summary>
/// <param name="Date">Data e hora UTC da aprovação.</param>
/// <param name="Client">Nome do cliente de IA.</param>
/// <param name="Proposal">Identificador da proposta.</param>
/// <param name="Justification">Por que o assistente propôs (o pedido do usuário).</param>
/// <param name="Changes">Linhas aprovadas.</param>
public sealed record AssistantEntry(
    [property: JsonPropertyName("data")] DateTime Date,
    [property: JsonPropertyName("cliente")] string Client,
    [property: JsonPropertyName("proposta")] string Proposal,
    [property: JsonPropertyName("justificativa")] string Justification,
    [property: JsonPropertyName("alteracoes")] IReadOnlyList<AssistantChange> Changes);
