using Reacao.Codes.Design;
using Reacao.Core.Model;

namespace Reacao.Codes.Concrete;

/// <summary>
/// Trecho de barra longitudinal com espaçamento livre abaixo do mínimo de 18.3.2.2 (que vale também nas emendas por
/// traspasse): a barra <paramref name="Mark"/> da peça <paramref name="Member"/> e a <paramref name="OtherMark"/> da
/// <paramref name="OtherMember"/> (a mesma peça ou outra), paralelas ao longo de <paramref name="Length"/> a partir de
/// <paramref name="X"/> (m, desde o nó inicial da peça), com folga <paramref name="Clear"/> contra <paramref name="Required"/>.
/// </summary>
public sealed record SpacingIssue(int Member, string Mark, int OtherMember, string OtherMark, double X, double Length, double Clear, double Required)
{
    /// <summary>Texto do aviso, com o local.</summary>
    public string Message => string.Create(System.Globalization.CultureInfo.GetCultureInfo("pt-BR"),
        $"Barras {Mark} e {(OtherMember == Member ? OtherMark : $"{OtherMark} da peça {OtherMember}")} com {Clear * 1000:0.#} mm livres entre faces (mínimo {Required * 1000:0.#} mm) a partir de x = {X:0.00} m, por {Length:0.00} m: confira a montagem.");
}

public sealed partial class ConcreteMemberDesigner
{
    /// <summary>
    /// Barras longitudinais paralelas do detalhamento automático (vigas e pilares de concreto) que ficam a menos do
    /// espaçamento livre de 18.3.2.2 por pelo menos 10 cm: horizontal max(20 mm, φ, 1,2·d_máx); vertical (camadas da viga)
    /// max(20 mm, φ, 0,5·d_máx). Barras encostadas (traspasse por contato, folga até 2 mm) ficam de fora. Só as vigas
    /// recebem os avisos; pilar com pilar fica de fora (a dobra da emenda encosta por desenho).
    /// </summary>
    public static IReadOnlyList<SpacingIssue> SpacingIssues(StructuralModel model, IDesignForces forces, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(model);
        return SpacingIssues(model, forces, model.Members.Where(m => IsConcrete(m.Material)).ToList(), cancellationToken);
    }

    /// <summary>
    /// Espaçamento livre abaixo de 18.3.2.2 vira pendência da própria viga (ESPACAMENTO_LIVRE), com o pior trecho: sem
    /// isso a viga saía "atende" e o problema só aparecia num capítulo do memorial e ia para as folhas. Fica fora de
    /// <see cref="Check"/> porque medir a folga refaz o detalhamento de cada peça (caro): quem já tem os avisos de
    /// <see cref="SpacingIssues(StructuralModel, IDesignForces, CancellationToken)"/> junta aqui.
    /// </summary>
    public static IReadOnlyList<MemberCheckResult> WithSpacing(IReadOnlyList<MemberCheckResult> results, IEnumerable<SpacingIssue> issues)
    {
        var byMember = issues.GroupBy(i => i.Member).ToDictionary(g => g.Key, g => g.ToList());
        return [.. results.Select(r => byMember.TryGetValue(r.MemberId, out var list)
            ? r with { Notes = [.. r.Notes, new CriteriaIssue(CriteriaIssueKind.Note, "ESPACAMENTO_LIVRE",
                $"{list.Count} trecho(s) do detalhamento automático com barras a menos do espaçamento livre; o pior: {list.MinBy(i => i.Clear / i.Required)!.Message}",
                Norm with { Item = "18.3.2.2" })] }
            : r)];
    }

    /// <summary>
    /// <see cref="WithSpacing"/> e as ancoragens no pilar de extremidade que o detalhamento da viga não fecha
    /// (ANCORAGEM_APOIO e ANCORAGEM_APOIO_SUPERIOR), que reprovam a viga: antes só a tela de detalhamento as mostrava.
    /// </summary>
    public static IReadOnlyList<MemberCheckResult> WithDetailing(IReadOnlyList<MemberCheckResult> results, StructuralModel model, IDesignForces forces, IEnumerable<SpacingIssue> issues) =>
        [.. WithSpacing(results, issues).AsParallel().AsOrdered().Select(r =>
        {
            if (r.Checks.Count == 0 || model.FindMember(r.MemberId) is not { } m || !IsConcrete(m.Material) || model.EffectiveDesign(m).Role == MemberRole.Column
                || SavedBeamDetail(model, r.MemberId, forces) is not { } d)
                return r;
            var at = r.Checks.FirstOrDefault(c => c.Id == "CORTANTE") ?? r.Checks[0];
            return r with
            {
                Checks = [.. r.Checks, .. d.Result.Checks.Where(c => !c.Ok && c.Id.StartsWith("ANCORAGEM_APOIO", StringComparison.Ordinal))
                    .Select(c => new MemberCheck(c.Id, c.Title, Norm with { Item = c.Item }, at.Combination, at.X, c.Required / Math.Max(c.Provided, 1e-3),
                        Step(c.Id, c.Title, "ℓb,nec ≤ ℓb,disp", c.Required / Math.Max(c.Provided, 1e-3), Sym("ℓb,nec", c.Required, "m", "pedido"), Sym("ℓb,disp", c.Provided, "m", "que cabe no pilar")))
                        { Forces = at.Forces })],
            };
        })];

