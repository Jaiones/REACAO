using Reacao.Connections.Model;
using Reacao.Core.Diagnostics;
using Reacao.Core.Model;

namespace Reacao.Editor.Session;

public static partial class SafetyFixes
{
    private static Fix Correcao9999 => new(9999, 74, m => m.Connections.OfType<GenericConnection>().Where(c => c.Template == nameof(PurlinTemplates.FlyBrace)).Select(c => new EntityRef(EntityKind.Node, c.Node)).Distinct(),
        "mãos-francesas da terça na tesoura: verifique de novo e refaça as ligações (a cantoneira saía só até o eixo da tesoura, menos da metade do comprimento, na verificação, no desenho e na lista de material)");
}
