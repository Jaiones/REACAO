namespace Reacao.Core.Model;

/// <summary>
/// Material elástico linear.
/// O núcleo não converte unidades: use um sistema consistente (recomendado: kN e m).
/// </summary>
/// <param name="Name">Nome, por exemplo "ASTM A572 Gr.50".</param>
/// <param name="ElasticModulus">Módulo de elasticidade E.</param>
/// <param name="UnitWeight">Peso específico γ, usado no peso próprio. Zero desliga o peso próprio do material.</param>
public sealed record Material(string Name, double ElasticModulus, double UnitWeight = 0.0);
