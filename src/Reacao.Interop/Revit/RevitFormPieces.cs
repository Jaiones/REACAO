namespace Reacao.Interop.Revit;

/// <summary>Lance de pilar: retângulo em planta e alturas do pé e do topo, tudo em metros.</summary>
public sealed record RevitColumnRun(RevitSheetArea Plan, double Bottom, double Top);

/// <summary>Contas da planta de forma que não dependem do Revit: que pilares nascem e morrem, e por onde passa o corte.</summary>
public static class RevitFormPieces
{
    /// <summary>
    /// Se <paramref name="above"/> segue <paramref name="below"/>. O de cima pode ter seção menor e eixo fora do eixo do de baixo, desde que
    /// as seções se sobreponham; entre um e outro cabe a altura da viga.
    /// </summary>
    public static bool Follows(RevitColumnRun above, RevitColumnRun below)
    {
        ArgumentNullException.ThrowIfNull(above);
        ArgumentNullException.ThrowIfNull(below);
        const double Beam = 1.0, Step = 0.1;
        return above.Top > below.Top + Step && above.Bottom < below.Top + Beam && above.Bottom > below.Bottom + Step && RevitSheetLayout.Touches(above.Plan, below.Plan, -0.01);
    }

    /// <summary>Se o lance nasce (não há outro embaixo) e se morre (não há outro em cima).</summary>
    public static (bool Born, bool Dies) Ends(RevitColumnRun column, IEnumerable<RevitColumnRun> others)
    {
        var line = others.ToList();
        return (!line.Exists(o => Follows(column, o)), !line.Exists(o => Follows(o, column)));
    }

    /// <summary>
    /// Posição do corte entre <paramref name="from"/> e <paramref name="to"/>: no meio do vão livre mais perto do centro, para não passar por
    /// dentro de uma viga nem de um pilar. Sem vão livre, o centro.
    /// </summary>
    /// <param name="blocked">Trechos ocupados por vigas paralelas ao corte e por pilares.</param>
    public static double CutAt(double from, double to, IEnumerable<(double From, double To)> blocked)
    {
        var (center, best, reached) = ((from + to) / 2, (double?)null, from);
        foreach (var (start, end) in blocked.OrderBy(b => b.From).Append((to, to)))
        {
            var middle = (reached + Math.Min(start, to)) / 2;
            if (Math.Min(start, to) - reached > 0.3 && (best is null || Math.Abs(middle - center) < Math.Abs(best.Value - center)))
                best = middle;
            reached = Math.Max(reached, end);
        }

        return best ?? center;
    }
}
