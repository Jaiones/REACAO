using Reacao.Core.Model;
using Reacao.Core.Validation;
using Reacao.Solver.Linear;

namespace Reacao.Solver.Frame2D;

/// <summary>
/// Análise estática linear de pórtico plano pelo método da rigidez direta (Martha caps. 4 e 6;
/// Hibbeler caps. 14 a 16). Três graus de liberdade por nó: Ux, Uy, Rz.
/// </summary>
public static class LinearStaticAnalysis
{
    private static readonly string[] DofNames = { "Ux", "Uy", "Rz" };

    public static AnalysisResult Run(StructuralModel model, LoadCase loadCase)
    {
        var issues = model.Validate();
        var errors = issues.Where(i => i.Severity == IssueSeverity.Error).ToList();
        if (errors.Count > 0)
        {
            throw new InvalidModelException(errors);
        }

        var notes = new List<string>();
        var nodes = model.Nodes.OrderBy(n => n.Id).ToList();
        var index = new Dictionary<int, int>();
        for (var i = 0; i < nodes.Count; i++)
        {
            index[nodes[i].Id] = i;
        }

        var nDof = 3 * nodes.Count;
        var k = new double[nDof, nDof];
        var f = new double[nDof];

        // Cargas locais por barra (inclui peso próprio)
        var memberLoads = BuildLocalLoads(model, loadCase);

        // Montagem
        var memberData = new Dictionary<int, (double[,] KLocal, double[] FefLocal, double[,] T, int[] Map)>();
        foreach (var m in model.Members)
        {
            var kl = MemberMatrices.LocalStiffness(m);
            var loads = memberLoads.TryGetValue(m.Id, out var lm) ? lm : new LocalMemberLoads();
            var fef = MemberMatrices.FixedEndForces(m.Length, loads);

            var released = new List<int>();
            if (m.IsMomentFreeAtStart)
            {
                released.Add(MemberMatrices.StartRotation);
            }

            if (m.IsMomentFreeAtEnd)
            {
                released.Add(MemberMatrices.EndRotation);
            }

            (kl, fef) = MemberMatrices.Condense(kl, fef, released);

            var t = MemberMatrices.Rotation(m.Cos, m.Sin);
            var kg = MemberMatrices.TransposeMultiply(t, kl);
            var feg = MemberMatrices.TransposeMultiply(t, fef);

            var a = 3 * index[m.Start.Id];
            var b = 3 * index[m.End.Id];
            var map = new[] { a, a + 1, a + 2, b, b + 1, b + 2 };

            for (var i = 0; i < 6; i++)
            {
                f[map[i]] -= feg[i];
                for (var j = 0; j < 6; j++)
                {
                    k[map[i], map[j]] += kg[i, j];
                }
            }

            memberData[m.Id] = (kl, fef, t, map);
        }

        foreach (var nl in loadCase.NodalLoads)
        {
            var a = 3 * index[nl.Node.Id];
            f[a] += nl.Fx;
            f[a + 1] += nl.Fy;
            f[a + 2] += nl.Mz;
        }

        // Classificação dos graus de liberdade
        var restrained = new bool[nDof];
        var springs = new double[nDof];
        foreach (var s in model.Supports)
        {
            var a = 3 * index[s.Node.Id];
            restrained[a] = s.FixUx;
            restrained[a + 1] = s.FixUy;
            restrained[a + 2] = s.FixRz;
            if (!s.FixUx) springs[a] = s.SpringUx;
            if (!s.FixUy) springs[a + 1] = s.SpringUy;
            if (!s.FixRz) springs[a + 2] = s.SpringRz;
        }

        // Rotações sem rigidez (nó ligado só a extremidades rotuladas): travadas automaticamente.
        var autoFixed = new bool[nDof];
        foreach (var n in nodes)
        {
            var r = 3 * index[n.Id] + 2;
            if (restrained[r] || springs[r] > 0)
            {
                continue;
            }

            var hasRotationalStiffness = model.Members.Any(m =>
                (m.Start.Id == n.Id && !m.IsMomentFreeAtStart) || (m.End.Id == n.Id && !m.IsMomentFreeAtEnd));
            if (!hasRotationalStiffness)
            {
                autoFixed[r] = true;
                if (Math.Abs(f[r]) > 0)
                {
                    notes.Add($"O momento aplicado no nó {n.Id} foi ignorado: nenhuma barra transmite momento a esse nó.");
                }
            }
        }

        var free = Enumerable.Range(0, nDof).Where(d => !restrained[d] && !autoFixed[d]).ToArray();
        var autoCount = autoFixed.Count(x => x);
        if (autoCount > 0)
        {
            notes.Add($"{autoCount} rotação(ões) de nó sem rigidez foram travadas automaticamente (nós só com barras rotuladas).");
        }

        // Sistema reduzido
        var nf = free.Length;
        var kff = new double[nf, nf];
        var ff = new double[nf];
        for (var i = 0; i < nf; i++)
        {
            ff[i] = f[free[i]];
            for (var j = 0; j < nf; j++)
            {
                kff[i, j] = k[free[i], free[j]];
            }

            kff[i, i] += springs[free[i]];
        }

        var u = new double[nDof];
        if (nf > 0)
        {
            var chol = Cholesky.TryFactor(kff, out var failed);
            if (chol is null)
            {
                var dof = free[failed];
                throw new MechanismException(nodes[dof / 3].Id, DofNames[dof % 3]);
            }

            var uf = chol.Solve(ff);
            for (var i = 0; i < nf; i++)
            {
                u[free[i]] = uf[i];
            }
        }

        // Reações: R = K·u − F nos graus restritos; molas: −k·u
        var reactions = new List<SupportReaction>();
        foreach (var s in model.Supports.OrderBy(s => s.Node.Id))
        {
            var a = 3 * index[s.Node.Id];
            var r = new double[3];
            for (var c = 0; c < 3; c++)
            {
                var d = a + c;
                if (restrained[d])
                {
                    var sum = -f[d];
                    for (var j = 0; j < nDof; j++)
                    {
                        sum += k[d, j] * u[j];
                    }

                    r[c] = sum;
                }
                else if (springs[d] > 0)
                {
                    r[c] = -springs[d] * u[d];
                }
            }

            reactions.Add(new SupportReaction(s.Node.Id, r[0], r[1], r[2]));
        }

        // Esforços de extremidade
        var endForces = new Dictionary<int, MemberEndForces>();
        foreach (var m in model.Members)
        {
            var (kl, fef, t, map) = memberData[m.Id];
            var ug = map.Select(d => u[d]).ToArray();
            var ul = MemberMatrices.Multiply(t, ug);
            var fl = MemberMatrices.Multiply(kl, ul);
            for (var i = 0; i < 6; i++)
            {
                fl[i] += fef[i];
            }

            endForces[m.Id] = new MemberEndForces(m.Id, fl[0], fl[1], fl[2], fl[3], fl[4], fl[5]);
        }

        var displacements = nodes.ToDictionary(
            n => n.Id,
            n =>
            {
                var a = 3 * index[n.Id];
                return new NodeDisplacement(n.Id, u[a], u[a + 1], u[a + 2]);
            });

        var applied = AppliedResultant(model, loadCase);
        var reactionResultant = new Resultant(
            reactions.Sum(r => r.Fx),
            reactions.Sum(r => r.Fy),
            reactions.Sum(r => r.Mz + model.GetNode(r.NodeId).X * r.Fy - model.GetNode(r.NodeId).Y * r.Fx));

        return new AnalysisResult(
            loadCase.Name,
            displacements,
            reactions.ToDictionary(r => r.NodeId),
            endForces,
            memberLoads,
            model,
            new EquilibriumCheck(applied, reactionResultant),
            issues.Where(i => i.Severity == IssueSeverity.Warning).Select(i => i.Message).Concat(notes).ToList());
    }

