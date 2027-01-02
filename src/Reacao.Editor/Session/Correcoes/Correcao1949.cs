using Reacao.Connections.Design;
using Reacao.Connections.Model;
using Reacao.Core.Diagnostics;
using Reacao.Core.Model;

namespace Reacao.Editor.Session;

public static partial class SafetyFixes
{
    private static readonly HashSet<string> Square1949 = ["WeldedShearPlate", nameof(ClassicTemplates.ExtendedEndPlate), nameof(ClassicTemplates.WeldedBeam), nameof(ClassicTemplates.HaunchedKnee),
        nameof(ClassicTemplates.MomentFlangePlates), nameof(ClassicTemplates.MomentFlangeTees), nameof(ClassicTemplates.WebContinuity), nameof(ClassicTemplates.Tee), nameof(ClassicTemplates.SeatedAngle)];

    private static Fix Correcao1949 => new(1949, 74, m => m.Connections
            .Where(c => (c is ShearPlateConnection or DoubleAngleConnection or EndPlateConnection || c is GenericConnection { Template: { } t } && Square1949.Contains(t)) && BeamSkew.Of(m, c) is not null)
            .Select(c => new EntityRef(EntityKind.Node, c.Node)).Distinct(),
        "vigas esconsas em planta: refaça as ligações (a chapa era calculada como se a viga chegasse no esquadro, com a excentricidade dos parafusos menor que a real, e a ponta entrava no apoio)");
}
