using Reacao.Catalogs.Slabs;
using Reacao.Core.Model;

namespace Reacao.Editor.Scene;

/// <summary>
/// Nervura, vigota, painel ou onda da chapa abaixo da capa: eixo na face de cima (<see cref="A"/> a <see cref="B"/>),
/// larguras em cima e embaixo e altura (m). <see cref="Up"/> aponta para cima, normal à laje.
/// </summary>
public sealed record SlabRib(Vec3 A, Vec3 B, Vec3 Up, double TopWidth, double BottomWidth, double Height)
{
    /// <summary>As seis faces, com os cantos no mundo.</summary>
    public IEnumerable<Vec3[]> Faces()
    {
        var side = Vec3.Cross(Up, (B - A).Normalized());
        Vec3[] Ring(Vec3 p) =>
        [
            p - side * (TopWidth / 2), p + side * (TopWidth / 2),
            p + side * (BottomWidth / 2) - Up * Height, p - side * (BottomWidth / 2) - Up * Height,
        ];
        var (a, b) = (Ring(A), Ring(B));
        yield return a;
        yield return b;
        for (var i = 0; i < 4; i++)
            yield return [a[i], a[(i + 1) % 4], b[(i + 1) % 4], b[i]];
    }
}

/// <summary>
/// Desenho da laje pelo tipo (pedido do João, 28/12: treliçada, nervurada, protendida etc. como no Eberick): camada
/// contínua, nervuras, regiões maciças, cabos e sentido. As nervuras ficam onde o modelo de análise as põe
/// (<c>AnalysisModel.Ribs</c>): a primeira a meio entre-eixo do contorno, paradas nas aberturas e regiões maciças.
/// </summary>
public sealed record SlabDrawing
{
    /// <summary>Altura total (m): nervura mais capa, ou a espessura.</summary>
    public required double Height { get; init; }

    /// <summary>Espessura da camada contínua (m): a capa quando há nervuras; senão, a altura.</summary>
    public required double Layer { get; init; }

    /// <summary>Do plano dos nós à face de cima.</summary>
    public required Vec3 ToTop { get; init; }

    public required Vec3 Up { get; init; }

    /// <summary>Sentidos em que a laje trabalha (unitários): um na unidirecional, dois nas demais.</summary>
    public required IReadOnlyList<Vec3> Directions { get; init; }

    public IReadOnlyList<SlabRib> Ribs { get; init; } = [];

    /// <summary>Regiões maciças e capitéis abaixo da camada contínua: contorno de cima e altura (m).</summary>
    public IReadOnlyList<(IReadOnlyList<Vec3> Outline, double Height)> Blocks { get; init; } = [];

    /// <summary>Traçado dos cabos de protensão, com as excentricidades.</summary>
    public IReadOnlyList<IReadOnlyList<Vec3>> Tendons { get; init; } = [];

    /// <summary>Faces das nervuras e das regiões maciças (a camada contínua é desenhada transparente pela vista).</summary>
    public IReadOnlyList<IReadOnlyList<Vec3>> Faces => _faces ??= [.. Ribs.SelectMany(r => r.Faces()), .. Blocks.SelectMany(b => Block(b.Outline, b.Height))];

    private IReadOnlyList<IReadOnlyList<Vec3>>? _faces;

    private IEnumerable<IReadOnlyList<Vec3>> Block(IReadOnlyList<Vec3> top, double height)
    {
        var bottom = top.Select(p => p - Up * height).ToList();
        yield return top;
        yield return bottom;
        for (var i = 0; i < top.Count; i++)
        {
            var j = (i + 1) % top.Count;
            yield return [top[i], top[j], bottom[j], bottom[i]];
        }
    }

    /// <summary>Folga desenhada entre os painéis alveolares (m), para a junta aparecer.</summary>
    private const double PanelJoint = 0.02;

    /// <summary>Limite de nervuras por direção: entre-eixo digitado errado não pode travar a tela.</summary>
    private const int MaxRibs = 2000;

