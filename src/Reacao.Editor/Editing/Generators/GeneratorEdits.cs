using Reacao.Editor.Scene;

namespace Reacao.Editor.Editing;

/// <summary>
/// Geradores paramétricos (ADR 0094): montam geometria a partir de poucas medidas. Só geometria e apoios: nenhuma
/// carga nem dimensionamento. Reaproveitam <see cref="DrawEdits.AddMember"/>, então nós coincidentes são unidos.
/// Um arquivo por gerador nesta pasta (roteiro 5.2a); aqui fica só o que eles compartilham.
/// </summary>
public static partial class GeneratorEdits
{
    /// <summary>Uma linha de barra gerada: pontas e se é pilar (vertical) ou viga.</summary>
    public readonly record struct Line(Vec3 Start, Vec3 End, bool IsColumn);

    private static List<double> Cumulative(IReadOnlyList<double> lengths)
    {
        var result = new List<double>(lengths.Count + 1) { 0 };
        foreach (var v in lengths)
            result.Add(result[^1] + v);
        return result;
    }
}
