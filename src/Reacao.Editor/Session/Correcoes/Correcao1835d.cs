using Reacao.Codes.Concrete;
using Reacao.Core.Diagnostics;
using Reacao.Core.Model;

namespace Reacao.Editor.Session;

public static partial class SafetyFixes
{
    private static Fix Correcao1835d => new(1835, 68, m => m.Plates.Where(p => ConcreteMemberDesigner.RibStirrup(p) > 0).Select(p => new EntityRef(EntityKind.Plate, p.Id)),
        "lajes nervuradas com entre-eixo grande, em que as nervuras são vigas no cortante: verifique de novo e refaça as barras e a lista de ferros (os estribos das nervuras só saíam como aviso, e a altura útil não os descontava)");
}