    internal static Dictionary<int, LocalMemberLoads> BuildLocalLoads(StructuralModel model, LoadCase loadCase)
    {
        var result = new Dictionary<int, LocalMemberLoads>();
        LocalMemberLoads For(Member m)
        {
            if (!result.TryGetValue(m.Id, out var l))
            {
                l = new LocalMemberLoads();
                result[m.Id] = l;
            }

            return l;
        }

        foreach (var ul in loadCase.UniformLoads)
        {
            var (gx, gy) = GlobalPerUnitLength(ul.Member, ul.Direction, ul.Value, ul.Projected);
            var (qx, qy) = ToLocal(ul.Member, gx, gy);
            var l = For(ul.Member);
            l.Qx += qx;
            l.Qy += qy;
        }

        if (loadCase.IncludeSelfWeight)
        {
            foreach (var m in model.Members.Where(m => m.Material.UnitWeight > 0))
            {
                var w = m.Material.UnitWeight * m.Section.Area;
                var (qx, qy) = ToLocal(m, 0, -w);
                var l = For(m);
                l.Qx += qx;
                l.Qy += qy;
            }
        }

        foreach (var pl in loadCase.PointLoads)
        {
            var (gx, gy) = GlobalVector(pl.Member, pl.Direction, pl.Value);
            var (px, py) = ToLocal(pl.Member, gx, gy);
            For(pl.Member).PointLoads.Add((pl.Position, px, py));
        }

        return result;
    }

