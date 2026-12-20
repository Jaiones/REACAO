namespace Reacao.Core.Model;

/// <summary>
/// Conta de uma barra de exemplo, para a apostila explicar como o motor pensa (ADR 0019, item 4.3). Só números, já
/// calculados pelo motor: quem preenche é o <c>Reacao.Solver</c> e quem apresenta é o <c>Reacao.Codes</c>. Graus de
/// liberdade locais na ordem [u, v, w, θx, θy, θz] da ponta inicial e depois da final; kN e m.
/// </summary>
/// <param name="MemberId">Barra.</param>
/// <param name="LoadCase">Caso de carga dos números.</param>
/// <param name="Length">Comprimento L (m).</param>
/// <param name="Rigidities">EA, EIy, EIz, GJ da barra.</param>
/// <param name="LocalStiffness">Rigidez local 12×12 sem liberações, k.</param>
/// <param name="Transformation">Matriz 12×12 que leva os deslocamentos globais dos nós às pontas da barra nos eixos locais, B.</param>
/// <param name="GlobalDisplacements">Deslocamentos dos dois nós nos eixos globais, u_g (12).</param>
/// <param name="LocalDisplacements">u = B·u_g (12).</param>
/// <param name="ElasticForces">Parcela das pontas que vem dos deslocamentos, k_c·u, com as liberações já condensadas (12).</param>
/// <param name="FixedEndForces">Parcela das cargas na própria barra com as pontas travadas (engastamento perfeito), f_0 (12).</param>
/// <param name="EndForces">Esforços nas pontas, f = k_c·u + f_0, como o resultado do motor (12).</param>
/// <param name="HasReleases">Verdadeiro quando a barra tem liberação ou ligação semirrígida: k_c difere de k.</param>
/// <param name="AppliedLoads">Resultante das cargas do caso no modelo inteiro [Fx, Fy, Fz, Mx, My, Mz].</param>
/// <param name="Reactions">Resultante das reações de apoio [Fx, Fy, Fz, Mx, My, Mz].</param>
public sealed record MemberWalkthrough(
    int MemberId,
    string LoadCase,
    double Length,
    IReadOnlyList<double> Rigidities,
    double[,] LocalStiffness,
    double[,] Transformation,
    IReadOnlyList<double> GlobalDisplacements,
    IReadOnlyList<double> LocalDisplacements,
    IReadOnlyList<double> ElasticForces,
    IReadOnlyList<double> FixedEndForces,
    IReadOnlyList<double> EndForces,
    bool HasReleases,
    IReadOnlyList<double> AppliedLoads,
    IReadOnlyList<double> Reactions);
