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

    /// <summary>Cópias automáticas de uma sessão que não fechou bem, a mais nova primeiro.</summary>
    IReadOnlyList<string> RecoverableCopies => [];

    /// <summary>Abre uma cópia automática como projeto não salvo.</summary>
    void RecoverCopy(string path) { }

    /// <summary>Abre a cópia automática mais nova.</summary>
    void RecoverLastCopy() { }
}
