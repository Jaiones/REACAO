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

    /// <summary>
    /// Distâncias extremas do contorno nos eixos principais centroidais (u no eixo de maior inércia, v no de menor;
    /// u = x·cos θ + y·sen θ e v = −x·sen θ + y·cos θ, com θ = <see cref="PrincipalAngle"/>). Nulo sem contorno.
    /// Servem para o módulo elástico na fibra pedida, como na cantoneira simples fletida.
    /// </summary>
    public (double UMin, double UMax, double VMin, double VMax)? PrincipalExtremes
    {
        get
        {
            if (Contour is null) return null;
            var pts = Contour.Loops.SelectMany(l => l.Points).Select(Principal).ToList();
            return (pts.Min(p => p.U), pts.Max(p => p.U), pts.Min(p => p.V), pts.Max(p => p.V));
        }
    }

    /// <summary>Módulo elástico mínimo em torno do eixo principal maior: I1 sobre a maior |v| do contorno. Nulo sem contorno.</summary>
    public double? W1 => PrincipalExtremes is { } e ? I1 / Math.Max(-e.VMin, e.VMax) : null;

    /// <summary>Módulo elástico mínimo em torno do eixo principal menor: I2 sobre a maior |u| do contorno. Nulo sem contorno.</summary>
    public double? W2 => PrincipalExtremes is { } e ? I2 / Math.Max(-e.UMin, e.UMax) : null;

    /// <summary>
    /// Coeficiente de monossimetria em torno do eixo principal maior, βw = (1/I1)·∫ v·(u² + v²) dA − 2·v0, com v0 a
    /// coordenada v do centro de cisalhamento (AISC 360-22, comentário de F10; o mesmo βx das seções monossimétricas).
    /// Zero quando a seção é simétrica em relação ao eixo maior (cantoneira de abas iguais, I). O sinal segue o eixo v:
    /// quem verifica escolhe o lado comprimido. Nulo sem contorno ou sem centro de cisalhamento.
    /// </summary>
    public double? BetaW
    {
        get
        {
            if (Contour is null || ShearCenterX is not { } scx || ShearCenterY is not { } scy) return null;
            double integral = 0;
            foreach (var loop in Contour.Loops)
            {
                var p = loop.Points.Select(Principal).ToList();
                // Leque de triângulos com a origem e regra de grau 3 (exata para o integrando cúbico).
                for (var i = 0; i < p.Count; i++)
                {
                    var (a, b) = (p[i], p[(i + 1) % p.Count]);
                    var area = (a.U * b.V - b.U * a.V) / 2;
                    static double F(double u, double v) => v * (u * u + v * v);
                    integral += area * (-27.0 / 48 * F((a.U + b.U) / 3, (a.V + b.V) / 3)
                        + 25.0 / 48 * (F(0.6 * a.U + 0.2 * b.U, 0.6 * a.V + 0.2 * b.V)
                            + F(0.2 * a.U + 0.6 * b.U, 0.2 * a.V + 0.6 * b.V)
                            + F(0.2 * a.U + 0.2 * b.U, 0.2 * a.V + 0.2 * b.V)));
                }
            }

            var v0 = Principal((scx - CentroidX, scy - CentroidY)).V;
            var beta = integral / I1 - 2 * v0;
            return Math.Abs(beta) <= 1e-9 * Math.Sqrt(Width * Width + Height * Height) ? 0 : beta;
        }
    }

    private (double U, double V) Principal((double X, double Y) p)
    {
        var (c, s) = (Math.Cos(PrincipalAngle), Math.Sin(PrincipalAngle));
        return (p.X * c + p.Y * s, -p.X * s + p.Y * c);
    }

    private double PrincipalRadius => Math.Sqrt((Ix - Iy) * (Ix - Iy) / 4 + Ixy * Ixy);

    /// <summary>Ix = Iy e Ixy = 0 (círculo, quadrado): qualquer eixo centroidal é principal.</summary>
    private bool IsIsotropic => PrincipalRadius <= 1e-12 * (Ix + Iy);
}
