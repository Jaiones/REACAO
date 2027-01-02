using Reacao.Core.Diagnostics;
using Reacao.Core.Model;

namespace Reacao.Editor.Session;

public static partial class SafetyFixes
{
    private static Fix Correcao1908 => new(1908, 73, m => m.Members.Where(x => x.Section.Profile is { Connection: "Welded", Arrangement: "DoubleBox" or "DoubleI" or "DoubleTee" or "SidePlates" })
            .Select(x => new EntityRef(EntityKind.Member, x.Id)),
        "barras de dois perfis com solda contínua (caixão, dois U em I, dupla cantoneira) e I com chapas laterais: verifique de novo (a solda entre as peças ficava de fora da cortante e, no caixão, da torção)");
}
