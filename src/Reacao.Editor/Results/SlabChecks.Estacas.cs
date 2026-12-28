using Reacao.Codes;
using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Foundations;
using Reacao.Codes.Concrete.Slabs;
using Reacao.Codes.Design;
using Reacao.Core.Model;
using Reacao.Codes.Trail;
using Reacao.Solver;

namespace Reacao.Editor.Results;

/// <summary>Uma estaca do grupo: reações extremas (kN, compressão positiva) com a combinação de cada uma, recalque e aproveitamentos.</summary>
/// <param name="Max">Maior reação de serviço; nula sem combinação de serviço.</param>
/// <param name="Min">Menor reação de serviço (negativa: tração).</param>
/// <param name="Design">Maior reação de cálculo (ELU).</param>
/// <param name="Settlement">Maior recalque de serviço da cabeça (m, positivo para baixo).</param>
/// <param name="Utilization">Reação de serviço sobre a carga admissível, infinito com tração; nulo sem carga admissível.</param>
/// <param name="Punching">Punção da estaca no radier, o maior entre C e C'; nulo sem radier de concreto.</param>
public sealed record GroupPileRow(int Node, double X, double Y, double? Max, string MaxCombination, double? Min, string MinCombination,
    double? Design, string DesignCombination, double? Settlement, double? Utilization, double? Punching);

/// <summary>Grupo de estacas verificado: as linhas de cada estaca e o resultado com verificações, trilha e notas.</summary>
public sealed record PileGroupCheck(PileGroup Group, IReadOnlyList<GroupPileRow> Piles, MemberCheckResult Result);

