using Reacao.Catalogs.Materials;
using Reacao.Codes;
using Reacao.Codes.Concrete.Detailing;
using Reacao.Codes.Concrete.Foundations;
using Reacao.Codes.Design;
using Reacao.Core.Model;
using Reacao.Solver;

namespace Reacao.Editor.Results;

/// <summary>Sapata corrida verificada: o registro, com a espessura e o comprimento da parede, e o resultado.</summary>
public sealed record StripFootingCheck(StripFooting Footing, MemberCheckResult Result);

/// <summary>Sapatas corridas gravadas (formato 69) verificadas por <see cref="FoundationDesigner.Strip"/>, para a janela, o memorial e o assistente.</summary>
public static class StripFootingChecks
{
    public static IReadOnlyList<StripFootingCheck> Run(StructuralModel model, ResultSet? set)
    {
        ArgumentNullException.ThrowIfNull(model);
        return model.StripFootings.OrderBy(f => f.Id).Select(f => new StripFootingCheck(f.On(model), One(model, set, f))).ToList();
    }

    public static MemberCheckResult One(StructuralModel model, ResultSet? set, StripFooting f)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(f);
        // Quem segura as travessas sem fundação no modelo conta como não informado: a pendência volta.
        if (f.Tie is { Held: true } tie && !Holds(model, tie))
            f = f with { Tie = tie with { InnerNodes = null, InnerStrip = null } };
        if (Loads(model, set, f) is { Count: > 0 } loads)
        {
            var result = FoundationDesigner.Strip(f.On(model), loads, FoundationChecks.Criteria(model.DesignCriteria), FoundationChecks.HasSeismic(model));
            if (result.Checks.Count > 0 && Starters(model, set, f) is { Count: > 0 } starters)
                result = result with { Checks = [.. result.Checks, FoundationDesigner.StripStarters(f, starters)] };
            return WithShared(result, Shared(model, f));
        }

