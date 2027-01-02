using Reacao.Core.Diagnostics;
using Reacao.Core.Model;

namespace Reacao.Editor.Session;

public static partial class SafetyFixes
{
    private static Fix Correcao1999b => new(1999, 68,
        m => m.Connections.OfType<GenericConnection>().Where(c => m.Connections.Any(b => b.Node == c.Node && b.Id != c.Id && b.SupportingMember != 0 && b is not SpliceConnection && b.SupportedMember == c.SupportingMember)).Select(c => new EntityRef(EntityKind.Node, c.Node)).Distinct(),
        "vigas de aço com outra barra presa nelas junto ao apoio: verifique e gere de novo a ligação da viga (a componente vertical da diagonal presa na viga passa por ela e não era somada)");
}
