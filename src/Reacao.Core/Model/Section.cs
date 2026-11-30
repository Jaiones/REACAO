namespace Reacao.Core.Model;

/// <summary>
/// Propriedades geométricas da seção para o modelo plano.
/// </summary>
/// <param name="Name">Nome, por exemplo "W 310 × 32,7".</param>
/// <param name="Area">Área A.</param>
/// <param name="Inertia">Momento de inércia em torno do eixo perpendicular ao plano (flexão no plano do pórtico).</param>
public sealed record Section(string Name, double Area, double Inertia);
