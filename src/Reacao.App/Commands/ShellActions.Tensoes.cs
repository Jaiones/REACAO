namespace Reacao.App.Commands;

// Vista das tensões normais nas barras (Interface B), em arquivo próprio.
public partial interface IShellActions
{
    /// <summary>Pinta as barras pela tensão normal elástica do estado escolhido (liga e desliga).</summary>
    void ToggleStresses() { }
}
