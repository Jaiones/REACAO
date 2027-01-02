using Reacao.Core.Diagnostics;
using Reacao.Editor.Results;

namespace Reacao.Editor.Session;

public static partial class SafetyFixes
{
    private static Fix Correcao1958 => new(1958, 74, m => SlabChecks.SlabsAtFramedColumns(m).Select(id => new EntityRef(EntityKind.Plate, id)),
        "lajes maciças, ou com região maciça, em pilar com viga: verifique de novo (a punção da laje entre as vigas, no contorno a 2d do pilar, não era verificada nem avisada)");
}
