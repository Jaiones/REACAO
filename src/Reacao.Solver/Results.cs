namespace Reacao.Solver;

/// <summary>Deslocamentos e rotações de um nó (eixos globais; rotações pela regra da mão direita, em radianos).</summary>
public sealed record NodeDisplacement(int NodeId, double Ux, double Uy, double Uz, double Rx, double Ry, double Rz);

/// <summary>
/// Reação de apoio (forças e momentos que o apoio exerce sobre a estrutura, eixos globais).
/// Inclui a força das molas.
/// </summary>
public sealed record SupportReaction(int NodeId, double Fx, double Fy, double Fz, double Mx, double My, double Mz);

/// <summary>
/// Esforços nas extremidades da barra deformável, no sistema local, na convenção do método da rigidez:
/// forças e momentos positivos no sentido dos eixos locais (mão direita), atuando sobre a barra.
/// I = extremidade inicial, J = extremidade final. Com trechos rígidos, são os esforços no fim do trecho rígido,
/// não no nó.
/// </summary>
public sealed record MemberEndForces(
    int MemberId,
    double FxI, double FyI, double FzI, double MxI, double MyI, double MzI,
    double FxJ, double FyJ, double FzJ, double MxJ, double MyJ, double MzJ);

/// <summary>
/// Esforços internos numa seção da barra, obtidos pelo equilíbrio do trecho entre a extremidade inicial e a seção
/// (convenção de engenharia, Martha, apêndice A, estendida ao espaço).
/// <list type="bullet">
/// <item>N: normal, positivo = tração.</item>
/// <item>Vy, Vz: cortantes nas direções locais y e z (resultante das forças à esquerda da seção).</item>
/// <item>T: torção, positiva quando o momento na face de normal +x aponta para +x.</item>
/// <item>My: fletor em torno de y, positivo quando traciona a face do lado −z local.</item>
/// <item>Mz: fletor em torno de z, positivo quando traciona a face do lado −y local.</item>
/// </list>
/// Numa viga horizontal sem giro de seção, z local aponta para cima: My positivo traciona a face de baixo.
/// </summary>
public sealed record InternalForces(double X, double N, double Vy, double Vz, double T, double My, double Mz);

/// <summary>Resultante de forças e de momentos em torno da origem global.</summary>
public sealed record Resultant(double Fx, double Fy, double Fz, double Mx, double My, double Mz);

/// <summary>
/// Conferência de equilíbrio global: cargas aplicadas mais reações devem somar zero.
/// </summary>
/// <param name="ForceScale">Soma dos módulos das forças aplicadas e das reações (escala para a tolerância).</param>
/// <param name="MomentScale">Soma dos módulos dos momentos, em torno da origem, das cargas e das reações.</param>
public sealed record EquilibriumCheck(
    Resultant AppliedLoads,
    Resultant Reactions,
    double ForceScale = 0.0,
    double MomentScale = 0.0)
{
    public Resultant Residual => new(
        AppliedLoads.Fx + Reactions.Fx,
        AppliedLoads.Fy + Reactions.Fy,
        AppliedLoads.Fz + Reactions.Fz,
        AppliedLoads.Mx + Reactions.Mx,
        AppliedLoads.My + Reactions.My,
        AppliedLoads.Mz + Reactions.Mz);

    /// <summary>
    /// Verdadeiro quando o resíduo é desprezível frente às cargas aplicadas e às reações.
    /// A escala é a soma dos módulos, não a resultante: num caso só de recalques ou de temperatura as reações se
    /// equilibram entre si e a resultante é nula.
    /// </summary>
    public bool IsSatisfied(double relativeTolerance = 1e-8)
    {
        static double MaxF(Resultant r) => Math.Max(Math.Abs(r.Fx), Math.Max(Math.Abs(r.Fy), Math.Abs(r.Fz)));
        static double MaxM(Resultant r) => Math.Max(Math.Abs(r.Mx), Math.Max(Math.Abs(r.My), Math.Abs(r.Mz)));

        // Escalas separadas por dimensão: a de momentos só com momentos (das cargas e reações em torno da origem), para
        // que a tolerância dos momentos não dependa da unidade de comprimento nem fique frouxa quando as forças são grandes.
        var scaleF = Math.Max(Math.Max(1.0, ForceScale), Math.Max(MaxF(AppliedLoads), MaxF(Reactions)));
        var scaleM = Math.Max(Math.Max(1.0, MomentScale), Math.Max(MaxM(AppliedLoads), MaxM(Reactions)));
        var r = Residual;
        return MaxF(r) <= relativeTolerance * scaleF && MaxM(r) <= relativeTolerance * scaleM;
    }
}

/// <summary>Formulação da matriz de massa das barras.</summary>
public enum MassFormulation
{
    /// <summary>Massa consistente com as funções de forma da barra (acopla translações e rotações).</summary>
    Consistent,

    /// <summary>Massa concentrada: metade da massa da barra em cada nó, só nas translações.</summary>
    Lumped,
}

/// <summary>
/// Massa concentrada num nó (unidade consistente: força·tempo²/comprimento). <paramref name="Mass"/> vale nas três
/// translações; X, Y e Z trocam o valor numa direção (zero tira a massa daquela direção). As inércias de rotação
/// (força·tempo²·comprimento) são opcionais.
/// </summary>
public sealed record NodalMass(Reacao.Core.Model.Node Node, double Mass)
{
    public double? X { get; init; }
    public double? Y { get; init; }
    public double? Z { get; init; }
    public double InertiaX { get; init; }
    public double InertiaY { get; init; }
    public double InertiaZ { get; init; }

    /// <summary>Massas nas seis direções do nó (três translações e três rotações).</summary>
    public double[] Values => new[] { X ?? Mass, Y ?? Mass, Z ?? Mass, InertiaX, InertiaY, InertiaZ };
}

/// <summary>Solver do sistema de equações da análise linear.</summary>
public enum EquationSolver
{
    /// <summary>Fatoração de Cholesky em perfil (padrão): exata, detecta mecanismos.</summary>
    Direct,

    /// <summary>Gradientes conjugados precondicionados: memória proporcional à matriz, para modelos muito grandes.</summary>
    Iterative,
}
