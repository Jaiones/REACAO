namespace Reacao.Core.Model;

/// <summary>
/// Diafragma rígido horizontal (plano perpendicular a Z): todos os nós se movem juntos como um corpo rígido no
/// plano. O primeiro nó é o de referência; nos demais, Ux = Ux₀ − Rz₀·(y − y₀), Uy = Uy₀ + Rz₀·(x − x₀) e Rz = Rz₀.
/// Uz, Rx e Ry de cada nó continuam livres. No modelo plano XZ sobra só a igualdade de Ux (piso indeformável).
/// </summary>
public sealed record RigidDiaphragm(string Name, IReadOnlyList<Node> Nodes);
