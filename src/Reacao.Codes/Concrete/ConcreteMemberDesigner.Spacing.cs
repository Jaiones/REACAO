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

/// <summary>
/// Barra <paramref name="Mark"/> da viga <paramref name="Member"/> no lugar da <paramref name="OtherMark"/> da peça
/// <paramref name="OtherMember"/>: as duas se cruzam e entram <paramref name="Overlap"/> (m) uma na outra.
/// </summary>
public sealed record BarClash(int Member, string Mark, int OtherMember, string OtherMark, double Overlap);

/// <summary>Barras <paramref name="Mark"/> e <paramref name="OtherMark"/> da mesma fundação no mesmo lugar: <paramref name="Count"/> pares, até <paramref name="Overlap"/> (m).</summary>
public sealed record FoundationClash(string Mark, string OtherMark, int Count, double Overlap);

public sealed partial class ConcreteMemberDesigner
{
    // Cruzamento que a amarração da armação já absorve, sem aviso (m).
    private const double TiedOverlap = 0.003;

    /// <summary>
    /// Barras longitudinais das vigas que ocupam o lugar de outra (do pilar, de outra viga ou da própria), com as dobras em
    /// arco. <see cref="SpacingIssues(StructuralModel, IDesignForces, CancellationToken)"/> só olha as paralelas; aqui entram
    /// as que se cruzam nos nós. Pilar com pilar fica de fora (a emenda encosta por desenho). Um registro por par de barras.
    /// </summary>
    public static IReadOnlyList<BarClash> BarClashes(StructuralModel model, IDesignForces forces)
    {
        ArgumentNullException.ThrowIfNull(model);
        // Em ordem: com barras empatadas, a chegada das threads trocava qual par sai como o maior no memorial.
        var segs = model.Members.Where(m => IsConcrete(m.Material)).AsParallel().AsOrdered().SelectMany(m =>
        {
            var column = model.EffectiveDesign(m).Role == MemberRole.Column;
            MemberRebars? r;
            try { r = column ? ColumnRebars(model, m.Id, forces) : BeamRebars(model, m.Id, forces); }
            catch (ArgumentException) { r = null; } // peça sem solução já sai recusada na verificação
            return (r?.Bars ?? []).Where(b => b.Kind == RebarKind.Longitudinal).SelectMany((b, bar) => Bent(b) is var p
                ? p.Zip(p.Skip(1), (from, to) => (m.Id, Column: column, Bar: bar, b.Mark, b.Diameter, A: from, B: to)) : []);
        }).AsSequential().OrderBy(s => Math.Min(s.A.X, s.B.X)).ToList();
        var found = new Dictionary<(int, int, int, int), BarClash>();
        for (var i = 0; i < segs.Count; i++)
        {
            var a = segs[i];
            var (aLo, aHi) = (Min(a.A, a.B), Max(a.A, a.B));
            for (var j = i + 1; j < segs.Count; j++)
            {
                var b = segs[j];
                var (bLo, bHi) = (Min(b.A, b.B), Max(b.A, b.B));
                var reach = (a.Diameter + b.Diameter) / 2;
                if (bLo.X > aHi.X + 0.04)
                    break;
                if (a.Column && b.Column || a.Id == b.Id && a.Bar == b.Bar
                    || bLo.Y > aHi.Y + reach || aLo.Y > bHi.Y + reach || bLo.Z > aHi.Z + reach || aLo.Z > bHi.Z + reach)
                    continue;
                var overlap = reach - SegmentDistance(a.A, a.B, b.A, b.B);
                if (overlap <= TiedOverlap)
                    continue;
                // A viga vem antes do pilar, e a de número menor antes da outra.
                var (x, y) = a.Column || !b.Column && (b.Id, b.Bar).CompareTo((a.Id, a.Bar)) < 0 ? (b, a) : (a, b);
                var key = (x.Id, x.Bar, y.Id, y.Bar);
                if (!found.TryGetValue(key, out var known) || known.Overlap < overlap)
                    found[key] = new(x.Id, x.Mark, y.Id, y.Mark, overlap);
            }
        }

        return [.. found.Values.OrderBy(c => c.Member).ThenByDescending(c => c.Overlap)];
    }

