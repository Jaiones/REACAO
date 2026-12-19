namespace Reacao.App.Commands;

// Ações do concreto (NBR 6118), em arquivo próprio para não esbarrar no fim do BuiltInCommands.cs.
public partial interface IShellActions
{
    /// <summary>Abre as verificações das barras de concreto (vigas e pilares) nas combinações calculadas.</summary>
    void OpenConcreteChecks() { }
}
