using Reacao.Connections.Design;
using Reacao.Connections.Model;
using Reacao.Core.Diagnostics;
using Reacao.Core.Model;

namespace Reacao.Editor.Session;

public static partial class SafetyFixes
{
    private static Fix Correcao1923 => new(1923, 73, m =>
        {
            var tubes = m.Members.Where(x => BracingDesign.Section(x) is { Shape: BraceShape.CircularTube }).Select(x => x.Id).ToHashSet();
            return m.Connections.OfType<GenericConnection>().Where(c => c.Template is nameof(PurlinTemplates.Cleat) or nameof(PurlinTemplates.Lap) && tubes.Contains(c.SupportingMember))
                .Select(c => new EntityRef(EntityKind.Node, c.Node)).Distinct();
        },
        "terças na chapa de apoio sobre banzo de tubo circular: verifique de novo e refaça as ligações que reprovarem (a parede do tubo sob a chapa não era verificada)");
}
