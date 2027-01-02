using Reacao.Core.Model;

namespace Reacao.Editor.Session;

public static partial class SafetyFixes
{
    // Saque, transporte e montagem da viga e do pilar (NBR 9062, 5.3.2), antes não verificados.
    private static Fix Correcao1875 => new(1875, 71, m => Members(m, x => Is(x, MaterialKind.PrecastConcrete)),
        "vigas e pilares pré-moldados: verifique de novo (saque, transporte e montagem)");
}
