namespace Reacao.Core.Model;

/// <summary>
/// Grupo de barras definido pelo usuário (formato 29, ADR 0253): mudar uma barra do grupo muda as outras. Uma barra
/// fica em um grupo só; a cópia das propriedades é do editor.
/// </summary>
/// <param name="Name">Nome, único sem diferenciar maiúsculas.</param>
/// <param name="Members">Barras do grupo.</param>
public sealed record MemberGroup(string Name, IReadOnlyList<int> Members);

/// <summary>
/// Peça definida à mão (formato 29, ADR 0253; ADR 00197): barras alinhadas em cadeia que se verificam como um elemento
/// só (flambagem, Lb e flecha pela peça inteira). As barras ficam na ordem da cadeia. O Core confere só nome e
/// pertença; a geometria fica em <c>MemberPieces.Chain</c>, chamada por quem usa a peça.
/// </summary>
/// <param name="Name">Nome, único sem diferenciar maiúsculas.</param>
/// <param name="Members">Barras, na ordem da cadeia (duas ou mais).</param>
public sealed record MemberPiece(string Name, IReadOnlyList<int> Members);
