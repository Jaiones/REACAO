namespace Reacao.Solver;

/// <summary>Deslocamentos de um nó (eixos globais; rotação anti-horária positiva, em radianos).</summary>
public sealed record NodeDisplacement(int NodeId, double Ux, double Uy, double Rz);

/// <summary>
/// Reação de apoio (força que o apoio exerce sobre a estrutura, eixos globais).
/// Inclui a força das molas.
/// </summary>
public sealed record SupportReaction(int NodeId, double Fx, double Fy, double Mz);

/// <summary>
/// Esforços nas extremidades da barra, no sistema local, na convenção do método da rigidez
/// (forças no sentido dos eixos locais e momentos anti-horários positivos, atuando sobre a barra).
/// </summary>
public sealed record MemberEndForces(int MemberId, double Ni, double Vi, double Mi, double Nj, double Vj, double Mj);

/// <summary>
/// Esforços internos numa seção da barra, na convenção de engenharia (Martha, apêndice A):
/// normal positivo = tração; momento positivo = traciona a face do lado −y local
/// (em viga horizontal da esquerda para a direita: tração embaixo).
/// </summary>
public sealed record InternalForces(double X, double N, double V, double M);

/// <summary>Resultante de forças e momento em torno da origem global.</summary>
public sealed record Resultant(double Fx, double Fy, double Mz);

/// <summary>
/// Conferência de equilíbrio global: cargas aplicadas mais reações devem somar zero.
/// </summary>
public sealed record EquilibriumCheck(Resultant AppliedLoads, Resultant Reactions)
{
    public Resultant Residual => new(
        AppliedLoads.Fx + Reactions.Fx,
        AppliedLoads.Fy + Reactions.Fy,
        AppliedLoads.Mz + Reactions.Mz);

    /// <summary>Verdadeiro quando o resíduo é desprezível frente às cargas aplicadas.</summary>
    public bool IsSatisfied(double relativeTolerance = 1e-8)
    {
        var scaleF = Math.Max(1.0, Math.Max(Math.Abs(AppliedLoads.Fx), Math.Abs(AppliedLoads.Fy)));
        var scaleM = Math.Max(1.0, Math.Abs(AppliedLoads.Mz));
        return Math.Abs(Residual.Fx) <= relativeTolerance * scaleF
            && Math.Abs(Residual.Fy) <= relativeTolerance * scaleF
            && Math.Abs(Residual.Mz) <= relativeTolerance * Math.Max(scaleM, scaleF);
    }
}
