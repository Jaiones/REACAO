namespace Reacao.App.Commands;

// Troca pelo mais leve por grupo (Interface B), em arquivo próprio.
public partial interface IShellActions
{
    /// <summary>Propõe o perfil mais leve que atende para cada grupo de barras e aplica os grupos escolhidos.</summary>
    void OptimizeGroups() { }
}
