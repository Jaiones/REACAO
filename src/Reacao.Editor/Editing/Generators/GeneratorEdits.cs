using Reacao.Core.Model;
using Reacao.Editor.Document;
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

    /// <summary>Barras de pilar e viga das linhas, num passo do desfazer, e o apoio escolhido nos pontos dados.</summary>
    private static EditCommand Build(string key, IReadOnlyList<Line> lines, IReadOnlyList<Vec3> supportPoints, Section column, Section beam,
        Material material, SupportType support) =>
        new(key, d =>
        {
            foreach (var l in lines)
                d = DrawEdits.AddMember(l.Start, l.End, l.IsColumn ? column : beam, material,
                    role: l.IsColumn ? MemberRole.Column : MemberRole.Beam).Apply(d);
            var nodes = supportPoints.Select(p => DrawEdits.NodeAt(d, p)!.Id).ToList();
            return DrawEdits.SetSupports(nodes, support).Apply(d);
        }, lines.Count);

    private static void Positive(string message, IEnumerable<double> values)
    {
        if (values.Any(v => !double.IsFinite(v) || v <= DrawEdits.MergeTolerance))
            throw new ArgumentException(message);
    }

    private static List<double> Cumulative(IReadOnlyList<double> lengths)
    {
        var result = new List<double>(lengths.Count + 1) { 0 };
        foreach (var v in lengths)
            result.Add(result[^1] + v);
        return result;
    }
}
