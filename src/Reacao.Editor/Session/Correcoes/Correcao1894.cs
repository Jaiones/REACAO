using Reacao.Core.Model;

namespace Reacao.Editor.Session;

public static partial class SafetyFixes
{
    // Torção no consolo (NBR 9062, 7.3.1.8) e cortante, fissuração e alça da peça solta (5.3.2 e 5.3.3).
    private static Fix Correcao1894 => new(1894, 72, m => Members(m, x => Is(x, MaterialKind.PrecastConcrete)),
        "vigas e pilares pré-moldados: verifique de novo (torção no consolo, cortante, fissuração e alça no içamento)");
}
