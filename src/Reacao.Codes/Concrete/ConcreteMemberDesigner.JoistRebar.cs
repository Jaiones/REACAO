using Reacao.Catalogs.Slabs;
using Reacao.Codes.Concrete.Detailing;
using Reacao.Core.Model;

namespace Reacao.Codes.Concrete;

public sealed partial class ConcreteMemberDesigner
{
    /// <summary>Bitolas da barra adicional da vigota, m (até duas por vigota).</summary>
    private static readonly double[] JoistDiameters = [0.005, 0.0063, 0.008, 0.010, 0.0125, 0.016];

    /// <summary>Aço dos dois banzos inferiores da treliça do catálogo, m² e bitola em m; nulo sem treliça escolhida.</summary>
    public static (double Area, double Diameter)? JoistChord(Plate plate) =>
        plate.System is { Type: SlabType.Lattice, Product: { Length: > 0 } name } && SlabCatalog.Embedded.Find(name) is LatticeGirder g
            ? (g.BottomChordArea, g.BottomChord / 1000) : null;

    /// <summary>
    /// Armadura de cima construtiva da vigota biapoiada sobre a viga entre duas lajes, m²/m nos eixos da placa (só na direção das
    /// vigotas): a que resiste a 0,15 do momento máximo do vão (EN 15037-1, anexo D, item D.3, citada em M. O. Cunha, dissertação,
    /// EESC-USP, 2012, p. 40), com o mínimo de 0,9 cm²/m (NBR 6118, 20.1). Não entra na resistência: segura a fissura sobre a viga.
    /// O braço de cima é tomado igual ao de baixo. NaN = sem barra (<see cref="SlabLayers"/>; com zero sairia a camada mínima). Nula se a placa não é de vigota biapoiada.
    /// </summary>
    public static (double BottomX, double BottomY, double TopX, double TopY)? JoistCrackSteel(Plate plate, double asPerRib)
    {
        if (plate.System is not { Type: SlabType.Lattice or SlabType.PrecastJoist, PinnedRibs: true, RibSpacing: > 0 and var s } system)
            return null;
        var need = Math.Max(SecondaryMinimum, 0.15 * asPerRib / s);
        var alongX = AlongPlateX(plate, system);
        return (double.NaN, double.NaN, alongX || system.TwoWay ? need : double.NaN, !alongX || system.TwoWay ? need : double.NaN);
    }

    private static bool AlongPlateX(Plate plate, SlabSystem system) =>
        Math.Abs(Vector3.Dot(Frame(plate with { LocalAxisX = system.Direction ?? plate.LocalAxisX }).Ex, plate.DesignAxes().X)) > 0.707;