    /// <summary>Desenho da laje, ou nulo na parede e no contorno sem área.</summary>
    public static SlabDrawing? Of(Plate plate)
    {
        if (plate.Kind != PlateKind.Slab || plate.Outline.Count < 3)
            return null;
        var normal = V(PlaneGeometry.Normal(plate.Outline));
        if (normal.Length < 0.5 || Math.Abs(normal.Z) < 1e-3)
            return null;
        var up = normal.Z < 0 ? -normal : normal;
        var system = plate.System;
        var (spacing, top, bottom, rib) = Section(system);
        var topping = system?.Topping ?? 0;
        var ribbed = spacing > 0 && top > 0 && bottom > 0 && top <= spacing && bottom <= spacing && rib > 0;
        var height = ribbed ? rib + topping : plate.Thickness;
        var middle = normal * (plate.Alignment switch { PlateAlignment.Top => -height / 2, PlateAlignment.Bottom => height / 2, _ => 0 });
        var toTop = middle + up * (height / 2);

        var guess = system?.Direction is { } d ? V(d) : V(plate.DesignAxes().X);
        var along = (guess - normal * Vec3.Dot(guess, normal)).Normalized();
        if (along.Length < 0.5)
            along = V(plate.DesignAxes().X);
        var directions = system?.IsOneWay == true ? new[] { along } : [along, Vec3.Cross(up, along)];

        var layer = ribbed ? topping : height;
        var regions = (plate.Regions ?? []).Where(r => r.Kind != SlabRegionKind.Recess && r.Outline.Count >= 3).ToList();
        var under = toTop - up * layer;
        var ribs = new List<SlabRib>();
        if (ribbed)
        {
            var outline = plate.Outline.Select(V).ToList();
            var holes = (plate.Openings ?? []).Concat(regions.Select(r => r.Outline)).Select(o => (IReadOnlyList<Vec3>)o.Select(V).ToList()).ToList();
            foreach (var axis in directions)
                foreach (var (a, b) in Lines(outline, holes, axis, up, spacing))
                    ribs.Add(new SlabRib(a + under, b + under, up, top, bottom, rib));
        }

        return new SlabDrawing
        {
            Height = height,
            Layer = layer,
            ToTop = toTop,
            Up = up,
            Directions = directions,
            Ribs = ribs,
            Blocks = regions.Where(r => r.Thickness > layer + 1e-6)
                .Select(r => ((IReadOnlyList<Vec3>)r.Outline.Select(p => V(p) + under).ToList(), r.Thickness!.Value - layer)).ToList(),
            Tendons = (plate.Tendons ?? []).Where(t => t.Path.Count >= 2)
                .Select(t => (IReadOnlyList<Vec3>)t.Path.Select((p, i) => V(p) + middle + normal * t.Eccentricities.ElementAtOrDefault(i)).ToList()).ToList(),
        };
    }

    private static Vec3 V(Vector3 v) => new(v.X, v.Y, v.Z);

    /// <summary>Entre-eixo, larguras em cima e embaixo e altura abaixo da capa (m); zeros quando o tipo não tem nervura ou falta dado.</summary>
    private static (double Spacing, double Top, double Bottom, double Height) Section(SlabSystem? system)
    {
        object? product = system?.Product is { Length: > 0 } name ? SlabCatalog.Embedded.Find(name) : null;
        return system switch
        {
            { Type: SlabType.HollowCore } when product is HollowCorePanel p => (p.Width / 1000, p.Width / 1000 - PanelJoint, p.Width / 1000 - PanelJoint, p.Height / 1000),
            // Onda da chapa cheia de concreto: mais larga em cima (passo menos a mesa superior) do que embaixo.
            { Type: SlabType.SteelDeck } when product is SteelDeck { Pitch: { } pitch, TopWidth: { } crest, RibBaseWidth: { } foot } deck =>
                (pitch / 1000, (pitch - crest) / 1000, (pitch - foot) / 1000, deck.RibHeight / 1000),
            { Type: SlabType.Ribbed or SlabType.Lattice or SlabType.PrecastJoist or SlabType.PrestressedJoist,
                RibSpacing: { } s, RibWidth: { } w, TotalHeight: { } h, Topping: { } c } => (s, w, w, h - c),
            _ => default,
        };
    }

    /// <summary>Eixos paralelos a <paramref name="along"/> a cada <paramref name="spacing"/>, dentro do contorno e fora dos furos.</summary>
    private static IEnumerable<(Vec3 A, Vec3 B)> Lines(IReadOnlyList<Vec3> outline, IReadOnlyList<IReadOnlyList<Vec3>> holes, Vec3 along, Vec3 up, double spacing)
    {
        var origin = outline[0];
        var across = Vec3.Cross(up, along);
        (double U, double V) Flat(Vec3 p) => (Vec3.Dot(p - origin, along), Vec3.Dot(p - origin, across));
        var shape = outline.Select(Flat).ToList();
        var cutouts = holes.Select(h => h.Select(Flat).ToList()).ToList();
        var (min, max) = (shape.Min(p => p.V), shape.Max(p => p.V));
        if ((max - min) / spacing > MaxRibs)
            yield break;
        for (var c = min + spacing / 2; c < max - 1e-6; c += spacing)
        {
            var cuts = cutouts.Append(shape).SelectMany(p => Crossings(p, c)).Order().ToList();
            for (var k = 0; k + 1 < cuts.Count; k++)
            {
                var middle = (cuts[k] + cuts[k + 1]) / 2;
                if (cuts[k + 1] - cuts[k] > 1e-6 && Inside(shape, middle, c) && !cutouts.Any(h => Inside(h, middle, c)))
                    yield return (origin + along * cuts[k] + across * c, origin + along * cuts[k + 1] + across * c);
            }
        }
    }

    /// <summary>Abscissas em que a reta V = <paramref name="v"/> corta o polígono (regra semiaberta: o vértice conta uma vez).</summary>
    private static IEnumerable<double> Crossings(List<(double U, double V)> polygon, double v)
    {
        for (var i = 0; i < polygon.Count; i++)
        {
            var (a, b) = (polygon[i], polygon[(i + 1) % polygon.Count]);
            if ((a.V > v) != (b.V > v))
                yield return a.U + (b.U - a.U) * (v - a.V) / (b.V - a.V);
        }
    }

    private static bool Inside(List<(double U, double V)> polygon, double u, double v) => Crossings(polygon, v).Count(x => x > u) % 2 == 1;
}