    private static Resultant AppliedResultant(StructuralModel model, LoadCase loadCase)
    {
        double fx = 0, fy = 0, mz = 0;
        void AddForce(double x, double y, double px, double py)
        {
            fx += px;
            fy += py;
            mz += x * py - y * px;
        }

        foreach (var nl in loadCase.NodalLoads)
        {
            AddForce(nl.Node.X, nl.Node.Y, nl.Fx, nl.Fy);
            mz += nl.Mz;
        }

        foreach (var ul in loadCase.UniformLoads)
        {
            var m = ul.Member;
            var (gx, gy) = GlobalPerUnitLength(m, ul.Direction, ul.Value, ul.Projected);
            AddForce((m.Start.X + m.End.X) / 2, (m.Start.Y + m.End.Y) / 2, gx * m.Length, gy * m.Length);
        }

        if (loadCase.IncludeSelfWeight)
        {
            foreach (var m in model.Members.Where(m => m.Material.UnitWeight > 0))
            {
                var w = m.Material.UnitWeight * m.Section.Area * m.Length;
                AddForce((m.Start.X + m.End.X) / 2, (m.Start.Y + m.End.Y) / 2, 0, -w);
            }
        }

        foreach (var pl in loadCase.PointLoads)
        {
            var m = pl.Member;
            var (gx, gy) = GlobalVector(m, pl.Direction, pl.Value);
            AddForce(m.Start.X + m.Cos * pl.Position, m.Start.Y + m.Sin * pl.Position, gx, gy);
        }

        return new Resultant(fx, fy, mz);
    }

    private static (double Gx, double Gy) GlobalVector(Member m, LoadDirection direction, double value) => direction switch
    {
        LoadDirection.LocalX => (m.Cos * value, m.Sin * value),
        LoadDirection.LocalY => (-m.Sin * value, m.Cos * value),
        LoadDirection.GlobalX => (value, 0),
        LoadDirection.GlobalY => (0, value),
        _ => throw new ArgumentOutOfRangeException(nameof(direction)),
    };

    private static (double Gx, double Gy) GlobalPerUnitLength(Member m, LoadDirection direction, double value, bool projected)
    {
        var (gx, gy) = GlobalVector(m, direction, value);
        if (!projected)
        {
            return (gx, gy);
        }

        return direction switch
        {
            LoadDirection.GlobalY => (gx, gy * Math.Abs(m.Cos)),
            LoadDirection.GlobalX => (gx * Math.Abs(m.Sin), gy),
            _ => (gx, gy),
        };
    }

    private static (double X, double Y) ToLocal(Member m, double gx, double gy) =>
        (m.Cos * gx + m.Sin * gy, -m.Sin * gx + m.Cos * gy);
}
