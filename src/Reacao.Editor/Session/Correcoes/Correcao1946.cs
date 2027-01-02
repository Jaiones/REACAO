using Reacao.Core.Diagnostics;
using Reacao.Core.Model;

namespace Reacao.Editor.Session;

public static partial class SafetyFixes
{
    private static Fix Correcao1946 => new(1946, 74, m => m.Connections.OfType<GenericConnection>().Where(c => c.Template == "Gusset").Select(c => new EntityRef(EntityKind.Node, c.Node)).Distinct(),
        "cartelas de contraventamento soldadas na alma do pilar ou da viga: verifique de novo e refaça as que reprovarem (a alma puxada ou empurrada fora do plano não era verificada)");
}
