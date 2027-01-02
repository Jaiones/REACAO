using Reacao.Core.Diagnostics;
using Reacao.Core.Model;
using Reacao.Editor.Results;

namespace Reacao.Editor.Session;

public static partial class SafetyFixes
{
    private static Fix Correcao1828a => new(1828, 68,
        m => HiddenCollectors.Lines(m).SelectMany(l => l.Beams).Where(x => x.Material.Kind is MaterialKind.Steel or MaterialKind.Unspecified).DistinctBy(x => x.Id).Select(x => new EntityRef(EntityKind.Member, x.Id)),
        "vigas de aço das linhas contraventadas, com diafragma rígido: verifique de novo, com as ligações delas (a força que a viga leva do piso ao contraventamento ficava escondida pelo diafragma; chega a 245 kN num prédio de 6 pavimentos)");
}
