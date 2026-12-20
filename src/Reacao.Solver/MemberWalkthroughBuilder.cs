using Reacao.Core.Model;

namespace Reacao.Solver;

/// <summary>Monta a conta de uma barra de exemplo a partir de uma análise linear já feita (ADR 0019, item 4.3).</summary>
public static class MemberWalkthroughBuilder
{
    /// <summary>
    /// Rigidez local, transformação, deslocamentos, parcela elástica e de engastamento perfeito e esforços nas pontas da
    /// barra, mais o equilíbrio global do caso. Nada é resolvido de novo: os deslocamentos e esforços são os do resultado,
    /// e f_0 é a diferença entre o esforço do motor e k_c·u.
    /// </summary>
    public static MemberWalkthrough Explain(StructuralModel model, AnalysisResult result, int memberId)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(result);
        var m = model.GetMember(memberId);
        var cache = LinearStaticAnalysis.MemberCache.Of(m);
        var b = MemberMatrices.NodeToLocal(m);
        double[] Node(int id) => result.Displacement(id) is var d ? [d.Ux, d.Uy, d.Uz, d.Rx, d.Ry, d.Rz] : [];
        var ug = Node(m.Start.Id).Concat(Node(m.End.Id)).ToArray();
        var ul = MemberMatrices.Multiply(b, ug);
        var elastic = MemberMatrices.Multiply(cache.Connected, ul);
        var e = result.MemberEnd(memberId);
        double[] f = [e.FxI, e.FyI, e.FzI, e.MxI, e.MyI, e.MzI, e.FxJ, e.FyJ, e.FzJ, e.MxJ, e.MyJ, e.MzJ];
        var hasReleases = false;
        for (var i = 0; i < MemberMatrices.Size && !hasReleases; i++)
            for (var j = 0; j < MemberMatrices.Size; j++)
                if (Math.Abs(cache.Connected[i, j] - cache.Local[i, j]) > 1e-9 * (Math.Abs(cache.Local[i, j]) + 1))
                {
                    hasReleases = true;
                    break;
                }

        var s = cache.Stiffness;
        var eq = result.Equilibrium;
        double[] R(Resultant r) => [r.Fx, r.Fy, r.Fz, r.Mx, r.My, r.Mz];
        return new MemberWalkthrough(
            memberId, result.LoadCaseName, s.L, [s.EA, s.EIy, s.EIz, s.GJ], (double[,])cache.Local.Clone(), b, ug, ul, elastic,
            f.Select((v, i) => v - elastic[i]).ToArray(), f, hasReleases, R(eq.AppliedLoads), R(eq.Reactions));
    }
}
