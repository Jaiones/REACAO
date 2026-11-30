namespace Reacao.Core.Model;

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
    /// Seção para modelo plano (plano XZ): basta a área e a inércia da flexão no plano (Iy).
    /// <paramref name="shearArea"/> é a área de cisalhamento para o cortante no plano (z local).
    /// </summary>
    public static Section Plane(string name, double area, double inertia, double shearArea = 0.0) =>
        new(name, area, inertia, 0.0, 0.0, 0.0, shearArea);
}
