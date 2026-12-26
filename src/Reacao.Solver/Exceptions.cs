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
/// A estrutura é hipostática (mecanismo) ou tem grau de liberdade sem rigidez. Quando o motor tem a matriz, o texto
/// diz também a causa provável, tirada do modo sem rigidez (<see cref="MechanismMode"/>): a estrutura inteira solta
/// numa direção, um nó solto ou uma parte do modelo sem travamento. A conta só é feita quando alguém lê o texto.
/// </summary>
public sealed class MechanismException : Exception
{
    private readonly Func<string?>? _explain;
    private string? _cause;
    private bool _explained;
    private Diagnostic? _diagnostic;
    private bool _attached;

    public MechanismException(int nodeId, string degreeOfFreedom)
        : this(nodeId, degreeOfFreedom, null)
    {
    }

    internal MechanismException(int nodeId, string degreeOfFreedom, Func<string?>? explain)
    {
        NodeId = nodeId;
        DegreeOfFreedom = degreeOfFreedom;
        _explain = explain;
    }

    /// <summary>Texto sem a causa provável (o modo sem rigidez da 2ª ordem é o de flambagem, não falta de apoio).</summary>
    internal string Plain => $"Mecanismo detectado: o nó {NodeId} não tem rigidez em {DegreeOfFreedom}.";

    /// <summary>Causa provável pelo modo sem rigidez, ou nulo sem a matriz.</summary>
    public string? Cause
    {
        get
        {
            if (!_explained)
            {
                _explained = true;
                _cause = _explain?.Invoke();
            }

            return _cause;
        }
    }

    public override string Message => Plain + " " + (Cause is { } c ? c + " " : "") + "Verifique apoios, rótulas e ligações.";

    /// <summary>Diagnóstico (código <c>MECANISMO</c>, com o nó, o grau de liberdade e a causa provável).</summary>
    public Diagnostic Diagnostic => _diagnostic ??= Cause is { } cause
        ? Diagnostic.Create("MECANISMO", Message, EntityRef.Node(NodeId), ("grau", DegreeOfFreedom), ("causa", cause))
        : Diagnostic.Create("MECANISMO", Message, EntityRef.Node(NodeId), ("grau", DegreeOfFreedom));

    public override System.Collections.IDictionary Data
    {
        get
        {
            if (!_attached)
            {
                _attached = true;
                this.With(Diagnostic);
            }

            return base.Data;
        }
    }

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

