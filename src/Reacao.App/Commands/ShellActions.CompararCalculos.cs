namespace Reacao.App.Commands;

// Comparar o cálculo atual com o anterior (Interface B), em arquivo próprio.
public partial interface IShellActions
{
    /// <summary>Mostra lado a lado massa, maior deslocamento e maior aproveitamento do cálculo anterior e do atual.</summary>
    void CompareRuns() { }

    /// <summary>Compara o projeto aberto com outra revisão gravada: modelo e aproveitamento, na tela e no memorial.</summary>
    void CompareRevision() { }

    /// <summary>Folha de esforços da barra selecionada: diagramas, verificação e ligações das pontas.</summary>
    void OpenMemberSheet() { }
}
