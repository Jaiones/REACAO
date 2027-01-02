using Reacao.Core.Diagnostics;
using Reacao.Core.Model;

namespace Reacao.Editor.Session;

public static partial class SafetyFixes
{
    private static Fix Correcao1883b => new(1883, 71,
        m => m.Connections.OfType<SpliceConnection>().Select(c => new EntityRef(EntityKind.Node, c.Node)).Distinct(),
        "emendas parafusadas de viga: verifique de novo (a área líquida da tala da mesa não era limitada a 0,85·A_g)");
}
