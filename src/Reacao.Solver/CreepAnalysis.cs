using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Solver.Linear;

namespace Reacao.Solver;

/// <summary>
/// Fluência e retração de uma barra num intervalo de tempo: coeficiente de fluência φ(t, t0) e deformação de
/// retração no intervalo (negativa = encurta). Os valores vêm da norma ou do ensaio — por exemplo, do anexo A da
/// ABNT NBR 6118:2014 —; o motor não os calcula.
/// </summary>
public sealed record CreepProperties(double Creep, double Shrinkage = 0.0);

/// <summary>
/// Estado depois da fluência e da retração: o estado inicial elástico mais a variação no intervalo. Os esforços das
/// barras incluem a redistribuição entre peças de idades ou materiais diferentes.
/// </summary>
public sealed class CreepResult : IResultState
{
    private readonly AnalysisResult _increment;
    private readonly AnalysisResult _homogeneous;
    private readonly IReadOnlyDictionary<int, double> _factor;

    internal CreepResult(
        AnalysisResult initial, AnalysisResult increment, AnalysisResult homogeneous, IReadOnlyDictionary<int, double> factor)
    {
        Initial = initial;
        _increment = increment;
        _homogeneous = homogeneous;
        _factor = factor;
    }

    /// <summary>Estado elástico no instante do carregamento.</summary>
    public AnalysisResult Initial { get; }

    public NodeDisplacement Displacement(int nodeId)
    {
        var a = Initial.Displacement(nodeId);
        var b = _increment.Displacement(nodeId);
        return new NodeDisplacement(nodeId, a.Ux + b.Ux, a.Uy + b.Uy, a.Uz + b.Uz, a.Rx + b.Rx, a.Ry + b.Ry, a.Rz + b.Rz);
    }

    public SupportReaction Reaction(int nodeId)
    {
        var a = Initial.Reaction(nodeId);
        var b = _increment.Reaction(nodeId);
        return new SupportReaction(nodeId, a.Fx + b.Fx, a.Fy + b.Fy, a.Fz + b.Fz, a.Mx + b.Mx, a.My + b.My, a.Mz + b.Mz);
    }

    public InternalForces InternalForcesAt(int memberId, double x)
    {
        var a = Initial.InternalForcesAt(memberId, x);
        var b = _increment.InternalForcesAt(memberId, x);
        var k = _factor.GetValueOrDefault(memberId);
        var h = k == 0 ? new InternalForces(x, 0, 0, 0, 0, 0, 0) : _homogeneous.InternalForcesAt(memberId, x);
        return new InternalForces(
            x, a.N + b.N - k * h.N, a.Vy + b.Vy - k * h.Vy, a.Vz + b.Vz - k * h.Vz, a.T + b.T - k * h.T,
            a.My + b.My - k * h.My, a.Mz + b.Mz - k * h.Mz);
    }

    public ShellForces Shell(int shellId)
    {
        var a = Initial.Shell(shellId);
        var b = _increment.Shell(shellId);
        return new ShellForces(
            shellId, a.Nx + b.Nx, a.Ny + b.Ny, a.Nxy + b.Nxy, a.Mx + b.Mx, a.My + b.My, a.Mxy + b.Mxy, a.Qx + b.Qx, a.Qy + b.Qy);
    }
}

