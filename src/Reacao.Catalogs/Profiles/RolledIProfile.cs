using System.Text.Json.Serialization;
using Reacao.Catalogs.Sections;

namespace Reacao.Catalogs.Profiles;

/// <summary>
/// Perfil laminado I ou H de catálogo (séries W e HP). Os campos guardam os valores tabelados nas
/// unidades do catálogo (mm, cm², cm³, cm⁴, cm⁶ e kg/m). <see cref="Properties"/> entrega os mesmos
/// valores em metros, que é a unidade padrão do núcleo de cálculo.
/// </summary>
public sealed record RolledIProfile : ISectionShape
{
    private SectionProperties? _properties;

    /// <summary>Designação do catálogo: série, altura nominal em mm e massa em kg/m. Ex.: "W 310 x 38,7".</summary>
    [JsonPropertyName("designacao")] public required string Designation { get; init; }

    /// <summary>Série: "W" ou "HP".</summary>
    [JsonPropertyName("serie")] public required string Series { get; init; }

    /// <summary>Massa linear nominal, kg/m.</summary>
    [JsonPropertyName("massa")] public required double MassPerMeter { get; init; }

    /// <summary>Altura total d, mm.</summary>
    [JsonPropertyName("d")] public required double D { get; init; }

    /// <summary>Largura da mesa bf, mm.</summary>
    [JsonPropertyName("bf")] public required double Bf { get; init; }

    /// <summary>Espessura da alma tw, mm.</summary>
    [JsonPropertyName("tw")] public required double Tw { get; init; }

    /// <summary>Espessura da mesa tf, mm.</summary>
    [JsonPropertyName("tf")] public required double Tf { get; init; }

    /// <summary>Altura livre da alma entre as mesas h, mm.</summary>
    [JsonPropertyName("h")] public required double H { get; init; }

    /// <summary>Altura plana da alma d' (descontados os raios de concordância), mm.</summary>
    [JsonPropertyName("dLinha")] public required double DPrime { get; init; }

    /// <summary>Área, cm².</summary>
    [JsonPropertyName("A")] public required double AreaCm2 { get; init; }

    /// <summary>Momento de inércia em torno de X-X, cm⁴.</summary>
    [JsonPropertyName("Ix")] public required double IxCm4 { get; init; }

    /// <summary>Módulo resistente elástico em torno de X-X, cm³.</summary>
    [JsonPropertyName("Wx")] public required double WxCm3 { get; init; }

    /// <summary>Raio de giração em torno de X-X, cm.</summary>
    [JsonPropertyName("rx")] public required double RxCm { get; init; }

    /// <summary>Módulo plástico em torno de X-X, cm³.</summary>
    [JsonPropertyName("Zx")] public required double ZxCm3 { get; init; }

    /// <summary>Momento de inércia em torno de Y-Y, cm⁴.</summary>
    [JsonPropertyName("Iy")] public required double IyCm4 { get; init; }

    /// <summary>Módulo resistente elástico em torno de Y-Y, cm³.</summary>
    [JsonPropertyName("Wy")] public required double WyCm3 { get; init; }

    /// <summary>Raio de giração em torno de Y-Y, cm.</summary>
    [JsonPropertyName("ry")] public required double RyCm { get; init; }

    /// <summary>Módulo plástico em torno de Y-Y, cm³.</summary>
    [JsonPropertyName("Zy")] public required double ZyCm3 { get; init; }

    /// <summary>Raio de giração rt da mesa comprimida mais um terço da alma comprimida, cm.</summary>
    [JsonPropertyName("rt")] public required double RtCm { get; init; }

    /// <summary>Constante de torção It (J), cm⁴.</summary>
    [JsonPropertyName("It")] public required double JCm4 { get; init; }

    /// <summary>Constante de empenamento Cw, cm⁶.</summary>
    [JsonPropertyName("Cw")] public required double CwCm6 { get; init; }

    /// <summary>Área de superfície por metro de perfil u, m²/m (pintura e proteção contra fogo).</summary>
    [JsonPropertyName("u")] public required double SurfacePerMeter { get; init; }

    /// <summary>Perfil tipo H (mesas largas), marcado com "(H)" no catálogo.</summary>
    [JsonPropertyName("tipoH")] public bool IsHShape { get; init; }

    /// <summary>Bitola produzida sob encomenda.</summary>
    [JsonPropertyName("sobEncomenda")] public bool MadeToOrder { get; init; }

    /// <summary>Designação equivalente em polegadas e lb/ft. Ex.: "W 12 x 26".</summary>
    [JsonPropertyName("polegadas")] public string ImperialDesignation { get; init; } = "";

    /// <summary>Raio de concordância entre alma e mesa, mm: (h − d')/2.</summary>
    [JsonIgnore] public double FilletRadius => (H - DPrime) / 2;

    /// <summary>Esbeltez da mesa, bf/(2·tf).</summary>
    [JsonIgnore] public double FlangeSlenderness => Bf / (2 * Tf);

    /// <summary>Esbeltez da alma, d'/tw.</summary>
    [JsonIgnore] public double WebSlenderness => DPrime / Tw;

    [JsonIgnore] public string Name => Designation;

    /// <summary>Propriedades tabeladas pelo fabricante, convertidas para metros.</summary>
    [JsonIgnore]
    public SectionProperties Properties => _properties ??= new SectionProperties
    {
        Area = AreaCm2 * 1e-4,
        Width = Bf * 1e-3,
        Height = D * 1e-3,
        CentroidX = Bf * 1e-3 / 2,
        CentroidY = D * 1e-3 / 2,
        Ix = IxCm4 * 1e-8,
        Iy = IyCm4 * 1e-8,
        Wx = WxCm3 * 1e-6,
        Wy = WyCm3 * 1e-6,
        Zx = ZxCm3 * 1e-6,
        Zy = ZyCm3 * 1e-6,
        J = JCm4 * 1e-8,
        Cw = CwCm6 * 1e-12,
    };

    /// <summary>
    /// Seção paramétrica com as dimensões do perfil, em metros. As propriedades dela são calculadas
    /// pela geometria e servem para conferir os valores tabelados.
    /// </summary>
    public ISection ToShape() =>
        new(D * 1e-3, Bf * 1e-3, Tw * 1e-3, Tf * 1e-3, FilletRadius * 1e-3, Designation);

    public bool Equals(RolledIProfile? other) => other is not null && Designation == other.Designation;

    public override int GetHashCode() => Designation.GetHashCode();

    public override string ToString() => Designation;
}
