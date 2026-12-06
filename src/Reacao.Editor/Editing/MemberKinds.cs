using Reacao.Core.Model;

namespace Reacao.Editor.Editing;

/// <summary>
/// Tipos prontos de barra para a ferramenta Barra e o inspetor (item 1 da avaliação de 03/12, ADR 0027). Cada tipo é só
/// uma combinação de <see cref="MemberBehavior"/> e <see cref="AxialLimit"/>, que o núcleo já guarda e a análise
/// linear já considera (barras só tração ou só compressão saem da rigidez quando o esforço troca de sinal).
/// </summary>
public enum MemberKind
{
    /// <summary>Barra de pórtico, tração e compressão.</summary>
    Frame,

    /// <summary>Barra de treliça (rotulada), tração e compressão.</summary>
    Truss,

    /// <summary>Contraventamento: treliça que só trabalha à tração (diagonais em X, tirantes, cabos).</summary>
    Bracing,

    /// <summary>Escora: treliça que só trabalha à compressão.</summary>
    Strut,
}

public static class MemberKinds
{
    /// <summary>Tipo de análise que o tipo da barra pede ao lançar: contraventamento rotulado, tirante só à tração, o resto pórtico.</summary>
    public static MemberKind ForRole(MemberRole role) => role switch
    {
        MemberRole.Brace => MemberKind.Truss,
        MemberRole.Tie => MemberKind.Bracing,
        _ => MemberKind.Frame,
    };

    public static (MemberBehavior Behavior, AxialLimit Axial) Of(MemberKind kind) => kind switch
    {
        MemberKind.Truss => (MemberBehavior.Truss, AxialLimit.None),
        MemberKind.Bracing => (MemberBehavior.Truss, AxialLimit.TensionOnly),
        MemberKind.Strut => (MemberBehavior.Truss, AxialLimit.CompressionOnly),
        _ => (MemberBehavior.Frame, AxialLimit.None),
    };

    /// <summary>Tipo da barra, ou nulo para combinações sem nome (pórtico só tração, por exemplo).</summary>
    public static MemberKind? KindOf(Member m) => (m.Behavior, m.AxialLimit) switch
    {
        (MemberBehavior.Frame, AxialLimit.None) => MemberKind.Frame,
        (MemberBehavior.Truss, AxialLimit.None) => MemberKind.Truss,
        (MemberBehavior.Truss, AxialLimit.TensionOnly) => MemberKind.Bracing,
        (MemberBehavior.Truss, AxialLimit.CompressionOnly) => MemberKind.Strut,
        _ => null,
    };

    /// <summary>Troca o tipo das barras (comportamento e limite axial juntos, um passo do desfazer).</summary>
    public static EditCommand Set(IReadOnlyCollection<int> ids, MemberKind kind)
    {
        var (b, a) = Of(kind);
        return PropertyEdits.SetMembers(ids, new MemberChanges { Behavior = b, AxialLimit = a });
    }
}
