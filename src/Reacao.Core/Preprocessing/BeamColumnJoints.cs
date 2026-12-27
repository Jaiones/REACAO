using Reacao.Core.Model;

namespace Reacao.Core.Preprocessing;

/// <summary>Ponta de viga de concreto num pilar de concreto: o que a dimensão do nó muda no pórtico.</summary>
/// <param name="MemberId">Viga.</param>
/// <param name="AtStart">Verdadeiro na ponta inicial.</param>
/// <param name="RigidLength">Trecho rígido do eixo do pilar para dentro da viga (m): até a face, menos 0,3·h (NBR 6118:2023, 14.6.2.1); 0 com menos de 5 cm.</param>
/// <param name="WidthRatio">Parte da largura do pilar que resiste ao giro da viga (1 = toda).</param>
/// <param name="Spring">Mola de flexão que dá ao pilar só essa parte (kN·m/rad); infinita sem ela.</param>
public sealed record BeamColumnEnd(int MemberId, bool AtStart, double RigidLength, double WidthRatio, double Spring);

/// <summary>
/// Nó viga–pilar com dimensão em prédios de concreto: trecho rígido na região comum (<see cref="AnalysisSettings.RigidJoints"/>) e
/// pilar alongado que só trabalha numa faixa quando a viga chega na direção fina dele (<see cref="AnalysisSettings.FlexibleWideColumns"/>).
/// </summary>
/// <remarks>
/// Faixa efetiva: largura da viga mais, de cada lado, o que houver de pilar até 1/4 do pé-direito. Vem de malha de sólidos do nó, comparada
/// com o pilar em barra de eixo a eixo (pilar de 20 cm, viga 20 × 50, 3 m entre inflexões): viga na ponta de pilar de 2 m, 0,97 m na malha
/// e 0,95 m na regra; de 1 m, 0,90 e 0,95; pé-direito de 4 m, 1,04 e 1,20; viga no meio, 2,09 e 1,70. O teste <c>KimuraTests</c> repete com casca. A
/// rigidez do pilar é a de curvatura dupla (6·E·I/H por lance).
/// </remarks>
public static class BeamColumnJoints
{
    /// <summary>Rigidez do trecho rígido: 400 vezes a flexão e o cortante da viga por metro de trecho (28 vezes com 7 cm, 240 com 60 cm), o que dá sempre a mesma folga de giro. Com 100 vezes em 7 cm, o P-Delta do prédio de Paiva ia de 4 a 11 iterações, pelo arredondamento.</summary>
    internal static StiffnessModifiers Stiffen(StiffnessModifiers? own, double length)
    {
        var factor = Math.Max(1, 400 * length);
        var k = own ?? new StiffnessModifiers();
        return k with { BendingY = factor * k.BendingY, BendingZ = factor * k.BendingZ, ShearY = factor * k.ShearY, ShearZ = factor * k.ShearZ };
    }

    private static bool IsConcrete(Member m) => m.Behavior == MemberBehavior.Frame && m.Material.Kind is MaterialKind.CastInPlaceConcrete or MaterialKind.PrecastConcrete;

    private static Vector3 Axis(Member m, int i)
    {
        var r = m.LocalAxes();
        return new(r[i, 0], r[i, 1], r[i, 2]);
    }

    // Ponto do eixo da barra no nó, com a disposição que é só desenho (a que entra no cálculo já está no StartPoint).
    private static Vector3 At(Member m, Node node)
    {
        var (start, end) = m.Placement is { AffectsAnalysis: false, IsNeutral: false } p ? p.AxisOffsets(m, m.Section.Bounds) : (Vector3.Zero, Vector3.Zero);
        return ReferenceEquals(m.Start, node) ? m.StartPoint + start : m.EndPoint + end;
    }

