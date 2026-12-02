using Reacao.Editor.Document;

namespace Reacao.Editor.Editing;

/// <summary>
/// Edição com nome: recebe um documento e devolve outro (ADR 0020, decisão 5).
/// O nome é uma chave de texto (traduzida pela interface) com argumentos, por exemplo
/// <c>edit.moveNodes</c> com o número de nós.
/// Devolver o mesmo documento significa "nada mudou" e não entra no histórico.
/// </summary>
public sealed record EditCommand(string NameKey, Func<ModelDocument, ModelDocument> Apply, params object[] Args);
