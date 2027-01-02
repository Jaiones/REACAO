using Reacao.Core.Diagnostics;
using Reacao.Core.Model;

namespace Reacao.Editor.Session;

public static partial class SafetyFixes
{
    private static Fix Correcao1834 => new(1834, 68, m => m.Foundations.Where(f => f.Pedestal(m).Height > 0).Select(f => new EntityRef(EntityKind.Node, f.Columns[0].Node)),
        "pilaretes de concreto sob pilar de aço: verifique de novo e refaça as barras (o momento nas duas direções junto com a normal, NBR 6118:2023, 17.2.2, e a cortante, 17.4.2.2, não eram verificados, e o desenho e a lista de ferros levavam sempre a armadura mínima)");
}