    /// <summary>
    /// Pares de barras longitudinais da fundação que ocupam o mesmo lugar, das que <see cref="FoundationRebars"/> desenha, com as dobras em
    /// arco. Um registro por par de posições, com a maior sobreposição (m) e quantas barras se encostam.
    /// </summary>
    public static IReadOnlyList<FoundationClash> FoundationClashes(IReadOnlyList<RebarPlacement> bars)
    {
        ArgumentNullException.ThrowIfNull(bars);
        var found = new Dictionary<(string, string), FoundationClash>();
        var sets = bars.Where(b => b.Kind == RebarKind.Longitudinal).ToList();
        for (var i = 0; i < sets.Count; i++)
            for (var j = i + 1; j < sets.Count; j++)
                if (Overlap(sets[i], sets[j]) is { Count: > 0 } o)
                {
                    var key = string.CompareOrdinal(sets[i].Mark, sets[j].Mark) <= 0 ? (sets[i].Mark, sets[j].Mark) : (sets[j].Mark, sets[i].Mark);
                    var known = found.GetValueOrDefault(key);
                    found[key] = new(key.Item1, key.Item2, (known?.Count ?? 0) + o.Count, Math.Max(known?.Overlap ?? 0, o.Depth));
                }

        return [.. found.Values.OrderByDescending(x => x.Overlap)];
    }

    // Quantos pares de barras de dois conjuntos entram um no outro além do que a amarração absorve, e a maior sobreposição.
    private static (int Count, double Depth) Overlap(RebarPlacement a, RebarPlacement b)
    {
        static List<List<Vector3>> Each(RebarPlacement r)
        {
            var axis = Bent(r);
            return [.. Enumerable.Range(0, Math.Max(1, r.Count)).Select(i => axis.Select(p => p + r.Direction * (i * r.Spacing)).ToList())];
        }

        static (Vector3 Lo, Vector3 Hi) Box(RebarPlacement r)
        {
            var all = r.Points.Concat(r.Points.Select(p => p + r.Direction * (Math.Max(0, r.Count - 1) * r.Spacing))).ToList();
            return (all.Aggregate(Min), all.Aggregate(Max));
        }

        var (reach, count, depth) = ((a.Diameter + b.Diameter) / 2, 0, 0.0);
        var ((aLo, aHi), (bLo, bHi)) = (Box(a), Box(b));
        if (bLo.X > aHi.X + reach || aLo.X > bHi.X + reach || bLo.Y > aHi.Y + reach || aLo.Y > bHi.Y + reach || bLo.Z > aHi.Z + reach || aLo.Z > bHi.Z + reach)
            return default;
        var others = Each(b);
        foreach (var p in Each(a))
            foreach (var q in others)
            {
                var most = 0.0;
                for (var i = 1; i < p.Count; i++)
                    for (var j = 1; j < q.Count; j++)
                        most = Math.Max(most, reach - SegmentDistance(p[i - 1], p[i], q[j - 1], q[j]));
                if (most <= TiedOverlap)
                    continue;
                count++;
                depth = Math.Max(depth, most);
            }

        return (count, depth);
    }

    // Recuo de cada ponta dos tirantes dos lados e até 2 cm para o lado, de 5 em 5 mm, com menos barras encostando nos outros lados;
    // repete até não mudar.
    private static RebarPlacement[] ClearHooks(List<(Func<double, double, double, RebarPlacement> Place, double[] Free)> sides)
    {
        var at = sides.Select(_ => new double[3]).ToArray();
        var placed = sides.Select(s => s.Place(0, 0, 0)).ToArray();
        int Hits(RebarPlacement bar, int self) => placed.Where((_, j) => j != self).Sum(o => Overlap(bar, o).Count);
        for (var (round, moved) = (0, true); moved && round < 4; round++)
        {
            moved = false;
            for (var i = 0; i < sides.Count; i++)
                foreach (var which in new[] { 0, 1, 2 })
                {
                    var (best, hits) = (at[i][which], Hits(placed[i], i));
                    foreach (var step in which < 2 ? Enumerable.Range(0, 17).Select(x => x * 0.005).Where(x => x <= sides[i].Free[which] + 1e-9) : [0, 0.005, -0.005, 0.01, -0.01, 0.015, -0.015, 0.02, -0.02])
                    {
                        if (hits == 0)
                            break;
                        at[i][which] = step;
                        var trial = sides[i].Place(at[i][0], at[i][1], at[i][2]);
                        if (Hits(trial, i) is var h && h < hits)
                            (best, hits, placed[i], moved) = (step, h, trial, true);
                    }

                    at[i][which] = best;
                }
        }

        return placed;
    }