        return new(f.Id, null, [], [new(CriteriaIssueKind.Error, "SEM_REACAO", $"Sem reações na base da parede {f.Wall}: dê apoio aos dois nós das pontas da base dela e calcule.")]);
    }

    /// <summary>A menor sapata que atende com as cargas de <see cref="Loads"/>, com as barras; nula sem cargas ou sem solução.</summary>
    public static StripFooting? Size(StructuralModel model, ResultSet? set, StripFooting f)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(f);
        if (Loads(model, set, f) is not { Count: > 0 } loads)
            return null;
        var (starters, soil) = (Starters(model, set, f), f.SoilPressure);
        // A área comum com outra sapata cresce com a largura: repete com o solo descontado até a sapata achada atender com a dela.
        for (var pass = 0; pass < 6; pass++)
        {
            if (FoundationDesigner.SizeStrip(f.On(model) with { SoilPressure = soil }, loads, FoundationChecks.Criteria(model.DesignCriteria), FoundationChecks.HasSeismic(model), starters) is not { } found)
                return null;
            found = found with { SoilPressure = f.SoilPressure };
            if (WithShared(FoundationDesigner.Strip(found, loads, FoundationChecks.Criteria(model.DesignCriteria), FoundationChecks.HasSeismic(model)), Shared(model, found)).Notes.All(n => n.Kind != CriteriaIssueKind.Error))
                return found;
            soil = Math.Min(f.SoilPressure * (1 - Shared(model, found).Lost), 0.99 * soil);
        }

        return null;
    }

    /// <summary>
    /// Parte da base da sapata corrida sob parede do modelo que fica dentro de outra fundação, e quais: metade do que divide com outra sapata
    /// corrida e tudo o que divide com a fundação de um pilar. O canto de duas paredes em L não conta: o que as bases têm em comum por dentro
    /// do canto é igual ao que se concreta a mais por fora dele. A parede de alvenaria não tem posição no modelo.
    /// </summary>
    internal static (double Lost, string With) Shared(StructuralModel model, StripFooting f)
    {
        if (Plan(model, f) is not { } mine)
            return (0, "");
        var found = new List<(string Name, double Area)>();
        foreach (var g in model.StripFootings.Where(g => g.Id != f.Id))
            if (Plan(model, g) is { } other && Meets(mine.Base, mine.Top, other.Base, other.Top)
                && !new[] { mine.Line.From, mine.Line.To }.Any(p => new[] { other.Line.From, other.Line.To }.Any(q => (p - q).Length < 0.02) && Math.Abs(Vector3.Dot((mine.Line.To - mine.Line.From).Normalized(), (other.Line.To - other.Line.From).Normalized())) < 0.999))
                found.Add(($"a sapata corrida {g.Id}", Common(mine.Corners, other.Corners) / 2));
        foreach (var box in FoundationChecks.Boxes(model, model.Foundations))
            if (model.Foundations.First(x => x.Id == box.Id) is var pad && Meets(mine.Base, mine.Top, box.Base, box.Base + pad.H))
                found.Add(($"a fundação {box.Id}", Common(mine.Corners, box.Corners)));
        found.RemoveAll(x => x.Area < 1e-3);
        return (Math.Min(found.Sum(x => x.Area) / (f.On(model).Length * f.B), 0.99), string.Join(", ", found.Select(x => x.Name)));

        static bool Meets(double a0, double a1, double b0, double b1) => Math.Min(a1, b1) - Math.Max(a0, b0) > 1e-3;
    }

    private static ((double X, double Y)[] Corners, (Vector3 From, Vector3 To) Line, double Base, double Top)? Plan(StructuralModel model, StripFooting f)
    {
        if (model.Plates.FirstOrDefault(p => p.Id == f.Wall) is not { } wall)
            return null;
        var (a, b) = StripFooting.BaseOf(wall);
        if (!((b - a).Length > 1e-3))
            return null;
        var along = (b - a).Normalized();
        var (left, offset) = (new Vector3(-along.Y, along.X, 0), f.On(model).Offset);
        (double X, double Y) At(Vector3 p, double side) => (p.X + left.X * (side - offset), p.Y + left.Y * (side - offset));
        return ([At(a, -f.B / 2), At(b, -f.B / 2), At(b, f.B / 2), At(a, f.B / 2)], (a, b), a.Z - f.H, a.Z);
    }

    // Área comum de dois retângulos com os vértices no sentido anti-horário: o primeiro cortado por cada lado do segundo.
    private static double Common((double X, double Y)[] a, (double X, double Y)[] b)
    {
        var left = a.ToList();
        for (var i = 0; i < b.Length && left.Count > 0; i++)
        {
            var (p, q) = (b[i], b[(i + 1) % b.Length]);
            double Side((double X, double Y) c) => (q.X - p.X) * (c.Y - p.Y) - (q.Y - p.Y) * (c.X - p.X);
            var next = new List<(double X, double Y)>();
            for (var k = 0; k < left.Count; k++)
            {
                var (c, d) = (left[k], left[(k + 1) % left.Count]);
                var (sc, sd) = (Side(c), Side(d));
                if (sc >= 0)
                    next.Add(c);
                if (sc >= 0 != sd >= 0)
                    next.Add((c.X + (d.X - c.X) * sc / (sc - sd), c.Y + (d.Y - c.Y) * sc / (sc - sd)));
            }

            left = next;
        }

        return Math.Abs(left.Select((c, k) => left[(k + 1) % left.Count] is var d ? c.X * d.Y - d.X * c.Y : 0).Sum()) / 2;
    }

    private static MemberCheckResult WithShared(MemberCheckResult result, (double Lost, string With) shared)
    {
        if (shared.Lost < 1e-3 || result.Checks.FirstOrDefault(c => c.Id == "SOLO") is not { } soil)
            return result;
        var u = soil.Utilization / (1 - shared.Lost);
        return result with
        {
            Notes = [.. result.Notes, new(u > 1 + 1e-9 ? CriteriaIssueKind.Error : CriteriaIssueKind.Note, "SAPATA_CORRIDA_CRUZADA", string.Create(System.Globalization.CultureInfo.GetCultureInfo("pt-BR"),
                $"A base tem {100 * shared.Lost:0.#} % da área em comum com {shared.With}. Sem contar essa área duas vezes, a tensão no solo chega a {u:0.00} da admissível{(u > 1 + 1e-9 ? ": aumente a largura." : ".")}"))],
        };
    }

    /// <summary>
    /// Verticais da parede de concreto por face, com As,calc/As,ef: M/(0,9·d) + N/2 com o maior momento e a maior tração da parede inteira, sem a
    /// mínima; na parede comprimida, a área que a seção pede. Vazia sob alvenaria ou sem a parede dimensionada.
    /// </summary>
    private static List<(double Diameter, double Ratio, bool Straight)> Starters(StructuralModel model, ResultSet? set, StripFooting f)
    {
        if (set is null || model.Plates.FirstOrDefault(p => p.Id == f.Wall) is not { } wall || SlabChecks.WallOf(model, set, wall) is not { Error: null } row)
            return [];
        (double, double, bool)? Of(SlabLayer? bar, double md, double all, SlabLayer? outer)
        {
            if (bar is null)
                return null;
            var d = wall.Thickness - row.Cover - (outer?.Diameter ?? 0) - bar.Diameter / 2;
            var area = row.Loaded ? all : (md / (0.9 * d) + row.Tension / 2) / Codes.Concrete.Nbr6118.Fyd(ReinforcingSteels.Of(bar.Diameter).Fyk);
            return (bar.Diameter, area / bar.AreaPerMeter, row.Loaded);
        }

        return [.. new[] { Of(row.Layers[0], row.Md.VerticalFront, row.VerticalFront, row.Layers[2]), Of(row.Layers[1], row.Md.VerticalBack, row.VerticalBack, row.Layers[3]) }.OfType<(double, double, bool)>()];
    }

    /// <summary>
    /// Esforços no topo da sapata, no comprimento inteiro. Carga digitada: G + Q em serviço e 1,4·(G + Q) no último (ABNT NBR 8681:2025).
    /// Parede do modelo: as reações dos nós da base dela em cada combinação, com os momentos em torno do centro da base; nó que é canto de
    /// outra parede de concreto divide a reação entre elas, e o que já tem fundação própria fica com ela. Vazia sem reação. Quando a sapata
    /// segura as travessas de outra, entram também as combinações com o alívio (com a carga digitada, só sobre G) e com a carga a mais delas.
    /// </summary>
    public static IReadOnlyList<FoundationLoad> Loads(StructuralModel model, ResultSet? set, StripFooting f)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(f);
        var loads = OfWall(model, set, f);
        // Interna mais comprida que a de divisa: o alívio fica no trecho das travessas, e a verificação é por metro.
        var length = f.On(model).Length;
        if (loads.Count == 0 || Ties(model, set, g => g.Id != f.Id && g.Tie!.InnerStrip == f.Id ? Math.Max(1, length / g.Length) : 0) is not { } ties)
            return loads;
        var least = f.Wall is null ? [new("G", false, f.Dead * f.Length), new("1,0·G", true, f.Dead * f.Length)] : loads;
        return
        [
            .. loads,
            .. least.Select(l => (Load: l, N: ties(l).Relief)).Where(x => x.N > 0.05).Select(x => x.Load with { Combination = x.Load.Combination + Relief, N = x.Load.N - x.N }),
            .. loads.Select(l => (Load: l, N: ties(l).Push)).Where(x => x.N > 0.05).Select(x => x.Load with { Combination = x.Load.Combination + Push, N = x.Load.N + x.N }),
        ];
    }

    internal const string Relief = " (alívio das travessas)", Push = " (carga das travessas)";

    private static bool Holds(StructuralModel model, StripTie tie) => tie.InnerStrip is { } strip ? model.StripFootings.Any(s => s.Id == strip)
        : tie.InnerNodes!.All(n => model.Foundations.Any(g => g.Columns.Any(c => c.Node == n)));

    /// <summary>
    /// Alívio e carga a mais, kN, das travessas que chegam numa fundação, por combinação dela; nulo quando nenhuma chega. Combinação que a
    /// sapata de divisa não tem (carga digitada de um lado e modelo do outro) leva o maior valor do mesmo estado limite.
    /// </summary>
    /// <param name="share">Parte da reação de todas as travessas da sapata de divisa que vai à fundação; zero = nenhuma.</param>
    internal static Func<FoundationLoad, (double Relief, double Push)>? Ties(StructuralModel model, ResultSet? set, Func<StripFooting, double> share)
    {
        var edges = model.StripFootings.Where(g => g is { Tie.Held: true } && g.Edge != StripEdge.None && Holds(model, g.Tie)).Select(g => g.On(model)).Select(g => (Edge: g, Share: share(g))).Where(x => x.Share > 0)
            .Select(x => OfWall(model, set, x.Edge).Select(l => (l.Combination, l.Ultimate, R: FoundationDesigner.TieReaction(x.Edge, l) is var (up, down) ? (Relief: x.Share * up, Push: x.Share * down) : default)).ToList())
            .Select(all => (ByName: all.ToLookup(r => (r.Combination, r.Ultimate), r => r.R),
                Worst: all.GroupBy(r => r.Ultimate).ToDictionary(g => g.Key, g => (Relief: g.Max(r => r.R.Relief), Push: g.Max(r => r.R.Push))))).ToList();
        return edges.Count == 0 ? null : l =>
        {
            var all = edges.Select(x => x.ByName[(l.Combination, l.Ultimate)].Cast<(double Relief, double Push)?>().FirstOrDefault() ?? x.Worst.GetValueOrDefault(l.Ultimate)).ToList();
            return (all.Sum(r => r.Relief), all.Sum(r => r.Push));
        };
    }

    /// <summary>Parte das travessas de <paramref name="edge"/> que chega ao nó: a faixa de uma travessa, ou mais, se há menos pilares que faixas.</summary>
    internal static double ShareAt(StripFooting edge, int node) =>
        edge.Tie?.InnerNodes is { Count: > 0 } inner && inner.Contains(node) ? Math.Max(edge.Tie.Spacing / edge.Length, 1.0 / inner.Count) : 0;

    private static IReadOnlyList<FoundationLoad> OfWall(StructuralModel model, ResultSet? set, StripFooting f)
    {
        if (f.Wall is null)
        {
            var n = (f.Dead + f.Live) * f.Length;
            return n > 0 ? [new("G + Q", false, n), new("1,4·(G + Q)", true, 1.4 * n)] : [];
        }

        if (model.Plates.FirstOrDefault(p => p.Id == f.Wall) is not { } wall || set?.Plumb is not { } solved)
            return [];
        var (a, b) = StripFooting.BaseOf(wall);
        var along = (b - a) * (1 / (b - a).Length);
        var across = new Vector3(-along.Y, along.X, 0);
        var center = (a + b) * 0.5;
        var walls = model.Plates.Where(SlabChecks.IsConcreteWall).Select(StripFooting.BaseOf).ToList();
        var founded = model.Foundations.SelectMany(x => x.Columns).Select(c => c.Node).ToHashSet();
        var nodes = solved.Supports.Select(s => s.Node).Where(n => !founded.Contains(n.Id) && On(n, (a, b)))
            .Select(n => (n.Id, At: new Vector3(n.X, n.Y, n.Z) - center, Share: 1.0 / Math.Max(1, walls.Count(w => On(n, w))))).ToList();
        if (nodes.Count == 0)
            return [];
        var increase = FoundationChecks.Criteria(model.DesignCriteria).WindSoilIncrease;
        var list = new List<FoundationLoad>();
        foreach (var c in new ResultDesignForces(set).Combinations)
        {
            if (set.States.FirstOrDefault(s => s.Name == c.Name)?.State is not { } state)
                continue;
            var (n, ma, mb, ha, hb) = (0.0, 0.0, 0.0, 0.0, 0.0);
            foreach (var (id, at, share) in nodes)
            {
                SupportReaction r;
                try { r = state.Reaction(id); }
                catch (KeyNotFoundException) { continue; }

                // A parede age na sapata com o oposto da reação, como em FoundationChecks; a reação fora do centro dá momento.
                n += share * r.Fz;
                ma += share * (-r.My * across.X + r.Mx * across.Y + r.Fz * Vector3.Dot(at, across));
                mb += share * (-r.My * along.X + r.Mx * along.Y + r.Fz * Vector3.Dot(at, along));
                ha -= share * (r.Fx * across.X + r.Fy * across.Y);
                hb -= share * (r.Fx * along.X + r.Fy * along.Y);
            }

            list.Add(new FoundationLoad(c.Name, c.Ultimate, n, ma, mb, ha, hb) { SoilFactor = c.Ultimate ? 1 : FoundationChecks.SoilFactor(model, c.Name, increase) });
        }

        return list;
    }

    /// <summary>Nós apoiados do modelo que ficam na base de uma parede com sapata corrida, com o número dela: têm fundação.</summary>
    public static IReadOnlyDictionary<int, int> FoundedNodes(StructuralModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        var found = new Dictionary<int, int>();
        foreach (var f in model.StripFootings)
        {
            if (model.Plates.FirstOrDefault(p => p.Id == f.Wall) is not { } wall)
                continue;
            var line = StripFooting.BaseOf(wall);
            foreach (var s in model.Supports.Where(s => On(s.Node, line)))
                found.TryAdd(s.Node.Id, f.Id);
        }

        return found;
    }

    private static bool On(Node n, (Vector3 From, Vector3 To) line)
    {
        var (p, ab) = (new Vector3(n.X, n.Y, n.Z), line.To - line.From);
        var t = Vector3.Dot(p - line.From, ab) / Vector3.Dot(ab, ab);
        return t is >= -1e-6 and <= 1 + 1e-6 && (line.From + ab * t - p).Length < 1e-3;
    }
}
