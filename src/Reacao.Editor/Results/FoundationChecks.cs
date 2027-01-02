using Reacao.Codes;
using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Foundations;
using Reacao.Codes.Design;
using Reacao.Core.Model;
using Reacao.Solver;

namespace Reacao.Editor.Results;

/// <summary>Fundação gravada verificada: o registro, o nó do primeiro pilar e o resultado com verificações e notas.</summary>
public sealed record FoundationCheck(Foundation Foundation, int Node, MemberCheckResult Result);

/// <summary>
/// Fundações gravadas (formato 24) verificadas por <see cref="FoundationDesigner.Check"/> com as reações de cada
/// combinação calculada, para o memorial e a lista de status da tela do concreto.
/// </summary>
public static class FoundationChecks
{
    public static IReadOnlyList<FoundationCheck> Run(StructuralModel model, ResultSet set)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(set);
        if (model.Foundations.Count == 0)
            return [];
        var forces = new ResultDesignForces(set);
        var (overlaps, steps) = (Overlaps(model), Steps(model));
        return model.Foundations.OrderBy(f => f.Id)
            .Select(f => new FoundationCheck(f, f.Columns.Count > 0 ? f.Columns[0].Node : 0, Check(model, f, Loads(model, f, set, forces), overlaps, steps)))
            .ToList();
    }

    /// <summary>Uma fundação só, com as reações do cálculo: a mesma conta de <see cref="Run"/>, para a prumada do pilar.</summary>
    public static MemberCheckResult One(StructuralModel model, ResultSet set, Foundation f)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(set);
        ArgumentNullException.ThrowIfNull(f);
        return Check(model, f, Loads(model, f, set, new ResultDesignForces(set)));
    }

    /// <summary>
    /// Uma fundação de <paramref name="model"/> com os esforços dados (já nos eixos a e b): a mesma conta de
    /// <see cref="Run"/>, para a janela de Fundações e o memorial não divergirem.
    /// </summary>
    public static MemberCheckResult Check(StructuralModel model, Foundation f, Func<int, IReadOnlyList<FoundationLoad>> loads,
        IReadOnlyList<(int A, int B, double Depth)>? overlaps = null, IReadOnlyList<(int Lower, int Upper, double Drop, double Gap)>? steps = null)
    {
        var (carried, note) = CapTies.Carry(model, f, loads);
        var result = WithComposite(model, f, WithHooks(model, f, WithSteps(f.Id, steps ?? Steps(model), WithOverlaps(f.Id, FoundationDesigner.Check(WithColumns(f, model), carried, XY(model), Criteria(model.DesignCriteria), ConcreteColumn(model, f), ColumnCover(model, f),
            HasSeismic(model), f.Pedestal(model)), overlaps ?? Overlaps(model)))));
        return note is null ? result : result with { Notes = [.. result.Notes, note] };
    }

    /// <summary>
    /// Com a fundação baixa para ancorar as barras do pilar de concreto, a nota ANCORAGEM_ESPERAS com a altura que resolve. Quem reprova é o
    /// pilar (ANCORAGEM_FUNDACAO); a altura gravada não muda sozinha.
    /// shortcut: só na janela de Fundações, porque dimensiona os pilares de novo (1,5 s cada na primeira vez; no desenho da janela isso já é feito); em <see cref="Run"/> entra quando isso for lido do pilar já verificado.
    /// </summary>
    public static MemberCheckResult WithStarters(StructuralModel model, Foundation f, MemberCheckResult result, IDesignForces forces)
    {
        ArgumentNullException.ThrowIfNull(f);
        ArgumentNullException.ThrowIfNull(result);
        var starters = ConcreteMemberDesigner.StarterHeight(model, f, forces);
        return f.H >= f.Cover + starters - 1e-9 ? result : result with { Notes = [.. result.Notes, new(CriteriaIssueKind.Note, "ANCORAGEM_ESPERAS", string.Create(System.Globalization.CultureInfo.GetCultureInfo("pt-BR"),
            $"As barras do pilar não ancoram na altura da fundação: h = {100 * f.H:0} cm, com o cobrimento e as malhas. Use h = {100 * ConcreteMemberDesigner.HeightToAnchor(f, starters):0} cm; as barras automáticas do pilar se ajustam a ela, e as gravadas ficam."),
            new NormReference("ABNT NBR 6118", "2023", f.Kind == FoundationKind.PileCap ? "22.7.4.1.4 e 9.4.2.5" : "22.6.4.1.2 e 9.4.2.5"))] };
    }

    // O retângulo equivalente do pilar em L, T ou U (FoundationColumn.Equal) não vê o vazio entre as lâminas: no U largo a base trabalha
    // entre as mesas, com tração em cima, e a estaca sob o vazio leva a biela para dentro. Esses casos ficam à mão.
    private static MemberCheckResult WithComposite(StructuralModel model, Foundation f, MemberCheckResult result)
    {
        if (result.Checks.Count == 0 || f.Columns.Select(c => (At: c, Member: Composite(model, c.Node))).FirstOrDefault(x => x.Member is not null) is not { Member: { } column, At: var at })
            return result;
        var (cos, sin) = (Math.Cos(f.Rotation), Math.Sin(f.Rotation));
        var cap = f.Kind == FoundationKind.PileCap;
        var gap = ConcreteMemberDesigner.CompositeGap(column);
        // Na isolada, alinhada com o pilar, a faixa entre as mesas tem conta própria (FLEXAO_ENTRE_MESAS).
        // shortcut: na divisa e na associada, aba pela caixa do pilar no centro da base; com mesas de topo a topo da base, sempre sai pendente.
        if (!(cap ? f.Piles?.Any(p => ConcreteMemberDesigner.InCompositeNotch(column, f.OffsetX + p.X * cos - p.Y * sin, f.OffsetY + p.X * sin + p.Y * cos)) == true
            : !(f.Kind == FoundationKind.Footing && Shaped(at, [column], f.Rotation).Flanges is not null) && gap > Math.Min(f.A - at.Ap, f.B - at.Bp)))
            return result;
        return result with { Notes = [.. result.Notes, new(CriteriaIssueKind.Note, "PILAR_COMPOSTO_NA_FUNDACAO",
            cap ? $"Há estaca sob o vazio do pilar {column.Id} ({column.Section.Name}), entre as lâminas: a biela dela vai às lâminas em volta, e o modelo do programa, com o pilar cheio no centro, não a representa. Confira o bloco à mão."
            : $"O vão livre entre as mesas do pilar {column.Id} ({column.Section.Name}), {gap.ToString("0.00", System.Globalization.CultureInfo.GetCultureInfo("pt-BR"))} m, é maior que duas abas da sapata: entre elas a base traciona em cima, e essa armadura não é calculada. Confira à mão.",
            new NormReference("ABNT NBR 6118", "2023", cap ? "22.7.4" : "22.6.2"))] };
    }

    private static Member? Composite(StructuralModel model, int node) => model.Members.FirstOrDefault(m => (m.Start.Id == node || m.End.Id == node) && ConcreteMemberDesigner.IsComposite(m));

    // Tirantes nos lados do bloco: os ganchos que não acharam lugar entre as barras do lado vizinho.
    private static MemberCheckResult WithHooks(StructuralModel model, Foundation f, MemberCheckResult result) =>
        f.Bars?.Any(b => CapBars.Is(b, CapBars.Sides)) == true && ConcreteMemberDesigner.FoundationRebars(model, f.Id) is { } rebars
            && ConcreteMemberDesigner.FoundationClashes(rebars.Bars).FirstOrDefault(c => c.Mark == c.OtherMark) is { } clash
            ? result with { Notes = [.. result.Notes, new(CriteriaIssueKind.Note, "GANCHOS_NO_VIZINHO", string.Create(System.Globalization.CultureInfo.GetCultureInfo("pt-BR"),
                $"Tirantes nos lados do bloco: {clash.Count} encontro(s) do gancho de um lado com as barras do vizinho, até {clash.Overlap * 1000:0} mm. Gire ou corra essas barras na montagem, ou use menos barras por lado, de φ maior, ou um bloco com mais folga além da estaca."),
                new NormReference("ABNT NBR 6118", "2023", "18.3.2.2"))] } : result;

    // Duas fundações que se invadem em planta não podem ser construídas assim: as duas ficam não verificadas.
    private static MemberCheckResult WithOverlaps(int id, MemberCheckResult result, IReadOnlyList<(int A, int B, double Depth)> overlaps) =>
        overlaps.Where(o => o.A == id || o.B == id).Select(o => new CriteriaIssue(CriteriaIssueKind.Error, "FUNDACOES_SOBREPOSTAS",
                $"A fundação {o.A} invade a {o.B} em {(o.Depth * 100).ToString("0", System.Globalization.CultureInfo.GetCultureInfo("pt-BR"))} cm em planta: afaste, diminua ou junte numa sapata associada."))
            .ToList() is { Count: > 0 } issues ? result with { Notes = [.. result.Notes, .. issues] } : result;

    /// <summary>
    /// Pares de fundações cujos retângulos em planta (a × b, centro no primeiro pilar mais o deslocamento, eixo a girado de
    /// <see cref="Foundation.Rotation"/>) se invadem, com a menor penetração entre os eixos dos dois (m). Encostar não conta.
    /// </summary>
    /// <param name="foundations">As fundações no lugar das do modelo, para conferir uma proposta antes de gravar.</param>
    public static IReadOnlyList<(int A, int B, double Depth)> Overlaps(StructuralModel model, IEnumerable<Foundation>? foundations = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        var boxes = Boxes(model, foundations ?? model.Foundations);
        var list = new List<(int, int, double)>();
        for (var i = 0; i < boxes.Count; i++)
        {
            for (var j = i + 1; j < boxes.Count; j++)
            {
                // Eixos separadores dos dois retângulos: a menor sobreposição das projeções é a penetração.
                var depth = boxes[i].Axes.Concat(boxes[j].Axes).Min(axis =>
                {
                    double Lo((double X, double Y)[] c) => c.Min(p => p.X * axis.Item1 + p.Y * axis.Item2);
                    double Hi((double X, double Y)[] c) => c.Max(p => p.X * axis.Item1 + p.Y * axis.Item2);
                    return Math.Min(Hi(boxes[i].Corners), Hi(boxes[j].Corners)) - Math.Max(Lo(boxes[i].Corners), Lo(boxes[j].Corners));
                });
                if (depth > 1e-3)
                    list.Add((boxes[i].Id, boxes[j].Id, depth));
            }
        }

        return list;
    }

    // Os retângulos em planta, com a cota da base (sem o lastro).
    internal static List<(int Id, (double X, double Y)[] Corners, (double, double)[] Axes, double Base, bool Shallow)> Boxes(StructuralModel model, IEnumerable<Foundation> foundations) =>
        [.. foundations.Where(f => f.Columns.Count > 0 && f.A > 0 && f.B > 0 && model.FindNode(f.Columns[0].Node) is not null)
            .Select(f =>
            {
                var n = model.GetNode(f.Columns[0].Node);
                var (ux, uy) = (Math.Cos(f.Rotation), Math.Sin(f.Rotation));
                var (cx, cy) = (n.X + f.OffsetX, n.Y + f.OffsetY);
                (double X, double Y)[] corners = [.. new[] { (-1, -1), (1, -1), (1, 1), (-1, 1) }
                    .Select(k => (cx + k.Item1 * f.A / 2 * ux - k.Item2 * f.B / 2 * uy, cy + k.Item1 * f.A / 2 * uy + k.Item2 * f.B / 2 * ux))];
                return (f.Id, corners, new[] { (ux, uy), (-uy, ux) }, n.Z - f.Pedestal(model).Height - f.H, f.Kind != FoundationKind.PileCap);
            }).OrderBy(b => b.Id)];

    /// <summary>
    /// Pares de fundações rasas em cotas diferentes perto demais para solo pouco resistente (ABNT NBR 6122:2019, 7.7.4): a reta entre os bordos das
    /// bases faz menos de 60° com a vertical. Devolve a de baixo, a de cima, o desnível das bases e a distância livre em planta (m). As que se invadem ficam em <see cref="Overlaps"/>.
    /// </summary>
    public static IReadOnlyList<(int Lower, int Upper, double Drop, double Gap)> Steps(StructuralModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        var invaded = Overlaps(model).Select(o => (o.A, o.B)).ToHashSet();
        var boxes = Boxes(model, model.Foundations).Where(b => b.Shallow).ToList();
        var list = new List<(int, int, double, double)>();
        foreach (var (p, i) in boxes.Select((p, i) => (p, i)))
        {
            foreach (var q in boxes.Skip(i + 1).Where(q => Math.Abs(q.Base - p.Base) > 0.01 && !invaded.Contains((p.Id, q.Id))))
            {
                var (drop, gap) = (Math.Abs(q.Base - p.Base), Math.Min(Near(p.Corners, q.Corners), Near(q.Corners, p.Corners)));
                if (gap < drop * Math.Sqrt(3) - 1e-6)
                    list.Add(p.Base < q.Base ? (p.Id, q.Id, drop, gap) : (q.Id, p.Id, drop, gap));
            }
        }

        return list;

        // A menor distância dos vértices de um retângulo aos lados do outro.
        static double Near((double X, double Y)[] corners, (double X, double Y)[] sides) => corners.Min(v => Enumerable.Range(0, 4).Min(k =>
        {
            var (a, b) = (sides[k], sides[(k + 1) % 4]);
            var (dx, dy) = (b.X - a.X, b.Y - a.Y);
            var t = Math.Clamp(((v.X - a.X) * dx + (v.Y - a.Y) * dy) / (dx * dx + dy * dy), 0, 1);
            return Math.Sqrt(Math.Pow(v.X - a.X - t * dx, 2) + Math.Pow(v.Y - a.Y - t * dy, 2));
        }));
    }

    // O tipo do solo não está no modelo: a nota diz em qual o ângulo serve, e quem projeta decide.
    private static MemberCheckResult WithSteps(int id, IReadOnlyList<(int Lower, int Upper, double Drop, double Gap)> steps, MemberCheckResult result) =>
        steps.Where(s => s.Lower == id || s.Upper == id).Select(s =>
        {
            var angle = Math.Atan2(s.Gap, s.Drop) * 180 / Math.PI;
            return new CriteriaIssue(CriteriaIssueKind.Note, "FUNDACOES_COTAS", string.Create(System.Globalization.CultureInfo.GetCultureInfo("pt-BR"),
                $"A base da fundação {s.Lower} fica {100 * s.Drop:0} cm abaixo da {s.Upper}, a {100 * s.Gap:0} cm dela em planta: {Math.Floor(angle):0}° com a vertical, {(angle >= 45 ? "só para solo resistente ou rocha" : angle >= 30 ? "só para rocha" : "menos que o pedido até em rocha")}. Em solo pouco resistente, afaste para {100 * s.Drop * Math.Sqrt(3):0} cm ou iguale as cotas. Execute primeiro a mais baixa."),
                new NormReference("ABNT NBR 6122", "2019", "7.7.4"));
        }).ToList() is { Count: > 0 } notes ? result with { Notes = [.. result.Notes, .. notes] } : result;

    /// <summary>Divisa ou associada dimensionada (<see cref="FoundationDesigner.ResizePair"/>) com os esforços dados, nos eixos dela, e os critérios do modelo.</summary>
    public static FootingResize ResizePair(StructuralModel model, Foundation f, Func<int, IReadOnlyList<FoundationLoad>> loads, double starters)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(f);
        return FoundationDesigner.ResizePair(WithColumns(f, model), loads, XY(model), Criteria(model.DesignCriteria), HasSeismic(model), f.Pedestal(model), starters);
    }

    /// <summary>
    /// A sapata mais econômica para cada uma das gravadas: a isolada, com as dimensões antes e depois de <see cref="FoundationDesigner.Resize"/>
    /// (do zero: as medidas gravadas não contam) e a de divisa, com a viga alavanca, ou a associada, por <see cref="FoundationDesigner.ResizePair"/>. Só as que precisam mudar: não atendem, são baixas para ancorar as barras do pilar,
    /// ficam abaixo das medidas do escritório ou gastam mais concreto que a proposta. Nada é gravado; a tela grava
    /// <see cref="FootingResize.After"/> se o usuário aceitar.
    /// </summary>
    /// <param name="sloped">Verdadeiro: sob pilar de concreto compara altura constante e piramidal, e a piramidal fica se poupar
    /// 10 % do concreto. Falso, ou sob pilar de aço (a placa e os chumbadores contam com o topo inteiro): mantém a forma gravada.</param>
    /// <param name="only">Só estas fundações mudam; as outras contam como vizinhas. Nulo = todas.</param>
    /// <remarks>
    /// As isoladas que invadiriam a vizinha são refeitas mais estreitas na direção dela e mais compridas na outra; quando nem assim cabem, a proposta fica
    /// como era e <see cref="Overlaps"/> as acusa. A isolada fora do centro do pilar mantém o lado na direção do deslocamento, para N·e não mudar.
    /// </remarks>
    public static IReadOnlyList<FootingResize> Resize(StructuralModel model, ResultSet set, bool sloped = true, IReadOnlySet<int>? only = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(set);
        var forces = new ResultDesignForces(set);
        var (criteria, seismic) = (Criteria(model.DesignCriteria), HasSeismic(model));
        var proposed = model.Foundations.Where(f => Mine(f) && f.SoilPressure is not null && (f.Kind is FoundationKind.EdgeFooting or FoundationKind.CombinedFooting || Isolated(f)))
            .OrderBy(f => f.Id).Select(f => One(WithColumns(f, model), Sides(f))).OfType<FootingResize>().ToList();
        return Apart(criteria.FootingEqualSizes > 0 ? Equal(proposed) : proposed);

        bool Mine(Foundation f) => only?.Contains(f.Id) != false;
        // shortcut: a piramidal fora do centro fica como está; a rampa do lado curto seria outra (FoundationDesigner.Slope supõe o pilar no meio).
        static bool Isolated(Foundation f) => f.Kind == FoundationKind.Footing && f.Columns.Count == 1 && !(OffCenter(f) && f.IsSloped);
        static bool OffCenter(Foundation f) => Reacao.Core.Preprocessing.AnalysisModel.IsOffCenter(f);

        // Na fora do centro, o lado na direção do deslocamento (o da divisa) não muda: nem N·e nem o modelo de análise mudam com a proposta.
        static FootingSides Sides(Foundation f)
        {
            if (!OffCenter(f))
                return FootingSides.Free;
            var (cos, sin) = (Math.Cos(f.Rotation), Math.Sin(f.Rotation));
            var (a, b) = (Math.Abs(f.OffsetX * cos + f.OffsetY * sin) > 1e-6, Math.Abs(f.OffsetY * cos - f.OffsetX * sin) > 1e-6);
            return new(a ? f.A : 0, b ? f.B : 0, a ? f.A : double.PositiveInfinity, b ? f.B : double.PositiveInfinity);
        }

        // Cada par que se invade reparte a distância entre os centros na razão dos lados; se um dos dois não pode estreitar, o outro cede tudo.
        List<FootingResize> Apart(List<FootingResize> list)
        {
            var (free, result) = (list.ToDictionary(r => r.Before.Id), list.ToDictionary(r => r.Before.Id));
            var known = model.Foundations.Where(f => Mine(f) && f.SoilPressure is not null && Isolated(f)).ToDictionary(f => f.Id);
            var (limits, stuck) = (known.ToDictionary(k => k.Key, k => Sides(k.Value)), new HashSet<int>());
            for (var pass = 0; pass < 10; pass++)
            {
                var now = model.Foundations.Select(f => result.GetValueOrDefault(f.Id)?.After ?? f).ToDictionary(f => f.Id);
                var narrow = new Dictionary<int, FootingSides>();
                foreach (var (a, b, _) in Overlaps(model, now.Values))
                {
                    foreach (var (id, other) in new[] { (a, b), (b, a) }.Where(p => known.ContainsKey(p.Item1) && !stuck.Contains(p.Item1)))
                        narrow[id] = Limit(now[id], now[other], known.ContainsKey(other) && !stuck.Contains(other), narrow.GetValueOrDefault(id) ?? limits[id]);
                }

                if (narrow.Count == 0)
                    break;
                foreach (var (id, sides) in narrow)
                {
                    // Com um lado menor que 60 cm, ou abaixo do mínimo do escritório, a sapata não tem como ceder.
                    var least = Math.Max(0.60, criteria.FootingMinSide) - 1e-9;
                    var tried = sides == limits[id] || sides.MaxA < Math.Max(least, sides.MinA) || sides.MaxB < Math.Max(least, sides.MinB) ? null : One(WithColumns(known[id], model), sides);
                    if (tried is { Ok: true } && sides.Holds(tried.After))
                        (limits[id], result[id]) = (sides, tried);
                    else if (tried is null && sides != limits[id] && sides.Holds(known[id]) && sides.MaxA >= least && sides.MaxB >= least)
                    {
                        limits[id] = sides; // a gravada já cabe e atende
                        result.Remove(id);
                    }
                    else
                    {
                        stuck.Add(id);
                        if (free.TryGetValue(id, out var wide))
                            result[id] = wide;
                        else
                            result.Remove(id);
                    }
                }
            }

            return [.. result.Values.OrderBy(r => r.Before.Id)];
        }

        // O maior lado de f na direção em que as duas estão mais longe, com a outra ocupando a parte dela (ou inteira, se ela não cede).
        FootingSides Limit(Foundation f, Foundation other, bool shares, FootingSides sides)
        {
            var (f0, o0) = (model.GetNode(f.Columns[0].Node), model.GetNode(other.Columns[0].Node));
            var (dx, dy) = (o0.X + other.OffsetX - f0.X - f.OffsetX, o0.Y + other.OffsetY - f0.Y - f.OffsetY);
            var (cos, sin) = (Math.Cos(f.Rotation), Math.Sin(f.Rotation));
            var (da, db) = (Math.Abs(dx * cos + dy * sin), Math.Abs(dy * cos - dx * sin));
            var (ct, st) = (Math.Abs(Math.Cos(other.Rotation - f.Rotation)), Math.Abs(Math.Sin(other.Rotation - f.Rotation)));
            var alongA = da >= db;
            var (d, mine, theirs) = alongA ? (da, f.A, other.A * ct + other.B * st) : (db, f.B, other.A * st + other.B * ct);
            var step = criteria.FootingSideStep > 0 ? criteria.FootingSideStep : 0.05;
            var room = Math.Round(Math.Floor((shares ? 2 * d * mine / (mine + theirs) : 2 * d - theirs) / step + 1e-6) * step, 6);
            return alongA ? sides with { MaxA = Math.Min(sides.MaxA, room) } : sides with { MaxB = Math.Min(sides.MaxB, room) };
        }

        // Da maior para a menor, cada isolada toma as medidas da primeira que a cobre com diferença até a tolerância e em que ela atende; as duas seguem em
        // quem já tinha essas medidas gravadas, sem proposta. A de divisa e a associada dependem do vizinho e ficam fora.
        List<FootingResize> Equal(List<FootingResize> list)
        {
            var (result, leaders) = (list.ToDictionary(r => r.Before.Id), new List<Foundation>());
            foreach (var f in model.Foundations.Where(f => f.SoilPressure is not null && Isolated(f) && !OffCenter(f))
                .Select(f => (Before: f, Target: result.GetValueOrDefault(f.Id)?.After ?? WithColumns(f, model)))
                .OrderByDescending(x => FoundationDesigner.Volume(x.Target)).ThenBy(x => x.Before.Id))
            {
                var leader = !Mine(f.Before) ? null : leaders.FirstOrDefault(l => l.IsSloped == f.Target.IsSloped && Near(l.A, f.Target.A) && Near(l.B, f.Target.B) && Near(l.H, f.Target.H) && Taken(f.Before, f.Target, l));
                if (leader is null)
                    leaders.Add(f.Target);
            }

            return [.. result.Values.OrderBy(r => r.Before.Id)];

            bool Near(double large, double small) => large - small is var d && d >= -1e-9 && d <= criteria.FootingEqualSizes + 1e-9;
            bool Same(Foundation a, Foundation b) => (a.A, a.B, a.H, a.EdgeHeight, a.TopMargin) == (b.A, b.B, b.H, b.EdgeHeight, b.TopMargin);
            bool Taken(Foundation before, Foundation target, Foundation leader)
            {
                if (Same(target, leader))
                    return true;
                var f = WithColumns(before, model);
                var (loads, starters) = (Loads(model, f, set, forces), ConcreteMemberDesigner.StarterHeight(model, f, forces));
                if (Same(f, leader) && f.H >= f.Cover + starters - 1e-9 && FoundationDesigner.Check(f, loads, XY(model), criteria, seismic: seismic, pedestal: f.Pedestal(model)).Status is not (CheckStatus.Fails or CheckStatus.NotChecked))
                {
                    result.Remove(f.Id);
                    return true;
                }

                var tried = FoundationDesigner.Resize(FoundationDesigner.SizedAs(target, leader), loads, XY(model), pedestal: f.Pedestal(model), criteria: criteria, seismic: seismic, starters: starters);
                if (!tried.Ok || !Same(tried.After, leader))
                    return false;
                result[f.Id] = tried with { Before = result.GetValueOrDefault(f.Id)?.Before ?? f };
                return true;
            }
        }

        FootingResize? One(Foundation f, FootingSides sides)
        {
            var (loads, starters) = (Loads(model, f, set, forces), ConcreteMemberDesigner.StarterHeight(model, f, forces));
            if (f.Kind != FoundationKind.Footing)
            {
                var pair = ResizePair(model, f, loads, starters);
                // Na divisa sem a seção ou as barras da viga alavanca, ou na associada sem as de cima, a proposta as traz mesmo com a sapata igual.
                var open = f.H < f.Cover + starters - 1e-9 || f.Kind == FoundationKind.EdgeFooting && (f.LeverBeam is null || f.Bars?.Any(LeverPositions.IsLever) != true)
                    || f.Kind == FoundationKind.CombinedFooting && f.Bars?.Any(CombinedPositions.IsCombined) != true
                    || FoundationDesigner.Check(f, loads, XY(model), criteria, seismic: seismic, pedestal: f.Pedestal(model)).Status is CheckStatus.Fails or CheckStatus.NotChecked;
                return pair.Changed && (open || pair.Ok && ConcreteMemberDesigner.FoundationVolume(model, pair.After) < ConcreteMemberDesigner.FoundationVolume(model, f) - 1e-6) ? pair : null;
            }

            FootingResize Best(Foundation shape) => FoundationDesigner.Resize(shape, loads, XY(model), pedestal: f.Pedestal(model), criteria: criteria, seismic: seismic, starters: starters, trim: true, sides: sides);
            FootingResize best;
            if (sloped && f.Socket is null && !OffCenter(f) && ConcreteColumn(model, f))
            {
                best = Best(f with { EdgeHeight = null, TopMargin = null });
                var ramp = Best(f with { EdgeHeight = f.EdgeHeight ?? f.H });
                if (ramp.Ok && (!best.Ok || FoundationDesigner.Volume(ramp.After) < 0.9 * FoundationDesigner.Volume(best.After)))
                    best = ramp;
            }
            else
            {
                best = Best(f);
            }

            var lacking = !sides.Holds(f) || f.H < f.Cover + starters - 1e-9 || FoundationDesigner.WithOfficeSizes(f, criteria) != f
                || FoundationDesigner.Check(f, loads, XY(model), criteria, seismic: seismic, pedestal: f.Pedestal(model)) is var now
                    && (now.Status == CheckStatus.Fails || now.Status == CheckStatus.NotChecked && (best.Ok || now.Checks.Any(c => c.Id == "SOLO")) || now.Notes.Any(n => n.Id == "SAPATA_DESLOCADA"));
            return lacking || best.Ok && FoundationDesigner.Volume(best.After) < FoundationDesigner.Volume(f) - 1e-6 ? best with { Before = f } : null;
        }
    }

    /// <summary>
    /// A fundação com o que ela não guarda dos pilares de concreto: os circulares marcados (<see cref="FoundationColumn.Round"/>) e o retângulo equivalente dos em L, T ou U (<see cref="FoundationColumn.Equal"/>), pela seção
    /// da barra que chega no nó, o lance que nasce nela (<see cref="FoundationColumn.Lift"/>) e, na divisa, o lado do pilar interno (<see cref="FoundationColumn.LeverSupport"/>). Com a fundação girada, as medidas
    /// gravadas do circular eram as da caixa do círculo girada (até 1,41·D): voltam a D.
    /// </summary>
    public static Foundation WithColumns(Foundation f, StructuralModel model)
    {
        ArgumentNullException.ThrowIfNull(f);
        ArgumentNullException.ThrowIfNull(model);
        // O menor lado do pilar interno, como LeverAxis o desenha; sem fundação nele, nulo.
        var support = f.Kind != FoundationKind.EdgeFooting ? null
            : model.Foundations.SelectMany(g => g.Columns).Where(c => c.Node == f.LeverNode).Select(c => (double?)Math.Min(c.Ap, c.Bp)).FirstOrDefault();
        var members = model.Members;
        var columns = f.Columns.Select(c =>
        {
            var here = members.Where(m => (m.Start.Id == c.Node || m.End.Id == c.Node) && ConcreteMemberDesigner.IsConcrete(m.Material)).ToList();
            var lift = here.FirstOrDefault(m => (m.Start.Id == c.Node ? m.End.Z - m.Start.Z : m.Start.Z - m.End.Z) > 0.7 * m.Length);
            var known = c with { Round = false, Equal = null, Flanges = null, Lift = lift is null ? null : (lift.Material.ElasticModulus, lift.Length), LeverSupport = support,
                Fck = here.Count == 0 ? null : here.Min(m => ConcreteMemberDesigner.FckOf(m.Material) ?? double.PositiveInfinity) is var fck && double.IsFinite(fck) ? 1000 * fck : null };
            if (Shaped(known, here, f.Rotation) is { Equal: not null } shaped)
                return shaped;
            return Math.Abs(c.Ap - c.Bp) < 1e-6 && here.Select(ConcreteMemberDesigner.CircleOf).FirstOrDefault(d => d > 0 && c.Ap >= d - 1e-6 && c.Ap <= Math.Sqrt(2) * d + 1e-6) is { } diameter
                ? known with { Ap = diameter, Bp = diameter, Round = true } : known;
        }).ToList();
        return columns.SequenceEqual(f.Columns) ? f : f with { Columns = columns };
    }

    /// <summary>O pilar com o retângulo equivalente e o contorno, se a barra que chega ao nó é em L, T ou U e as medidas são as da caixa da seção: as digitadas à mão ficam.</summary>
    public static FoundationColumn Shaped(FoundationColumn c, IEnumerable<Member> members, double rotation)
    {
        ArgumentNullException.ThrowIfNull(c);
        return members.FirstOrDefault(m => (m.Start.Id == c.Node || m.End.Id == c.Node) && ConcreteMemberDesigner.IsComposite(m)) is { } composite
            && Editing.PropertyEdits.ColumnSides(composite, rotation) is { } sides && Math.Abs(sides.Ap - c.Ap) < 0.005 && Math.Abs(sides.Bp - c.Bp) < 0.005
            ? c with { Equal = ConcreteMemberDesigner.EqualColumn(composite, rotation), Flanges = ConcreteMemberDesigner.CompositeFlanges(composite, rotation) } : c;
    }

    /// <summary>Critério do concreto do modelo (CAA do cobrimento); o padrão se não houver ou estiver inválido.</summary>
    public static ConcreteCriteria Criteria(IEnumerable<DesignCriterion> criteria)
    {
        var criterion = criteria.FirstOrDefault(c => c.Material is MaterialKind.CastInPlaceConcrete or MaterialKind.PrecastConcrete);
        try
        {
            return criterion?.Options is { } o ? ConcreteCriteria.FromOptions(o) : ConcreteCriteria.Default;
        }
        catch (FormatException)
        {
            return ConcreteCriteria.Default;
        }
    }

    /// <summary>Falso quando só chega pilar de aço (galpão): sem armadura no trecho enterrado e com a placa de base no topo da fundação.</summary>
    private static bool ConcreteColumn(StructuralModel model, Foundation f) =>
        f.Columns.Count == 0 || model.Members.Where(m => f.Columns.Any(c => c.Node == m.Start.Id || c.Node == m.End.Id))
            .Select(m => m.Material).DefaultIfEmpty().Any(m => m is null || Reacao.Codes.Concrete.ConcreteMemberDesigner.IsConcrete(m));

    // Cobrimento do pilar de concreto que nasce na fundação pelo critério da própria barra (um critério com 4,5 cm só
    // para o lance enterrado fecha a pendência); nulo sem pilar de concreto.
    private static double? ColumnCover(StructuralModel model, Foundation f) =>
        model.Members.Where(m => f.Columns.Any(c => c.Node == m.Start.Id || c.Node == m.End.Id) && Reacao.Codes.Concrete.ConcreteMemberDesigner.IsConcrete(m.Material))
            .Select(m => (double?)Reacao.Codes.Concrete.ConcreteCriteria.For(model, m).NominalCover(Reacao.Codes.Concrete.ConcreteKind.Reinforced, Reacao.Codes.Concrete.CoverElement.BeamOrColumn))
            .Min();

    /// <summary>Modelo com sismo (espectro ou caso de natureza sísmica): a fundação não conta com o concreto simples (NBR 6118, 24.2).</summary>
    public static bool HasSeismic(StructuralModel model) =>
        model.SeismicCases.Count > 0 || model.LoadCases.Any(c => c.Nature == LoadNature.Seismic);

    private static Func<int, (double X, double Y)> XY(StructuralModel model) =>
        n => model.Nodes.FirstOrDefault(x => x.Id == n) is { } p ? (p.X, p.Y) : (0, 0);

    /// <summary>
    /// Fator sobre a tensão admissível do solo numa combinação de serviço: 1 + o acréscimo do critério
    /// (<see cref="ConcreteCriteria.WindSoilIncrease"/>) quando o vento é a ação variável principal, ou seja, quando um caso
    /// de vento tem o maior coeficiente entre as ações variáveis (NBR 6122:2019, 6.3.2); 1 nas demais.
    /// </summary>
    public static double SoilFactor(StructuralModel model, string combination, double increase)
    {
        if (!(increase > 0) || model.Combinations.FirstOrDefault(c => c.Name == combination) is not { } c)
            return 1;
        var variable = c.Terms.Where(t => t.Factor > 0 && t.Case.Nature is not (LoadNature.Permanent or LoadNature.Unspecified)).ToList();
        var wind = variable.Where(t => t.Case.Nature == LoadNature.Wind).Select(t => t.Factor).DefaultIfEmpty(0).Max();
        var other = variable.Where(t => t.Case.Nature != LoadNature.Wind).Select(t => t.Factor).DefaultIfEmpty(0).Max();
        return wind > 0 && wind >= other - 1e-9 ? 1 + increase : 1;
    }

    /// <summary>Combinação de serviço quase permanente, a da flecha da viga alavanca.</summary>
    public static bool IsQuasiPermanent(StructuralModel model, string combination)
    {
        ArgumentNullException.ThrowIfNull(model);
        return model.Combinations.Any(c => c.Name == combination && c.Kind == CombinationKind.ServiceQuasiPermanent);
    }

    /// <summary>
    /// Momentos (eixos X e Y do modelo) no centro da sapata isolada deslocada, a partir dos do nó do apoio: o cálculo já põe o
    /// apoio no centro (<c>AnalysisModel</c>) e nada muda; se o cálculo é de antes do deslocamento, entra N·e. Nas demais
    /// fundações, os momentos voltam como estão.
    /// </summary>
    /// <param name="column">Eixo do pilar no documento.</param>
    /// <param name="analysis">Modelo calculado; nulo = esforços no eixo do pilar.</param>
    public static (double Ma, double Mb) AtCenter(Foundation f, int node, (double X, double Y) column, StructuralModel? analysis, double n, double ma, double mb)
    {
        ArgumentNullException.ThrowIfNull(f);
        if (!Reacao.Core.Preprocessing.AnalysisModel.IsOffCenter(f))
            return (ma, mb);
        var support = analysis?.FindNode(node) is { } p ? (p.X, p.Y) : column;
        var (ex, ey) = (column.X + f.OffsetX - support.X, column.Y + f.OffsetY - support.Y);
        return (ma - ex * n, mb - ey * n);
    }

    /// <summary>Momento no pé do pilar e empuxo na base que a viga alavanca da sapata de divisa dá nesta combinação, já dentro dos esforços.</summary>
    public static (double Moment, double Thrust)? LeverFrame(ResultSet set, Foundation f, string combination) => LeverFrames.Of(set).At(f, combination);

    /// <summary>Reação do nó na combinação, com a parcela das vigas alavanca (que não estão no modelo de análise).</summary>
    /// <exception cref="KeyNotFoundException">O nó não tem apoio.</exception>
    public static SupportReaction Reaction(ResultSet set, IResultState state, string combination, int node) => LeverFrames.Of(set).Reaction(state, combination, node);

    internal static Func<int, IReadOnlyList<FoundationLoad>> Loads(StructuralModel model, Foundation f, ResultSet set, ResultDesignForces forces)
    {
        var increase = Criteria(model.DesignCriteria).WindSoilIncrease;
        var (cos, sin) = (Math.Cos(f.Rotation), Math.Sin(f.Rotation));
        // Os esforços do nó nos eixos do modelo, para as sapatas de divisa que se apoiam nesta fundação.
        IReadOnlyList<FoundationLoad> Raw(int node) => At(node, (_, n, ma, mb) => (ma, mb), 1, 0);
        // O dimensionamento verifica dezenas de tamanhos com os mesmos esforços: cada nó é lido uma vez.
        var known = new System.Collections.Concurrent.ConcurrentDictionary<int, IReadOnlyList<FoundationLoad>>();
        return node => known.GetOrAdd(node, _ => WithLevers(model, f, node, At(node, (at, n, ma, mb) => AtCenter(f, node, at, set.Model, n, ma, mb), cos, sin), Raw, set));

        IReadOnlyList<FoundationLoad> At(int node, Func<(double X, double Y), double, double, double, (double Ma, double Mb)> center, double cos, double sin)
        {
            var loads = new List<FoundationLoad>();
            foreach (var c in forces.Combinations)
            {
                if (set.States.FirstOrDefault(s => s.Name == c.Name)?.State is not { } state)
                    continue;
                SupportReaction r;
                try
                {
                    r = LeverFrames.Of(set).Reaction(state, c.Name, node);
                }
                catch (KeyNotFoundException)
                {
                    continue;
                }

                // O pilar age na fundação com o oposto da reação (ver FoundationsViewModel), girado para a e b.
                var (ma, mb) = center(model.FindNode(node) is { } at ? (at.X, at.Y) : (0, 0), r.Fz, -r.My, r.Mx);
                double ha = -r.Fx, hb = -r.Fy;
                loads.Add(new FoundationLoad(c.Name, c.Ultimate, r.Fz, ma * cos + mb * sin, -ma * sin + mb * cos,
                    ha * cos + hb * sin, -ha * sin + hb * cos) { LeverFrame = LeverFrame(set, f, c.Name), SoilFactor = c.Ultimate ? 1 : SoilFactor(model, c.Name, increase), QuasiPermanent = IsQuasiPermanent(model, c.Name) });
            }

            return loads;
        }
    }

    /// <summary>
    /// Os esforços de <paramref name="f"/> e, quando as vigas alavanca ou as travessas de sapatas de divisa chegam no pilar dela, as mesmas combinações com o
    /// alívio (ou a carga a mais) que elas trazem: a viga não está no modelo de análise. As sem a viga continuam, porque são as que pesam mais no solo.
    /// Na associada, a combinação a mais sai nos dois pilares, também no que não recebe viga, para as duas continuarem casadas pelo nome.
    /// </summary>
    /// <param name="modelAxes">Esforços de um nó nos eixos X e Y do modelo.</param>
    /// <param name="set">Resultados, para as reações da parede de concreto sobre a sapata corrida que tem travessas.</param>
    public static IReadOnlyList<FoundationLoad> WithLevers(StructuralModel model, Foundation f, int node, IReadOnlyList<FoundationLoad> loads, Func<int, IReadOnlyList<FoundationLoad>> modelAxes, ResultSet? set = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(f);
        ArgumentNullException.ThrowIfNull(loads);
        ArgumentNullException.ThrowIfNull(modelAxes);
        int[] nodes = f.Kind == FoundationKind.CombinedFooting ? [.. f.Columns.Select(c => c.Node)] : [f.Columns[0].Node];
        var edges = !nodes.Contains(node) ? []
            : model.Foundations.Where(g => g.Id != f.Id && g.Kind == FoundationKind.EdgeFooting && g.LeverNode is { } inner && nodes.Contains(inner) && g.Columns.Count > 0)
                .Select(g => (Edge: g, Loads: modelAxes(g.Columns[0].Node).ToLookup(l => (l.Combination, l.Ultimate)))).ToList();
        var ties = nodes.Contains(node) ? StripFootingChecks.Ties(model, set, g => nodes.Sum(n => StripFootingChecks.ShareAt(g, n))) : null;
        if (edges.Count == 0 && ties is null)
            return loads;
        var tiesHere = ties is null ? null : StripFootingChecks.Ties(model, set, g => StripFootingChecks.ShareAt(g, node));
        var (reliefName, pushName) = edges.Count > 0 ? (" (alívio da viga alavanca)", " (carga da viga alavanca)") : (StripFootingChecks.Relief, StripFootingChecks.Push);
        var extra = new List<FoundationLoad>();
        // Metade do trecho livre de cada viga alavanca pesa nesta fundação. Só entra o que passa do alívio dela, que as combinações de sempre não contam.
        var beams = edges.Where(g => g.Edge.LeverNode == node && g.Edge.LeverBeam is not null).Sum(g => FoundationDesigner.LeverHalfWeight(g.Edge, XY(model)));
        var kept = loads.ToArray();
        foreach (var (l, i) in loads.Select((l, i) => (l, i)))
        {
            // As somas da fundação dizem se a combinação existe; as deste nó, quanto a normal dele muda.
            var (relief, push, reliefHere, pushHere) = (0.0, 0.0, 0.0, 0.0);
            foreach (var (g, at) in edges)
            {
                if (at[(l.Combination, l.Ultimate)].FirstOrDefault() is not { } edge)
                    continue;
                var (cos, sin) = (Math.Cos(g.Rotation), Math.Sin(g.Rotation));
                var own = edge with
                {
                    Ma = edge.Ma * cos + edge.Mb * sin, Mb = -edge.Ma * sin + edge.Mb * cos, Ha = edge.Ha * cos + edge.Hb * sin, Hb = -edge.Ha * sin + edge.Hb * cos,
                };
                var one = FoundationDesigner.LeverReaction(g, own, XY(model));
                (relief, push) = (relief + one.Relief, push + one.Push);
                if (g.LeverNode == node)
                    (reliefHere, pushHere) = (reliefHere + one.Relief, pushHere + one.Push);
            }

            if (ties is not null)
            {
                var (all, here) = (ties(l), tiesHere?.Invoke(l) ?? default);
                (relief, push, reliefHere, pushHere) = (relief + all.Relief, push + all.Push, reliefHere + here.Relief, pushHere + here.Push);
            }

            if (beams * (l.Ultimate ? 1.4 : 1) - reliefHere is > 0.05 and var more)
                kept[i] = l with { N = l.N + more };
            if (relief > 0.05)
                extra.Add(l with { Combination = l.Combination + reliefName, N = l.N - reliefHere });
            if (push > 0.05)
                extra.Add(l with { Combination = l.Combination + pushName, N = l.N + pushHere });
        }

        return [.. kept, .. extra];
    }

    /// <summary>Tipo da fundação por extenso.</summary>
    public static string Kind(Foundation f) => f.Kind switch
    {
        FoundationKind.Footing => "sapata isolada",
        FoundationKind.EdgeFooting => "sapata de divisa",
        FoundationKind.CombinedFooting => "sapata associada",
        _ => "bloco sobre estacas",
    };
}
