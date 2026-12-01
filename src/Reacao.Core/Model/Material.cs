namespace Reacao.Core.Model;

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
    double MassDensity = 0.0);
