using Reacao.Editor.Document;

namespace Reacao.Editor.Editing;

/// <summary>
/// Edição com nome: recebe um documento e devolve outro (ADR 0020, decisão 5).
/// O nome é uma chave de texto (traduzida pela interface) com argumentos, por exemplo
/// <c>edit.moveNodes</c> com o número de nós.
/// Devolver o mesmo documento significa "nada mudou" e não entra no histórico.
/// </summary>
public sealed record EditCommand(string NameKey, Func<ModelDocument, ModelDocument> Apply, params object[] Args)
{
    /// <summary>A edição; barras, apoios, cascas e sólidos saem dela com os nós na posição nova (<see cref="ModelEdits.Reattach"/>).</summary>
    public Func<ModelDocument, ModelDocument> Apply { get; init => field = Attached(value); } = Attached(Apply);

    private static Func<ModelDocument, ModelDocument> Attached(Func<ModelDocument, ModelDocument> edit) => d => ModelEdits.Reattach(d, edit(d));

    /// <summary>Quem fez a edição (ADR 0090, decisão 5). O padrão é o usuário.</summary>
    public EditActor Actor { get; init; } = EditActor.User;
}

/// <summary>Autor de uma edição: o usuário ou o assistente de IA, com o cliente e a proposta de origem.</summary>
public sealed record EditActor(bool IsAssistant, string? Client = null, string? ProposalId = null)
{
    public static EditActor User { get; } = new(false);

    public static EditActor Assistant(string client, string proposalId) => new(true, client, proposalId);
}
