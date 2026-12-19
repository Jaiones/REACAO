using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Scene;

namespace Reacao.Editor.Editing;

public static partial class GeneratorEdits
{
    /// <summary>
    /// Linhas de um pórtico espacial (roteiro 5.2d): eixos a partir da origem com os vãos <paramref name="spansX"/> ao
    /// longo de X e <paramref name="spansY"/> ao longo de Y; pilares em cada cruzamento de eixos e pavimento, e vigas nas
    /// duas direções em cada nível acima da base. Medidas em m.
    /// </summary>
    public static IReadOnlyList<Line> SpaceFrameLines(Vec3 origin, IReadOnlyList<double> spansX, IReadOnlyList<double> spansY,
        IReadOnlyList<double> heights)
    {
        if (heights is null || heights.Count == 0)
            throw new ArgumentException("O pórtico precisa de pelo menos um pavimento.");
        Positive("Vãos e alturas precisam ser números positivos.", heights);
        var levels = Cumulative(heights);
        var lines = new List<Line>();
        for (var j = 0; j < heights.Count; j++)
        {
            foreach (var p in GridPoints(origin, spansX, spansY))
                lines.Add(new Line(p + new Vec3(0, 0, levels[j]), p + new Vec3(0, 0, levels[j + 1]), true));
            lines.AddRange(GridLines(origin + new Vec3(0, 0, levels[j + 1]), spansX, spansY));
        }

        return lines;
    }

    /// <summary>
    /// Linhas de uma grelha horizontal (roteiro 5.2d) no nível da origem: vigas ao longo de X e de Y em cada eixo, com os
    /// vãos dados. Medidas em m.
    /// </summary>
    public static IReadOnlyList<Line> GridLines(Vec3 origin, IReadOnlyList<double> spansX, IReadOnlyList<double> spansY)
    {
        var points = GridPoints(origin, spansX, spansY);
        var nx = spansX.Count + 1;
        // GridPoints vem eixo Y por eixo Y: o ponto (i, k) fica em k·nx + i.
        var lines = new List<Line>();
        for (var k = 0; k <= spansY.Count; k++)
            for (var i = 0; i < spansX.Count; i++)
                lines.Add(new Line(points[k * nx + i], points[k * nx + i + 1], false));
        for (var i = 0; i < nx; i++)
            for (var k = 0; k < spansY.Count; k++)
                lines.Add(new Line(points[k * nx + i], points[(k + 1) * nx + i], false));
        return lines;
    }

    /// <summary>Pontos do contorno da grelha (os eixos das pontas), onde vão os apoios.</summary>
    public static IReadOnlyList<Vec3> GridBoundary(Vec3 origin, IReadOnlyList<double> spansX, IReadOnlyList<double> spansY)
    {
        var (xs, ys) = (Cumulative(spansX), Cumulative(spansY));
        return GridPoints(origin, spansX, spansY)
            .Where(p => p.X == origin.X + xs[0] || p.X == origin.X + xs[^1] || p.Y == origin.Y + ys[0] || p.Y == origin.Y + ys[^1]).ToList();
    }

    /// <summary>Pórtico espacial: barras de <see cref="SpaceFrameLines"/>, pilares e vigas, e o apoio escolhido na base.</summary>
    public static EditCommand SpaceFrame(Vec3 origin, IReadOnlyList<double> spansX, IReadOnlyList<double> spansY, IReadOnlyList<double> heights,
        Section column, Section beam, Material material, SupportType baseSupport)
    {
        var lines = SpaceFrameLines(origin, spansX, spansY, heights);
        return Build("edit.generateSpaceFrame", lines, PlaneFrameBase(lines), column, beam, material, baseSupport);
    }

    /// <summary>Grelha: barras de <see cref="GridLines"/> como vigas e o apoio escolhido em todo o contorno.</summary>
    public static EditCommand Grid(Vec3 origin, IReadOnlyList<double> spansX, IReadOnlyList<double> spansY, Section beam, Material material,
        SupportType support) =>
        Build("edit.generateGrid", GridLines(origin, spansX, spansY), GridBoundary(origin, spansX, spansY), beam, beam, material, support);

    private static List<Vec3> GridPoints(Vec3 origin, IReadOnlyList<double> spansX, IReadOnlyList<double> spansY)
    {
        if (spansX is null || spansX.Count == 0 || spansY is null || spansY.Count == 0)
            throw new ArgumentException("Precisa de pelo menos um vão em X e um em Y.");
        Positive("Vãos e alturas precisam ser números positivos.", spansX.Concat(spansY));
        var (xs, ys) = (Cumulative(spansX), Cumulative(spansY));
        return ys.SelectMany(y => xs.Select(x => origin + new Vec3(x, y, 0))).ToList();
    }
}
