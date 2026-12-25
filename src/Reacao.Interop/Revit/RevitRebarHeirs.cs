namespace Reacao.Interop.Revit;

/// <summary>Barra que o Reação apagou do Revit ao receber um pacote.</summary>
/// <param name="At">Começo dela, em metros.</param>
/// <param name="Source">A barra do pacote que ela representava, se foi apagada para ser criada de novo; nula se o pacote não a usa mais.</param>
public sealed record RevitGoneRebar(string Mark, RevitPoint At, RevitRebar? Source);

/// <summary>Que barra nova fica no lugar de cada apagada, para refazer nela o detalhe de dobra e a etiqueta da folha.</summary>
public static class RevitRebarHeirs
{
    /// <returns>Para cada apagada, a posição da substituta em <paramref name="created"/>; nula se nenhuma nova é da mesma marca.</returns>
    public static IReadOnlyList<int?> Match(IReadOnlyList<RevitGoneRebar> gone, IReadOnlyList<RevitRebar> created)
    {
        ArgumentNullException.ThrowIfNull(gone);
        ArgumentNullException.ThrowIfNull(created);
        return gone.Select(g => created.Select((r, i) => (Rebar: r, Index: (int?)i))
            .Where(c => g.Source is null ? c.Rebar.Mark == g.Mark : ReferenceEquals(c.Rebar, g.Source))
            .OrderBy(c => c.Rebar.Points[0].DistanceTo(g.At)).Select(c => c.Index).FirstOrDefault()).ToList();
    }
}
