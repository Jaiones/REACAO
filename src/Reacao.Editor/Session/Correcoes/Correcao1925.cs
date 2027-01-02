using Reacao.Connections.Design;
using Reacao.Connections.Model;
using Reacao.Core.Diagnostics;
using Reacao.Core.Model;

namespace Reacao.Editor.Session;

public static partial class SafetyFixes
{
    private static Fix Correcao1925 => new(1925, 73, m =>
        {
            var tubes = m.Members.Where(x => BracingDesign.Section(x) is { Shape: BraceShape.RectangularTube }).Select(x => x.Id).ToHashSet();
            return m.Connections.OfType<GenericConnection>().Where(c => c.Template is nameof(PurlinTemplates.Cleat) or nameof(PurlinTemplates.Lap) && tubes.Contains(c.SupportingMember))
                .Select(c => new EntityRef(EntityKind.Node, c.Node)).Distinct();
        },
        "terças na chapa de apoio sobre banzo de tubo retangular: verifique de novo e refaça as ligações que reprovarem (a parede do tubo sob a chapa não era verificada)");
}
