namespace Reacao.Core.Diagnostics;

/// <summary>Tipo do elemento do modelo a que um diagnóstico se refere.</summary>
public enum EntityKind
{
    Node,
    Member,
    Shell,
    Solid,
    Support,
    Link,
    /// <summary>Laje (placa do documento), pelo número.</summary>
    Plate,
    /// <summary>Pano de carga, pelo número.</summary>
    Panel,
}

/// <summary>Referência a um elemento do modelo: tipo e número (o Id do nó, da barra, da casca...).</summary>
public readonly record struct EntityRef(EntityKind Kind, int Number)
{
    public static EntityRef Node(int number) => new(EntityKind.Node, number);

    public static EntityRef Member(int number) => new(EntityKind.Member, number);

    public static EntityRef Shell(int number) => new(EntityKind.Shell, number);

    public static EntityRef Solid(int number) => new(EntityKind.Solid, number);

    public static EntityRef Support(int number) => new(EntityKind.Support, number);

    public static EntityRef Link(int number) => new(EntityKind.Link, number);

    public override string ToString() => $"{Kind} {Number}";
}

/// <summary>
/// Argumento da mensagem de um diagnóstico: nome (o mesmo do marcador no modelo de frase de
/// <c>docs/diagnosticos.md</c>) e valor. O valor é <see cref="int"/>, <see cref="double"/>, <see cref="string"/> ou
/// uma lista de inteiros (por exemplo, os números das barras desligadas); a interface formata no idioma escolhido.
/// </summary>
public readonly record struct DiagnosticArgument(string Name, object Value);

/// <summary>
/// Parte de um diagnóstico na criação: uma referência a elemento ou um argumento (nome e valor). Existe só para
/// permitir escrever <c>Diagnostic.Create(código, texto, EntityRef.Member(3), ("passo", 5))</c>.
/// </summary>
public readonly struct DiagnosticPart
{
    private DiagnosticPart(EntityRef? entity, DiagnosticArgument? argument)
    {
        Entity = entity;
        Argument = argument;
    }

    public EntityRef? Entity { get; }

    public DiagnosticArgument? Argument { get; }

    public static implicit operator DiagnosticPart(EntityRef entity) => new(entity, null);

    public static implicit operator DiagnosticPart((string Name, object Value) argument) =>
        new(null, new DiagnosticArgument(argument.Name, Normalize(argument.Value)));

    private static object Normalize(object value) => value switch
    {
        int or double or string => value,
        float f => (double)f,
        long l => (double)l,
        IEnumerable<int> list => list.ToArray(),
        _ => value.ToString() ?? string.Empty,
    };
}

/// <summary>
/// Diagnóstico do modelo ou do cálculo (aviso do verificador, observação de uma análise ou erro), na forma que a
/// interface usa: <see cref="Code"/> estável, que escolhe o modelo de frase de cada idioma; <see cref="Arguments"/>,
/// os valores que entram na frase; <see cref="Entities"/>, os elementos a apontar; e <see cref="Message"/>, o texto
/// em português de sempre, que vale como reserva quando o código ainda não tem tradução. Os códigos estão em
/// <c>docs/diagnosticos.md</c>.
/// </summary>
public sealed record Diagnostic(string Code, string Message)
{
    public IReadOnlyList<DiagnosticArgument> Arguments { get; init; } = Array.Empty<DiagnosticArgument>();

    public IReadOnlyList<EntityRef> Entities { get; init; } = Array.Empty<EntityRef>();

    /// <summary>Valor do argumento com esse nome, ou nulo.</summary>
    public object? this[string name] => Arguments.FirstOrDefault(a => a.Name == name).Value;

    public static Diagnostic Create(string code, string message, params DiagnosticPart[] parts) => new(code, message)
    {
        Arguments = parts.Where(p => p.Argument is not null).Select(p => p.Argument!.Value).ToArray(),
        Entities = parts.Where(p => p.Entity is not null).Select(p => p.Entity!.Value).ToArray(),
    };

    /// <summary>
    /// Partes para uma lista de elementos de um tipo: o argumento <paramref name="argument"/> com os números e uma
    /// referência a cada elemento.
    /// </summary>
    public static DiagnosticPart[] List(EntityKind kind, string argument, IEnumerable<int> numbers)
    {
        var all = numbers.ToArray();
        return all.Select(n => (DiagnosticPart)new EntityRef(kind, n)).Prepend((argument, (object)all)).ToArray();
    }
}

/// <summary>
/// Diagnóstico preso a uma exceção. A exceção continua do mesmo tipo e com o mesmo texto; o diagnóstico vai em
/// <see cref="Exception.Data"/>, para que ninguém que já captura <see cref="InvalidOperationException"/> ou outra
/// exceção do motor precise mudar.
/// </summary>
public static class DiagnosticExceptions
{
    private const string Key = "Reacao.Diagnostic";

    /// <summary>
    /// Diagnóstico da exceção. Exceções do motor sem código próprio devolvem um diagnóstico genérico pelo tipo
    /// (<c>ERRO_ARGUMENTO</c>, <c>ERRO_NAO_SUPORTADO</c>, <c>ERRO_CALCULO</c>, <c>ERRO</c>) com o texto da exceção.
    /// </summary>
    public static Diagnostic GetDiagnostic(this Exception exception) =>
        exception.Data[Key] as Diagnostic ?? new Diagnostic(
            exception switch
            {
                ArgumentException => "ERRO_ARGUMENTO",
                NotSupportedException => "ERRO_NAO_SUPORTADO",
                InvalidOperationException => "ERRO_CALCULO",
                _ => "ERRO",
            },
            exception.Message);

    /// <summary>Prende à exceção um diagnóstico com o código, as partes e o texto da própria exceção.</summary>
    public static TException With<TException>(this TException exception, string code, params DiagnosticPart[] parts)
        where TException : Exception
    {
        exception.Data[Key] = Diagnostic.Create(code, exception.Message, parts);
        return exception;
    }

    /// <summary>Prende à exceção um diagnóstico já montado.</summary>
    public static TException With<TException>(this TException exception, Diagnostic diagnostic)
        where TException : Exception
    {
        exception.Data[Key] = diagnostic;
        return exception;
    }
}
