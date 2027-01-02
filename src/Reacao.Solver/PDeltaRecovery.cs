using Reacao.Core.Model;
using Reacao.Core.Validation;
using static Reacao.Solver.LinearStaticAnalysis;

namespace Reacao.Solver;

/// <summary>
/// Resultado de uma combinação de 2ª ordem tirado dos deslocamentos: os esforços das cascas e as forças nos nós são calculados
/// quando alguém pede, então cada combinação guarda só os deslocamentos e os esforços das barras. Não segura a fatoração.
/// </summary>
internal sealed class PDeltaRecovery
{
    public (ShellElement Shell, IShellMatrices Matrices, int[] Map)[] Shells { get; }

    private readonly StructuralModel _model;
    private readonly int[] _nodeIds;
    private readonly Dictionary<int, int> _node;
    private readonly Dictionary<int, int> _shell = [];
    private readonly int[] _shellIds;
    // Linha da rigidez elástica de cada grau fixo de apoio.
    private readonly Dictionary<int, (int Dof, double K)[]> _supportRows = [];

    public PDeltaRecovery(StructuralModel model, int[] nodeIds, FactorCache? shared)
    {
        (_model, _nodeIds) = (model, nodeIds);
        _node = nodeIds.Select((id, i) => (id, i)).ToDictionary(x => x.id, x => x.i);
        Shells = model.Shells.Select(s => (s, ShellCache.Of(s).Matrices(imposedStrain: false), ShellMap(s, _node))).ToArray();
        _shellIds = Array.ConvertAll(Shells, s => s.Shell.Id);
        for (var s = 0; s < Shells.Length; s++)
        {
            _shell[Shells[s].Shell.Id] = s;
        }

        var stiffness = (shared ?? new FactorCache()).ElasticStiffness(model, _node, 6 * nodeIds.Length);
        foreach (var s in model.Supports)
        {
            for (var c = 0; c < 6; c++)
            {
                if (s.Fixes[c])
                {
                    var row = new List<(int, double)>();
                    foreach (var (j, value) in stiffness.Row(6 * _node[s.Node.Id] + c))
                    {
                        row.Add((j, value));
                    }

                    _supportRows[6 * _node[s.Node.Id] + c] = [.. row];
                }
            }
        }

        // Grau dependente de um mestre apoiado: a parte de 2ª ordem fora do equilíbrio nele passa à reação do mestre.
        if (model.HasConstraints)
        {
            foreach (var (dof, terms) in Dependents(model, _node))
            {
                foreach (var (master, coefficient) in terms.Where(t => t.Coefficient != 0 && _supportRows.ContainsKey(t.Dof)))
                {
                    _passed.Add((master, coefficient, dof, stiffness.Row(dof).Select(kv => (kv.Key, kv.Value)).ToArray()));
                }
            }
        }
    }

    private readonly List<(int Master, double Coefficient, int Dof, (int Dof, double K)[] Row)> _passed = [];

    /// <summary>
    /// Falso com temperatura em casca (a deformação imposta entra no esforço), rotação travada (a trava depende da rigidez) e
    /// estacas em grupo (as molas são acopladas): essas combinações seguem pelo caminho completo.
    /// </summary>
    public bool Applies(IReadOnlyList<(AnalysisResult Result, double Factor)> terms) =>
        _model.PileGroups.Count == 0
        && terms.All(t => !t.Result.ShellStrain && !t.Result.Diagnostics.Any(d => d.Code == "ROTACOES_TRAVADAS"));

