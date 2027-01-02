using Reacao.Core.Model;

namespace Reacao.Editor.Session;

public static partial class SafetyFixes
{
    private static Fix Correcao1854a => new(1854, 68,
        m => Templated(m, "SeatedAngle", "StiffenedSeat", "SeatTee", "Tee", "WeldedBeam", "MomentFlangePlates", "MomentFlangeTees", "ExtendedEndPlate", "HaunchedKnee"),
        "ligações de viga no pilar por assento, tê ou rígidas com força pequena: verifique de novo (a força mínima de 45 kN não entrava nos elementos finitos)");
}
