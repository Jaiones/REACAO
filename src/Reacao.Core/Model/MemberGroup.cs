namespace Reacao.Core.Model;

/// <summary>Grupo de barras definido pelo usuário: mudar uma barra do grupo muda as outras (formato 29).</summary>
public sealed record MemberGroup(string Name, IReadOnlyList<int> Members);
