using Reacao.Core.Diagnostics;
using Reacao.Core.Model;

namespace Reacao.Editor.Session;

public static partial class SafetyFixes
{
    private static Fix Correcao1839 => new(1839, 68, SidewaysLevers, "sapatas de divisa com a viga alavanca indo a um pilar ao longo da própria divisa: troque o pilar da viga alavanca por um para dentro da planta e verifique de novo (a janela de Fundações escolhia o pilar mais perto, muitas vezes o vizinho na mesma divisa, e a sapata ficava excêntrica de lado, ainda passando da divisa)");

    // Sapata de divisa cuja viga alavanca faz mais de 45° com a excentricidade (que aponta para dentro da planta).
    private static IEnumerable<EntityRef> SidewaysLevers(StructuralModel m) => m.Foundations
        .Where(f => f is { Kind: FoundationKind.EdgeFooting, LeverNode: int lever } && f.OffsetX * f.OffsetX + f.OffsetY * f.OffsetY > 1e-6
            && m.FindNode(f.Columns[0].Node) is { } a && m.FindNode(lever) is { } b
            && (b.X - a.X, b.Y - a.Y) is var (dx, dy) && dx * f.OffsetX + dy * f.OffsetY < Math.Sqrt((dx * dx + dy * dy) * (f.OffsetX * f.OffsetX + f.OffsetY * f.OffsetY)) * Math.Sqrt(0.5))
        .Select(f => new EntityRef(EntityKind.Node, f.Columns[0].Node));
}
