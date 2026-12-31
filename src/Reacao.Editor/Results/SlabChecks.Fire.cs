using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Slabs;
using Reacao.Codes.Concrete.Detailing;
using Reacao.Codes.Concrete.Fire;
using Reacao.Core.Model;

namespace Reacao.Editor.Results;

/// <summary>
/// Laje em situação de incêndio pelo método tabular (ABNT NBR 15200:2024, 8.2.3). Maciça: altura contra a da função
/// corta-fogo; nervurada: a capa contra ela e a largura da nervura. Medidas em m; c1 é o do eixo das barras de baixo à face.
/// </summary>
/// <param name="Kind">Tabela usada, em português ("duas direções, ly/lx 1,30").</param>
/// <param name="RibWidth">Largura da nervura e a mínima; nulas na maciça.</param>
/// <param name="Error">Por que não foi verificada; nulo se foi.</param>
public sealed record SlabFireRow(int Plate, string Name, int Minutes, string Kind, double Height, double HeightNeeded, double? RibWidth, double? RibWidthNeeded,
    double C1, double C1Needed, string? Error)
{
    public double Utilization => Error is null ? Math.Max(Math.Max(HeightNeeded / Height, C1Needed / C1), (RibWidthNeeded ?? 0) / (RibWidth ?? 1)) : 0;

    public bool Ok => Error is null && Utilization <= 1 + 1e-9;
}

public static partial class SlabChecks
{
    /// <summary>
    /// Incêndio das lajes de concreto, com o TRRF do critério; vazio sem ele. A tabela sai da geometria: apoiada em pilares
    /// sem viga é lisa; com as bordas todas sobre viga ou parede, pelo ly/lx, e contínua quando uma borda maior tem laje do
    /// outro lado; o resto conta como armada em uma direção. O balanço tem a armadura em cima, longe do fogo.
    /// </summary>
    public static IReadOnlyList<SlabFireRow> Fire(StructuralModel document, IReadOnlyList<SlabFlexureRow> flexure, IReadOnlyList<RibbedSlabRow> ribbed) =>
        [.. document.Plates.Where(p => p.Kind == PlateKind.Slab && ConcreteMemberDesigner.IsConcrete(p.Material)).OrderBy(p => p.Id)
            .Select(p => Criteria(document, p) is { FireMinutes: { } minutes } criteria
                ? FireOf(document, p, criteria, minutes, flexure.FirstOrDefault(r => r.Plate == p.Id), ribbed.FirstOrDefault(r => r.Plate == p.Id)) : null)
            .OfType<SlabFireRow>()];