    public AnalysisResult Result(string name, PDeltaPredictor.Prediction p, CaseData data, IReadOnlyList<(AnalysisResult Result, double Factor)> terms,
        int[] memberIds, double[] ends, IReadOnlyDictionary<int, (double Axial, double[] Ends)> secondOrder, double[][] caseU)
    {
        var u = p.U;
        var reactions = Reactions(p, terms);
        // As cargas fictícias −K_g·u têm resultante de força nula e momento N·Δ: o momento de 2ª ordem das cargas.
        var (loads, supports) = (new ResultantAccumulator(), new ResultantAccumulator());
        for (var n = 0; n < _nodeIds.Length; n++)
        {
            var at = _model.GetNode(_nodeIds[n]);
            var f = p.Force.AsSpan(6 * n, 6);
            loads.AddForce(new Vector3(at.X, at.Y, at.Z), f[..3].ToArray());
            loads.AddMoment(f[3..].ToArray());
        }

        foreach (var r in reactions.Values)
        {
            var at = _model.GetNode(r.NodeId);
            supports.AddForce(new Vector3(at.X, at.Y, at.Z), [r.Fx, r.Fy, r.Fz]);
            supports.AddMoment([r.Mx, r.My, r.Mz]);
        }

        var applied = loads.ToResultant();
        double forceScale = supports.ForceScale, momentScale = supports.MomentScale;
        foreach (var (result, factor) in terms)
        {
            var e = result.Equilibrium;
            var a = e.AppliedLoads;
            applied = new Resultant(applied.Fx + factor * a.Fx, applied.Fy + factor * a.Fy, applied.Fz + factor * a.Fz,
                applied.Mx + factor * a.Mx, applied.My + factor * a.My, applied.Mz + factor * a.Mz);
            forceScale += Math.Abs(factor) * e.ForceScale;
            momentScale += Math.Abs(factor) * e.MomentScale;
        }

        var endForces = PackedRows.EndForces(memberIds, ends);
        var notes = data.Issues.Where(i => i.Severity == IssueSeverity.Warning).Select(i => i.Diagnostic)
            .Concat(terms.Where(t => t.Factor != 0).SelectMany(t => t.Result.Diagnostics)).DistinctBy(d => d.Message).ToList();
        return new AnalysisResult(
            name,
            new ComputedRows<NodeDisplacement>(_nodeIds, id =>
            {
                var a = 6 * _node[id];
                return new NodeDisplacement(id, u[a], u[a + 1], u[a + 2], u[a + 3], u[a + 4], u[a + 5]);
            }),
            reactions,
            endForces,
            data.MemberLoads,
            new Dictionary<int, Resultant>(),
            _model,
            new EquilibriumCheck(applied, supports.ToResultant(), forceScale, momentScale),
            notes)
        {
            SecondOrder = secondOrder,
            NodeForces = new ComputedRows<double[]>(memberIds, id =>
            {
                ((PackedRows<MemberEndForces>)endForces).TryGetSpan(id, out var f);
                return MemberMatrices.TransposeMultiply(MemberCache.Of(_model.GetMember(id)).NodeToLocal, f.ToArray());
            }),
            ShellResults = new ComputedRows<ShellForces>(_shellIds, id => Shells[_shell[id]] is var s ? s.Matrices.Forces(Local(s, u)) : null!),
            ShellNodalResults = new ComputedRows<(ShellForces[], double[,])>(_shellIds, id =>
            {
                var s = Shells[_shell[id]];
                var local = Local(s, u);
                var at = new ShellForces[s.Map.Length / 6];
                for (var n = 0; n < at.Length; n++)
                {
                    at[n] = s.Matrices.ForcesAtNode(local, n);
                }

                return (at, s.Matrices.Axes);
            }),
            // Soma dos casos (com as cargas do elemento) mais a rigidez vezes a parte de 2ª ordem dos deslocamentos. A parte de 2ª
            // ordem sai de u menos a soma dos casos, em vez de guardar mais um vetor do tamanho de u por combinação.
            ShellNodeForces = new ComputedRows<double[]>(_shellIds, id =>
            {
                var s = Shells[_shell[id]];
                var stiffness = ShellCache.Of(s.Shell).Global;
                Span<double> delta = stackalloc double[s.Map.Length];
                for (var i = 0; i < delta.Length; i++)
                {
                    delta[i] = u[s.Map[i]];
                }

                var f = new double[s.Map.Length];
                for (var t = 0; t < terms.Count; t++)
                {
                    var (result, factor) = terms[t];
                    var (part, own) = (caseU[t], result.ShellNodeForces[id]);
                    for (var i = 0; i < delta.Length; i++)
                    {
                        delta[i] -= factor * part[s.Map[i]];
                        f[i] += factor * own[i];
                    }
                }

                for (var i = 0; i < f.Length; i++)
                {
                    for (var j = 0; j < f.Length; j++)
                    {
                        f[i] += stiffness[i, j] * delta[j];
                    }
                }

                return f;
            }),
        };
    }

    private static double[] Local((ShellElement Shell, IShellMatrices Matrices, int[] Map) s, double[] u) => s.Matrices.ToLocal(Array.ConvertAll(s.Map, d => u[d]));

    /// <summary>Reações dos casos somadas mais a parte de 2ª ordem: K·Δu + K_g·u nos graus fixos, −k·Δu nas molas.</summary>
    private Dictionary<int, SupportReaction> Reactions(PDeltaPredictor.Prediction p, IReadOnlyList<(AnalysisResult Result, double Factor)> terms)
    {
        var reactions = new Dictionary<int, SupportReaction>();
        foreach (var s in _model.Supports.OrderBy(s => s.Node.Id))
        {
            var r = new double[6];
            foreach (var (result, factor) in terms)
            {
                var c = result.Reaction(s.Node.Id);
                r[0] += factor * c.Fx;
                r[1] += factor * c.Fy;
                r[2] += factor * c.Fz;
                r[3] += factor * c.Mx;
                r[4] += factor * c.My;
                r[5] += factor * c.Mz;
            }

            for (var c = 0; c < 6; c++)
            {
                var d = 6 * _node[s.Node.Id] + c;
                if (_supportRows.TryGetValue(d, out var row))
                {
                    r[c] -= p.Force[d];
                    foreach (var (j, value) in row)
                    {
                        r[c] += value * p.Delta[j];
                    }
                }
                else
                {
                    r[c] -= s.Springs[c] * p.Delta[d];
                }
            }

            foreach (var (master, coefficient, dof, row) in _passed)
            {
                if (master / 6 == _node[s.Node.Id] && !_supportRows.ContainsKey(dof))
                {
                    var residual = -p.Force[dof];
                    foreach (var (j, value) in row)
                    {
                        residual += value * p.Delta[j];
                    }

                    r[master % 6] += coefficient * residual;
                }
            }

            reactions[s.Node.Id] = new SupportReaction(s.Node.Id, r[0], r[1], r[2], r[3], r[4], r[5]);
        }

        return reactions;
    }
}
