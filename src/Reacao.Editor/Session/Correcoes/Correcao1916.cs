using Reacao.Core.Model;

namespace Reacao.Editor.Session;

public static partial class SafetyFixes
{
    private static Fix Correcao1916 => new(1916, 73, m => m.Analysis.PDelta.Enabled || m.Analysis.Imperfection is not null ? Steel(m) : [],
        "estruturas de aço com P-Delta ou desaprumo: calcule de novo (na média e na grande deslocabilidade, as combinações últimas saíam com a rigidez integral, e não a 80 %, e o desaprumo subia os limites de 1,10 e 1,40 para 1,13 e 1,55)");
}
