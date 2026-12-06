using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Scene;

namespace Reacao.Editor.Editing;

/// <summary>
/// Geradores paramétricos (ADR 0094): montam geometria a partir de poucas medidas. Só geometria e apoios: nenhuma
/// carga nem dimensionamento. Reaproveitam <see cref="DrawEdits.AddMember"/>, então nós coincidentes são unidos.
/// </summary>
public static class GeneratorEdits
{
    /// <summary>Limite de barras por gerador, contra pedidos grandes demais.</summary>
    public const int MaxMembers = 1000;

    /// <summary>Uma linha de barra gerada: pontas e se é pilar (vertical) ou viga.</summary>
    public readonly record struct Line(Vec3 Start, Vec3 End, bool IsColumn);

    /// <summary>
    /// Linhas de um pórtico plano com vários vãos e pavimentos, no plano vertical que passa pela origem, ao longo de X
    /// (ou de Y). Pilares em cada eixo e pavimento; vigas em cada nível acima da base. Medidas em m.
    /// </summary>
    public static IReadOnlyList<Line> PlaneFrameLines(Vec3 origin, IReadOnlyList<double> spans, IReadOnlyList<double> heights, bool alongY = false)
    {
        if (spans is null || spans.Count == 0 || heights is null || heights.Count == 0)
            throw new ArgumentException("O pórtico precisa de pelo menos um vão e um pavimento.");
        if (spans.Concat(heights).Any(v => !double.IsFinite(v) || v <= DrawEdits.MergeTolerance))
            throw new ArgumentException("Vãos e alturas precisam ser números positivos.");
        var count = (spans.Count + 1) * heights.Count + spans.Count * heights.Count;
        if (count > MaxMembers)
            throw new ArgumentException($"O pórtico teria {count} barras; o limite é {MaxMembers}.");

        var axes = Cumulative(spans);
        var levels = Cumulative(heights);
        Vec3 At(int axis, int level) => alongY
            ? new Vec3(origin.X, origin.Y + axes[axis], origin.Z + levels[level])
            : new Vec3(origin.X + axes[axis], origin.Y, origin.Z + levels[level]);

        var lines = new List<Line>(count);
        for (var j = 0; j < heights.Count; j++)
        {
            for (var k = 0; k < axes.Count; k++)
                lines.Add(new Line(At(k, j), At(k, j + 1), true));
            for (var k = 0; k < spans.Count; k++)
                lines.Add(new Line(At(k, j + 1), At(k + 1, j + 1), false));
        }

        return lines;
    }

    /// <summary>Pontos da base do pórtico (um por eixo), onde vão os apoios.</summary>
    public static IReadOnlyList<Vec3> PlaneFrameBase(IReadOnlyList<Line> lines) =>
        lines.Where(l => l.IsColumn).Select(l => l.Start).GroupBy(p => (p.X, p.Y)).Select(g => g.MinBy(p => p.Z)).ToList();

    /// <summary>Pórtico plano: barras de <see cref="PlaneFrameLines"/> e o apoio escolhido nos nós da base.</summary>
    public static EditCommand PlaneFrame(Vec3 origin, IReadOnlyList<double> spans, IReadOnlyList<double> heights, bool alongY,
        Section column, Section beam, Material material, SupportType baseSupport)
    {
        var lines = PlaneFrameLines(origin, spans, heights, alongY);
        return new EditCommand("edit.generateFrame", d =>
        {
            foreach (var l in lines)
                d = DrawEdits.AddMember(l.Start, l.End, l.IsColumn ? column : beam, material).Apply(d);
            var baseNodes = PlaneFrameBase(lines).Select(p => DrawEdits.NodeAt(d, p)!.Id).ToList();
            return DrawEdits.SetSupports(baseNodes, baseSupport).Apply(d);
        }, lines.Count);
    }

    private static List<double> Cumulative(IReadOnlyList<double> lengths)
    {
        var result = new List<double>(lengths.Count + 1) { 0 };
        foreach (var v in lengths)
            result.Add(result[^1] + v);
        return result;
    }
}