    /// <summary>
    /// Barras da laje treliçada ou de vigota armada, nas mesmas marcas de <see cref="RibbedRebars"/>: N1, a barra adicional da vigota
    /// (o que falta de <paramref name="asPerRib"/> depois dos banzos inferiores da treliça, contados com o fyd do CA-50); N3/N4, os
    /// negativos na direção das vigotas, quando o cálculo os dá (vigota contínua); na biapoiada, só o N3 construtivo sobre a viga entre
    /// duas lajes (<see cref="JoistCrackSteel"/>; a vizinha em <paramref name="neighbours"/> evita o N3 em dobro); N5/N6, a malha da capa (20.1: 0,9 cm²/m).
    /// As vigotas ficam a meio entre-eixo da borda, como no cálculo. Nulo se a placa não é desse tipo ou falta medida.
    /// shortcut: vigotas pelo retângulo envolvente, sem corte nas aberturas; trocar quando a paginação das vigotas estiver no modelo.
    /// </summary>
    public static MemberRebars? JoistRebars(StructuralModel model, int plateId, double asPerRib, double asTopPerRib,
        IReadOnlyDictionary<int, (double BottomX, double BottomY, double TopX, double TopY)>? neighbours = null)
    {
        if (model.Plates.FirstOrDefault(p => p.Id == plateId) is not { Kind: PlateKind.Slab } plate || !IsConcrete(plate.Material)
            || plate.System is not { Type: SlabType.Lattice or SlabType.PrecastJoist, RibSpacing: > 0 and var s, Topping: > 0 and var hf } system)
            return null;
        var criteria = ConcreteCriteria.ForSlab(model, plate);
        var cover = criteria.NominalCover(ConcreteKind.Reinforced, CoverElement.Slab);
        var h = plate.Thickness;
        // Mesmo eixo do desenho e da grelha das vigotas: a direção da laje ou, sem ela, o x da placa.
        var frame = Frame(plate with { LocalAxisX = system.Direction ?? plate.LocalAxisX });
        var (origin, ex, ey, ez) = frame;
        var rect = Rect(frame, plate.Outline);
        var list = new List<RebarPlacement>();

        void Add(string mark, double phi, bool alongX, double from, double to, double across, double z, int count, double spacing)
        {
            Vector3 G(double t) => origin + (alongX ? ex * t + ey * across : ex * across + ey * t) + ez * z;
            if (count > 0 && to > from)
                list.Add(new RebarPlacement(mark, RebarKind.Longitudinal, phi, [G(from), G(to)], 0, 0, BeamDetailing.MandrelDiameter(phi), count, spacing, alongX ? ey : ex));
        }

        if (asPerRib - (JoistChord(plate)?.Area ?? 0) is > 1e-9 and var extra)
        {
            var (phi, n) = JoistDiameters.Select(d => (Phi: d, N: Math.Max(1, (int)Math.Ceiling(extra / (Math.PI * d * d / 4) - 1e-9))))
                .Where(x => x.N <= 2).OrderBy(x => x.N * x.Phi * x.Phi).Append((Phi: JoistDiameters[^1], N: (int)Math.Ceiling(extra / (Math.PI * JoistDiameters[^1] * JoistDiameters[^1] / 4)))).First();
            var gap = Math.Max(0.02, phi) + phi;
            void Joists(bool alongX)
            {
                var (from, to, a0, a1) = alongX ? (rect.X0, rect.X1, rect.Y0, rect.Y1) : (rect.Y0, rect.Y1, rect.X0, rect.X1);
                var count = (int)Math.Ceiling((a1 - a0) / s - 0.5 - 1e-6);
                for (var k = 0; k < n; k++)
                    Add(alongX ? "N1" : "N2", phi, alongX, from - SlabDetailing.SupportExtension, to + SlabDetailing.SupportExtension,
                        a0 + s / 2 + (k - (n - 1) / 2.0) * gap, -h / 2 + cover + phi / 2, count, s);
            }

            Joists(true);
            if (system.TwoWay)
                Joists(false);
        }

        // Negativos como na maciça, só na direção das vigotas.
        var crack = asTopPerRib > 0 ? null : JoistCrackSteel(plate, asPerRib);
        if (asTopPerRib > 0 || crack is not null)
        {
            var alongPlateX = AlongPlateX(plate, system);
            var need = asTopPerRib / s;
            if (SlabRebars(model, plateId, crack ?? (0, 0, alongPlateX || system.TwoWay ? need : 0, !alongPlateX || system.TwoWay ? need : 0), null, neighbours) is { } top)
                list.AddRange(top.Bars.Where(b => IsNegative(b) && (crack is null || b.Mark.StartsWith("N3", StringComparison.Ordinal)) && (system.TwoWay || Run(b) is var (a, c) && Math.Abs(Vector3.Dot((c - a).Normalized(), ex)) > 0.707)));
        }

        if (ChooseLayer(criteria, SecondaryMinimum, hf, main: false) is { } mesh)
        {
            var (z, e) = (h / 2 - hf / 2, cover + mesh.Diameter / 2);
            int Count(double width) => (int)Math.Floor((width - 2 * e) / mesh.Spacing + 1e-9) + 1;
            Add("N5", mesh.Diameter, true, rect.X0 + cover, rect.X1 - cover, rect.Y0 + e, z, Count(rect.Y1 - rect.Y0), mesh.Spacing);
            Add("N6", mesh.Diameter, false, rect.Y0 + cover, rect.Y1 - cover, rect.X0 + e, z - mesh.Diameter, Count(rect.X1 - rect.X0), mesh.Spacing);
        }

        return new MemberRebars(plateId, cover, Distinct(list));
    }
}
