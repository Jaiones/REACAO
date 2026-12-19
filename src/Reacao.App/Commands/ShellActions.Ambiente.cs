namespace Reacao.App.Commands;

// Ações do ambiente da máquina (5.4h), em arquivo próprio para não esbarrar no fim do BuiltInCommands.cs.
public partial interface IShellActions
{
    /// <summary>Projetos recentes, o mais recente primeiro.</summary>
    IReadOnlyList<string> RecentFiles => [];

    /// <summary>Abre um projeto da lista de recentes.</summary>
    void OpenRecent(string path) { }

    /// <summary>Reabre o projeto mais recente.</summary>
    void OpenLastProject() { }
}
