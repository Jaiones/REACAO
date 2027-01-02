using Reacao.Core.Diagnostics;
using Reacao.Core.Model;
using Reacao.Editor.Results;

namespace Reacao.Editor.Session;

public static partial class SafetyFixes
{
    private static Fix Correcao1874a => new(1874, 71, m => SlabChecks.ColumnsUnderBands(m).Select(id => new EntityRef(EntityKind.Member, id)),
        "pilares sob viga-faixa bem mais larga que eles: verifique a punção (não era feita nem avisada quando havia viga no nó)");
}
