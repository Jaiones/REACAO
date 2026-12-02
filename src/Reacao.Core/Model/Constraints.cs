namespace Reacao.Core.Model;

/// <summary>
/// Diafragma rígido horizontal (plano perpendicular a Z): todos os nós se movem juntos como um corpo rígido no
/// plano. O primeiro nó é o de referência; nos demais, Ux = Ux₀ − Rz₀·(y − y₀), Uy = Uy₀ + Rz₀·(x − x₀) e Rz = Rz₀.
/// Uz, Rx e Ry de cada nó continuam livres. No modelo plano XZ sobra só a igualdade de Ux (piso indeformável).
/// </summary>
public sealed record RigidDiaphragm(string Name, IReadOnlyList<Node> Nodes);

/// <summary>
/// Igualdade de graus de liberdade: nos graus marcados em <paramref name="Dofs"/> (ordem Ux, Uy, Uz, Rx, Ry, Rz, eixos
/// globais), todos os nós acompanham o primeiro. Serve para simetria, juntas que transmitem só algumas componentes
/// e nós coincidentes ligados em parte.
/// </summary>
public sealed record EqualConstraint(string Name, IReadOnlyList<Node> Nodes, IReadOnlyList<bool> Dofs);

/// <summary>
/// Corpo rígido: todos os nós se movem como um sólido indeformável junto com o primeiro (translações e rotações).
/// Serve para ligar o eixo de um pilar-parede às cascas, uma viga ao pilar fora do eixo, um bloco rígido.
/// </summary>
public sealed record RigidBodyConstraint(string Name, IReadOnlyList<Node> Nodes);

/// <summary>Combinação linear de casos de carga: soma dos casos, cada um com o seu coeficiente.</summary>
public sealed record LoadCombination(string Name, IReadOnlyList<(LoadCase Case, double Factor)> Terms)
{
    /// <summary>Tipo da combinação. <see cref="CombinationKind.User"/> = escrita pelo usuário; os demais são gerados por norma.</summary>
    public CombinationKind Kind { get; init; } = CombinationKind.User;

    /// <summary>Expressão da combinação em texto (por exemplo <c>1,25·PP + 1,5·SC</c>), para listas e memorial.</summary>
    public string? Description { get; init; }

    /// <summary>Verdadeiro quando a combinação foi gerada por uma norma (pode ser refeita ao mudar os critérios).</summary>
    public bool IsGenerated => Kind != CombinationKind.User;
}
