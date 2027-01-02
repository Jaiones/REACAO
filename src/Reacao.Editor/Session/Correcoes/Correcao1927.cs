using Reacao.Connections.Design;
using Reacao.Core.Diagnostics;
using Reacao.Core.Model;

namespace Reacao.Editor.Session;

public static partial class SafetyFixes
{
    private static Fix Correcao1927 => new(1927, 73, m => m.Connections
            .Where(c => c is ShearPlateConnection or DoubleAngleConnection && BeamNotch.Of(m, c) is not null)
            .Select(c => new EntityRef(EntityKind.Node, c.Node)).Distinct(),
        "vigas secundárias cujas mesas batem nas da principal: verifique de novo e refaça as ligações que reprovarem (a ponta da viga, recortada na obra, era verificada com a seção inteira)");
}
