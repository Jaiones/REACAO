using Reacao.Core.Model;

namespace Reacao.Editor.Session;

public static partial class SafetyFixes
{
    private static Fix Correcao1891b => new(1891, 71, m => Templated(m, "Brace", "Gusset"),
        "diagonais e escoras em cartela: verifique de novo (com cortante e momento na ponta, a cartela, o tubo nos rasgos e a solda do apoio não recebiam o momento)");
}
