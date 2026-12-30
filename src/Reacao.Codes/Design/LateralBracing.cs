using System.Collections.Concurrent;
using Reacao.Codes.Nbr;
using Reacao.Codes.Trail;
using Reacao.Core.Model;

namespace Reacao.Codes.Design;

/// <summary>
/// Força e rigidez de contenção lateral que a barra dá aos pilares, banzos e vigas de aço que passam retos pelos nós dela
/// (NBR 8800:2024, 4.12.2.2 e 4.12.3.3). Conta o nó em que a peça travada usa comprimento destravado menor que a linha
/// reta de que faz parte. Pela 4.12.1.1, a força não se soma às outras ações: é uma verificação à parte.
/// </summary>
/// <remarks>
/// shortcut: só a barra perpendicular à peça (cosseno de 0,9 ou mais com a direção travada) e uma peça por vez; a força não
/// se acumula até o contraventamento quando uma linha de terças trava várias peças em paralelo.
/// </remarks>
internal sealed class LateralBracing(StructuralModel model, IDesignForces forces, IReadOnlyList<string> ultimate, Func<Section, (double H0, bool Lying)?> flanges, Func<Member, bool> covered)
{
    /// <summary>Contenção pedida à barra: força (kN), rigidez (kN/m) e de onde vem.</summary>
    internal sealed record Demand(double Force, double Stiffness, double N, double M, double H0, double Cd, int Supported, Node Node, string Combination);

    /// <summary>O que uma peça pede no nó, na pior combinação, em cada direção local.</summary>
    private sealed record Need(double Force, double Stiffness, double N, double M, double H0, double Cd, string Combination);

    private readonly Lazy<ILookup<int, Member>> _at = new(() => model.Members.SelectMany(m => new[] { (Node: m.Start.Id, M: m), (Node: m.End.Id, M: m) }).ToLookup(t => t.Node, t => t.M));
    private readonly Lazy<HashSet<int>> _supports = new(() => model.Supports.Select(s => s.Node.Id).ToHashSet());
    private readonly ConcurrentDictionary<(int Member, int Node, bool AlongY), Need?> _needs = new();

    /// <summary>A maior contenção pedida à barra nas duas pontas; nula quando ela não trava ninguém.</summary>
    public Demand? Of(Member brace)
    {
        Demand? worst = null;
        var direction = (brace.EndPoint - brace.StartPoint).Normalized();
        foreach (var node in new[] { brace.Start, brace.End })
        {
            if (_supports.Value.Contains(node.Id))
                continue;
            foreach (var m in _at.Value[node.Id])
            {
                if (m.Id == brace.Id)
                    continue;
                var r = m.LocalAxes();
                double Along(int i) => Math.Abs(direction.X * r[i, 0] + direction.Y * r[i, 1] + direction.Z * r[i, 2]);
                var y = Along(1) >= 0.9;
                if (!y && Along(2) < 0.9)
                    continue;
                if (_needs.GetOrAdd((m.Id, node.Id, y), _ => NeedOf(m, node, y)) is { } need && !(need.Force <= worst?.Force))
                    worst = new(need.Force, need.Stiffness, need.N, need.M, need.H0, need.Cd, m.Id, node, need.Combination);
            }
        }

        return worst;
    }

    private Need? NeedOf(Member m, Node node, bool alongY)
    {
        if (Next(m, node) is null || !covered(m))
            return null;
        // Linha reta da peça: comprimento e nós de dentro (n da rigidez de 4.12.2.2, por cima quando nem todos travam).
        var (run, inside) = (m.Length, 0);
        foreach (var end in new[] { m.Start, m.End })
        {
            var (at, from) = (end, m);
            var seen = new HashSet<int> { m.Id };
            while (Next(from, at) is { } next && seen.Add(next.Id))
            {
                run += next.Length;
                inside++;
                (at, from) = (next.Start.Id == at.Id ? next.End : next.Start, next);
            }
        }

        var design = model.EffectiveDesign(m);
        var length = DesignPiece.Of(model, m, out _)?.Length ?? m.Length;
        var unbraced = alongY ? design.BucklingZ is { } z ? z.Length ?? length : BucklingLengths.WeakAxis(design, length) : design.BucklingY?.Length ?? length;
        var column = unbraced > 1e-6 && unbraced < run - 1e-3;
        // A mesa comprimida do perfil em pé se desloca no y local.
        var h0 = alongY && flanges(m.Section) is { Lying: false } f ? f.H0 : 0;
        var lb = h0 > 0 ? new[] { design.LateralBuckling?.Top, design.LateralBuckling?.Bottom }.Min(x => (x ?? new FlangeBracing()).Segments(length).Max()) : 0;
        var beam = lb > 1e-6 && lb < run - 1e-3;
        if (!column && !beam)
            return null;
        Need? worst = null;
        foreach (var c in ultimate)
        {
            var stations = forces.Stations(m.Id, c);
            if (stations.Count == 0)
                continue;
            var end = m.Start.Id == node.Id ? stations.MinBy(s => s.X)! : stations.MaxBy(s => s.X)!;
            var n = column ? Math.Max(0, -end.N) : 0;
            var moment = beam ? Math.Abs(end.My) : 0;
            // C_d = 2 na contenção perto do ponto de inflexão: o momento troca de sinal no trecho ao lado.
            var cd = moment > 0 && stations.Any(s => s.My * end.My < -1e-6) ? 2.0 : 1.0;
            var (cn, cm) = (n > 0 ? Nbr8800.ColumnBracing(n, unbraced, Math.Max(inside, 1)) : null, moment > 0 ? Nbr8800.BeamBracing(moment, h0, lb, cd) : null);
            var force = (cn?.Force ?? 0) + (cm?.Force ?? 0);
            if (force > (worst?.Force ?? 1e-3))
                worst = new(force, (cn?.Stiffness ?? 0) + (cm?.Stiffness ?? 0), n, moment, h0, cd, c);
        }

        return worst;
    }

