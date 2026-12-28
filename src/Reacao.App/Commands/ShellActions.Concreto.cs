namespace Reacao.App.Commands;

// Ações do concreto (NBR 6118), em arquivo próprio para não esbarrar no fim do BuiltInCommands.cs.
public partial interface IShellActions
{
    /// <summary>Abre as verificações das barras de concreto (vigas e pilares) nas combinações calculadas.</summary>
    void OpenConcreteChecks() { }

    /// <summary>Abre a janela das configurações do concreto, separadas das do aço.</summary>
    void OpenConcreteSettings() { }

    /// <summary>Abre o módulo Concreto na aba Pilares ou Vigas com a barra selecionada (ou a primeira de concreto).</summary>
    void OpenConcreteModule() { }

    /// <summary>Abre o módulo Concreto na aba Pilares ou Vigas com a barra dada (duplo clique na tela de verificação).</summary>
    void OpenConcreteElement(int memberId) { }
}
