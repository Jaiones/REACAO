using Reacao.Core.Model;

namespace Reacao.Editor.Session;

public static partial class SafetyFixes
{
    private static Fix Correcao1922 => new(1922, 73, ContinuousConcreteBeams, "vigas de concreto em balanço que continuam outra viga: verifique de novo a flecha (o giro do apoio levava pouco da fissura da viga vizinha)");
}
