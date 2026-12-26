using System.Globalization;
using Reacao.Codes.Design;
using Reacao.Codes.Nbr;
using Reacao.Codes.Trail;
using Reacao.Core.Model;
using Reacao.Editor.Editing;
using Reacao.Solver;

namespace Reacao.Editor.Results;

/// <summary>
/// Vibração de passarela pelo caminhar (NBR 8800:2024, Anexo I) sobre o cálculo modal: o modo vertical de menor frequência
/// (a maior fração de massa em Z, acima de X e de Y) dá f_0 e a massa modal, e <see cref="Nbr8800Vibration.Mode"/> compara a
/// aceleração de pico com o limite. Vale para o modelo com caso de multidão de passarela (classe de ψ "passarela").
/// </summary>
public static class WalkwayVibration
{
    /// <summary>Amortecimento padrão de passarela (estrutura sem acabamentos; AISC Design Guide 11, 2ª ed., 4.1).</summary>
    public const double DefaultDamping = 0.01;

    /// <summary>Aceleração-limite padrão de passarela externa, 5 % de g (AISC Design Guide 11, 2ª ed., Figura 2-1).</summary>
    public const double DefaultPeakLimit = 0.49;

    /// <summary>Passo da verificação, ou nulo sem caso de passarela ou sem modo vertical.</summary>
    public static CalcStep? Check(StructuralModel model, ModalResult modal)
    {
        if (!model.LoadCases.Any(c => c.PsiClass == GeneratorEdits.WalkwayPsiClass))
            return null;
        var mode = modal.Modes.FirstOrDefault(m => m.MassRatio[2] > 0.05 && m.MassRatio[2] >= m.MassRatio[0] && m.MassRatio[2] >= m.MassRatio[1]);
        var peak = mode?.Shape.Values.Max(u => Math.Abs(u.Uz)) ?? 0;
        if (mode is null || !(peak > 0))
            return null;
        double Option(string key, double fallback) => model.Members.Select(m => model.EffectiveDesignOptions(m).GetValueOrDefault(key))
            .Select(t => double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && v > 0 ? v : (double?)null)
            .FirstOrDefault(v => v is not null) ?? fallback;
        // Forma normalizada pela massa (t): com o maior deslocamento vertical igual a 1, M = 1/φ² em t.
        return Nbr8800Vibration.Mode(mode.Frequency, 1000 / (peak * peak),
            Option(VibrationKeys.Damping, DefaultDamping), Option(VibrationKeys.PeakLimit, DefaultPeakLimit));
    }

    /// <summary>
    /// Modo lateral (horizontal, perpendicular à maior extensão do modelo em planta) de menor frequência, com a maior fração
    /// de massa nessa direção: passo de <see cref="FootbridgeVibration.Lateral"/>, ou nulo sem caso de passarela ou sem modo.
    /// </summary>
    public static CalcStep? Lateral(StructuralModel model, ModalResult modal)
    {
        if (!model.LoadCases.Any(c => c.PsiClass == GeneratorEdits.WalkwayPsiClass) || model.Nodes.Count == 0)
            return null;
        var alongX = model.Nodes.Max(n => n.X) - model.Nodes.Min(n => n.X) >= model.Nodes.Max(n => n.Y) - model.Nodes.Min(n => n.Y);
        var (side, other) = alongX ? (1, 0) : (0, 1);
        var mode = modal.Modes.FirstOrDefault(m => m.MassRatio[side] > 0.05 && m.MassRatio[side] >= m.MassRatio[other] && m.MassRatio[side] >= m.MassRatio[2]);
        var peak = mode?.Shape.Values.Max(u => Math.Abs(alongX ? u.Uy : u.Ux)) ?? 0;
        if (mode is null || !(peak > 0))
            return null;
        var damping = model.Members.Select(m => model.EffectiveDesignOptions(m).GetValueOrDefault(VibrationKeys.Damping))
            .Select(t => double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && v > 0 ? v : (double?)null)
            .FirstOrDefault(v => v is not null) ?? DefaultDamping;
        return FootbridgeVibration.Lateral(mode.Frequency, 1000 / (peak * peak), damping);
    }
}
