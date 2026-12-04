namespace Reacao.Core.Model;

/// <summary>Eixo principal da seção, como o catálogo o nomeia (x = maior inércia de um perfil I).</summary>
public enum SectionAxis
{
    /// <summary>Eixo x da seção.</summary>
    X,

    /// <summary>Eixo y da seção.</summary>
    Y,
}

/// <summary>Perfil de catálogo de onde a seção saiu.</summary>
/// <param name="Catalog">Nome do catálogo (por exemplo "Gerdau").</param>
/// <param name="Designation">Designação do perfil no catálogo (por exemplo "W 310 x 38,7").</param>
public sealed record CatalogReference(string Catalog, string Designation);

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