    private static SlabFireRow FireOf(StructuralModel document, Plate plate, ConcreteCriteria criteria, int minutes, SlabFlexureRow? flexure, RibbedSlabRow? ribbed)
    {
        var name = plate.Name ?? "";
        SlabFireRow Fail(string error) => new(plate.Id, name, minutes, "", 0, 0, null, null, 0, 0, error);
        var system = plate.System;
        if (system?.Type is SlabType.PrestressedJoist or SlabType.HollowCore or SlabType.SteelDeck)
            return Fail("Incêndio não verificado: laje de vigota protendida, alveolar ou de steel deck; confira pela tabela do fabricante.");
        if (ConcreteMemberDesigner.FckOf(plate.Material) is not { } fck || fck > 50)
            return Fail("Incêndio não verificado: concreto sem fck ou acima de C50, fora do alcance da NBR 15200.");
        var edges = FireEdges(document, plate);
        // Contínua só com vizinha ao longo de uma borda maior, a que recebe o momento do vão menor.
        var (axisX, axisY, _) = plate.DesignAxes();
        double Extent(Vector3 a) => plate.Outline.Max(p => Vector3.Dot(p, a)) - plate.Outline.Min(p => Vector3.Dot(p, a));
        var (lx, ly) = (Math.Min(Extent(axisX), Extent(axisY)), Math.Max(Extent(axisX), Extent(axisY)));
        var ratio = lx > 0 ? ly / lx : 1;
        var supported = edges.All(e => e.Supported);
        var continuous = edges.Any(e => e is { Supported: true, Continuous: true } && e.Length > lx * (1 - 1e-6) - 0.01);
        var cover = criteria.NominalCover(ConcreteKind.Reinforced, CoverElement.Slab);
        var h = plate.Thickness;
        // Com TRRF de 90 min ou mais, a tabela das contínuas e a das lisas só valem com a negativa até 0,3·ℓ mais ℓb (8.2.3 com 8.2.2);
        // senão, a contínua vai para a das simplesmente apoiadas e a lisa leva o c1 da armada em uma direção.
        bool LongNegatives(SlabLayer? top) => minutes < 90 || criteria.SlabNegativeReach * lx
            >= 0.3 * lx + Anchorage.Basic(top?.Diameter ?? 0.010, new ConcreteDesignParameters(fck)) - 1e-9;
        if (plate.Tendons is { Count: > 0 } tendons)
        {
            // c1 do eixo do cabo no ponto mais baixo, com 15 mm a mais que o da armadura passiva (8.2.1).
            var down = PlaneGeometry.Normal(plate.Outline).Z < 0 ? 1 : -1;
            var drop = tendons.SelectMany(t => t.Eccentricities).DefaultIfEmpty(0).Max(e => down * e);
            if (system is { Type: not SlabType.Solid })
                return Fail("Incêndio não verificado: laje nervurada com cabos de protensão.");
            var strands = Table(h / 2 - drop, LongNegatives(null), "cabos, ", FireDesign.StrandC1);
            // A armadura passiva gravada também precisa do c1 dela.
            var (px, py, _, _) = ConcreteMemberDesigner.SlabLayers(document, plate.Id);
            return (px ?? py) is { } passive && Table(cover + passive.Diameter / 2, LongNegatives(null), "", 0) is var mild && mild.Utilization > strands.Utilization ? mild : strands;
        }

        if (system is { Type: SlabType.Ribbed or SlabType.Lattice or SlabType.PrecastJoist })
        {
            if (ribbed is not { Error: null, D: > 0 } || SlabTypeDesign.MinimumWidth(system) is not { } bw || system is not { TotalHeight: { } total, Topping: { } hf })
                return Fail(ribbed?.Error ?? "Incêndio não verificado: nervurada sem os dados da nervura.");
            var rib = !system.TwoWay || !supported ? FireRib.OneWay : continuous ? FireRib.TwoWayContinuous : FireRib.TwoWay;
            var (width, ribC1, topping) = FireDesign.Rib(minutes, rib, bw);
            return new(plate.Id, name, minutes, rib switch { FireRib.OneWay => "nervurada em uma direção", FireRib.TwoWay => "nervurada em duas direções", _ => "nervurada contínua" },
                hf, topping, bw, width, total - ribbed.D, ribC1, null);
        }

        if (flexure is not { Error: null })
            return Fail(flexure?.Error ?? "Incêndio não verificado: laje sem resultados.");
        var (bx, by, tx, ty) = ConcreteMemberDesigner.SlabLayers(document, plate.Id, (flexure.AsBottomX, flexure.AsBottomY, flexure.AsTopX, flexure.AsTopY));
        if (CantileverLength(document, plate) is not null && (tx ?? ty) is not null)
            return Row("balanço, armadura em cima", FireSlab.OneWay, h - cover - new[] { tx?.Diameter ?? 0, ty?.Diameter ?? 0 }.Max() * 1.5);
        if ((bx ?? by) is not { } outer)
            return Fail("Incêndio não verificado: laje sem malha inferior adotada.");
        return Table(cover + outer.Diameter / 2, LongNegatives(new[] { tx, ty }.MaxBy(t => t?.Diameter ?? 0)), "", 0);

        SlabFireRow Table(double c1, bool negatives, string prefix, double extra)
        {
            var pt = System.Globalization.CultureInfo.GetCultureInfo("pt-BR");
            return OnColumns(document, plate) ? negatives ? Row(prefix + "lisa, sobre pilares", FireSlab.Flat, c1, extra)
                    : Row(prefix + "lisa, sobre pilares", FireSlab.OneWay, c1, extra) with { HeightNeeded = FireDesign.Slab(minutes, FireSlab.Flat, ratio).Height }
                : !supported ? Row(prefix + "uma direção (bordas sem apoio)", FireSlab.OneWay, c1, extra)
                : continuous && negatives ? Row(prefix + "contínua", FireSlab.Continuous, c1, extra)
                : Row(string.Create(pt, $"{prefix}{(ratio > 2 + 1e-9 ? "uma direção" : "duas direções")}, ly/lx {ratio:0.00}"), FireSlab.TwoWay, c1, extra);
        }

        SlabFireRow Row(string label, FireSlab kind, double axis, double extra = 0) =>
            FireDesign.Slab(minutes, kind, ratio) is var (height, need) ? new(plate.Id, name, minutes, label, h, height, null, null, axis, need + extra, null) : null!;
    }

