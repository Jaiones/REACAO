using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Sections;
using Reacao.Core.Model;

namespace Reacao.Catalogs;

/// <summary>Eixo da seção em torno do qual a barra flete no plano do modelo.</summary>
public enum BendingAxis
{
    /// <summary>Flexão em torno do eixo x da seção (maior inércia de um perfil I em pé).</summary>
    X,

    /// <summary>Flexão em torno do eixo y da seção.</summary>
    Y,
}

/// <summary>
/// Ponte entre o catálogo e o modelo do núcleo (<see cref="Section"/> e <see cref="Material"/>).
/// As seções precisam estar em metros e os materiais em kN e m, que é o sistema padrão do núcleo.
/// </summary>
public static class CoreAdapters
{
    /// <summary>
    /// Converte para a seção do modelo plano, que só usa a área e a inércia no plano do pórtico.
    /// </summary>
    public static Section ToCoreSection(this ISectionShape shape, BendingAxis axis = BendingAxis.X)
    {
        ArgumentNullException.ThrowIfNull(shape);
        var p = shape.Properties;
        return new Section(shape.Name, p.Area, axis == BendingAxis.X ? p.Ix : p.Iy);
    }

    /// <summary>Converte o aço para o material elástico linear do núcleo (E e peso específico).</summary>
    public static Material ToCoreMaterial(this SteelGrade steel)
    {
        ArgumentNullException.ThrowIfNull(steel);
        return new Material(steel.Name, steel.ElasticModulus, steel.UnitWeight);
    }

    /// <summary>
    /// Converte o concreto para o material elástico linear do núcleo, com o módulo secante Ecs
    /// e o peso específico do concreto armado ou simples.
    /// </summary>
    public static Material ToCoreMaterial(this Concrete concrete)
    {
        ArgumentNullException.ThrowIfNull(concrete);
        return new Material(concrete.Name, concrete.SecantModulus, concrete.UnitWeight);
    }
}
