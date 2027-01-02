using Reacao.Core.Model;

namespace Reacao.Editor.Session;

public static partial class SafetyFixes
{
    private static Fix Correcao1837c => new(1837, 68, m => Templated(m, "TubePurlin"),
        "terças de tubo soldadas na mesa de viga I: verifique de novo a ligação (a solda contava a largura toda da mesa, e só a parte junto da alma leva força)");
}
