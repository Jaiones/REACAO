using Reacao.Connections.Model;

namespace Reacao.Editor.Session;

public static partial class SafetyFixes
{
    private static Fix Correcao9999 => new(9999, 74, m => Templated(m, nameof(ClassicTemplates.DoubleSidedEndPlate), nameof(ClassicTemplates.DoubleSidedClipAngles),
            nameof(ClassicTemplates.ThroughPlate), nameof(ClassicTemplates.MomentBeamToBeam)),
        "ligações com uma viga de cada lado do apoio: verifique de novo (os elementos finitos recebiam os esforços de uma viga só, e a do outro lado atendia sem conta)");
}
