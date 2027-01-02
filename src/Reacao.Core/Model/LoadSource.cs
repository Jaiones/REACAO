namespace Reacao.Core.Model;

/// <summary>
/// De onde saiu o valor de uma carga (formato 74, ADR 0297): o item da biblioteca de cargas, copiado para a carga, para a
/// conferência não depender da biblioteca de quem lançou. O cálculo não usa.
/// </summary>
/// <param name="Item">Identificador do item (o da NBR 6120, ou <c>usuario:…</c>).</param>
/// <param name="Name">Nome do item como aparece nas listas.</param>
/// <param name="Weight">Valor da tabela, na unidade de <paramref name="Unit"/>.</param>
/// <param name="Unit"><c>kN/m²</c>, <c>kN/m³</c> ou <c>kN/m</c>.</param>
/// <param name="Factor">O que multiplicou o valor: altura da parede, largura de influência ou espessura (m); 1 sem multiplicar.</param>
public sealed record LoadSource(string Item, string Name, double Weight, string Unit, double Factor = 1)
{
    /// <summary>Carga que o item dá, na unidade do lançamento (kN/m² em área, kN/m em linha), sempre positiva.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public double Expected => Weight * Factor;

    /// <summary>A carga lançada é a do item, com folga de arredondamento na segunda casa.</summary>
    public bool Matches(double value) => Math.Abs(Math.Abs(value) - Expected) <= 0.0051;
}