    // Eixo da barra com as dobras em arco (dois trechos por dobra): no vértice da polilinha a barra não passa.
    private static List<Vector3> Bent(RebarPlacement bar)
    {
        var (p, radius) = (bar.Points, (bar.BendDiameter + bar.Diameter) / 2);
        var points = new List<Vector3> { p[0] };
        for (var i = 1; i < p.Count - 1; i++)
        {
            var (before, after) = (p[i - 1] - p[i], p[i + 1] - p[i]);
            var (u, v) = (before.Normalized(), after.Normalized());
            var half = Math.Acos(Math.Clamp(Vector3.Dot(u, v), -1, 1)) / 2;
            if (half > 1.5)
            {
                points.Add(p[i]);
                continue;
            }

            var cut = Math.Min(radius / Math.Tan(half), 0.5 * Math.Min(before.Length, after.Length));
            var r = cut * Math.Tan(half);
            points.AddRange([p[i] + u * cut, p[i] + (u + v).Normalized() * (r / Math.Sin(half) - r), p[i] + v * cut]);
        }

        points.Add(p[^1]);
        return points;
    }

    /// <summary>
    /// Barras longitudinais paralelas do detalhamento automático (vigas e pilares de concreto) que ficam a menos do
    /// espaçamento livre de 18.3.2.2 por pelo menos 10 cm: horizontal max(20 mm, φ, 1,2·d_máx); vertical (camadas da viga)
    /// max(20 mm, φ, 0,5·d_máx). As pernas em pé dos ganchos não entram: a norma mede no plano da seção. Barras encostadas (traspasse por contato, folga até 2 mm) ficam de fora. Só as vigas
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
    /// No pilar reprovam as verificações do detalhamento que não fecham, como a armadura máxima na emenda.
    /// O pilar que não passa ganha a menor seção que atende (<see cref="LargerColumn"/>).
    /// As barras que se cruzam no nó (<see cref="BarClashes"/>) saem numa nota, que não é pendência: afastam-se na montagem.
    /// </summary>
    /// <param name="clashes">false pula os cruzamentos de barras (só nota, e detalha o modelo inteiro): para quem confere poucas
    /// peças várias vezes, como a revisão do assistente que tenta seções.</param>
    public static IReadOnlyList<MemberCheckResult> WithDetailing(IReadOnlyList<MemberCheckResult> results, StructuralModel model, IDesignForces forces, IEnumerable<SpacingIssue> issues,
        bool clashes = true) =>
        WithDetailing(results, model, forces, issues, clashes ? BarClashes(model, forces).ToLookup(c => c.Member) : Array.Empty<BarClash>().ToLookup(c => c.Member));

