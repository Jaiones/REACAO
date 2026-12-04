namespace Reacao.Core.Model;

/// <summary>
/// Camada de desenho (layer): agrupa nós, barras, cascas e apoios para mostrar, esconder e colorir. Só organiza a
/// tela; o solver a ignora.
/// </summary>
/// <param name="Name">Nome, único no modelo (sem diferenciar maiúsculas).</param>
/// <param name="Color">Cor em <c>#RRGGBB</c>.</param>
/// <param name="Visible">Verdadeiro quando a camada aparece na tela.</param>
public sealed record Layer(string Name, string Color = Layer.DefaultColor, bool Visible = true)
{
    /// <summary>Cor padrão de uma camada nova (cinza médio).</summary>
    public const string DefaultColor = "#808080";
}

/// <summary>Tipo de objeto que pode estar numa camada.</summary>
public enum LayerTarget
{
    /// <summary>Nó, pelo número.</summary>
    Node,

    /// <summary>Barra, pelo número.</summary>
    Member,

    /// <summary>Elemento de casca, pelo número.</summary>
    Shell,

    /// <summary>Apoio, pelo número do nó apoiado.</summary>
    Support,

    /// <summary>Placa, pelo número (formato 7).</summary>
    Plate,

    /// <summary>Pano de carga, pelo número (formato 7).</summary>
    LoadPanel,
}