    /// <summary>Os mesmos avisos só da viga <paramref name="memberId"/>, contra as peças de concreto que tocam os nós dela.</summary>
    public static IReadOnlyList<SpacingIssue> SpacingIssues(StructuralModel model, IDesignForces forces, int memberId)
    {
        ArgumentNullException.ThrowIfNull(model);
        var m = model.GetMember(memberId);
        // Também as de outra largura: uma barra que passa do apoio pode encontrar a de duas vigas adiante.
        var nodes = RunMembers(model, m, anyWidth: true).Select(model.GetMember).SelectMany(o => new[] { o.Start.Id, o.End.Id }).ToHashSet();
        var near = model.Members.Where(o => IsConcrete(o.Material) && (o.Id == memberId || nodes.Contains(o.Start.Id) || nodes.Contains(o.End.Id))).ToList();
        return [.. SpacingIssues(model, forces, near, default).Where(i => i.Member == memberId)];
    }

    private static IReadOnlyList<SpacingIssue> SpacingIssues(StructuralModel model, IDesignForces forces, List<Member> members, CancellationToken cancellationToken)
    {
        var segs = members.AsParallel().WithCancellation(cancellationToken).SelectMany(m =>
        {
            var column = model.EffectiveDesign(m).Role == MemberRole.Column;
            MemberRebars? r;
            try { r = column ? ColumnRebars(model, m.Id, forces) : BeamRebars(model, m.Id, forces); }
            catch (ArgumentException) { r = null; } // peça sem solução já sai recusada na verificação
            return (r?.Bars ?? []).Where(b => b.Kind == RebarKind.Longitudinal)
                .SelectMany(b => b.Points.Zip(b.Points.Skip(1), (p, q) => new SpacingSegment(m.Id, column, b.Mark, b.Diameter, p, q, m.StartPoint, (m.EndPoint - m.StartPoint).Normalized())))
                .Where(s => (s.B - s.A).Length > 0.05);
        }).ToList();
        return ClearSpacing(segs, ConcreteCriteria.ForSlabs(model).Aggregate);
    }

    /// <summary>Os avisos entre os trechos retos dados (separado para o teste com geometria fechada).</summary>
    internal static IReadOnlyList<SpacingIssue> ClearSpacing(IEnumerable<SpacingSegment> segments, double aggregate = 0.019)
    {
        var segs = segments.OrderBy(s => Math.Min(s.A.X, s.B.X)).ToList();
        var issues = new List<SpacingIssue>();
        for (var i = 0; i < segs.Count; i++)
        {
            var si = segs[i];
            var (iLo, iHi) = (Min(si.A, si.B), Max(si.A, si.B));
            for (var j = i + 1; j < segs.Count; j++)
            {
                var sj = segs[j];
                var (jLo, jHi) = (Min(sj.A, sj.B), Max(sj.A, sj.B));
                if (jLo.X > iHi.X + 0.06)
                    break;
                if (jLo.Y > iHi.Y + 0.06 || iLo.Y > jHi.Y + 0.06 || jLo.Z > iHi.Z + 0.06 || iLo.Z > jHi.Z + 0.06)
                    continue;
                if (si.Column && sj.Column || si.Member == sj.Member && si.Mark == sj.Mark && (si.A - sj.A).Length < 1e-9)
                    continue;
                var length = (si.B - si.A).Length;
                var u = (si.B - si.A) * (1 / length);
                var v = sj.B - sj.A;
                if (Math.Abs(Vector3.Dot(u, v)) / v.Length < 0.999)
                    continue;
                var (t1, t2) = (Vector3.Dot(sj.A - si.A, u), Vector3.Dot(sj.B - si.A, u));
                var (from, to) = (Math.Max(0, Math.Min(t1, t2)), Math.Min(length, Math.Max(t1, t2)));
                if (to - from < 0.10)
                    continue;
                var w = sj.A - si.A;
                w -= u * Vector3.Dot(w, u);
                var d = w.Length;
                var clear = d - (si.Phi + sj.Phi) / 2;
                var vertical = Math.Abs(u.Z) < 0.5 && Math.Abs(w.Z) > 0.7 * d;
                var need = ClearNeed(si.Phi, sj.Phi, vertical, aggregate);
                if (clear is >= -0.001 and <= Contact || clear >= need - 1e-4)
                    continue;
                var mid = si.A + u * ((from + to) / 2);
                foreach (var (a, b) in si.Member == sj.Member ? new[] { (si, sj) } : [(si, sj), (sj, si)])
                    if (!a.Column)
                    {
                        var x = Vector3.Dot(mid - a.Origin, a.Axis) - (to - from) / 2;
                        issues.Add(new SpacingIssue(a.Member, a.Mark, b.Member, b.Mark, Math.Round(x, 2), to - from, Math.Max(clear, 0), need));
                    }
            }
        }

        return [.. issues.DistinctBy(s => (s.Member, s.Mark, s.OtherMember, s.OtherMark, s.X)).OrderBy(s => s.Member).ThenBy(s => s.X)];
    }

    private static Vector3 Min(Vector3 a, Vector3 b) => new(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Min(a.Z, b.Z));

    private static Vector3 Max(Vector3 a, Vector3 b) => new(Math.Max(a.X, b.X), Math.Max(a.Y, b.Y), Math.Max(a.Z, b.Z));

    /// <summary>Trecho reto de barra longitudinal, com a origem e o eixo da peça para dar o x do aviso.</summary>
    internal sealed record SpacingSegment(int Member, bool Column, string Mark, double Phi, Vector3 A, Vector3 B, Vector3 Origin, Vector3 Axis);
}
