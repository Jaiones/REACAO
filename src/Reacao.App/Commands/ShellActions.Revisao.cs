namespace Reacao.App.Commands;

// Revisão do modelo (a mesma lista do assistente), em arquivo próprio para não esbarrar nas outras frentes.
public partial interface IShellActions
{
    /// <summary>Abre a revisão do modelo: cargas sem destino, nós soltos, panos sem vento e verificações omitidas.</summary>
    void OpenModelReview() { }

    /// <summary>Abre "O que falta": as etapas do projeto, cada uma com o botão para a tela onde se faz.</summary>
    void OpenProjectSteps() { }
}
