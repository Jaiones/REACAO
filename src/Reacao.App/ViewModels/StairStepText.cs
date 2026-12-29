using Reacao.App.Localization;
using Reacao.Core.Model;
using Reacao.Editor.Editing;

namespace Reacao.App.ViewModels;

/// <summary>Aviso do degrau fora da fórmula de Blondel ou dos limites da NBR 9050, com o que resolve.</summary>
internal static class StairStepText
{
    /// <summary>Aviso de um lance; nulo quando o degrau atende.</summary>
    public static string? Warning(Localizer l, StairRun s)
    {
        if (StairStep.Ok(s.Riser, s.Tread))
            return null;
        string N(double v, string f = "0.0") => v.ToString(f, l.Culture);
        var text = Warning(l, s.Riser, s.Tread)!;
        if (StairStep.Suggest(s) is not { } fix)
            return text;
        var length = (fix.Risers - 1) * fix.Tread;
        return text + " " + l.Format(Math.Abs(length - s.Flight) < 0.005 ? "stairStep.fixRisers" : "stairStep.fixLength", fix.Risers,
            N((s.End.Z - s.Start.Z) / fix.Risers * 100), N(fix.Tread * 100), N(length, "0.00"), N(s.Flight, "0.00"));
    }

    /// <summary>Aviso das medidas pedidas no lançamento (m); nulo quando atendem.</summary>
    public static string? Warning(Localizer l, double riser, double tread) => StairStep.Ok(riser, tread) ? null
        : StairStep.BlondelOk(riser, tread) ? l["tool.stair.nbr9050"]
        : l.Format("stairStep.blondel", (StairStep.Blondel(riser, tread) * 100).ToString("0.0", l.Culture));
}