    private static IReadOnlyList<MemberCheckResult> WithDetailing(IReadOnlyList<MemberCheckResult> results, StructuralModel model, IDesignForces forces, IEnumerable<SpacingIssue> issues,
        ILookup<int, BarClash> clashes)
    {
        // Fatias pequenas, pegas conforme cada thread acaba: as poucas peças que reprovam, com números vizinhos, levam segundos cada e
        // caíam todas na mesma.
        return [.. System.Collections.Concurrent.Partitioner.Create(WithSpacing(results, issues).ToArray(), loadBalance: true).AsParallel().AsOrdered().Select(r =>
        {
            if (clashes[r.MemberId].MaxBy(c => c.Overlap) is { } worst)
                r = r with { Notes = [.. r.Notes, new CriteriaIssue(CriteriaIssueKind.Note, "BARRAS_CRUZADAS", string.Create(System.Globalization.CultureInfo.GetCultureInfo("pt-BR"),
                    $"{clashes[r.MemberId].Count()} cruzamento(s) de barras no detalhamento automático, a afastar na montagem; o maior: {worst.Mark} com {(worst.OtherMember == r.MemberId ? worst.OtherMark : $"{worst.OtherMark} da peça {worst.OtherMember}")}, {worst.Overlap * 1000:0} mm."))] };
            if (model.FindMember(r.MemberId) is not { } m || !IsConcrete(m.Material))
                return r;
            var column = model.EffectiveDesign(m).Role == MemberRole.Column;
            if (r.Checks.Count == 0)
                return column ? WithLarger(r) : r;
            r = WithLoosePiece(r, model, m, forces);
            MemberCheckResult WithLarger(MemberCheckResult x) => new[] { LargerColumn(model, m, x, forces), AnchorageWay(model, m, x, forces) }.OfType<CriteriaIssue>().ToList() is { Count: > 0 } ways
                ? x with { Notes = [.. x.Notes, .. ways] } : x;
            // Pilar: o que o detalhamento não fecha, fora a As, que a flexo-compressão e ARMADURA_ADOTADA já cobram.
            if (column)
            {
                // Barras inclinadas do canto que abre: a nota passa a dizer quais saíram e o que falta.
                if (r.Notes.Any(n => n.Id == "NO_ABRINDO") && ColumnCage(model, m.Id, forces) is { } cage && OpeningCornerBars(model, m.Id, forces, cage.Bars) is { Complete: true, Bars: { Count: > 0 } inclined })
                    r = r with { Notes = [.. r.Notes.Select(n => n.Id == "NO_ABRINDO" ? WithInclinedBars(n, inclined) : n)] };
                return WithLarger(r with
                {
                    Notes = !ThinLapStirrups(model, m.Id, forces) ? r.Notes : [.. r.Notes, new CriteriaIssue(CriteriaIssueKind.Note, "ESTRIBO_FINO_NA_EMENDA",
                        "Na emenda do pé os estribos só somam, em cada terço extremo, a força de uma barra emendada com passo menor que 2,5 cm, que não se monta: use estribo mais grosso ou barra mais fina.",
                        Norm with { Item = "9.5.2.4" })],
                    Checks = [.. r.Checks, .. (ColumnFrame(model, m.Id, forces)?.Detail.Checks ?? []).Where(c => !c.Ok && c.Id != "AS_PILAR").Select(c =>
                    {
                        var u = c.Provided > 0 && c.Required > 0 ? Math.Max(c.Required / c.Provided, c.Provided / c.Required) : double.PositiveInfinity;
                        return new MemberCheck(c.Id, c.Title, Norm with { Item = c.Item }, r.Checks[0].Combination, r.Checks[0].X, u,
                            Step(c.Id, c.Title, "", u, Sym("limite", c.Required, c.Unit, "pedido pela norma"), Sym("adotado", c.Provided, c.Unit, "do detalhamento"))) { Forces = r.Checks[0].Forces };
                    })],
                });
            }

            if (SavedBeamDetail(model, r.MemberId, forces) is not { } d)
                return r;
            var at = r.Checks.FirstOrDefault(c => c.Id == "CORTANTE") ?? r.Checks[0];
            var lowered = LoweredBars(model, m, d, forces).ToList();
            return r with
            {
                Notes = [.. r.Notes, .. AnchorageNotes(model, m, d, forces), .. BeamRebars(model, m.Id, forces) is { ThinLaps: true } ? [new CriteriaIssue(CriteriaIssueKind.Note, "ESTRIBO_FINO_NA_EMENDA",
                        "Numa emenda das barras os estribos só somam, em cada terço extremo, a força de uma barra emendada com passo menor que 3 cm, que não se monta: use estribo mais grosso ou barra mais fina.",
                        Norm with { Item = "9.5.2.4" })] : Array.Empty<CriteriaIssue>(), .. new[] { m.Start, m.End }.Where(n => d.Result.Checks.Any(c => !c.Ok && double.IsNaN(c.Provided)) && EndSupportOf(model, m, n, forces).Unknown).Select(n =>
                {
                    // A linha que segue com um desvio pequeno não entra como continuação: a transversal, que se apoia nela, passava por apoio desta.
                    if (Following(model, model.Members, m, n).Select(f => (Member?)f.Beam).FirstOrDefault() is { } next)
                        return new CriteriaIssue(CriteriaIssueKind.Error, "ANCORAGEM_APOIO_PENDENTE",
                            $"Ancoragem das barras de baixo não verificada no nó {n.Id}: a viga {next.Id} segue esta com um desvio pequeno em planta, e as barras das duas param no nó. Se é uma linha só, use Alinhar vigas (aba Modelo): as barras passam direto.", Norm with { Item = "18.3.2.4.1" });
                    var on = Carrier(model, m, n, forces)!;
                    var why = WebOf(on) is var (_, height) && height < d.Height - 1e-3 && !IsRole(model, on, MemberRole.Column)
                        ? $"tem {height * 100:0} cm de altura, contra {d.Height * 100:0} cm desta, e as barras de baixo passam sob ela. Aumente a altura da peça {on.Id}, diminua a desta viga ou ponha um pilar no nó"
                        : "não segue dos dois lados do nó ou não cobre a altura desta, e as barras de baixo não têm concreto dela para o gancho. Confira a seção e a posição das duas ou ponha um pilar no nó";
                    return new CriteriaIssue(CriteriaIssueKind.Error, "ANCORAGEM_APOIO_PENDENTE", string.Create(System.Globalization.CultureInfo.GetCultureInfo("pt-BR"),
                        $"Ancoragem das barras de baixo não verificada no nó {n.Id}: a peça {on.Id}, que apoia esta viga, {why}. Pedidos {d.Result.Checks.First(c => double.IsNaN(c.Provided)).Required * 100:0.0} cm.{DappedEnd(model, m, n, on, d, forces)}"), Norm with { Item = "18.3.2.4.1" });
                }), .. new[] { m.Start, m.End }.Where(n => ContinuesAt(model, m, n) is null && EndSupportOf(model, m, n, forces) is { Width: <= 0, Unknown: false } && (model.GetSupport(n.Id) is not null || WallBelow(model, n)) && EndShear(m, n, forces) > 0)
                    .Select(n => new CriteriaIssue(CriteriaIssueKind.Note, "ANCORAGEM_APOIO_SEM_LARGURA", $"A ancoragem das barras de baixo{(d.Envelope[n == m.Start ? 0 : ^1].MNegative < 0.02 * d.Envelope.Min(p => p.MNegative) ? " e de cima" : "")} no nó {n.Id} não foi conferida: a largura do apoio não está no modelo. Confira à mão ou lance o pilar.", Norm with { Item = "18.3.2.4.1" })), .. AlmostAligned(model, m)],
                Checks = [.. r.Checks, .. d.Result.Checks.Where(c => !c.Ok && c.Id == "RAMOS_ESTRIBO")
                    .Select(c => new MemberCheck(c.Id, c.Title, Norm with { Item = c.Item }, at.Combination, at.X, c.Provided / c.Required,
                        Step(c.Id, c.Title, "st ≤ st,máx", c.Provided / c.Required, Sym("st", c.Provided, "m", "entre ramos vizinhos"), Sym("st,máx", c.Required, "m", "18.3.3.2")))
                        { Forces = at.Forces }), .. d.Result.Checks.Where(c => !c.Ok && !double.IsNaN(c.Provided) && c.Id.StartsWith("ANCORAGEM_APOIO", StringComparison.Ordinal))
                    .Select(c => new MemberCheck(c.Id, c.Title, Norm with { Item = c.Item }, at.Combination, at.X, c.Required / Math.Max(c.Provided, 1e-3),
                        Step(c.Id, c.Title, "ℓb,nec ≤ ℓb,disp", c.Required / Math.Max(c.Provided, 1e-3), Sym("ℓb,nec", c.Required, "m", "pedido"), Sym("ℓb,disp", c.Provided, "m", "que cabe no pilar")))
                        { Forces = at.Forces }),
                    .. d.Result.Checks.Where(c => !c.Ok && c.Id == "DOBRA_NO_PORTICO")
                    .Select(c => new MemberCheck(c.Id, c.Title, Norm with { Item = c.Item }, at.Combination, at.X, c.Required / Math.Max(c.Provided, 1e-3),
                        Step(c.Id, c.Title, "D ≥ 15φ·σs/fyd", c.Required / Math.Max(c.Provided, 1e-3), Sym("D,nec", c.Required, "m", "pino pedido"), Sym("D", c.Provided, "m", "que cabe no apoio")))
                        { Forces = at.Forces }),
                    // A barra que desceu de camada ao se acertar com as vizinhas, no braço que sobrou.
                    .. lowered.Select(x => new MemberCheck("ARMADURA_DESCIDA", $"Armadura {(x.Bottom ? "inferior" : "superior")} com as barras na camada em que couberam", Norm with { Item = "17.2.2" }, at.Combination, at.X, x.Required / x.Given,
                        Step("ARMADURA_DESCIDA", "Armadura × braço com as barras na camada em que couberam", "As,nec·d ≤ ΣAs,i·d_i", x.Required / x.Given, Sym("As,nec·d", x.Required * 1e6, "cm³", "pedida, com a altura útil do detalhamento"), Sym("ΣAs,i·d_i", x.Given * 1e6, "cm³", "barras nas camadas do desenho")))
                        { Forces = at.Forces }),
                    // Barras a menos no d real delas: a bitola e as camadas afastam o centro da face mais que os 1,5 cm da flexão.
                    .. d.Result.Checks.Where(c => !c.Ok && (c.Id is "AS_INFERIOR" or "AS_SUPERIOR" && !r.Checks.Any(k => k.Id == "ARMADURA_ADOTADA" && k.Utilization > 1)))
                    .Select(c => new MemberCheck(c.Id, c.Title, Norm with { Item = c.Item }, at.Combination, at.X, c.Required / Math.Max(c.Provided, 1e-6),
                        Step(c.Id, c.Title, "As,nec ≤ As,adot", c.Required / Math.Max(c.Provided, 1e-6), Sym("As,nec", c.Required, "cm²", "com a altura útil até o centro das barras"), Sym("As,adot", c.Provided, "cm²", "barras do detalhamento")))
                        { Forces = at.Forces }),
                    .. d.Result.Checks.Where(c => !c.Ok && c.Id == "CENTRO_ARMADURA")
                    .Select(c => new MemberCheck(c.Id, c.Title, Norm with { Item = c.Item }, at.Combination, at.X, c.Provided / c.Required,
                        Step(c.Id, c.Title, "distância < 0,10·h", c.Provided / c.Required, Sym("distância", c.Provided, "m", "do centro das camadas à face de fora das barras"), Sym("0,10·h", c.Required, "m", "17.2.4.1")))
                        { Forces = at.Forces })],
            };
        })];
    }