/// <summary>
/// Fluência e retração do concreto em estruturas de barras pelo método do módulo efetivo ajustado pela idade
/// (Trost, 1967; Bažant, "Prediction of concrete creep effects using age-adjusted effective modulus method", ACI
/// Journal, 1972): para carga aplicada em t0 e mantida, ε(t) = σ0·(1 + φ)/E + Δσ·(1 + χ·φ)/E + ε_cs, com χ o
/// coeficiente de envelhecimento (0,8 em geral). O intervalo é resolvido de uma vez: estrutura com E/(1 + χ·φ) em
/// cada barra, sob as deformações impostas φ·ε0 e ε_cs. Peças sem fluência (aço) ou com φ diferentes redistribuem
/// esforços; numa estrutura homogênea só os deslocamentos crescem, por (1 + φ).
/// </summary>
/// <remarks>
/// Vale para um intervalo com o esquema estático constante e a carga mantida. Uma história com várias idades de
/// carregamento ou mudança de esquema é uma sequência de intervalos, cada um partindo do estado anterior; hoje a
/// análise parte do estado elástico do caso dado. Cascas e sólidos entram sem fluência.
/// </remarks>
public static class CreepAnalysis
{
    public static CreepResult Run(
        StructuralModel model, LoadCase sustained, IReadOnlyDictionary<Member, CreepProperties> properties, double aging = 0.8)
    {
        TimeProperties.CheckAging(aging);
        if (properties.Values.Any(p => !double.IsFinite(p.Creep) || p.Creep < 0 || !double.IsFinite(p.Shrinkage)))
        {
            throw new ArgumentException("O coeficiente de fluência precisa ser finito e não negativo e a retração, finita.");
        }

        if (sustained.SupportDisplacements.Any(d => d.Values.Any(v => v != 0)))
        {
            throw new NotSupportedException("A análise de fluência não aceita recalques impostos no caso de carga mantido.");
        }

        if (model.Members.Any(m => m.AxialLimit != AxialLimit.None || m.Foundation is { Contact: not FoundationContact.Both })
            || model.Shells.Any(sh => sh.FoundationModulus > 0 && sh.FoundationContact != FoundationContact.Both))
        {
            throw new NotSupportedException("A análise de fluência não aceita barras de um só sentido nem base que descola.");
        }

        var initial = LinearStaticAnalysis.RunOnce(model, sustained, new LinearStaticAnalysis.SolveOptions(), out var snapshot);
        var chol = Cholesky.TryFactor(snapshot.Stiffness, out _) ?? throw new InvalidOperationException("Estrutura instável.").With("ESTRUTURA_INSTAVEL");
        var q0 = chol.Solve(snapshot.ReducedLoad);
        // Parte homogênea do estado inicial: os mesmos deslocamentos sem as cargas nas barras (K·u de cada barra).
        var homogeneous = ModalAnalysis.Recover(model, null, q0);

        foreach (var (member, p) in properties)
        {
            if (p.Creep < 0)
            {
                throw new ArgumentException($"Barra {member.Id}: coeficiente de fluência negativo.");
            }
        }

        // Cópia do modelo com as rigidezes ajustadas.
        var adjusted = AdjustedModel(model, properties.ToDictionary(kv => kv.Key.Id, kv => 1 / (1 + aging * kv.Value.Creep)));
        var factor = new Dictionary<int, double>();
        var load = new LoadCase("fluência e retração");
        var nodal = new Dictionary<int, double[]>();
        foreach (var (member, p) in properties)
        {
            var reduction = 1 / (1 + aging * p.Creep);
            var replaced = adjusted.GetMember(member.Id);

            var k = p.Creep * reduction;
            factor[member.Id] = k;
            if (k != 0)
            {
                var forces = homogeneous.NodeForces[member.Id];
                foreach (var (node, offset) in new[] { (member.Start, 0), (member.End, 6) })
                {
                    if (!nodal.TryGetValue(node.Id, out var sum))
                    {
                        nodal[node.Id] = sum = new double[6];
                    }

                    for (var c = 0; c < 6; c++)
                    {
                        sum[c] += k * forces[offset + c];
                    }
                }
            }

            if (p.Shrinkage != 0)
            {
                load.Add(new MemberElongation(replaced, p.Shrinkage * replaced.Length));
            }
        }

        foreach (var (id, f) in nodal)
        {
            load.Add(new NodalLoad(adjusted.GetNode(id), f[0], f[1], f[2], f[3], f[4], f[5]));
        }

        var increment = LinearStaticAnalysis.Run(adjusted, load);
        return new CreepResult(initial, increment, homogeneous, factor);
    }

    /// <summary>Cópia do modelo com todas as rigidezes de cada barra listada multiplicadas pelo fator dado.</summary>
    internal static StructuralModel AdjustedModel(StructuralModel model, IReadOnlyDictionary<int, double> reductions)
    {
        var adjusted = ModelFile.FromJson(ModelFile.ToJson(model));
        foreach (var (id, reduction) in reductions)
        {
            var copy = adjusted.GetMember(id);
            var current = (copy.Modifiers ?? new StiffnessModifiers()).Values;
            adjusted.RemoveMember(copy.Id);
            adjusted.AddMember(new Member(copy.Id, copy.Start, copy.End, copy.Section, copy.Material, copy.Behavior)
            {
                RollAngle = copy.RollAngle,
                ConnectionAtStart = copy.ConnectionAtStart,
                ConnectionAtEnd = copy.ConnectionAtEnd,
                OffsetAtStart = copy.OffsetAtStart,
                OffsetAtEnd = copy.OffsetAtEnd,
                WarpingRestraint = copy.WarpingRestraint,
                SectionAtEnd = copy.SectionAtEnd,
                SectionStations = copy.SectionStations,
                InertiaVariation = copy.InertiaVariation,
                Foundation = copy.Foundation,
                Modifiers = new StiffnessModifiers(
                    current[0] * reduction, current[1] * reduction, current[2] * reduction, current[3] * reduction,
                    current[4] * reduction, current[5] * reduction),
            });
        }

        return adjusted;
    }
}
