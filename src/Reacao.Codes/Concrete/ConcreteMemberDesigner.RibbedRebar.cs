using Reacao.Codes.Concrete.Detailing;
using Reacao.Core.Model;

namespace Reacao.Codes.Concrete;

public sealed partial class ConcreteMemberDesigner
{
    /// <summary>Bitolas da nervura, m (até duas barras por nervura).</summary>
    private static readonly double[] RibDiameters = [0.008, 0.010, 0.0125, 0.016, 0.020];

    /// <summary>
    /// Barras da laje nervurada para o Revit, no mesmo arranjo de <see cref="SlabRebars"/> (eixos da placa com x na direção
    /// das nervuras, conjuntos com o entre-eixo como espaçamento):
    /// <list type="bullet">
    /// <item>N1/N2: barras de baixo das nervuras (N2 só na nervurada em duas direções, por cima da N1), uma ou duas por
    /// nervura, a menor bitola que cobre <paramref name="asPerRib"/>, 4 cm além do contorno (20.1). Nervuras no meio de
    /// cada entre-eixo a partir da borda.</item>
    /// <item>N3/N4: negativos de <see cref="SlabRebars"/> com <paramref name="asTopPerRib"/> por entre-eixo, na capa.</item>
    /// <item>N5/N6: malha da mesa no meio da capa, a mínima de distribuição da biblioteca (prática de projeto).</item>
    /// <item>N7/N8: superior de cada região maciça (<see cref="SlabRegionKind.Solid"/>) nas duas direções, com
    /// <paramref name="solidTopPerMeter"/>, do contorno da região.</item>
    /// </list>
    /// Nulo se a placa não é nervurada de concreto com entre-eixo, nervura, altura total e capa.
    /// shortcut: nervuras pelo retângulo envolvente e sem corte nas aberturas nem nas regiões maciças; trocar quando a grelha
    /// das nervuras da forma estiver no modelo.
    /// </summary>
    /// <param name="asPerRib">Armadura de baixo por nervura (RibbedSlabRow.AsPositive), m².</param>
    /// <param name="asTopPerRib">Armadura de cima por nervura sobre os apoios (RibbedSlabRow.AsNegative), m².</param>
    /// <param name="solidTopPerMeter">Armadura de cima da região maciça, m²/m; 0 sem região.</param>
    /// <param name="neighbours">As de cálculo das lajes vizinhas (como em <see cref="SlabRebars"/>): a borda comum fica com a maior.</param>
    public static MemberRebars? RibbedRebars(StructuralModel model, int plateId, double asPerRib, double asTopPerRib, double solidTopPerMeter = 0,
        IReadOnlyList<SlabMoment>? moments = null, IReadOnlyDictionary<int, (double BottomX, double BottomY, double TopX, double TopY)>? neighbours = null)
    {
        if (model.Plates.FirstOrDefault(p => p.Id == plateId) is not { Kind: PlateKind.Slab } plate || !IsConcrete(plate.Material)
            || plate.System is not { Type: SlabType.Ribbed, RibSpacing: { } s, RibWidth: { } bw, Topping: { } hf } system || !(bw < s))
            return null;
        // Negativos como na maciça, com a área por nervura espalhada no entre-eixo.
        var top = asTopPerRib > 0 ? SlabRebars(model, plateId, (0, 0, asTopPerRib / s, asTopPerRib / s), moments, neighbours) : null;
        var cover = top?.Cover ?? ConcreteCriteria.Default.NominalCover(ConcreteKind.Reinforced, CoverElement.Slab);
        var list = top is null ? [] : top.Bars.Where(b => b.Mark.StartsWith("N3", StringComparison.Ordinal) || b.Mark.StartsWith("N4", StringComparison.Ordinal)).ToList();

        // As nervuras seguem a direção da laje ou, sem ela, o eixo local da placa (como na verificação).
        var ribbed = plate with { LocalAxisX = system.Direction ?? plate.LocalAxisX ?? plate.Outline[1] - plate.Outline[0] };
        var frame = Frame(ribbed);
        var (origin, ex, ey, ez) = frame;
        Vector3 G(double x, double y, double z) => origin + ex * x + ey * y + ez * z;
        var rect = Rect(frame, plate.Outline);
        var h = plate.Thickness;

        RebarPlacement Bar(string mark, double phi, bool alongX, double from, double to, double across, double z, int count, double spacing)
        {
            IReadOnlyList<Vector3> points = alongX ? [G(from, across, z), G(to, across, z)] : [G(across, from, z), G(across, to, z)];
            return new RebarPlacement(mark, RebarKind.Longitudinal, phi, points, 0, 0, BeamDetailing.MandrelDiameter(phi), count, spacing,
                alongX ? ey : ex);
        }

        // Barras de baixo: uma ou duas por nervura, conjunto com uma barra em cada nervura.
        var (phi, n) = RibDiameters.Select(d => (d, (int)Math.Ceiling(asPerRib / (Math.PI * d * d / 4) - 1e-9))).FirstOrDefault(x => x.Item2 <= 2);
        if (phi == 0) (phi, n) = (RibDiameters[^1], 2);
        n = Math.Max(n, 1);
        var bottom = -h / 2 + cover;
        void Ribs(string mark, bool alongX, double z)
        {
            var (from, to, a0, a1) = alongX ? (rect.X0, rect.X1, rect.Y0, rect.Y1) : (rect.Y0, rect.Y1, rect.X0, rect.X1);
            var count = (int)Math.Floor((a1 - a0) / s + 1e-9);
            if (count < 1) return;
            var first = a0 + (a1 - a0 - (count - 1) * s) / 2;
            var offset = n == 1 ? 0 : bw / 2 - cover - phi / 2;
            foreach (var side in n == 1 ? [0.0] : new[] { -1.0, 1.0 })
                list.Add(Bar(mark, phi, alongX, from - SlabDetailing.SupportExtension, to + SlabDetailing.SupportExtension, first + side * offset, z, count, s));
        }

        Ribs("N1", true, bottom + phi / 2);
        if (system.TwoWay)
            Ribs("N2", false, bottom + 1.5 * phi);

        // Malha da mesa, no meio da capa.
        if (SlabDetailing.Choose(0, hf, main: false) is { } mesh)
        {
            var z = h / 2 - hf / 2;
            var nx = (int)Math.Floor((rect.Y1 - rect.Y0 - 2 * cover) / mesh.Spacing + 1e-9) + 1;
            var ny = (int)Math.Floor((rect.X1 - rect.X0 - 2 * cover) / mesh.Spacing + 1e-9) + 1;
            list.Add(Bar("N5", mesh.Diameter, true, rect.X0 + cover, rect.X1 - cover, rect.Y0 + cover, z, nx, mesh.Spacing));
            list.Add(Bar("N6", mesh.Diameter, false, rect.Y0 + cover, rect.Y1 - cover, rect.X0 + cover, z - mesh.Diameter, ny, mesh.Spacing));
        }

        // Superior das regiões maciças, nas duas direções.
        var layer = solidTopPerMeter > 0
            ? SlabDetailing.Choose(solidTopPerMeter, h, main: true, [.. SlabDetailing.Standard, 0.020]) ?? new SlabLayer(0.020, 0.10)
            : null;
        foreach (var region in (plate.Regions ?? []).Where(r => r.Kind == SlabRegionKind.Solid))
        {
            if (layer is null)
                break;
            var r = Rect(frame, region.Outline);
            var z = h / 2 - cover - layer.Diameter / 2;
            var nx = (int)Math.Floor((r.Y1 - r.Y0 - 2 * cover) / layer.Spacing + 1e-9) + 1;
            var ny = (int)Math.Floor((r.X1 - r.X0 - 2 * cover) / layer.Spacing + 1e-9) + 1;
            list.Add(Bar("N7", layer.Diameter, true, r.X0 + cover, r.X1 - cover, r.Y0 + cover, z, nx, layer.Spacing));
            list.Add(Bar("N8", layer.Diameter, false, r.Y0 + cover, r.Y1 - cover, r.X0 + cover, z - layer.Diameter, ny, layer.Spacing));
        }

        return new MemberRebars(plateId, cover, Distinct(list));
    }
}
