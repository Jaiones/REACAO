namespace Reacao.Core.Model;

/// <summary>Eixo principal da seção, como o catálogo o nomeia (x = maior inércia de um perfil I).</summary>
public enum SectionAxis
{
    /// <summary>Eixo x da seção.</summary>
    X,

    /// <summary>Eixo y da seção.</summary>
    Y,
}

/// <summary>
/// Perfil de catálogo de onde a seção saiu. Numa seção composta (formato 11), as quatro partes: o perfil-base
/// (<paramref name="Catalog"/> e <paramref name="Designation"/>), a disposição, a forma de ligação e os dados adicionais,
/// com os nomes do catálogo (<c>CompositeArrangement</c>, <c>CompositeConnection</c>, <c>CompositeData</c>). As
/// propriedades continuam gravadas na própria seção; as quatro partes servem para reabrir a escolha e redesenhar.
/// </summary>
/// <param name="Catalog">Nome do catálogo (por exemplo "Gerdau").</param>
/// <param name="Designation">Designação do perfil no catálogo (por exemplo "W 310 x 38,7").</param>
public sealed record CatalogReference(string Catalog, string Designation)
{
    /// <summary>Disposição (por exemplo "DoubleBox"); nula no perfil simples.</summary>
    public string? Arrangement { get; init; }

    /// <summary>Forma de ligação entre as peças (por exemplo "Welded"); nula no perfil simples.</summary>
    public string? Connection { get; init; }

    /// <summary>Dados adicionais da disposição, em mm (só os diferentes de zero; verdadeiro/falso como 1/0).</summary>
    public IReadOnlyDictionary<string, double>? Data { get; init; }

    /// <summary>Designação do segundo perfil (peças diferentes, U de capa, mesas de madeira; formato 13); nula quando todas as peças são o perfil-base.</summary>
    public string? Second { get; init; }

    // Igualdade pelo conteúdo dos dados (o record compararia o dicionário por referência).
    public bool Equals(CatalogReference? other) =>
        other is not null && Catalog == other.Catalog && Designation == other.Designation && Arrangement == other.Arrangement
        && Connection == other.Connection && Second == other.Second
        && (ReferenceEquals(Data, other.Data) || (Data is not null && other.Data is not null && Data.Count == other.Data.Count
            && Data.All(kv => other.Data.TryGetValue(kv.Key, out var v) && v.Equals(kv.Value))));

    public override int GetHashCode() => HashCode.Combine(Catalog, Designation, Arrangement, Connection, Second, Data?.Count ?? -1);
}

/// <summary>
/// Propriedades geométricas da seção, referidas aos eixos locais principais da barra.
/// </summary>
/// <param name="Name">Nome, por exemplo "W 310 × 32,7".</param>
/// <param name="Area">Área A.</param>
/// <param name="InertiaY">Momento de inércia Iy, em torno do eixo local y (flexão no plano local x–z).</param>
/// <param name="InertiaZ">Momento de inércia Iz, em torno do eixo local z (flexão no plano local x–y).</param>
/// <param name="TorsionConstant">Constante de torção de Saint-Venant J (para seção circular, o momento polar).</param>
/// <param name="ShearAreaY">
/// Área efetiva de cisalhamento para cortante na direção y local. Zero despreza a deformação por cortante
/// nesse plano (viga de Euler-Bernoulli); positivo ativa a viga de Timoshenko.
/// </param>
/// <param name="ShearAreaZ">Área efetiva de cisalhamento para cortante na direção z local. Zero despreza.</param>
/// <param name="WarpingConstant">
/// Constante de empenamento Cw. Só é usada nas barras que declaram restrição ao empenamento
/// (<see cref="WarpingRestraint"/>).
/// </param>
public sealed record Section(
    string Name,
    double Area,
    double InertiaY,
    double InertiaZ,
    double TorsionConstant,
    double ShearAreaY = 0.0,
    double ShearAreaZ = 0.0,
    double WarpingConstant = 0.0)
{
    /// <summary>
    /// Eixo da seção (como o catálogo o nomeia) que ficou em torno do eixo local y da barra:
    /// <see cref="SectionAxis.X"/> = perfil em pé, <see cref="SectionAxis.Y"/> = perfil deitado. Nulo quando não se
    /// sabe (seção digitada ou de arquivo antigo). Só informa o desenho, o memorial e a verificação: o cálculo usa
    /// as inércias já atribuídas aos eixos locais.
    /// </summary>
    public SectionAxis? AxisOnLocalY { get; init; }

    /// <summary>
    /// Produto de inércia Iyz = ∫y·z dA nos eixos locais (cantoneira, Z); zero quando y ou z é eixo de simetria. Não zero,
    /// a barra prismática de pórtico flete nos eixos principais (<c>MemberMatrices.LocalStiffness</c>), e os esforços
    /// continuam nos eixos locais. Sai do catálogo (<c>ToCoreSection</c>; no cálculo, também pelo perfil ligado à seção de
    /// arquivo antigo) e vai ao arquivo só quando não é zero, sem número de formato: o programa antigo ignora o campo.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public double ProductOfInertia { get; init; }

    /// <summary>Perfil do catálogo de onde a seção saiu; nulo para seção digitada ou paramétrica.</summary>
    public CatalogReference? Profile { get; init; }

    /// <summary>
    /// Retângulo que envolve a seção nos eixos locais, a partir do centroide (m); nulo quando não se conhece. Usado
    /// pelos pontos de inserção 1 a 9 da disposição da seção (formato 7, ADR 0050).
    /// </summary>
    public SectionBounds? Bounds { get; init; }

    /// <summary>
    /// Seção para modelo plano (plano XZ): basta a área e a inércia da flexão no plano (Iy).
    /// <paramref name="shearArea"/> é a área de cisalhamento para o cortante no plano (z local).
    /// </summary>
    public static Section Plane(string name, double area, double inertia, double shearArea = 0.0) =>
        new(name, area, inertia, 0.0, 0.0, 0.0, shearArea);
}
