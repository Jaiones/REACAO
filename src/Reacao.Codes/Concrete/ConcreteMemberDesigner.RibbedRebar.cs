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
    /// <param name="solidBottomPerMeter">Armadura de baixo da região maciça, m²/m (N9/N10, nas duas direções); 0 sem positivo nela.</param>
    public static MemberRebars? RibbedRebars(StructuralModel model, int plateId, double asPerRib, double asTopPerRib, double solidTopPerMeter = 0,
        IReadOnlyList<SlabMoment>? moments = null, IReadOnlyDictionary<int, (double BottomX, double BottomY, double TopX, double TopY)>? neighbours = null,
        double solidBottomPerMeter = 0)
    {
        if (model.Plates.FirstOrDefault(p => p.Id == plateId) is not { Kind: PlateKind.Slab } plate || !IsConcrete(plate.Material)
            || plate.System is not { Type: SlabType.Ribbed, RibSpacing: { } s, RibWidth: { } bw, Topping: { } hf } system || !(bw < s))
            return null;
        // Negativos como na maciça, com a área por nervura espalhada no entre-eixo.
        var top = asTopPerRib > 0 ? SlabRebars(model, plateId, (0, 0, asTopPerRib / s, asTopPerRib / s), moments, neighbours) : null;
        var criteria = ConcreteCriteria.ForSlabs(model);
        var cover = criteria.NominalCover(ConcreteKind.Reinforced, CoverElement.Slab);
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
        if (ChooseLayer(criteria, 0, hf, main: false) is { } mesh)
        {
            var z = h / 2 - hf / 2;
            var nx = (int)Math.Floor((rect.Y1 - rect.Y0 - 2 * cover) / mesh.Spacing + 1e-9) + 1;
            var ny = (int)Math.Floor((rect.X1 - rect.X0 - 2 * cover) / mesh.Spacing + 1e-9) + 1;
            list.Add(Bar("N5", mesh.Diameter, true, rect.X0 + cover, rect.X1 - cover, rect.Y0 + cover, z, nx, mesh.Spacing));
            list.Add(Bar("N6", mesh.Diameter, false, rect.Y0 + cover, rect.Y1 - cover, rect.X0 + cover, z - mesh.Diameter, ny, mesh.Spacing));
        }

        // Regiões maciças, nas duas direções: em cima (N7/N8), com gancho de 90° para baixo na ponta que fica na borda da laje
        // (sem ele a barra não ancorava até a face do pilar de borda: prédio de Paiva, 53,6 pedidos contra 35,9 kN·m/m), e
        // embaixo (N9/N10) com o positivo dentro da região.
        var layer = solidTopPerMeter > 0 ? SolidLayer(solidTopPerMeter, h) : null;
        var under = solidBottomPerMeter > 0 ? SolidLayer(solidBottomPerMeter, h) : null;
        foreach (var region in (plate.Regions ?? []).Where(r => r.Kind == SlabRegionKind.Solid))
        {
            var r = Rect(frame, region.Outline);
            void Pair(string mx, string my, SlabLayer l, double z, double step, bool hooks)
            {
                var nx = (int)Math.Floor((r.Y1 - r.Y0 - 2 * cover) / l.Spacing + 1e-9) + 1;
                var ny = (int)Math.Floor((r.X1 - r.X0 - 2 * cover) / l.Spacing + 1e-9) + 1;
                list.Add(Hooked(Bar(mx, l.Diameter, true, r.X0 + cover, r.X1 - cover, r.Y0 + cover, z, nx, l.Spacing), hooks && Math.Abs(r.X0 - rect.X0) < 0.02, hooks && Math.Abs(r.X1 - rect.X1) < 0.02, l.Diameter));
                list.Add(Hooked(Bar(my, l.Diameter, false, r.Y0 + cover, r.Y1 - cover, r.X0 + cover, z + step, ny, l.Spacing), hooks && Math.Abs(r.Y0 - rect.Y0) < 0.02, hooks && Math.Abs(r.Y1 - rect.Y1) < 0.02, l.Diameter));
            }

            if (layer is not null)
                Pair("N7", "N8", layer, h / 2 - cover - layer.Diameter / 2, -layer.Diameter, true);
            if (under is not null)
                Pair("N9", "N10", under, -h / 2 + cover + under.Diameter / 2, under.Diameter, false);
        }

        RebarPlacement Hooked(RebarPlacement bar, bool atStart, bool atEnd, double phi)
        {
            var leg = ez * (h - 2 * cover - phi);
            return bar with { Points = [.. atStart ? [bar.Points[0] - leg] : Array.Empty<Vector3>(), bar.Points[0], bar.Points[1], .. atEnd ? [bar.Points[1] - leg] : Array.Empty<Vector3>()] };
        }

        return new MemberRebars(plateId, cover, Distinct(list));
    }

    private static SlabLayer SolidLayer(double perMeter, double h) =>
        SlabDetailing.Choose(perMeter, h, main: true, [.. SlabDetailing.Standard, 0.020]) ?? new SlabLayer(0.020, 0.10);

    /// <summary>
    /// Armadura de cima da região maciça com gancho na borda (9.4.2.5): ℓb,nec = 0,7·ℓb·As,calc/As,ef cabe em <paramref name="room"/>
    /// (da ponta da barra à face de dentro do pilar de borda), aumentando As,ef; <c>Fits</c> falso quando nem o mínimo
    /// máx(0,3·ℓb; 10φ; 10 cm) cabe.
    /// </summary>
    public static (double PerMeter, bool Fits) HookedSolidTop(double required, double h, double room, ConcreteDesignParameters concrete)
    {
        // A bitola menor ancora em menos: a primeira que cabe no espaçamento com a área que ela mesma pede, como SolidLayer escolhe.
        (double Need, bool Fits) last = (required, false);
        foreach (var phi in SlabDetailing.Standard.Append(0.020))
        {
            var lb = Anchorage.Basic(phi, concrete);
            var need = Math.Max(required, 0.7 * lb * required / Math.Max(room, 1e-3));
            last = (need, room >= Math.Max(Math.Max(0.3 * lb, 10 * phi), 0.10) - 1e-9);
            if (last.Fits && SlabDetailing.Choose(need, h, main: true, [phi]) is not null)
                return last;
        }

        return last;
    }
}