    // A saída sem mudar as seções na ponta que passa sob a peça de apoio: um dente Gerber (22.5.2) da altura que as duas têm em comum, com a reação no
    // eixo da peça de apoio. Vazio se ela não está assim ou se o dente não passa.
    // shortcut: só as áreas, sem desenho nem lista de ferros, e a ponta segue pendente; gerar as barras se aparecer projeto com muitas pontas assim.
    private static string DappedEnd(StructuralModel model, Member m, Node node, Member on, ConcreteBeamDetail d, IDesignForces forces)
    {
        if (WebOf(on) is not var (width, height) || IsRole(model, on, MemberRole.Column))
            return "";
        double Level(Member o) => (AxisOffsets(o) is var (start, end) && o.Start == node ? o.OffsetAtStart + start : o.OffsetAtEnd + end).Z;
        var nib = Math.Min(Level(m) + d.Height / 2 - (Level(on) - height / 2), height);
        if (nib >= d.Height - 1e-3)
            return "";
        var side = d.Cover + d.Stirrups.Diameter;
        try
        {
            var g = Corbels.Corbel.Gerber(EndShear(m, node, forces), 0, width / 2, side + 0.05, d.Width, nib, nib - side - 0.005, width, new ConcreteDesignParameters(Fck(m.Material) ?? 25));
            if (!g.AngleOk || !g.StrutOk)
                return "";
            var (phi, legs) = (d.Stirrups.Diameter, Math.Max(2, d.Stirrups.Legs));
            return string.Create(System.Globalization.CultureInfo.GetCultureInfo("pt-BR"),
                $" Sem mudar as seções, a ponta pode trabalhar como dente Gerber de {nib * 100:0} cm (22.5.2): {Math.Ceiling(g.Suspension / (legs * Math.PI * phi * phi / 4) - 1e-9):0} estribos φ {phi * 1000:0.#} juntos na ponta da viga ({g.Suspension * 1e4:0.00} cm², para suspender a reação toda), tirante de {g.TieSteel * 1e4:0.00} cm² no nível de baixo da peça {on.Id}, ancorado nas duas, e {g.Stitching * 1e4:0.00} cm² de costura em laços deitados. Essas barras não saem no desenho nem na lista de ferros.");
        }
        catch (ArgumentException)
        {
            return ""; // o dente não cabe: resta mudar a seção ou o apoio
        }
    }

