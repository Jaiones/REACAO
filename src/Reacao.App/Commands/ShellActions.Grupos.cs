namespace Reacao.App.Commands;

// Grupos de barras do usuário (pedido do João, 20/12), em arquivo próprio.
public partial interface IShellActions
{
    /// <summary>Agrupa as barras selecionadas: mudar uma muda as outras.</summary>
    void GroupMembers() { }

    /// <summary>Desfaz os grupos das barras selecionadas.</summary>
    void UngroupMembers() { }

    bool HasGroupedMemberSelection => false;
}