    /// <summary>A barra que continua a peça, reta, depois do nó.</summary>
    private Member? Next(Member m, Node node)
    {
        static Vector3 Away(Member x, Node n) => (x.Start.Id == n.Id ? x.EndPoint - x.StartPoint : x.StartPoint - x.EndPoint).Normalized();
        var axis = Away(m, node);
        return _supports.Value.Contains(node.Id) ? null : _at.Value[node.Id].FirstOrDefault(x => x.Id != m.Id && Vector3.Dot(Away(x, node), axis) < -0.99);
    }

    /// <summary>Junta a verificação da contenção ao resultado da barra.</summary>
    /// <param name="check">Verifica a barra só com os esforços dados.</param>
    public MemberCheckResult With(Member brace, MemberCheckResult result, Func<IDesignForces, IReadOnlyList<string>, MemberCheckResult> check)
    {
        var idle = result.Notes.Any(n => n.Kind == CriteriaIssueKind.Error && n.Id == "SEM_ESFORCOS");
        if (result.Code is null || !idle && result.Notes.Any(n => n.Kind == CriteriaIssueKind.Error) || Of(brace) is not { } d)
            return result;
        IReadOnlyList<string> names = brace.AxialLimit == AxialLimit.TensionOnly ? ["tração"] : ["tração", "compressão"];
        MemberCheckResult own;
        try
        {
            own = check(new Axial(d.Force, brace.Length, names), names);
        }
        catch (NotSupportedException)
        {
            return result;
        }

        var worst = own.Checks.Where(c => !c.Id.Contains("esbeltez", StringComparison.Ordinal)
            && (c.Id.Contains("tracao", StringComparison.Ordinal) || c.Id.Contains("compressao", StringComparison.Ordinal) || c.Id.Contains("interacao", StringComparison.Ordinal))).MaxBy(c => c.Utilization);
        if (worst is null)
            return result;
        var provided = brace.Material.ElasticModulus * brace.Section.Area / brace.Length;
        var norm = Nbr8800.Ref(d.M > 0 ? "4.12.3.3" : "4.12.2.2");
        var u = Math.Max(worst.Utilization, d.Stiffness / provided);
        var trail = new CalcStep
        {
            Id = "nbr8800.contencao",
            Title = $"Contenção lateral da barra {d.Supported} no nó {d.Node.Id}",
            Formula = d.M > 0 ? "F_br = 0,01·N + 0,02·M·C_d/h_o" : "F_br = 0,01·N",
            Symbols = d.M > 0
                ? [new("N", d.N, "kN", "compressão na peça travada"), new("M", d.M, "kN·m", "momento na peça travada, no nó"), new("C_d", d.Cd, "", "2 junto do ponto de inflexão"), new("h_o", d.H0, "m", "distância entre os centros das mesas")]
                : [new("N", d.N, "kN", "compressão na peça travada")],
            Value = d.Force,
            Unit = "kN",
            Norm = norm,
            Comment = "Não se soma às outras ações da barra (4.12.1.1).",
            Verdict = new TrailVerdict(u <= 1, u),
        };
        trail.Add(worst.Trail);
        trail.Add(new CalcStep
        {
            Id = "nbr8800.contencao.rigidez",
            Title = "Rigidez da contenção",
            Formula = d.M > 0 ? "S_br = 2·(4 − 2/n)·γ_r·N/L_bc + 10·γ_r·M·C_d/(L_bb·h_o) ≤ E·A/L" : "S_br = 2·(4 − 2/n)·γ_r·N/L_bc ≤ E·A/L",
            Symbols = [new("S_br", d.Stiffness, "kN/m", "rigidez exigida, γ_r = 1,35")],
            Value = provided,
            Unit = "kN/m",
            Norm = norm,
            Comment = "Rigidez axial da barra, sem a das ligações nem a do ponto em que ela se ancora.",
            Verdict = new TrailVerdict(d.Stiffness <= provided, d.Stiffness / provided),
        });
        return result with
        {
            Checks = result.Checks.Append(new MemberCheck("nbr8800.contencao", "Contenção lateral", norm, d.Combination, brace.Start.Id == d.Node.Id ? 0 : brace.Length, u, trail)).ToList(),
            Notes = idle ? result.Notes.Select(n => n.Id == "SEM_ESFORCOS" ? n with { Kind = CriteriaIssueKind.Note } : n).ToList() : result.Notes,
        };
    }

    /// <summary>Só a força da contenção, nos dois sentidos.</summary>
    private sealed class Axial(double force, double length, IReadOnlyList<string> names) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = names.Select(n => new DesignCombination(n, true)).ToList();

        public double? Deflection(int memberId, string combination) => null;

        public SectionForces? ForcesAt(int memberId, string combination, double x) => new(x, combination == "tração" ? force : -force, 0, 0, 0, 0, 0);

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) => [ForcesAt(memberId, combination, 0)!, ForcesAt(memberId, combination, length)!];
    }
}