public static partial class SlabChecks
{
    /// <summary>
    /// Estacas em grupo (formato 44, ADR 0268) com as reações do cálculo: carga de serviço contra a admissível e punção de
    /// cada estaca no radier (<see cref="PiledRaft"/>, NBR 6118:2023, 19.5), com a taxa mínima de armadura. O radier são as
    /// cascas de concreto que chegam à cabeça da estaca, venham de uma laje do documento ou soltas.
    /// </summary>
    public static IReadOnlyList<PileGroupCheck> PileGroups(StructuralModel document, ResultSet set)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(set);
        if (document.PileGroups.Count == 0 || set.Plumb is not { } model)
            return [];
        var combinations = new ResultDesignForces(set).Combinations;
        var service = combinations.Where(c => !c.Ultimate).Select(c => c.Name).ToList();
        var ultimate = combinations.Where(c => c.Ultimate).Select(c => c.Name).ToList();
        return document.PileGroups.OrderBy(g => g.Id).Select(g => GroupOf(document, set, model, g, service, ultimate)).ToList();
    }

    private static PileGroupCheck GroupOf(StructuralModel document, ResultSet set, StructuralModel model, PileGroup g,
        IReadOnlyList<string> service, IReadOnlyList<string> ultimate)
    {
        var notes = new List<CriteriaIssue>();
        var capacity = new List<MemberCheck>();
        var punching = new List<MemberCheck>();
        var rows = new List<GroupPileRow>();
        void Note(CriteriaIssueKind kind, string id, string text)
        {
            if (notes.All(n => n.Id != id)) notes.Add(new(kind, id, text));
        }

        var heads = g.Nodes.Select(id => document.Nodes.FirstOrDefault(n => n.Id == id)).OfType<Node>().ToList();
        var reactions = service.Concat(ultimate).Distinct().ToDictionary(c => c, c => heads.ToDictionary(n => n.Id, n => PileReaction(set, c, n.Id)));
        if (service.Count == 0)
            Note(CriteriaIssueKind.Error, "SEM_SERVICO", "Sem combinação de serviço: a carga nas estacas não foi verificada.");
        if (g.Capacity is null)
            Note(CriteriaIssueKind.Error, "SEM_CARGA_ADMISSIVEL", "Sem carga admissível no grupo: a carga nas estacas não foi verificada.");
        if (ultimate.Count == 0)
            Note(CriteriaIssueKind.Error, "SEM_ELU", "Sem combinação última: a punção das estacas não foi verificada.");

        foreach (var head in heads)
        {
            var id = head.Id;
            (string Name, double R)[] Of(IEnumerable<string> names) =>
                names.Select(c => (c, R: reactions[c][id])).Where(t => t.R is not null).Select(t => (t.c, t.R!.Value)).ToArray();
            var (s, u) = (Of(service), Of(ultimate));
            double? used = null, punch = null, settlement = null;
            if (s.Length > 0)
            {
                settlement = -s.Min(t => set.States.First(x => x.Name == t.Name).State!.Displacement(id).Uz);
                if (g.Capacity is { } allowable)
                {
                    var (max, min) = (s.MaxBy(t => t.R), s.MinBy(t => t.R));
                    var governing = min.R < 0 ? min : max;
                    used = PiledRaft.PileUtilization(new RaftPile(head.X, head.Y, g.Diameter, governing.R, 0, allowable));
                    capacity.Add(new MemberCheck("ESTACAS", "Carga nas estacas", new NormReference("ABNT NBR 6122", "2019"), governing.Name, 0, used.Value,
                        PileStep("ESTACAS", $"Estaca no nó {id}", "Rk ≤ Radm, sem tração", new NormReference("ABNT NBR 6122", "2019"), used.Value,
                            new("Rk,máx", max.R, "kN", "maior reação de serviço"), new("Rk,mín", min.R, "kN", "menor reação de serviço (negativa: tração)"),
                            new("Radm", allowable, "kN", "carga admissível da estaca"),
                            new("w", settlement.Value * 1000, "mm", "maior recalque de serviço da cabeça"))));
                }
            }

            if (u.Length > 0 && PunchingOf(document, set, model, g, heads, head, u.Select(t => t.Name), reactions, Note) is { } p)
            {
                punch = p.Utilization;
                punching.Add(p);
            }

            var (sMax, sMin, dMax) = (s.DefaultIfEmpty().MaxBy(t => t.R), s.DefaultIfEmpty().MinBy(t => t.R), u.DefaultIfEmpty().MaxBy(t => t.R));
            rows.Add(new GroupPileRow(id, head.X, head.Y, s.Length > 0 ? sMax.R : null, sMax.Name ?? "", s.Length > 0 ? sMin.R : null, sMin.Name ?? "",
                u.Length > 0 ? dMax.R : null, dMax.Name ?? "", settlement, used, punch));
        }

        if (rows.Any(r => r.Max is null && r.Design is null))
            Note(CriteriaIssueKind.Error, "SEM_REACAO", "Há estacas sem reação no resultado: calcule de novo.");
        var checks = new[] { capacity.MaxBy(c => c.Utilization), punching.MaxBy(c => c.Utilization) }.OfType<MemberCheck>().ToList();
        return new PileGroupCheck(g, rows, new MemberCheckResult(rows.MaxBy(r => r.Max ?? r.Design ?? 0)?.Node ?? 0, null, checks, notes));
    }

    // A pior combinação da punção de uma estaca. Em C vale a reação dela; em C', a força que atravessa o contorno: ela e as
    // vizinhas de centro dentro dele, menos o que os pilares ali dentro descem. O peso do radier no contorno não é descontado.
    // shortcut: ρ mínimo em vez da armadura adotada sobre a estaca, a favor da segurança; ler a malha gravada se a punção governar a altura.
    private static MemberCheck? PunchingOf(StructuralModel document, ResultSet set, StructuralModel model, PileGroup g, IReadOnlyList<Node> heads, Node head,
        IEnumerable<string> combinations, IReadOnlyDictionary<string, Dictionary<int, double?>> reactions, Action<CriteriaIssueKind, string, string> note)
    {
        var touching = model.Shells.Where(s => s.Nodes.Any(n => n.Id == head.Id) && ConcreteMemberDesigner.IsConcrete(s.Material)).ToList();
        if (touching.Count == 0)
        {
            note(CriteriaIssueKind.Error, "ESTACA_SEM_RADIER", $"A estaca do nó {head.Id} não chega a uma laje de concreto: a punção não foi verificada.");
            return null;
        }

        var h = touching.Min(s => s.Thickness);
        var cover = ConcreteCriteria.ForSlabs(document, head.Z).NominalCover(ConcreteKind.Reinforced, CoverElement.Slab);
        var dx = h - cover - Bar / 2;
        var dy = dx - Bar;
        if (Fck(touching[0].Material) is not ({ } fck and >= 20 and <= 90) || dy <= 0)
        {
            note(CriteriaIssueKind.Error, "RADIER_SEM_CLASSE", $"O radier na estaca do nó {head.Id} não tem classe de concreto no nome (C20 a C90) ou é fino demais para o cobrimento.");
            return null;
        }

        var concrete = new ConcreteDesignParameters(fck);
        var steel = SlabMinimumSteel.PerMeter(SlabSteelPosition.Negative, h, dx, concrete);
        var radius = g.Diameter / 2 + (dx + dy);
        var near = model.Shells.Where(s => Math.Abs(s.Nodes[0].Z - head.Z) < Tolerance && ConcreteMemberDesigner.IsConcrete(s.Material))
            .Select(s => s.Nodes.Select(n => (n.X, n.Y)).ToArray())
            .Where(o => o.Min(p => p.X) <= head.X + radius && o.Max(p => p.X) >= head.X - radius && o.Min(p => p.Y) <= head.Y + radius && o.Max(p => p.Y) >= head.Y - radius)
            .ToList();
        var u1 = PiledRaft.ArcInside(head.X, head.Y, radius, (x, y) => near.Any(o => InConvex(o, x, y)));
        var inside = heads.Where(n => n.Id != head.Id && Math.Sqrt(Math.Pow(n.X - head.X, 2) + Math.Pow(n.Y - head.Y, 2)) <= radius).ToList();
        // Barras que chegam ao radier por um nó dentro do contorno, vindas de fora do plano dele.
        var columns = model.Members.Select(m => (Member: m, AtStart: Math.Abs(m.Start.Z - head.Z) < Tolerance, AtEnd: Math.Abs(m.End.Z - head.Z) < Tolerance))
            .Where(t => t.AtStart != t.AtEnd).Where(t => (t.AtStart ? t.Member.Start : t.Member.End) is var n
                && Math.Sqrt(Math.Pow(n.X - head.X, 2) + Math.Pow(n.Y - head.Y, 2)) <= radius && near.Any(o => InConvex(o, n.X, n.Y))).ToList();
        MemberCheck? worst = null;
        var norm = new NormReference("ABNT NBR 6118", "2023") { Item = "19.5" };
        foreach (var c in combinations)
        {
            if (reactions[c][head.Id] is not { } own)
                continue;
            var others = inside.Sum(n => Math.Max(reactions[c][n.Id] ?? 0, 0));
            var state = set.States.First(x => x.Name == c).State!;
            var relief = Math.Max(columns.Sum(t => DownForce(state, t.Member, t.AtStart)), 0);
            var crossing = Math.Max(Math.Max(own, 0) + others - relief, 0);
            var r = PiledRaft.Pile(new RaftPile(head.X, head.Y, g.Diameter, 0, own, 0), dx, dy, steel / dx, steel / dy, concrete, Math.Max(u1, 1e-9), others - relief);
            var u = Math.Max(r.TauSdC / r.TauRd2, u1 > 1e-6 ? r.TauSdC1 / r.TauRd1 : 0);
            if (worst is not null && u <= worst.Utilization)
                continue;
            worst = new MemberCheck("PUNCAO_ESTACA", "Punção da estaca no radier", norm, c, 0, u,
                PileStep("PUNCAO_ESTACA", $"Estaca no nó {head.Id}, sem armadura de punção", "τSd ≤ τRd2 em C e τSd ≤ τRd1 em C'", norm, u,
                    new("Rd", own, "kN", "reação de cálculo da estaca"), new("ΣRd,viz", others, "kN", "estacas vizinhas com centro dentro de C'"),
                    new("Pd,pil", relief, "kN", "carga dos pilares dentro de C'"), new("FSd", crossing, "kN", "força que atravessa C'"),
                    new("h", h, "m", "altura do radier"), new("d", (dx + dy) / 2, "m", "altura útil média"),
                    new("ρ", steel / ((dx + dy) / 2) * 100, "%", "taxa mínima da laje"), new("u0", Math.PI * g.Diameter, "m", "contorno C"),
                    new("u1", u1, "m", "contorno C' dentro do radier"), new("τSd,C", r.TauSdC, "kPa", "tensão em C"), new("τRd2", r.TauRd2, "kPa", "resistência em C (19.5.3.1)"),
                    new("τSd,C'", r.TauSdC1, "kPa", "tensão em C'"), new("τRd1", r.TauRd1, "kPa", "resistência em C' (19.5.3.2)")));
        }

        return worst;
    }

    // Força que a barra desce no nó da ponta (kN). V é a resultante do lado esquerdo da seção (docs/convencoes.md): o nó inicial recebe
    // N·x − Vy·y − Vz·z, e o final, o oposto.
    private static double DownForce(IResultState state, Member m, bool atStart)
    {
        var f = state.InternalForcesAt(m.Id, atStart ? 0 : state.MemberLength(m.Id) ?? m.Length);
        var r = m.LocalAxes();
        var up = f.N * r[0, 2] - f.Vy * r[1, 2] - f.Vz * r[2, 2];
        return atStart ? -up : up;
    }

    /// <summary>Reação vertical (kN, compressão positiva) do nó na combinação; nula sem resultado.</summary>
    private static double? PileReaction(ResultSet set, string combination, int node)
    {
        try
        {
            return set.States.FirstOrDefault(s => s.Name == combination)?.State?.Reaction(node).Fz;
        }
        catch (KeyNotFoundException)
        {
            return null;
        }
    }

    // Casca de 3 ou 4 nós, convexa: o ponto fica do mesmo lado de todas as arestas.
    private static bool InConvex((double X, double Y)[] o, double x, double y)
    {
        var (left, right) = (false, false);
        for (var i = 0; i < o.Length; i++)
        {
            var (a, b) = (o[i], o[(i + 1) % o.Length]);
            var cross = (b.X - a.X) * (y - a.Y) - (b.Y - a.Y) * (x - a.X);
            left |= cross > 1e-9;
            right |= cross < -1e-9;
        }

        return !(left && right);
    }

    private static CalcStep PileStep(string id, string title, string formula, NormReference norm, double utilization, params TrailSymbol[] symbols) => new()
    {
        Id = id, Title = title, Formula = formula, Symbols = symbols, Value = utilization, Norm = norm, Verdict = new TrailVerdict(utilization <= 1, utilization),
    };
}
