namespace Reacao.App.Commands;

public partial interface IShellActions
{
    /// <summary>Abre a biblioteca de cargas, ou a conferência das cargas lançadas (ADR 0297).</summary>
    void OpenLoadLibrary(bool audit) { }
}
