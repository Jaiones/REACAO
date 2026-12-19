using Reacao.Codes.Nbr;

namespace Reacao.OpenFoam;

/// <summary>
/// Perfil de entrada do túnel virtual (ADR 0230, decisão 6). A velocidade média é a característica da NBR 6123 em cada
/// altura, Vk(z) = V0·S1·S2(z)·S3 (4.2), com S2 limitado à altura gradiente (acima dela vale o valor de z_g). k e ω
/// seguem Richards e Hoxey (1993): z0 pela categoria (<see cref="RoughnessLengthOf"/>) e u* tal que a lei logarítmica
/// dê a mesma Vk na altura de referência, u* = κ·Vk(h)/ln((h + z0)/z0).
/// </summary>
/// <param name="Heights">Alturas acima do terreno (m), crescentes, a partir de 0.</param>
/// <param name="Speeds">Vk em cada altura (m/s).</param>
/// <param name="FrictionVelocity">u* (m/s).</param>
/// <param name="RoughnessLength">z0 da categoria (m).</param>
/// <param name="ReferenceSpeed">Vk na altura de referência (topo da edificação), para o Cp (ADR 0230, decisão 3).</param>
public sealed record InletProfile(
    IReadOnlyList<double> Heights, IReadOnlyList<double> Speeds, double FrictionVelocity, double RoughnessLength, double ReferenceSpeed)
{
    /// <summary>Constante de von Kármán.</summary>
    public const double Karman = 0.41;

    /// <summary>Cμ do modelo k-ε padrão, usado nas relações de Richards e Hoxey.</summary>
    public const double Cmu = 0.09;

    /// <summary>Energia cinética turbulenta da entrada, k = u*²/√Cμ (constante na altura).</summary>
    public double TurbulentKineticEnergy => FrictionVelocity * FrictionVelocity / Math.Sqrt(Cmu);

    /// <summary>Taxa de dissipação específica, ω = u*/(κ·√Cμ·(z + z0)).</summary>
    public double SpecificDissipation(double z) => FrictionVelocity / (Karman * Math.Sqrt(Cmu) * (z + RoughnessLength));

    /// <summary>Monta o perfil de 0 até <paramref name="top"/> com <paramref name="intervals"/> trechos iguais.</summary>
    public static InletProfile FromNbr6123(
        Nbr6123 code, double v0, double s1, TerrainCategory category, BuildingClass buildingClass, int s3Group,
        double referenceHeight, double top, int intervals = 60)
    {
        ArgumentNullException.ThrowIfNull(code);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(referenceHeight);
        ArgumentOutOfRangeException.ThrowIfLessThan(top, referenceHeight);
        var s3 = code.S3(s3Group).Value;
        var zg = code.GradientHeight(category);
        // S2 recusa z = 0 e acima de z_g; abaixo da altura mínima da tabela a própria função usa o valor dela.
        double Vk(double z) => code.CharacteristicSpeed(v0, s1, code.S2(category, buildingClass, Math.Clamp(z, 1e-3, zg)).Value, s3);

        var heights = Enumerable.Range(0, intervals + 1).Select(i => top * i / intervals).ToArray();
        var z0 = RoughnessLengthOf(category);
        var vh = Vk(referenceHeight);
        return new InletProfile(heights, heights.Select(Vk).ToArray(), Karman * vh / Math.Log((referenceHeight + z0) / z0), z0, vh);
    }

    /// <summary>
    /// z0 de cada categoria da NBR 6123 pela classificação de Wieringa (1992) para o terreno que a norma descreve:
    /// I mar e lagos (0,005 m), II campo aberto (0,07 m), III casas baixas esparsas (0,3 m), IV subúrbio e cidade
    /// pequena (1,0 m), V centro de cidade grande (2,5 m). Correspondência do Reação, a conferir na F.4.
    /// </summary>
    public static double RoughnessLengthOf(TerrainCategory category) => category switch
    {
        TerrainCategory.I => 0.005,
        TerrainCategory.II => 0.07,
        TerrainCategory.III => 0.3,
        TerrainCategory.IV => 1.0,
        _ => 2.5,
    };
}
