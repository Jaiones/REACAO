using Reacao.Connections.Design;
using Reacao.Core.Diagnostics;
using Reacao.Core.Model;

namespace Reacao.Editor.Session;

public static partial class SafetyFixes
{
    private static Fix Correcao1940 => new(1940, 74, m =>
        {
            var tubes = m.Members.Where(x => x.Design?.Role == MemberRole.Beam && BracingDesign.Section(x) is { Tube: true }).Select(x => x.Id).ToHashSet();
            var columns = m.Members.Where(x => x.Design?.Role == MemberRole.Column).Select(x => x.Id).ToHashSet();
            // Cartela no pilar, ou o pilar soldado na viga como se ela passasse pelo nó.
            return m.Connections.OfType<GenericConnection>()
                .Where(c => tubes.Contains(c.SupportedMember) && columns.Contains(c.SupportingMember) || c.Template == "TubeJoint" && tubes.Contains(c.SupportingMember) && columns.Contains(c.SupportedMember))
                .Select(c => new EntityRef(EntityKind.Node, c.Node)).Distinct();
        },
        "vigas e banzos de tubo rotulados em pilar: verifique de novo e refaça as ligações que reprovarem (a cortante e a parede do pilar sob a cartela não eram verificadas, e duas vigas em linha podiam sair soldadas ao topo do pilar como banzo contínuo)");
}
