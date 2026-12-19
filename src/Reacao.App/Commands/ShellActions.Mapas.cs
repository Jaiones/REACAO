namespace Reacao.App.Commands;

// Mapas de cores das cascas (7.1c), em arquivo próprio para não esbarrar no fim do BuiltInCommands.cs.
public partial interface IShellActions
{
    /// <summary>Mostra o mapa da grandeza; nula alterna entre sem mapa e o deslocamento.</summary>
    void ShowShellMap(Reacao.Editor.Results.ShellMapQuantity? quantity) { }

    /// <summary>Itens do menu do botão Mapas, com o texto já traduzido.</summary>
    IReadOnlyList<(string Label, Action Run)> ShellMapMenu() => [];
}
