using Reacao.Core.Validation;

namespace Reacao.Solver;

/// <summary>O modelo tem erros que impedem o cálculo.</summary>
public sealed class InvalidModelException : Exception
{
    public InvalidModelException(IReadOnlyList<ModelIssue> issues)
        : base("O modelo tem erros: " + string.Join(" | ", issues.Select(i => i.Message)))
    {
        Issues = issues;
    }

    public IReadOnlyList<ModelIssue> Issues { get; }
}

/// <summary>
/// A estrutura é hipostática (mecanismo) ou tem grau de liberdade sem rigidez.
/// </summary>
public sealed class MechanismException : Exception
{
    public MechanismException(int nodeId, string degreeOfFreedom)
        : base($"Mecanismo detectado: o nó {nodeId} não tem rigidez em {degreeOfFreedom}. " +
               "Verifique apoios, rótulas e ligações.")
    {
        NodeId = nodeId;
        DegreeOfFreedom = degreeOfFreedom;
    }

    public int NodeId { get; }
    public string DegreeOfFreedom { get; }
}