    // Vigas da mesma largura que seguem uma da outra com um desvio pequeno em planta (planta traçada à mão, nó fora de lugar): para o detalhamento são duas
    // linhas, cada uma com gancho no apoio, e as barras das duas disputam o mesmo pilar.
    // shortcut: só avisa até 3°; juntar as duas pede a barra dobrada no nó e a corrida desdobrada no Arrange, se aparecer projeto com planta curva.
    private static IEnumerable<CriteriaIssue> AlmostAligned(StructuralModel model, Member m)
    {
        foreach (var node in new[] { m.Start, m.End })
            if (ContinuesAt(model, m, node) is null)
                foreach (var (o, angle) in Following(model, model.Members, m, node))
                    yield return new CriteriaIssue(CriteriaIssueKind.Note, "VIGA_QUASE_ALINHADA", string.Create(System.Globalization.CultureInfo.GetCultureInfo("pt-BR"),
                        $"No nó {node.Id} a viga {o.Id} segue esta com {angle * 180 / Math.PI:0.0#}° de desvio ({Math.Sin(angle) * o.Length * 100:0.0} cm na outra ponta). As duas saem separadas, com gancho no apoio. Se na obra é uma linha só, use Alinhar vigas, na aba Modelo, para as barras passarem de um vão ao outro."),
                        Norm with { Item = "18.3.2" });
    }

