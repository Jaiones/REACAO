namespace Reacao.App.Commands;

// Exportar a verificação em planilha (Interface B), em arquivo próprio.
public partial interface IShellActions
{
    /// <summary>Grava a verificação por elemento em CSV: combinação, aproveitamento, verificação que governa e situação.</summary>
    void ExportChecks() { }
}
