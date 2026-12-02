using Reacao.Core.Diagnostics;
using Reacao.Core.Validation;

namespace Reacao.Solver;

/// <summary>O modelo tem erros que impedem o cálculo.</summary>
public sealed class InvalidModelException : Exception
{
    public InvalidModelException(IReadOnlyList<ModelIssue> issues)
        : base("O modelo tem erros: " + string.Join(" | ", issues.Select(i => i.Message)))
    {
        Issues = issues;
        Diagnostic = new Diagnostic("MODELO_INVALIDO", Message)
        {
            Arguments = new[] { new DiagnosticArgument("erros", issues.Count) },
            Entities = issues.SelectMany(i => i.Diagnostic.Entities).Distinct().ToArray(),
        };
        this.With(Diagnostic);
    }

    /// <summary>
    /// Diagnóstico do conjunto (código <c>MODELO_INVALIDO</c>, com os elementos de todos os erros); cada erro tem o seu
    /// em <see cref="ModelIssue.Diagnostic"/>.
    /// </summary>
    public Diagnostic Diagnostic { get; }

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
        Diagnostic = Diagnostic.Create("MECANISMO", Message, EntityRef.Node(nodeId), ("grau", degreeOfFreedom));
        this.With(Diagnostic);
    }

    /// <summary>Diagnóstico (código <c>MECANISMO</c>, com o nó e o grau de liberdade).</summary>
    public Diagnostic Diagnostic { get; }

    public int NodeId { get; }
    public string DegreeOfFreedom { get; }
}

/// <summary>
/// Sinal de convergência dos Newtons locais dos elementos (modos incompatíveis do sólido, catenária, cortante das
/// fibras). Numa iteração intermediária do Newton global o estado local pode estar só em parte convergido; o que
/// importa é o estado em que o equilíbrio global é aceito. O laço global zera o sinal antes de montar e só aceita a
/// convergência se nenhum elemento o acendeu.
/// </summary>
internal static class LocalConvergence
{
    [ThreadStatic]
    private static bool _failed;

    [ThreadStatic]
    private static string? _detail;

    public static bool Failed => _failed;

    public static string? Detail => _detail;

    public static void Reset()
    {
        _failed = false;
        _detail = null;
    }

    public static void Fail(string detail)
    {
        _failed = true;
        _detail ??= detail;
    }
}

