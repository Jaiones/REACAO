namespace Reacao.Core.Model;

/// <summary>
/// Natureza da ação representada por um caso de carga. É o que a camada de normas (<c>Reacao.Codes</c>) usa para
/// escolher os coeficientes de ponderação e os fatores de combinação. O motor de cálculo não usa a natureza.
/// </summary>
public enum LoadNature
{
    /// <summary>Sem natureza informada (arquivos da versão 1). O caso não entra nas combinações geradas.</summary>
    Unspecified,

    /// <summary>Ação permanente: peso próprio, elementos construtivos, empuxos permanentes, recalque, retração.</summary>
    Permanent,

    /// <summary>Ação variável de uso e ocupação e demais variáveis sem natureza própria.</summary>
    Variable,

    /// <summary>Vento.</summary>
    Wind,

    /// <summary>Variação de temperatura.</summary>
    Temperature,

    /// <summary>Ação excepcional (explosão, choque, incêndio).</summary>
    Exceptional,

    /// <summary>Sismo. Entra nas combinações como ação excepcional.</summary>
    Seismic,
}

/// <summary>Situação em que uma ação variável ocorre.</summary>
public enum LoadOccurrence
{
    /// <summary>Uso normal da construção.</summary>
    Normal,

    /// <summary>Ação especial ou de construção: só entra nas combinações especiais ou de construção, como ação principal.</summary>
    SpecialOrConstruction,
}

/// <summary>Relação entre os casos de um grupo de cargas.</summary>
public enum LoadGroupRelation
{
    /// <summary>Os casos atuam sempre juntos: o grupo é uma única ação.</summary>
    Together,

    /// <summary>Os casos se excluem: só um atua de cada vez (vento em cada direção, posições de uma carga móvel).</summary>
    Alternative,
}

/// <summary>
/// Grupo de cargas: casos que formam uma única ação para as combinações. Todos os casos de um grupo têm a mesma
/// natureza e a mesma ocorrência. Um caso fora de grupo é uma ação sozinho.
/// </summary>
public sealed record LoadGroup(string Name, LoadGroupRelation Relation, IReadOnlyList<LoadCase> Cases)
{
    /// <summary>Começo do nome do grupo que o programa cria com a sobrecarga inteira e os arranjos parciais dela.</summary>
    public const string ArrangementPrefix = "Sobrecarga alternada: ";

    /// <summary>
    /// Grupo dos arranjos de uma sobrecarga: o primeiro caso é ela inteira, em todos os vãos, e os outros a põem só em alguns
    /// (NBR 6118:2023, 14.6.6.3). O nome é a marca, como no grupo do vento gerado.
    /// </summary>
    public bool IsArrangement => IsArrangementName(Name, Relation);

    /// <summary>A mesma marca, para quem guarda o grupo pelas chaves dos casos.</summary>
    public static bool IsArrangementName(string name, LoadGroupRelation relation) =>
        relation == LoadGroupRelation.Alternative && name.StartsWith(ArrangementPrefix, StringComparison.Ordinal);
}

/// <summary>
/// Liga um caso de imperfeição global (forças horizontais equivalentes ao desaprumo) ao caso de cargas verticais de
/// que foi gerado. Nas combinações, o caso de imperfeição entra com o mesmo coeficiente do caso de origem.
/// </summary>
/// <param name="Source">Caso de cargas verticais de origem.</param>
/// <param name="Direction">Direção horizontal das forças: <see cref="LoadDirection.GlobalX"/> ou <see cref="LoadDirection.GlobalY"/>.</param>
/// <param name="Angle">Inclinação adotada (rad): a força horizontal é a carga vertical multiplicada por este valor.</param>
public sealed record ImperfectionLink(LoadCase Source, LoadDirection Direction, double Angle);

/// <summary>Tipo de uma combinação: do usuário ou gerada por uma norma.</summary>
public enum CombinationKind
{
    /// <summary>Combinação escrita pelo usuário: os coeficientes são dele.</summary>
    User,

    /// <summary>Estado-limite último, combinação normal.</summary>
    UltimateNormal,

    /// <summary>Estado-limite último, combinação especial ou de construção.</summary>
    UltimateSpecial,

    /// <summary>Estado-limite último, combinação excepcional.</summary>
    UltimateExceptional,

    /// <summary>Estado-limite de serviço, combinação quase permanente.</summary>
    ServiceQuasiPermanent,

    /// <summary>Estado-limite de serviço, combinação frequente.</summary>
    ServiceFrequent,

    /// <summary>Estado-limite de serviço, combinação rara.</summary>
    ServiceRare,
}
