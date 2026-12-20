using Reacao.Core.Model;
using Reacao.Solver;

namespace Reacao.Connections.Model;

/// <summary>Um ponto da curva momento-rotação da ligação.</summary>
/// <param name="Moment">M (kN·m).</param>
/// <param name="Rotation">φ da ligação (rad), já sem a flexão elástica do trecho da viga na malha.</param>
/// <param name="PlasticStrain">Maior ε̄p entre as cascas neste passo.</param>
public sealed record FemMomentRotationPoint(double Moment, double Rotation, double PlasticStrain);

/// <summary>Curva momento-rotação da ligação pelos elementos finitos (8.8c).</summary>
/// <param name="Points">Passos convergidos, da origem em diante.</param>
/// <param name="Resistant">M_j,Rd: momento em que alguma peça chega a ε̄p = 5% (interpolado entre passos), ou o maior momento da curva se nenhuma chegou.</param>
/// <param name="ReachedLimit">Alguma peça chegou a 5% dentro da curva; falso = <see cref="Resistant"/> é só o maior momento alcançado.</param>
/// <param name="Initial">S_j,ini (kN·m/rad), da análise linear.</param>
/// <param name="Secant">S_j = M_Ed/φ(M_Ed) na curva, quando se dá M_Ed e ele não passa do maior momento da curva.</param>
/// <param name="Rigidity">Classificação pela NBR 8800 (6.1.2) com S_j,ini.</param>
/// <param name="Problem">Mensagem do solver quando a curva parou antes do alvo de rotação.</param>
public sealed record FemMomentRotation(IReadOnlyList<FemMomentRotationPoint> Points, double Resistant, bool ReachedLimit, double Initial, double? Secant,
    Codes.Nbr.ConnectionRigidity Rigidity, string? Problem);

public static partial class ConnectionFem
{
    /// <summary>
    /// Curva momento-rotação (8.8c, ADR 0163), como a análise de rigidez do fluxo de referência: momento no eixo forte
    /// da viga apoiada, aplicado por controle de rotação da ponta em <paramref name="steps"/> passos até 4 vezes a
    /// rotação elástica do momento plástico da viga (assim a curva passa do pico mesmo em ligação mais forte que a
    /// viga). Cascas em camadas como em <see cref="Plastic"/>; o momento resistente é o da deformação plástica de 5%
    /// (EN 1993-1-5, anexo C.8).
    /// </summary>
    /// <param name="momentEd">M_Ed para a rigidez secante; nulo = sem secante.</param>
    /// <param name="rotation">Rotação final da ponta da viga (rad); nula = 4 vezes a elástica do momento plástico da viga.</param>
    public static FemMomentRotation MomentRotation(StructuralModel model, GenericConnection c, double? momentEd = null, int steps = 12,
        double meshSize = 0.025, double depths = 2, double concreteModulus = DefaultConcreteModulus, double? rotation = null)
    {
        var (beam, axis, inertia, length, z) = BeamBending(model, c, depths);
        if (steps < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(steps), "A curva precisa de pelo menos um passo.");
        }

        var probe = Analyze(model, c, new[] { new MemberLoad(beam.Id, Vector3.Zero, axis) }, meshSize, depths, concreteModulus);
        var mpl = z * probe.Parts.First(p => p.Part == -beam.Id).Fy;
        var linear = Analyze(model, c, new[] { new MemberLoad(beam.Id, Vector3.Zero, axis * mpl) }, meshSize, depths, concreteModulus);
        var end = linear.Mesh.GetNode(linear.EndNodes[beam.Id]);
        var u = linear.Result.Displacement(end.Id);
        double Phi(double m, Vector3 rotation) => Vector3.Dot(rotation, axis) - m * length / (SteelE * inertia);
        var initial = mpl / Math.Abs(Phi(mpl, new Vector3(u.Rx, u.Ry, u.Rz)));

        // Grau de controle: a componente global da rotação em que o eixo do momento mais pesa.
        var a = new[] { axis.X, axis.Y, axis.Z };
        var component = Array.IndexOf(a, a.MaxBy(Math.Abs));
        var elastic = new[] { u.Rx, u.Ry, u.Rz }[component];
        IReadOnlyList<LayeredShellStep> run = Array.Empty<LayeredShellStep>();
        string? problem = null;
        try
        {
            // Pivô por linha (Motor, #534): os elos rígidos ao lado das cascas plastificadas dariam um falso "singular".
            run = LayeredShellAnalysis.Run(linear.Mesh, linear.Mesh.LoadCases[0], Sections(linear),
                new LayeredShellOptions { Steps = steps, ControlNode = end, ControlComponent = 3 + component, TargetDisplacement = rotation is { } target ? Math.Sign(elastic) * target : 4 * elastic, PivotPerRow = true, StopAtFailure = true });
            if (run.Count < steps)
            {
                problem = $"A curva parou no passo {run.Count} de {steps}: o passo seguinte não convergiu.";
            }
        }
        catch (InvalidOperationException e)
        {
            problem = e.Message;
        }

        var points = new List<FemMomentRotationPoint> { new(0, 0, 0) };
        var growth = 0.0;
        foreach (var step in run)
        {
            // Depois do pico o solver pode aceitar passos com o fator de carga disparando (critério relativo a |λ|): a
            // curva para no primeiro salto maior que o dobro do maior avanço até ali, ou no fator negativo.
            var previous = points[^1].Moment / mpl;
            if (step.LoadFactor < 0 || (points.Count > 2 && step.LoadFactor - previous > 2 * growth))
            {
                problem = $"A curva parou em λ = {previous:G4}: o passo seguinte saltou para λ = {step.LoadFactor:G4}.";
                break;
            }

            growth = Math.Max(growth, step.LoadFactor - previous);
            var r = step.Displacements[end.Id];
            var m = step.LoadFactor * mpl;
            points.Add(new FemMomentRotationPoint(m, Phi(m, new Vector3(r.Rx, r.Ry, r.Rz)), step.PlasticStrain.Values.DefaultIfEmpty(0).Max()));
        }

        var limit = points.FindIndex(p => p.PlasticStrain >= PlasticLimit);
        var resistant = limit > 0
            ? Interpolate(points[limit - 1].PlasticStrain, points[limit].PlasticStrain, points[limit - 1].Moment, points[limit].Moment, PlasticLimit)
            : points.Max(p => p.Moment);
        return new FemMomentRotation(points, resistant, limit > 0, initial, Secant(points, momentEd), Classify(beam, initial, inertia),
            problem);
    }

    private static double Interpolate(double x0, double x1, double y0, double y1, double x) => x1 == x0 ? y1 : y0 + (y1 - y0) * (x - x0) / (x1 - x0);

    /// <summary>S_j = M_Ed/φ no primeiro trecho da curva que chega a M_Ed.</summary>
    private static double? Secant(IReadOnlyList<FemMomentRotationPoint> points, double? momentEd)
    {
        if (momentEd is not { } m || m <= 0)
        {
            return null;
        }

        for (var i = 1; i < points.Count; i++)
        {
            if (points[i].Moment >= m)
            {
                return m / Interpolate(points[i - 1].Moment, points[i].Moment, points[i - 1].Rotation, points[i].Rotation, m);
            }
        }

        return null;
    }
}
