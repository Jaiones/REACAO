using Reacao.Core.Diagnostics;
using Reacao.Core.Model;

namespace Reacao.Editor.Session;

public static partial class SafetyFixes
{
    private static Fix Correcao9999 => new(9999, 74, m => m.Connections.Where(c => c is ShearPlateConnection { Face: not SupportFace.ColumnFlange })
            .Select(c => new EntityRef(EntityKind.Node, c.Node)).Concat(Templated(m, "Brace", "Gusset")).Distinct(),
        "chapas de cisalhamento e cartelas soldadas na alma do apoio: verifique de novo (a compressão do próprio pilar não reduzia a resistência da alma à força normal das barras)");
}