    // Vigas de concreto da mesma largura que seguem esta no nó, com o desvio (rad), até 3°.
    private static IEnumerable<(Member Beam, double Angle)> Following(StructuralModel model, IEnumerable<Member> candidates, Member m, Node node)
    {
        Vector3 Away(Member o) => (o.Start == node ? o.EndPoint - o.StartPoint : o.StartPoint - o.EndPoint).Normalized();
        foreach (var o in candidates.Where(o => o.Id != m.Id && (o.Start == node || o.End == node) && IsConcrete(o.Material) && IsRole(model, o, MemberRole.Beam)
                     && WebOf(o) is var (width, _) && WebOf(m) is var (own, _) && Math.Abs(width - own) < 1e-6))
            if (Math.Acos(Math.Clamp(-Vector3.Dot(Away(m), Away(o)), -1, 1)) is var angle && angle < 3 * Math.PI / 180)
                yield return (o, angle);
    }

    /// <summary>
    /// Linhas de vigas com ao menos um encontro quase alinhado (o aviso VIGA_QUASE_ALINHADA): os números das vigas de cada linha, com as que já
    /// seguem retas, para o comando que as alinha.
    /// </summary>
    public static IReadOnlyList<IReadOnlyList<int>> AlmostAlignedLines(StructuralModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        var beams = model.Members.Where(m => IsRole(model, m, MemberRole.Beam)).ToList();
        var at = beams.SelectMany(m => new[] { (Node: m.Start.Id, Beam: m), (Node: m.End.Id, Beam: m) }).ToLookup(x => x.Node, x => x.Beam);
        var seen = new HashSet<int>();
        var lines = new List<IReadOnlyList<int>>();
        foreach (var first in beams.Where(m => seen.Add(m.Id)))
        {
            var (line, kinked) = (new List<Member> { first }, false);
            for (var i = 0; i < line.Count; i++)
                foreach (var node in new[] { line[i].Start, line[i].End })
                {
                    var next = Following(model, at[node.Id], line[i], node).ToList();
                    kinked |= next.Count > 0 && ContinuesAt(model, line[i], node) is null;
                    line.AddRange(next.Select(x => x.Beam).Where(o => seen.Add(o.Id)));
                }

            if (kinked)
                lines.Add([.. line.Select(m => m.Id).Order()]);
        }

        return lines;
    }

