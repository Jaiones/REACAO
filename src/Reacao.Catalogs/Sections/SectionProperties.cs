namespace Reacao.Catalogs.Sections;

/// <summary>
/// Propriedades geométricas de uma seção transversal.
/// <para>
/// Eixos da seção: x horizontal e y vertical, ambos passando pelo centroide (mesma convenção dos
/// catálogos de perfis: X-X é o eixo de maior inércia de um perfil I em pé). As unidades são as
/// mesmas das dimensões informadas: dimensões em m resultam em m², m³, m⁴ e m⁶.
/// </para>
/// </summary>
public sealed record SectionProperties
{
    /// <summary>Área A.</summary>
    public required double Area { get; init; }

    /// <summary>Largura do retângulo envolvente (direção x).</summary>
    public required double Width { get; init; }

    /// <summary>Altura do retângulo envolvente (direção y).</summary>
    public required double Height { get; init; }

    /// <summary>Posição x do centroide, medida do canto inferior esquerdo do retângulo envolvente.</summary>
    public required double CentroidX { get; init; }

    /// <summary>Posição y do centroide, medida do canto inferior esquerdo do retângulo envolvente.</summary>
    public required double CentroidY { get; init; }

    /// <summary>Momento de inércia em torno do eixo x centroidal.</summary>
    public required double Ix { get; init; }

    /// <summary>Momento de inércia em torno do eixo y centroidal.</summary>
    public required double Iy { get; init; }

    /// <summary>Produto de inércia em relação aos eixos x e y centroidais. Zero quando há eixo de simetria.</summary>
    public double Ixy { get; init; }

    /// <summary>Módulo resistente elástico mínimo em torno de x (Ix dividido pela maior distância à fibra extrema).</summary>
    public required double Wx { get; init; }

    /// <summary>Módulo resistente elástico mínimo em torno de y.</summary>
    public required double Wy { get; init; }

    /// <summary>Módulo plástico em torno do eixo paralelo a x que divide a área ao meio.</summary>
    public required double Zx { get; init; }

    /// <summary>Módulo plástico em torno do eixo paralelo a y que divide a área ao meio.</summary>
    public required double Zy { get; init; }

    /// <summary>Constante de torção de Saint-Venant (J, também chamada It).</summary>
    public required double J { get; init; }

    /// <summary>Constante de empenamento Cw. Nulo quando a forma ainda não tem esse cálculo.</summary>
    public double? Cw { get; init; }

    /// <summary>
    /// Posição x do centro de cisalhamento, medida do canto inferior esquerdo do retângulo envolvente.
    /// Nulo quando a forma ainda não tem esse cálculo.
    /// </summary>
    public double? ShearCenterX { get; init; }

    /// <summary>Posição y do centro de cisalhamento, na mesma referência de <see cref="ShearCenterX"/>.</summary>
    public double? ShearCenterY { get; init; }

    /// <summary>
    /// Contorno real da seção nos eixos centroidais (o mesmo de onde saem as propriedades), para o desenho em perfil
    /// real. Nulo só em seções montadas à mão sem contorno.
    /// </summary>
    public SectionContour? Contour { get; init; }

    /// <summary>Raio de giração em torno de x.</summary>
    public double Rx => Math.Sqrt(Ix / Area);

    /// <summary>Raio de giração em torno de y.</summary>
    public double Ry => Math.Sqrt(Iy / Area);

    /// <summary>Maior momento de inércia principal.</summary>
    public double I1 => (Ix + Iy) / 2 + PrincipalRadius;

    /// <summary>Menor momento de inércia principal.</summary>
    public double I2 => (Ix + Iy) / 2 - PrincipalRadius;

    /// <summary>Raio de giração mínimo (em torno do eixo principal de menor inércia).</summary>
    public double Rmin => Math.Sqrt(I2 / Area);

    /// <summary>
    /// Ângulo, em radianos, do eixo x até o eixo principal de maior inércia; positivo no sentido anti-horário.
    /// </summary>
    public double PrincipalAngle => IsIsotropic ? 0.0 : 0.5 * Math.Atan2(-2 * Ixy, Ix - Iy);

    private double PrincipalRadius => Math.Sqrt((Ix - Iy) * (Ix - Iy) / 4 + Ixy * Ixy);

    /// <summary>Ix = Iy e Ixy = 0 (círculo, quadrado): qualquer eixo centroidal é principal.</summary>
    private bool IsIsotropic => PrincipalRadius <= 1e-12 * (Ix + Iy);
}
