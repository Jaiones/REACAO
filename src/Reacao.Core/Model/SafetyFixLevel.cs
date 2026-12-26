namespace Reacao.Core.Model;

/// <summary>
/// Nível das correções contra a segurança (ADR 0274): o nível N quer dizer "tem as N primeiras correções" da lista da
/// Interface B (defeitos que deixavam passar uma peça que não passa). O arquivo guarda o nível com que o projeto foi
/// conferido (<see cref="StructuralModel.SavedFixLevel"/>); abaixo do atual, a tela avisa o que refazer.
/// </summary>
public static class SafetyFixLevel
{
    /// <summary>Nível atual: 30 correções (#1029 ao #1322, depois #1319, as duas do #1348 e a das armaduras de laje nas direções das barras).</summary>
    public const int Current = 31;
}
