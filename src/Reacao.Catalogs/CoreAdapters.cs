using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Sections;
using Reacao.Core.Model;

namespace Reacao.Catalogs;

/// <summary>
/// Eixo da seção (catálogo) que fica em torno do eixo local y da barra, isto é, o eixo que trabalha
/// na flexão por cargas de gravidade numa viga horizontal sem giro (ver <c>docs/convencoes.md</c>).
/// </summary>
public enum BendingAxis
{
    /// <summary>Perfil em pé: o eixo x da seção (maior inércia de um perfil I) vira o y local (Iy = Ix).</summary>
    X,

    /// <summary>Perfil deitado: o eixo y da seção vira o y local (Iy = Iy da seção, Iz = Ix da seção).</summary>
    Y,
}

/// <summary>
/// Ponte entre o catálogo e o modelo do núcleo (<see cref="Section"/> e <see cref="Material"/>).
/// As seções precisam estar em metros e os materiais em kN e m, que é o sistema padrão do núcleo.
/// </summary>
public static class CoreAdapters
{
    /// <summary>Aceleração da gravidade padrão, para passar do peso específico (kN/m³) à massa específica (t/m³).</summary>
    private const double StandardGravity = 9.80665;

    /// <summary>
    /// Converte para a seção do modelo 3D: área, inércias nos dois eixos locais, constante de torção J
    /// e constante de empenamento Cw (zero quando o formato ainda não a calcula). As áreas de cisalhamento
    /// ficam em zero (viga de Euler-Bernoulli) enquanto o catálogo não as calcula.
    /// </summary>
    /// <param name="shape">Seção do catálogo, com cotas em metros.</param>
    /// <param name="axis">Eixo da seção que fica em torno do y local da barra. Padrão: perfil em pé.</param>
    public static Section ToCoreSection(this ISectionShape shape, BendingAxis axis = BendingAxis.X)
    {
        ArgumentNullException.ThrowIfNull(shape);
        var p = shape.Properties;
        var (iy, iz) = axis == BendingAxis.X ? (p.Ix, p.Iy) : (p.Iy, p.Ix);
        return new Section(shape.Name, p.Area, iy, iz, p.J, WarpingConstant: p.Cw ?? 0.0);
    }

    /// <summary>Converte o aço para o material elástico linear do núcleo (E, γ, G, α e ρ).</summary>
    public static Material ToCoreMaterial(this SteelGrade steel)
    {
        ArgumentNullException.ThrowIfNull(steel);
        return new Material(steel.Name, steel.ElasticModulus, steel.UnitWeight,
            steel.ShearModulus, steel.ThermalExpansion, steel.UnitWeight / StandardGravity);
    }

    /// <summary>
    /// Converte o concreto para o material elástico linear do núcleo, com o módulo secante Ecs,
    /// G = Ecs/2,4, α e o peso específico do concreto armado ou simples (ρ = γ/g).
    /// </summary>
    public static Material ToCoreMaterial(this Concrete concrete)
    {
        ArgumentNullException.ThrowIfNull(concrete);
        return new Material(concrete.Name, concrete.SecantModulus, concrete.UnitWeight,
            concrete.ShearModulus, concrete.ThermalExpansion, concrete.UnitWeight / StandardGravity);
    }
}
