namespace Reacao.App.Commands;

// Exemplos da aba Arquivo (pedido do João, 19/12: mostrar o que o programa faz), um por tipo de obra.
public partial interface IShellActions
{
    /// <summary>Exemplos embutidos: nome mostrado e arquivo.</summary>
    IReadOnlyList<(string Label, string File)> ExampleFiles => [];

    void OpenExampleFile(string file) { }
}
