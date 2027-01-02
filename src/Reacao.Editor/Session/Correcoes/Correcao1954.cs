using Reacao.Core.Diagnostics;
using Reacao.Core.Model;

namespace Reacao.Editor.Session;

public static partial class SafetyFixes
{
    private static Fix Correcao1954 => new(1954, 74, m => m.Connections.OfType<GenericConnection>()
            .Where(c => c.Template == "TubeJoint" && (c.OtherMembers ?? []).Append(c.SupportedMember).Any(i => m.Members.FirstOrDefault(b => b.Id == i)?.Design?.Role is MemberRole.Beam or MemberRole.Column))
            .Select(c => new EntityRef(EntityKind.Node, c.Node)).Distinct(),
        "vigas de tubo soldadas em outro tubo: verifique de novo (a cortante e o momento da ponta não entravam na conta, e a viga rotulada atendia com zero)");
}
