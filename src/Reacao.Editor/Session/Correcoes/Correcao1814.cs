using Reacao.Core.Diagnostics;
using Reacao.Core.Model;

namespace Reacao.Editor.Session;

public static partial class SafetyFixes
{
    private static Fix Correcao1814 => new(1814, 68, TriangleSlabs, "lajes malhadas com triângulos (lado inclinado, abertura, contorno não ortogonal) e cascas triangulares: calcule e verifique de novo (o elemento travava na laje fina, com momento no vão até 9 % abaixo e junto a canto reentrante até 30 % abaixo com malha de 0,5 m)");

    // Laje com abertura, ou de mais de quatro lados com algum fora das duas direções do primeiro: a malha tem triângulos.
    private static IEnumerable<EntityRef> TriangleSlabs(StructuralModel m) => m.Plates
        .Where(p => p.Kind == PlateKind.Slab && (p.Openings is { Count: > 0 } || p.Outline.Count > 4 && Skewed(p.Outline)))
        .Select(p => new EntityRef(EntityKind.Plate, p.Id))
        .Concat(m.Shells.Where(s => s.Nodes.Count == 3).Select(s => new EntityRef(EntityKind.Shell, s.Id)));

    private static bool Skewed(IReadOnlyList<Vector3> outline)
    {
        var x = (outline[1] - outline[0]).Normalized();
        return outline.Zip(outline.Skip(1).Append(outline[0]), (a, b) => b - a).Any(e => e.Length > 1e-6
            && Math.Abs(Vector3.Dot(e, x)) > 0.01 * e.Length && Math.Abs(Vector3.Dot(e, x)) < 0.99 * e.Length);
    }
}