    // Pilar que chega à laje sem viga no nó.
    private static bool OnColumns(StructuralModel document, Plate plate) =>
        document.Members.SelectMany(m => new[] { (Node: m.Start, Member: m), (Node: m.End, Member: m) }).ToLookup(x => x.Node, x => x.Member)
            .Any(g => g.All(m => IsColumn(document, m)) && g.Any(m => Math.Min(m.Start.Z, m.End.Z) < g.Key.Z - 1e-6) && OnPlane(plate, g.Key));

    // Bordas do contorno: apoiada quando vigas ou paredes cobrem 90 % dela; contínua quando outra laje, sem rótula, divide pelo menos metade.
    private static List<(double Length, bool Supported, bool Continuous)> FireEdges(StructuralModel document, Plate plate)
    {
        static Vector3 P(Node n) => new(n.X, n.Y, n.Z);
        static IEnumerable<(Vector3, Vector3)> Sides(Plate p) => p.Outline.Select((v, i) => (v, p.Outline[(i + 1) % p.Outline.Count]));
        var bearing = document.Members.Where(m => !IsColumn(document, m)).Select(m => (P(m.Start), P(m.End)))
            .Concat(document.Plates.Where(p => p.Kind == PlateKind.Wall).SelectMany(Sides)).ToList();
        var others = plate.Hinged ? [] : document.Plates.Where(p => p.Id != plate.Id && p.Kind == PlateKind.Slab && !p.Hinged).SelectMany(Sides).ToList();
        return [.. Sides(plate).Where(e => (e.Item2 - e.Item1).Length > 1e-6).Select(e =>
        {
            var (a, length) = (e.Item1, (e.Item2 - e.Item1).Length);
            var u = (e.Item2 - e.Item1).Normalized();
            // Comprimento da borda coberto pelos segmentos que estão sobre a reta dela, sem contar duas vezes.
            double Covered(IEnumerable<(Vector3 S, Vector3 E)> segments)
            {
                var (sum, reach) = (0.0, 0.0);
                foreach (var (from, to) in segments.Where(s => Off(s.S) < 0.02 && Off(s.E) < 0.02)
                    .Select(s => (Vector3.Dot(s.S - a, u), Vector3.Dot(s.E - a, u))).Select(s => (Math.Min(s.Item1, s.Item2), Math.Min(length, Math.Max(s.Item1, s.Item2)))).OrderBy(s => s.Item1))
                {
                    sum += Math.Max(0, to - Math.Max(from, reach));
                    reach = Math.Max(reach, to);
                }

                return sum;
            }

            double Off(Vector3 p) => (p - a - u * Vector3.Dot(p - a, u)).Length;
            return (length, Covered(bearing) >= 0.9 * length, Covered(others) >= 0.5 * length);
        })];
    }
}
