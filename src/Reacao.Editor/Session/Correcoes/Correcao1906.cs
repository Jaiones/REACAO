using Reacao.Catalogs.Profiles;
using Reacao.Core.Diagnostics;
using Reacao.Core.Model;

namespace Reacao.Editor.Session;

public static partial class SafetyFixes
{
    private static Fix Correcao1906 => new(1906, 73, m => m.Members.Where(x => ConcreteSections.TryParse(x.Section.Name, out var p) && p!.Shape == ProfileShape.ConcreteL).Select(x => new EntityRef(EntityKind.Member, x.Id)),
        "pilares e vigas em L de concreto: calcule e verifique de novo (flexão nos eixos principais, flecha maior)");
}
