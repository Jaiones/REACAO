using System.Text.Json.Serialization;

namespace Reacao.Core.Model;

/// <summary>Tipo do material, para as normas (ADR 0049).</summary>
public enum MaterialKind
{
    /// <summary>Não informado: a norma usa a opção do projeto ou o coeficiente mais desfavorável.</summary>
    Unspecified,

    /// <summary>Aço estrutural.</summary>
    Steel,

    /// <summary>Concreto moldado no local.</summary>
    CastInPlaceConcrete,

    /// <summary>Concreto pré-moldado.</summary>
    PrecastConcrete,

    /// <summary>Madeira.</summary>
    Timber,

    /// <summary>Alumínio.</summary>
    Aluminum,

    /// <summary>Alvenaria.</summary>
    Masonry,

    /// <summary>Outro material.</summary>
    Other,
}

/// <summary>
/// Material elástico linear.
/// O núcleo não converte unidades: use um sistema consistente (recomendado: kN e m).
/// </summary>
/// <param name="Name">Nome, por exemplo "ASTM A572 Gr.50".</param>
/// <param name="ElasticModulus">Módulo de elasticidade E.</param>
/// <param name="UnitWeight">Peso específico γ, usado no peso próprio. Zero desliga o peso próprio do material.</param>
/// <param name="ShearModulus">
/// Módulo de elasticidade transversal G, usado na rigidez à torção (G·J) do modelo espacial.
/// O modelo plano não usa. Informe o valor explicitamente: o núcleo não presume um coeficiente de Poisson.
/// </param>
/// <param name="MassDensity">Massa específica ρ (massa por volume, em unidades consistentes), usada na análise modal.</param>
/// <param name="ThermalExpansion">Coeficiente de dilatação térmica α (por grau), usado nas cargas de temperatura.</param>
public sealed record Material(
    string Name,
    double ElasticModulus,
    double UnitWeight = 0.0,
    double ShearModulus = 0.0,
    double ThermalExpansion = 0.0,
    double MassDensity = 0.0)
{
    /// <summary>
    /// Tipo do material, para as normas: o γ do peso próprio da NBR 8681 sai daqui (estrutura de aço, pré-moldada ou
    /// de madeira, moldada no local). Não muda a rigidez nem o peso; o padrão é não informado.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public MaterialKind Kind { get; init; }

    /// <summary>
    /// Resistência ao escoamento f_y (kN/m²) do aço ou alumínio do usuário (formato 37, ADR 0261); nula = a norma acha pelo
    /// nome do catálogo. Concreto e madeira seguem pela classe no nome.
    /// </summary>
    public double? Fy { get; init; }

    /// <summary>Resistência à ruptura f_u (kN/m²), com <see cref="Fy"/>; nula = pelo nome do catálogo.</summary>
    public double? Fu { get; init; }

    /// <summary>
    /// Resistência característica à compressão f_ck (kN/m²) do concreto, ou f_c0,k da madeira (formato 48, ADR 0272);
    /// nula = a norma acha pela classe no nome.
    /// </summary>
    public double? Fck { get; init; }

    /// <summary>Classe do material como texto, por exemplo "C30" ou "D40" (formato 48); nula = pela classe no nome.</summary>
    public string? Grade { get; init; }
}