    /// <summary>Pontas em que a dimensão do nó conta (trecho rígido ou só parte da largura do pilar).</summary>
    public static IReadOnlyList<BeamColumnEnd> Ends(StructuralModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        var at = model.Members.Where(IsConcrete).SelectMany(m => new[] { (Node: m.Start, Member: m), (Node: m.End, Member: m) })
            .ToLookup(x => x.Node, x => x.Member, ReferenceEqualityComparer.Instance as IEqualityComparer<Node>);
        var ends = new List<BeamColumnEnd>();
        foreach (var beam in model.Members.Where(m => IsConcrete(m) && Math.Abs(Axis(m, 0).Z) < 0.2 && Math.Abs(Axis(m, 2).Z) > 0.95 && m.Section.Bounds is not null))
        {
            foreach (var start in new[] { true, false })
            {
                var node = start ? beam.Start : beam.End;
                var columns = at[node].Where(c => Math.Abs(Axis(c, 0).Z) > 0.95 && c.Section.Bounds is { } b
                    && c.Section.Area > 0.75 * (b.YMax - b.YMin) * (b.ZMax - b.ZMin)).ToList();
                if (columns.Count == 0)
                    continue;

                var into = Axis(beam, 0) * (start ? 1 : -1);
                var across = Axis(beam, 1);
                // A viga apoia no pilar de baixo; no pilar que nasce, no de cima.
                var column = columns.MinBy(c => Math.Min(c.Start.Z, c.End.Z))!;
                double Half(Member c, Vector3 d) => (Math.Abs(Vector3.Dot(d, Axis(c, 1))) * (c.Section.Bounds!.YMax - c.Section.Bounds.YMin)
                    + Math.Abs(Vector3.Dot(d, Axis(c, 2))) * (c.Section.Bounds.ZMax - c.Section.Bounds.ZMin)) / 2;
                var center = At(column, node) - At(beam, node);
                var bounds = beam.Section.Bounds!;
                var face = Half(column, into) + Vector3.Dot(center, into);
                var rigid = Math.Clamp(face - 0.3 * (bounds.ZMax - bounds.ZMin), 0, 0.45 * beam.Length);
                // Trecho rígido já dado pelo usuário no sentido da viga: vale o dele.
                if (Vector3.Dot(start ? beam.OffsetAtStart : beam.OffsetAtEnd, into) > 1e-6)
                    rigid = 0;

                var (ratio, spring) = (1.0, double.PositiveInfinity);
                // shortcut: viga que continua do outro lado do pilar fica como está: a mola entraria entre os dois vãos, e não
                // entre a viga e o pilar; separar pede um nó duplo no motor.
                var continues = at[node].Any(o => o != beam && Math.Abs(Axis(o, 0).Z) < 0.2
                    && Vector3.Dot(Axis(o, 0) * (ReferenceEquals(o.Start, node) ? 1 : -1), into) < -0.95);
                var aligned = Math.Max(Math.Abs(Vector3.Dot(into, Axis(column, 1))), Math.Abs(Vector3.Dot(into, Axis(column, 2)))) > 0.99;
                if (aligned && !continues && (start ? beam.ConnectionAtStart : beam.ConnectionAtEnd) == EndConnection.Rigid)
                {
                    var (half, side, height) = (Half(column, across), Vector3.Dot(center, across), columns.Max(c => c.Length));
                    var b = bounds.YMax - bounds.YMin;
                    double Side(double edge) => Math.Clamp(edge - b / 2, 0, height / 4);
                    ratio = Math.Min(1, (b + Side(half + side) + Side(half - side)) / (2 * half));
                    if (ratio < 0.99)
                    {
                        // Inércia que resiste ao giro da viga: a da flexão em torno do eixo transversal a ela.
                        spring = ratio / (1 - ratio) * columns.Sum(c => 6 * c.Material.ElasticModulus / c.Length
                            * (Math.Abs(Vector3.Dot(across, Axis(c, 1))) > 0.7 ? c.Section.InertiaY * (c.Modifiers?.BendingY ?? 1) : c.Section.InertiaZ * (c.Modifiers?.BendingZ ?? 1)));
                    }
                    else
                    {
                        ratio = 1;
                    }
                }

                if (rigid > 0.05 || ratio < 1)
                    ends.Add(new(beam.Id, start, rigid > 0.05 ? rigid : 0, ratio, spring));
            }
        }

        return ends;
    }
}
