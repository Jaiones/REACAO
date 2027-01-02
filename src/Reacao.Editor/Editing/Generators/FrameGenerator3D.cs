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

    /// <summary>
    /// Panos de carga do prédio: um por vão em cada piso e na cobertura (cargas de área sobre as vigas) e um por vão e
    /// pavimento nas quatro fachadas (o vento). Cada pano apoia nas vigas e pilares do seu vão. Os pisos internos vêm
    /// primeiro; o vento fica só com a cobertura e as fachadas (WindEdits.EnvelopePanels). Medidas em m.
    /// </summary>
    public static IReadOnlyList<IReadOnlyList<Vec3>> SpaceFramePanels(Vec3 origin, IReadOnlyList<double> spansX, IReadOnlyList<double> spansY,
        IReadOnlyList<double> heights)
    {
        SpaceFrameLines(origin, spansX, spansY, heights); // mesma validação das barras
        var (xs, ys, zs) = (Cumulative(spansX), Cumulative(spansY), Cumulative(heights));
        Vec3 P(double x, double y, double z) => origin + new Vec3(x, y, z);
        var panels = new List<IReadOnlyList<Vec3>>();
        for (var k = 1; k < zs.Count; k++)
            for (var j = 0; j < spansY.Count; j++)
                for (var i = 0; i < spansX.Count; i++)
                    panels.Add([P(xs[i], ys[j], zs[k]), P(xs[i + 1], ys[j], zs[k]), P(xs[i + 1], ys[j + 1], zs[k]), P(xs[i], ys[j + 1], zs[k])]);
        for (var k = 0; k < heights.Count; k++)
        {
            var (z0, z1) = (zs[k], zs[k + 1]);
            foreach (var y in new[] { ys[0], ys[^1] })
                for (var i = 0; i < spansX.Count; i++)
                    panels.Add([P(xs[i], y, z0), P(xs[i + 1], y, z0), P(xs[i + 1], y, z1), P(xs[i], y, z1)]);
            foreach (var x in new[] { xs[0], xs[^1] })
                for (var j = 0; j < spansY.Count; j++)
                    panels.Add([P(x, ys[j], z0), P(x, ys[j + 1], z0), P(x, ys[j + 1], z1), P(x, ys[j], z1)]);
        }

        return panels;
    }

    /// <summary>
    /// Pórtico espacial: barras de <see cref="SpaceFrameLines"/>, pilares e vigas, e o apoio escolhido na base; com
    /// <paramref name="loadPanels"/>, também os panos de <see cref="SpaceFramePanels"/>.
    /// </summary>
    public static EditCommand SpaceFrame(Vec3 origin, IReadOnlyList<double> spansX, IReadOnlyList<double> spansY, IReadOnlyList<double> heights,
        Section column, Section beam, Material material, SupportType baseSupport, bool loadPanels = false)
    {
        var lines = SpaceFrameLines(origin, spansX, spansY, heights);
        var frame = Build("edit.generateSpaceFrame", lines, PlaneFrameBase(lines), column, beam, material, baseSupport);
        // Eixo forte dos pilares contra o vento na fachada maior: no giro 0 ele resiste em X, e o prédio mais longo em X
        // recebe o vento maior em Y. Na galeria (26 × 10 m, dois pavimentos, V0 30 m/s) o deslocamento entre pavimentos ia a
        // 315 % com os pilares W 200 x 26,6 de eixo forte em X e fica abaixo de 100 % com eles girados.
        var build = spansX.Sum() > spansY.Sum() + 1e-9
            ? frame with
            {
                Apply = d =>
                {
                    var before = d.Members.Keys.ToHashSet();
                    d = frame.Apply(d);
                    foreach (var m in d.Members.Values.Where(m => !before.Contains(m.Id) && m.Design?.Role == MemberRole.Column).ToList())
                        d = d with { Members = d.Members.SetItem(m.Id, m.With(rollAngle: m.RollAngle + Math.PI / 2)) };
                    return d;
                },
            }
            : frame;
        if (!loadPanels)
            return build;
        var panels = SpaceFramePanels(origin, spansX, spansY, heights);
        return build with
        {
            Apply = d =>
            {
                d = build.Apply(d);
                var ids = new List<int>();
                foreach (var outline in panels)
                {
                    var before = d.LoadPanels.Keys.ToHashSet();
                    d = PanelEdits.Add(outline, PanelDistribution.TwoWay, null, null, 0).Apply(d);
                    ids.AddRange(d.LoadPanels.Keys.Where(k => !before.Contains(k)));
                }

                // O vento só age no envelope: a tela do vento tira os pisos internos (WindEdits.EnvelopePanels). Sem
                // V0 o vento não é gravado aqui: WindSettings com V0 nulo não abre de novo.
                return d.Wind is { } wind ? d with { Wind = wind with { Panels = WindEdits.EnvelopePanels(d) } } : d;
            },
        };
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
