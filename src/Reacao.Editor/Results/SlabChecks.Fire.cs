using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Fire;
using Reacao.Core.Model;

namespace Reacao.Editor.Results;

/// <summary>
/// Laje em situação de incêndio pelo método tabular (ABNT NBR 15200:2012, 8.2). Maciça: altura contra a da função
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
        if (plate.Tendons is { Count: > 0 } || system?.Type is SlabType.PrestressedJoist or SlabType.HollowCore or SlabType.SteelDeck)
            return Fail("Incêndio não verificado: laje protendida, alveolar ou de steel deck; confira pela tabela do fabricante ou pela NBR 15200.");
        var edges = FireEdges(document, plate);
        // Contínua só com vizinha ao longo de uma borda maior, a que recebe o momento do vão menor.
        var (axisX, axisY, _) = plate.DesignAxes();
        double Extent(Vector3 a) => plate.Outline.Max(p => Vector3.Dot(p, a)) - plate.Outline.Min(p => Vector3.Dot(p, a));
        var (lx, ly) = (Math.Min(Extent(axisX), Extent(axisY)), Math.Max(Extent(axisX), Extent(axisY)));
        var ratio = lx > 0 ? ly / lx : 1;
        var supported = edges.All(e => e.Supported);
        var continuous = edges.Any(e => e is { Supported: true, Continuous: true } && e.Length > lx * (1 - 1e-6) - 0.01);
        if (system is { Type: SlabType.Ribbed or SlabType.Lattice or SlabType.PrecastJoist })
        {
            if (ribbed is not { Error: null, D: > 0 } || system is not { RibWidth: { } bw, TotalHeight: { } total, Topping: { } hf })
                return Fail(ribbed?.Error ?? "Incêndio não verificado: nervurada sem os dados da nervura.");
            var rib = !system.TwoWay || !supported ? FireRib.OneWay : continuous ? FireRib.TwoWayContinuous : FireRib.TwoWay;
            var (width, ribC1, topping) = FireDesign.Rib(minutes, rib, bw);
            return new(plate.Id, name, minutes, rib switch { FireRib.OneWay => "nervurada em uma direção", FireRib.TwoWay => "nervurada em duas direções", _ => "nervurada contínua" },
                hf, topping, bw, width, total - ribbed.D, ribC1, null);
        }

        if (flexure is not { Error: null })
            return Fail(flexure?.Error ?? "Incêndio não verificado: laje sem resultados.");
        var (bx, by, tx, ty) = ConcreteMemberDesigner.SlabLayers(document, plate.Id, (flexure.AsBottomX, flexure.AsBottomY, flexure.AsTopX, flexure.AsTopY));
        var cover = criteria.NominalCover(ConcreteKind.Reinforced, CoverElement.Slab);
        var h = plate.Thickness;
        if (CantileverLength(document, plate) is not null && (tx ?? ty) is not null)
            return Row("balanço, armadura em cima", FireSlab.OneWay, h - cover - new[] { tx?.Diameter ?? 0, ty?.Diameter ?? 0 }.Max() * 1.5);
        if ((bx ?? by) is not { } outer)
            return Fail("Incêndio não verificado: laje sem malha inferior adotada.");
        var c1 = cover + outer.Diameter / 2;
        var pt = System.Globalization.CultureInfo.GetCultureInfo("pt-BR");
        return OnColumns(document, plate) ? Row("lisa, sobre pilares", FireSlab.Flat, c1)
            : !supported ? Row("uma direção (bordas sem apoio)", FireSlab.OneWay, c1)
            : continuous ? Row("contínua", FireSlab.Continuous, c1)
            : Row(string.Create(pt, $"{(ratio > 2 + 1e-9 ? "uma direção" : "duas direções")}, ly/lx {ratio:0.00}"), FireSlab.TwoWay, c1);

        SlabFireRow Row(string label, FireSlab kind, double axis) =>
            FireDesign.Slab(minutes, kind, ratio) is var (height, need) ? new(plate.Id, name, minutes, label, h, height, null, null, axis, need, null) : null!;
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
