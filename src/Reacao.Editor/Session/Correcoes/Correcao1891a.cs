using Reacao.Core.Model;

namespace Reacao.Editor.Session;

public static partial class SafetyFixes
{
    private static Fix Correcao1891a => new(1891, 71, m => Templated(m, "TubeJoint", "Crossing", "TubeCap"),
        "nós de treliça em tubo, chapas de nó e montantes sobre pilar: verifique de novo (o momento da excentricidade no banzo, a seção da chapa de nó com a força excêntrica e a flexão da chapa de topo ficavam de fora)");
}
