using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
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
    /// <para>
    /// A seção guarda o eixo que ficou no y local (<see cref="Section.AxisOnLocalY"/>) e, quando a forma é um perfil
    /// de catálogo, a referência ao catálogo e à designação (<see cref="Section.Profile"/>), para a vista 3D, o
    /// memorial e a verificação saberem se o perfil foi posto em pé ou deitado (ADR 0046).
    /// </para>
    /// <para>
    /// Guarda também o retângulo envolvente nos eixos locais, a partir do centroide (<see cref="Section.Bounds"/>,
    /// formato 7, ADR 0050), para os pontos de inserção 1 a 9. Em pé, o x da seção vai no y local e o y da seção no
    /// z local, como no desenho da barra. Deitado, o perfil gira 90° do y para o z local: o x da seção vai no z local
    /// e o y da seção no −y local.
    /// </para>
    /// </summary>
    /// <param name="shape">Seção do catálogo, com cotas em metros.</param>
    /// <param name="axis">Eixo da seção que fica em torno do y local da barra. Padrão: perfil em pé.</param>
    /// <param name="shearDeformation">
    /// Preenche as áreas de cisalhamento (<see cref="ShearAreas"/>), o que liga a viga de Timoshenko no motor. Padrão:
    /// desligado, como até aqui (viga de Euler-Bernoulli).
    /// </param>
    public static Section ToCoreSection(this ISectionShape shape, BendingAxis axis = BendingAxis.X, bool shearDeformation = false)
    {
        ArgumentNullException.ThrowIfNull(shape);
        var p = shape.Properties;
        var (iy, iz) = axis == BendingAxis.X ? (p.Ix, p.Iy) : (p.Iy, p.Ix);
        double left = -p.CentroidX, right = p.Width - p.CentroidX, bottom = -p.CentroidY, top = p.Height - p.CentroidY;
        // y local = x da seção em pé, y da seção deitado (cortante em y local usa a faixa paralela a esse eixo).
        var (ax, ay) = shearDeformation ? ShearAreas.Of(shape) : (0, 0);
        var (asy, asz) = axis == BendingAxis.X ? (ax, ay) : (ay, ax);
        return new Section(shape.Name, p.Area, iy, iz, p.J, asy, asz, WarpingConstant: p.Cw ?? 0.0)
        {
            Bounds = axis == BendingAxis.X
                ? new SectionBounds(left, right, bottom, top)
                : new SectionBounds(-top, -bottom, left, right),
            AxisOnLocalY = axis == BendingAxis.X ? SectionAxis.X : SectionAxis.Y,
            // Em pé, y local = x da seção e z local = y da seção; deitado, z local = x e y local = −y.
            ProductOfInertia = axis == BendingAxis.X ? p.Ixy : -p.Ixy,
            Profile = shape is CatalogProfile profile && CatalogOf(profile) is { } catalog
                ? new CatalogReference(catalog.Name, profile.Designation)
                : null,
        };
    }

    /// <summary>Catálogo que contém o perfil (pela própria instância), ou nulo para um perfil montado fora dos catálogos.</summary>
    private static ProfileCatalog? CatalogOf(CatalogProfile profile) =>
        ProfileCatalogs.WithUser.FirstOrDefault(c => c.Profiles.Any(p => ReferenceEquals(p, profile)));

    /// <summary>
    /// Converte o aço para o material elástico linear do núcleo (E, γ, G, α e ρ), com o tipo
    /// <see cref="MaterialKind.Steel"/> (ADR 0049, decisão 1: o tipo escolhe a linha do γg do peso próprio).
    /// </summary>
    public static Material ToCoreMaterial(this SteelGrade steel)
    {
        ArgumentNullException.ThrowIfNull(steel);
        return new Material(steel.Name, steel.ElasticModulus, steel.UnitWeight,
            steel.ShearModulus, steel.ThermalExpansion, steel.UnitWeight / StandardGravity)
        {
            Kind = MaterialKind.Steel,
        };
    }

    /// <summary>Converte a liga de alumínio para o material do núcleo (E, γ, G, α e ρ), com o tipo <see cref="MaterialKind.Aluminum"/>.</summary>
    public static Material ToCoreMaterial(this AluminumAlloy alloy)
    {
        ArgumentNullException.ThrowIfNull(alloy);
        return new Material(alloy.Name, alloy.ElasticModulus, alloy.UnitWeight,
            alloy.ShearModulus, alloy.ThermalExpansion, alloy.UnitWeight / StandardGravity)
        {
            Kind = MaterialKind.Aluminum,
        };
    }

    /// <summary>
    /// Converte o concreto para o material elástico linear do núcleo, com o módulo secante Ecs,
    /// G = Ecs/2,4, α e o peso específico do concreto armado ou simples (ρ = γ/g). O tipo é
    /// <see cref="MaterialKind.CastInPlaceConcrete"/>, ou <see cref="MaterialKind.PrecastConcrete"/> com
    /// <paramref name="precast"/> (ADR 0049, decisão 1). O tipo não muda rigidez, peso nem massa.
    /// </summary>
    public static Material ToCoreMaterial(this Concrete concrete, bool precast = false)
    {
        ArgumentNullException.ThrowIfNull(concrete);
        return new Material(concrete.Name, concrete.SecantModulus, concrete.UnitWeight,
            concrete.ShearModulus, concrete.ThermalExpansion, concrete.UnitWeight / StandardGravity)
        {
            Kind = precast ? MaterialKind.PrecastConcrete : MaterialKind.CastInPlaceConcrete,
        };
    }

    /// <summary>
    /// Converte a classe de madeira para o material do núcleo, com E0,med, o peso e a massa pela densidade a 12 % e o
    /// tipo <see cref="MaterialKind.Timber"/>. G vem do usuário (o núcleo não presume relação entre E e G) e a
    /// dilatação térmica fica em zero.
    /// </summary>
    public static Material ToCoreMaterial(this TimberClass timber, double shearModulus)
    {
        ArgumentNullException.ThrowIfNull(timber);
        if (!(shearModulus > 0))
            throw new ArgumentOutOfRangeException(nameof(shearModulus), "Informe o módulo de elasticidade transversal G (positivo).");
        return new Material(timber.Name, timber.E0Mean, timber.UnitWeight, shearModulus, 0, timber.UnitWeight / StandardGravity)
        {
            Kind = MaterialKind.Timber,
        };
    }
}
