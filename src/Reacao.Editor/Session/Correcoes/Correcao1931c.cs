using Reacao.Core.Diagnostics;
using Reacao.Core.Model;

namespace Reacao.Editor.Session;

public static partial class SafetyFixes
{
    private static Fix Correcao1931c => new(1931, 74, m => m.Plates.Where(p => p.System is { Type: SlabType.Ribbed or SlabType.Lattice, IsOneWay: false } && Results.SlabChecks.CutRibs(m, p) > 0)
            .Select(p => new EntityRef(EntityKind.Plate, p.Id)),
        "lajes nervuradas em duas direções com abertura sem viga nem região maciça na borda: confira a nervura de borda da abertura (ela não é dimensionada, e isso não era avisado)");
}
