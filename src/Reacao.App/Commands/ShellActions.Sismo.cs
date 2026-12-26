namespace Reacao.App.Commands;

// Tela de sismo (7.2d), em arquivo próprio para não esbarrar no fim do BuiltInCommands.cs.
public partial interface IShellActions
{
    void OpenSeismic() { }

    /// <summary>Carga de temperatura em barra: a ferramenta de carga em barra já com o tipo temperatura.</summary>
    void StartTemperatureLoad() { }
}
