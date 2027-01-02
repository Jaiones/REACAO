using Reacao.Connections.Design;
using Reacao.Core.Diagnostics;
using Reacao.Core.Model;

namespace Reacao.Editor.Session;

public static partial class SafetyFixes
{
    private static Fix Correcao9999 => new(9999, 74, m => m.Connections.Where(c => BeamSlope.Of(m, c) is not null)
            .Select(c => new EntityRef(EntityKind.Node, c.Node)).Distinct(),
        "vigas inclinadas ligadas por chapa de cisalhamento: verifique de novo (o furo ficava mais longe da ponta da viga que o real, e a alma do apoio não contava a parcela vertical da normal)");
}
