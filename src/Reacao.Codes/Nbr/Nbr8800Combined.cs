using Reacao.Codes.Trail;
using static Reacao.Codes.Nbr.Nbr8800Compression;

namespace Reacao.Codes.Nbr;

/// <summary>Força axial combinada com momentos fletores pela NBR 8800:2024 (5.5.1.2). Unidades: kN e m.</summary>
public static class Nbr8800Combined
{
    /// <summary>
    /// Equação de interação: N/N_R + 8/9·(M_x/M_xR + M_y/M_yR) ≤ 1 quando N/N_R ≥ 0,2; senão
    /// N/(2N_R) + M_x/M_xR + M_y/M_yR ≤ 1. Os resistentes vêm de 5.2 ou 5.3 e de 5.4.
    /// </summary>
    /// <param name="axialForce">N_Sd, tração ou compressão (kN).</param>
    /// <param name="axialResistance">N_Rd do mesmo sentido (kN).</param>
    /// <param name="momentX">M_x,Sd (kN·m).</param>
    /// <param name="resistanceX">M_x,Rd (kN·m).</param>
    /// <param name="momentY">M_y,Sd (kN·m).</param>
    /// <param name="resistanceY">M_y,Rd (kN·m); pode ficar nulo quando M_y,Sd = 0.</param>
    public static CalcStep Interaction(double axialForce, double axialResistance, double momentX, double resistanceX, double momentY = 0, double? resistanceY = null)
    {
        var value = InteractionValue(axialForce, axialResistance, momentX, resistanceX, momentY, resistanceY, out var high);
        return new CalcStep
        {
            Id = "nbr8800.flexocompressao",
            // Os chamadores usam sinais diferentes para N (tração positiva na barra, compressão positiva no pilar misto): título neutro.
            Title = "Força axial e momentos fletores: interação",
            Formula = high ? "N_Sd/N_Rd + 8/9 · (M_x,Sd/M_x,Rd + M_y,Sd/M_y,Rd) ≤ 1,0" : "N_Sd/(2·N_Rd) + M_x,Sd/M_x,Rd + M_y,Sd/M_y,Rd ≤ 1,0",
            Symbols = new[]
            {
                S("N_Sd", axialForce, "kN", "solicitante"), S("N_Rd", axialResistance, "kN", "resistente (5.2 ou 5.3)"),
                S("M_x,Sd", momentX, "kN·m", "solicitante"), S("M_x,Rd", resistanceX, "kN·m", "resistente (5.4)"),
                S("M_y,Sd", momentY, "kN·m", "solicitante"), S("M_y,Rd", resistanceY ?? double.NaN, "kN·m", "resistente (5.4)"),
            },
            Value = value,
            Norm = Nbr8800.Ref(high ? "5.5.1.2-a" : "5.5.1.2-b"),
            Verdict = new TrailVerdict(value <= 1, value),
        };
    }

    /// <summary>O valor de <see cref="Interaction"/>, sem montar a trilha, para achar a pior de muitas seções.</summary>
    /// <param name="axialForce">N_Sd (kN).</param>
    /// <param name="axialResistance">N_Rd (kN).</param>
    /// <param name="momentX">M_x,Sd (kN·m).</param>
    /// <param name="resistanceX">M_x,Rd (kN·m).</param>
    /// <param name="momentY">M_y,Sd (kN·m).</param>
    /// <param name="resistanceY">M_y,Rd (kN·m).</param>
    /// <param name="high">Se vale a expressão de N_Sd/N_Rd ≥ 0,2.</param>
    public static double InteractionValue(double axialForce, double axialResistance, double momentX, double resistanceX, double momentY, double? resistanceY, out bool high)
    {
        Nbr8800.Positive(axialResistance, resistanceX);
        if (momentY != 0 && resistanceY is not > 0)
            throw new ArgumentException("Com M_y,Sd diferente de zero, informe M_y,Rd.");
        var n = Math.Abs(axialForce) / axialResistance;
        var m = Math.Abs(momentX) / resistanceX + (momentY == 0 ? 0 : Math.Abs(momentY) / resistanceY!.Value);
        high = n >= 0.2;
        return high ? n + 8.0 / 9.0 * m : n / 2 + m;
    }
}
