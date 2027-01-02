using Reacao.Codes.Concrete;
using Reacao.Core.Model;
using Reacao.Editor.Scene;

namespace Reacao.Editor.Results;

/// <summary>Laje do pavimento desenhado: a placa, as vigotas ou nervuras e as barras (as mesmas da lista de ferros).</summary>
public sealed record FloorSlab(Plate Plate, SlabDrawing? Drawing, IReadOnlyList<RebarPlacement> Bars)
{
    public int Id => Plate.Id;

    /// <summary>A barra fica na face de cima (negativa ou malha da capa)? O U da borda, que passa pelas duas, conta como de cima.</summary>
    public bool IsTop(RebarPlacement bar) => !IsCrossRib(bar) && bar.Points.Zip(bar.Points.Skip(1)).Where(s => Flat(s.First, s.Second) > 0.5)
        .Any(s => Vector3.Dot((s.First + s.Second) * 0.5 - Plate.Outline[0], Up) > 0);

    /// <summary>A barra é da malha da capa (N5 e N6 da nervurada e da vigota)? Ela cobre a laje toda e não é armadura negativa.</summary>
    public bool IsTopping(RebarPlacement bar) => Plate.System is { Type: SlabType.Ribbed or SlabType.Lattice or SlabType.PrecastJoist }
        && (bar.Mark.StartsWith("N5", StringComparison.Ordinal) || bar.Mark.StartsWith("N6", StringComparison.Ordinal));

    /// <summary>A barra é da nervura de travamento da treliçada (N7)? Ela corre de través às vigotas, embaixo e sob a capa.</summary>
    public bool IsCrossRib(RebarPlacement bar) => Plate.System is { Type: SlabType.Lattice } && bar.Mark.StartsWith("N7", StringComparison.Ordinal);

    private Vector3 Up => PlaneGeometry.Normal(Plate.Outline) is { Z: < 0 } n ? n * -1 : PlaneGeometry.Normal(Plate.Outline);

    // Quanto do trecho está no plano da laje (1) e não na espessura (0).
    private double Flat(Vector3 a, Vector3 b) => 1 - Math.Abs(Vector3.Dot((b - a).Normalized(), Up));
}

/// <summary>Pavimento em planta para a aba Lajes: as lajes de concreto do mesmo nível, as vigas e os pilares que chegam nele.</summary>
public sealed record SlabFloor(IReadOnlyList<FloorSlab> Slabs, IReadOnlyList<IReadOnlyList<Vector3>> Beams, IReadOnlyList<IReadOnlyList<Vector3>> Columns)
{
    /// <summary>Diferença de cota que ainda é o mesmo pavimento (laje rebaixada), m.</summary>
    private const double SameLevel = 0.30;

    public static SlabFloor Of(StructuralModel model, int plateId, Func<int, MemberRebars?> bars)
    {
        static double Level(Plate p) => p.Outline.Average(v => v.Z);
        var z = Level(model.Plates.First(p => p.Id == plateId));
        var slabs = model.Plates.Where(p => p.Kind == PlateKind.Slab && ConcreteMemberDesigner.IsConcrete(p.Material) && Math.Abs(Level(p) - z) < SameLevel)
            .OrderBy(p => p.Id).Select(p => new FloorSlab(p, SlabDrawing.Of(p), bars(p.Id)?.Bars ?? [])).ToList();

        var (beams, columns) = (new List<IReadOnlyList<Vector3>>(), new List<IReadOnlyList<Vector3>>());
        foreach (var m in model.Members)
        {
            if (m.Section.Bounds is not { } b || m.Length < 1e-6)
                continue;
            var (offS, offE) = m.Placement is { IsNeutral: false } p ? p.AxisOffsets(m, b) : (Vector3.Zero, Vector3.Zero);
            var (s, e) = (m.StartPoint + offS, m.EndPoint + offE);
            var axes = m.LocalAxes();
            Vector3 Axis(int i) => new(axes[i, 0], axes[i, 1], axes[i, 2]);
            var (low, high) = (Math.Min(m.StartPoint.Z, m.EndPoint.Z), Math.Max(m.StartPoint.Z, m.EndPoint.Z));
            if (Math.Abs(Axis(0).Z) > 0.9)
            {
                if (low < z + 0.05 && high > z - 0.05)
                    columns.Add([.. new[] { (b.YMin, b.ZMin), (b.YMax, b.ZMin), (b.YMax, b.ZMax), (b.YMin, b.ZMax) }.Select(c => s + Axis(1) * c.Item1 + Axis(2) * c.Item2)]);
            }
            else if (Math.Abs(low - z) < SameLevel && Math.Abs(high - z) < SameLevel)
                beams.Add([s + Axis(1) * b.YMin, e + Axis(1) * b.YMin, e + Axis(1) * b.YMax, s + Axis(1) * b.YMax]);
        }

        return new SlabFloor(slabs, beams, columns);
    }
}
