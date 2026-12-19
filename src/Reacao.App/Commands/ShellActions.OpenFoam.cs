namespace Reacao.App.Commands;

// Túnel virtual pelo OpenFOAM (F.6, ADR 0230), em arquivo próprio para não esbarrar no fim do BuiltInCommands.cs.
public partial interface IShellActions
{
    /// <summary>Abre a tela que gera o caso, roda no OpenFOAM do usuário e mostra o Cp por pano.</summary>
    void OpenOpenFoam() { }
}