    // Saída da ancoragem que não cabe no apoio de extremidade, por nó: a largura que falta.
    private static IEnumerable<CriteriaIssue> AnchorageNotes(StructuralModel model, Member m, ConcreteBeamDetail d, IDesignForces forces)
    {
        var pt = System.Globalization.CultureInfo.GetCultureInfo("pt-BR");
        foreach (var a in d.Result.Anchorages.Where(a => a.Room < a.Needed - 1e-9))
        {
            var node = a.AtStart ? m.Start : m.End;
            var more = Math.Ceiling((a.Needed - a.Room) * 100 - 1e-6);
            var wider = Carrier(model, m, node, forces) is { } on && !IsRole(model, on, MemberRole.Column) && WebOf(on) is var (width, _)
                ? string.Create(pt, $"alargue a peça {on.Id}, que apoia esta viga, de {width * 100:0.#} para {width * 100 + more:0.#} cm")
                : string.Create(pt, $"aumente em {more:0} cm a medida do apoio na direção da viga");
            yield return new CriteriaIssue(CriteriaIssueKind.Note, "ANCORAGEM_APOIO_SAIDA", string.Create(pt,
                $"No nó {node.Id} as barras de baixo pedem {a.Needed * 100:0.0} cm de ancoragem e cabem {a.Room * 100:0.0} cm. Saída: {wider}."), Norm with { Item = "18.3.2.4.1" });
        }
    }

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
        // Antes, cada corrida de vigas uma vez só, as mais compridas primeiro: várias threads pedindo a mesma corrida esperavam por ela.
        var runs = members.Where(m => model.EffectiveDesign(m).Role != MemberRole.Column).Select(m => (Member: m, Run: RunMembers(model, m, anyWidth: true)))
            .DistinctBy(x => x.Run.Min()).OrderBy(x => Turn(model, x.Member)).ThenByDescending(x => x.Run.Count()).Select(x => x.Member).ToList();
        void Each(IEnumerable<Member> which, Action<Member> ask) => System.Collections.Concurrent.Partitioner.Create(which, System.Collections.Concurrent.EnumerablePartitionerOptions.NoBuffering)
            .AsParallel().WithCancellation(cancellationToken).ForAll(m =>
            {
                try { ask(m); }
                catch (ArgumentException) { } // sai recusada abaixo
            });
        // O lugar das barras das vigas de fora, depois o das de dentro, que desviam delas, e só então as peças inteiras, que leem as vizinhas.
        Each(runs.Where(m => !Inner(m)), m => RunLayout(model, m, forces));
        Each(runs.Where(Inner), m => RunLayout(model, m, forces));
        Each(runs, m => CageOf(model, m.Id, forces));
        Each(runs, m => BeamRebars(model, m.Id, forces));
        var segs = members.AsParallel().AsOrdered().WithCancellation(cancellationToken).SelectMany(m =>
        {
            var column = model.EffectiveDesign(m).Role == MemberRole.Column;
            MemberRebars? r;
            try { r = column ? ColumnRebars(model, m.Id, forces) : BeamRebars(model, m.Id, forces); }
            catch (ArgumentException) { r = null; } // peça sem solução já sai recusada na verificação
            return (r?.Bars ?? []).Where(b => b.Kind == RebarKind.Longitudinal)
                .SelectMany(b => b.Points.Zip(b.Points.Skip(1), (p, q) => new SpacingSegment(m.Id, column, b.Mark, b.Diameter, p, q, m.StartPoint, (m.EndPoint - m.StartPoint).Normalized())))
                // O gancho da espera do pilar que nasce na viga pousa nas barras de baixo dela: não é barra da seção.
                .Where(s => (s.B - s.A).Length > 0.05 && !(column && s.Mark == "N5" && Math.Abs(s.B.Z - s.A.Z) < 1e-6));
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
                // Perna de gancho em pé, junto da barra do pilar ou de outra perna: a folga de 18.3.2.2 e 18.4.2.2 é a das barras
                // longitudinais no plano da seção da peça, e a perna não é uma delas. Se entra na outra, sai em BarClashes.
                if (Math.Abs(u.Z) > 0.9)
                    continue;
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
