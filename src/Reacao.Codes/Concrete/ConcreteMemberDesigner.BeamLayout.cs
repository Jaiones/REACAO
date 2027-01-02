using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using Reacao.Codes.Concrete.Beams;
using Reacao.Codes.Concrete.Detailing;
using Reacao.Codes.Design;
using Reacao.Core.Model;

namespace Reacao.Codes.Concrete;

public sealed partial class ConcreteMemberDesigner
{
    // Barra longitudinal reta da viga em x local (m), com os ganchos (perna do vértice à ponta) e o lugar na seção: y desde a
    // lateral (entre Low e High, encostada no estribo) e profundidade do eixo desde a face dela.
    private sealed class BeamBar(Member member, string mark, double phi, bool bottom, double from, double to, bool hookFrom, bool hookTo, double legFrom, double legTo)
    {
        public Member Member => member;
        public string Mark => mark;
        public double Phi => phi;
        public bool Bottom => bottom;
        public double From => from + RetreatFrom - ShiftFrom;
        public double To => to - RetreatTo + ShiftTo;
        public bool HookFrom => hookFrom;
        public bool HookTo => hookTo;
        // O que a ponta recua além do que sobrava de ancoragem, a perna de cima desce a mais.
        public double LegFrom => Math.Min(legFrom + Math.Max(0, RetreatFrom - SlackFrom.Spare), SlackFrom.Bed - Depth);
        public double LegTo => Math.Min(legTo + Math.Max(0, RetreatTo - SlackTo.Spare), SlackTo.Bed - Depth);

        // Bed: da face da barra até onde a perna pode ir. No pilar há concreto abaixo da viga; na viga que apoia, para no estribo de baixo.
        // shortcut: o que a camada de dentro tira da perna (um passo, uns 3 cm) não volta à ANCORAGEM_APOIO_SUPERIOR; passar a camada ao detalhamento se ela mandar.
        // Quanto a ponta com gancho recua da face de fora do pilar; até quanto pode (Limit) e até quanto sem descer a perna (Spare).
        public double RetreatFrom { get; set; }
        public double RetreatTo { get; set; }
        // Quanto a ponta reta avança para a barra sair do tamanho da gêmea, que recuou o gancho da outra ponta; e até quanto pode.
        public double ShiftFrom { get; set; }
        public double ShiftTo { get; set; }
        public (double From, double To) Free { get; init; }
        public (double Limit, double Spare, double Bed) SlackFrom { get; init; }
        public (double Limit, double Spare, double Bed) SlackTo { get; init; }
        public int Layer { get; set; }
        public double Pitch { get; init; }
        public double Y { get; set; }
        public double Depth { get; set; }
        public double Low { get; init; }
        public double High { get; init; }

        // Vigas cuja armadura esta barra supre (mais de uma na barra que atravessa apoios).
        public required IReadOnlyList<int> Spans { get; init; }

        /// <summary>Pino de dobramento das pontas, m (<see cref="DetailedBar.Bend"/>).</summary>
        public required double Bend { get; init; }
    }

    // Barra na corrida: trecho e pernas em s (eixo da primeira viga), e y e z dela a partir dos locais: y = Y0 + Side·bar.Y e
    // z = Z0 + Up·bar.Depth.
    private sealed class RunBar
    {
        public RunBar(BeamBar bar, double y0, int side, double z0, int up, double origin, int along)
        {
            (Bar, Y0, Side, Z0, Up, Origin, Along, IdealY, IdealDepth, IdealLayer) = (bar, y0, side, z0, up, origin, along, bar.Y, bar.Depth, bar.Layer);
            Retreat(0, 0);
        }

        public BeamBar Bar { get; }
        public double Y0 { get; }
        public int Side { get; }
        public double Z0 { get; }
        public int Up { get; }
        public double Origin { get; }
        public int Along { get; }
        public double IdealY { get; }
        public double IdealDepth { get; }
        public int IdealLayer { get; }
        public bool OneRow { get; set; } // as iguais a ela vão numa camada só: o par dos cantos, ou mais, se couberem
        public double S0 { get; private set; }
        public double S1 { get; private set; }
        public (double S, double Length)[] Legs { get; private set; } = [];
        public (double Y, double Z) Seat => At(Bar.Y, Bar.Depth);

        // Recuos da ponta a experimentar (o de cada gancho): nenhum, um passo de camada, fora das barras do pilar, e um passo além.
        public IReadOnlyList<(double From, double To)> Retreats { get; set; } = [];

        public (double Y, double Z) At(double y, double depth) => (Y0 + Side * y, Z0 + Up * depth);

        public void Retreat(double from, double to)
        {
            (Bar.RetreatFrom, Bar.RetreatTo) = (from, to);
            var (a, b) = (Origin + Along * Bar.From, Origin + Along * Bar.To);
            (S0, S1) = (Math.Min(a, b), Math.Max(a, b));
            var legs = new List<(double, double)>();
            if (Bar.HookFrom) legs.Add((a, Bar.LegFrom));
            if (Bar.HookTo) legs.Add((b, Bar.LegTo));
            Legs = [.. legs];
        }
    }

    // Barra em pé perto de uma barra da corrida: From e To são os y entre os quais ela pode custar alguma coisa àquela, e Plumb diz que o
    // y dela é o mesmo em qualquer altura. São centenas por barra, quase todas longe: o y descarta sem a conta.
    private readonly record struct Post(Vector3 Low, Vector3 High, double Phi, double From, double To, bool Plumb);

    private static readonly DetailTable<ConcurrentDictionary<DetailKey, Lazy<IReadOnlyDictionary<int, List<BeamBar>>>>> BeamRuns = new();

    // Por face, a armadura adotada e a pedida × d do detalhamento, só onde a adotada cobre a pedida (a que não cobre já reprova por si).
    private static IEnumerable<(bool Bottom, double Area, double Moment)> FaceNeeds(ConcreteBeamDetail detail, (double Bottom, double Top) cross)
    {
        foreach (var (bottom, set) in new[] { (true, detail.Bottom), (false, detail.Top) })
            if (set is not null && detail.Result.Checks.FirstOrDefault(k => k.Id == (bottom ? "AS_INFERIOR" : "AS_SUPERIOR")) is { Ok: true } check)
                yield return (bottom, set.Area, check.Required * 1e-4
                    * (detail.Height - BeamDetailing.FaceEdge(set, detail.Width, detail.Cover, detail.Stirrups.Diameter, detail.Aggregate, bottom ? 0 : detail.VibratorGap) - (bottom ? cross.Bottom : cross.Top)));
    }

    /// <summary>
    /// Faces em que as barras, no lugar em que o desenho as pôs, já não cobrem a armadura pedida: a que desceu de camada perde braço. As pedida × d
    /// contra a soma da área de cada barra pela altura útil dela, m³.
    /// </summary>
    internal static IEnumerable<(bool Bottom, double Required, double Given)> LoweredBars(StructuralModel model, Member m, ConcreteBeamDetail detail, IDesignForces forces)
    {
        var bars = RunMembers(model, m, anyWidth: true).SelectMany(id => RunLayout(model, model.GetMember(id), forces)).Where(b => b.Spans.Contains(m.Id)).ToList();
        foreach (var (bottom, _, moment) in FaceNeeds(detail, CrossOffsets(model, m, forces)))
            if (Given(bars.Where(b => b.Bottom == bottom).Select(b => (b.Phi, b.Depth)), detail.Height) is var given && given < moment * (1 - 1e-6))
                yield return (bottom, moment, given);
    }

    /// <summary>Σ As,i·d_i das barras de uma face, m³, com a profundidade do centro de cada uma medida da face.</summary>
    internal static double Given(IEnumerable<(double Phi, double Depth)> bars, double height) => bars.Sum(b => Math.PI * b.Phi * b.Phi / 4 * (height - b.Depth));

    // Barras longitudinais da viga com o lugar já resolvido na corrida inteira (guardado pela viga de menor número dela).
    private static IEnumerable<BeamBar> RunLayout(StructuralModel model, Member m, IDesignForces forces)
    {
        // A de outra largura para no mesmo pilar, com o gancho ao lado destas. Em ordem, para o resultado não depender de qual
        // viga pediu primeiro.
        var ids = RunMembers(model, m, anyWidth: true).Order().ToList();
        var run = BeamRuns.Of(forces, model).GetOrAdd(new(model, model.Reinforcements, ids[0]),
            _ => new(() => Arrange(model, ids, forces))).Value;
        // Três vigas alinhadas no mesmo nó: a corrida não é a mesma vista de cada uma, e a que ficou de fora se resolve só.
        return run.TryGetValue(m.Id, out var bars) ? bars : Arrange(model, [m.Id], forces)[m.Id];
    }

    /// <summary>
    /// Lugar de cada barra na seção, com as da corrida toda (vigas alinhadas): a de um vão que entra no vizinho precisa ficar
    /// encostada na barra de lá (traspasse por contato) ou à folga de 18.3.2.2 dela, e o mesmo com os vizinhos do vizinho.
    /// Parte da grade de posições e, uma barra por vez, escolhe o lugar de menor custo contra as já postas, as barras dos
    /// pilares e as das vigas que cruzam por fora; depois refaz as que ainda ficaram juntas demais (Untangle) e, se não
    /// basta, junta duas barras emendadas numa só (Fuse).
    /// </summary>
    private static IReadOnlyDictionary<int, List<BeamBar>> Arrange(StructuralModel model, IReadOnlyList<int> ids, IDesignForces forces)
    {
        var members = ids.Select(model.GetMember).ToList();
        var first = members[0];
        static (Vector3 X, Vector3 Y, Vector3 Z) Axes(Member m) =>
            m.LocalAxes() is var a ? (new(a[0, 0], a[0, 1], a[0, 2]), new(a[1, 0], a[1, 1], a[1, 2]), new(a[2, 0], a[2, 1], a[2, 2])) : default;
        var (ex, ey, ez) = Axes(first);
        var origin = first.StartPoint + AxisOffsets(first).Start;
        members = [.. members.OrderBy(m => Vector3.Dot((m.StartPoint + m.EndPoint) * 0.5 - origin, ex))];

        Vector3 InRun(Vector3 p) => new(Vector3.Dot(p - origin, ex), Vector3.Dot(p - origin, ey), Vector3.Dot(p - origin, ez));

        // Barras dos pilares nos nós da corrida, em (s, y, z): os trechos em pé e as pernas deitadas do topo ao longo da viga.
        var segments = members.SelectMany(m => new[] { m.Start, m.End }).DistinctBy(n => n.Id)
            .SelectMany(n => model.Members.Where(o => (o.Start == n || o.End == n) && IsConcrete(o.Material) && model.EffectiveDesign(o).Role == MemberRole.Column))
            .DistinctBy(o => o.Id)
            .SelectMany(o => ColumnCage(model, o.Id, forces)?.Bars.Where(r => r.Kind == RebarKind.Longitudinal) ?? [])
            .SelectMany(r => r.Points.Select(InRun).ToList() is var p ? p.Zip(p.Skip(1), (a, b) => (A: a, B: b, Phi: r.Diameter)) : []).ToList();
        var columns = segments.Where(c => Math.Abs(c.B.Z - c.A.Z) > 0.9 * (c.B - c.A).Length).Select(c => c.A.Z <= c.B.Z ? (Low: c.A, High: c.B, c.Phi) : (Low: c.B, High: c.A, c.Phi)).ToList();
        var pillars = columns.ToList();
        var topBends = segments.Where(c => Math.Abs(c.B.X - c.A.X) > 0.999 * (c.B - c.A).Length).ToList();

        // Barras já resolvidas das vigas que cruzam esta corrida por fora (CrossOffsets: passa por dentro a mais alinhada com Y), com a
        // dobra em arco: a barra desta que passa rente à perna do gancho de lá entraria na curva dele.
        var others = model.Members.Where(o => !ids.Contains(o.Id) && members.Any(m => o.Start == m.Start || o.End == m.Start || o.Start == m.End || o.End == m.End)
                && IsConcrete(o.Material) && model.EffectiveDesign(o).Role == MemberRole.Beam && !Inner(o)
                && Math.Abs(Vector3.Dot((o.EndPoint - o.StartPoint).Normalized(), ex)) < 0.5)
            .SelectMany(o => RunMembers(model, o, anyWidth: true)).Distinct().ToList();
        var crossing = (members.Any(Inner) ? others : []).SelectMany(id => MainRebars(model, model.GetMember(id), forces))
            .SelectMany(r => Bent(r).Select(InRun).ToList() is var p ? p.Zip(p.Skip(1), (a, b) => (A: a, B: b, Phi: r.Diameter, Hit: Tight)) : []).ToList();
        columns.AddRange(crossing.Where(c => Math.Abs(c.B.Z - c.A.Z) > 0.9 * (c.B - c.A).Length).Select(c => c.A.Z <= c.B.Z ? (c.A, c.B, c.Phi) : (c.B, c.A, c.Phi)));
        crossing.RemoveAll(c => Math.Abs(c.B.Y - c.A.Y) < 0.9 * (c.B - c.A).Length);
        // E as pernas deitadas do topo do pilar que atravessam a viga, no meio do caminho dos ganchos dela.
        crossing.AddRange(segments.Where(c => Math.Abs(c.B.Z - c.A.Z) < 0.1 * (c.B - c.A).Length && Math.Abs(c.B.Y - c.A.Y) > 0.1 * (c.B - c.A).Length)
            .Select(c => (c.A, c.B, c.Phi, TopLeg)));

        var bars = new List<RunBar>();
        // Por viga e face: área adotada e As pedida × d do detalhamento, para a conta do braço.
        var needs = new Dictionary<(int Member, bool Bottom), (double Height, double Area, double Moment)>();
        // E o trecho dela na corrida e os y das barras encostadas nos dois cantos do estribo.
        var extent = new Dictionary<int, (double From, double To)>();
        var corner = new Dictionary<(int Member, bool Bottom), (double A, double B)>();
        var vibrator = new Dictionary<int, double>(); // folga do vibrador em cima, por viga
        foreach (var m in members)
        {
            if (SavedBeamDetail(model, m.Id, forces) is not { } detail)
                continue;
            vibrator[m.Id] = detail.VibratorGap;
            var cross = CrossOffsets(model, m, forces);
            foreach (var (bottom, area, moment) in FaceNeeds(detail, cross))
                needs[(m.Id, bottom)] = (detail.Height, area, moment);

            var axes = Axes(m);
            var start = m.StartPoint + AxisOffsets(m).Start;
            var (along, side, up) = (Vector3.Dot(axes.X, ex) >= 0 ? 1 : -1, Vector3.Dot(axes.Y, ey) >= 0 ? 1 : -1, Vector3.Dot(axes.Z, ez) >= 0 ? 1 : -1);
            var (y0, z0) = (Vector3.Dot(start - origin, ey) - side * detail.Width / 2, Vector3.Dot(start - origin, ez));
            var s0 = Vector3.Dot(start - origin, ex);
            extent[m.Id] = (Math.Min(s0, s0 + along * m.Length), Math.Max(s0, s0 + along * m.Length));
            foreach (var bar in StraightBars(model, m, detail, forces))
            {
                var face = bar.Bottom ? -1 : 1;
                bars.Add(new RunBar(bar, y0, side, z0 + up * face * detail.Height / 2, -up * face, Vector3.Dot(start - origin, ex), along));
                corner.TryAdd((m.Id, bar.Bottom), (y0 + side * bar.Low, y0 + side * bar.High));
            }
        }

        // Lugares (y) de cada lado em que uma barra lateral de torção de 8 mm passa entre as dos pilares, do estribo até 2,5 cm para
        // dentro (NewSideRebars): a perna de cima que não deixa nenhum livre fecha o caminho dela.
        var sideways = new[] { 0, 1 }.Select(_ => new List<double>()).ToArray();
        if (members.Select(m => SavedBeamDetail(model, m.Id, forces)).FirstOrDefault(d => d?.Torsion.Side > 0) is { } twisted && bars.FirstOrDefault(r => SavedBeamDetail(model, r.Bar.Member.Id, forces) == twisted) is { } like)
            foreach (var side in new[] { 0, 1 })
                sideways[side].AddRange(Enumerable.Range(0, 11).Select(k => twisted.Cover + twisted.Stirrups.Diameter + SideBar / 2 + 0.0025 * k)
                    .Select(y => like.At(side == 0 ? y : twisted.Width - y, 0).Y).Where(y => !pillars.Any(c => Math.Abs(c.Low.Y - y) < (SideBar + c.Phi) / 2 - 5e-4)));

        var aggregate = AggregateOf(model, first);
        var (stock, lengthStep, equal, ratio) = BarLengthsOf(model, first);
        var result = new List<RunBar>();
        RunBar? blocker = null; // a última barra que barrou uma posição em Cost
        var nearPost = Leg; // perna perto demais da barra do pilar; Even baixa
        var nudge = false; // a barra que entra pouco na do pilar custa na proporção; só para o par que não achou outro lugar
        var (marks, mark) = (Array.Empty<int>(), 0); // Place
        var beside = new Dictionary<RunBar, Post[]>(ReferenceEqualityComparer.Instance);
        var across = new Dictionary<RunBar, List<(Vector3 A, Vector3 B, double Phi, double Hit)>>(ReferenceEqualityComparer.Instance);
        var lying = new Dictionary<RunBar, List<(Vector3 A, Vector3 B, double Phi)>>(ReferenceEqualityComparer.Instance);
        foreach (var face in bars.GroupBy(r => r.Up).Select(g => Joined([.. g])).ToList())
        {
            Rows(face);
            var placed = new List<RunBar>();
            var done = result.ToList(); // a outra face, já resolvida: só as pernas dos ganchos podem encontrar estas
            foreach (var bar in face)
            {
                Place(bar, [.. placed, .. done]);
                placed.Add(bar);
            }

            // Ainda junto demais: menos emendas. Onde duas barras se emendam sobre um apoio dentro do trecho cheio, uma barra só
            // atravessa os vãos das duas, até a barra comercial; primeiro as de mesmo φ, depois a mais fina passa a ter o φ da outra.
            Untangle(placed, done, 15);
            while (Bad(placed, done) is { Count: > 0 } bad && Fusion(placed, bad) is { } pair)
            {
                // As gêmeas das duas também: unir só uma deixava o canto do estribo com duas barras diferentes.
                var (left, right) = (Row(pair.A, placed), Row(pair.B, placed));
                // A barra avulsa do vão vizinho entra nas duas do par, se o que ela acrescenta cabe na diferença que o critério iguala.
                var fewer = left.Count < right.Count ? left : right;
                var more = fewer == left ? right : left;
                if (fewer.Count < more.Count && Fuse(more[0], fewer[0]).Bar is var both && both.To - both.From - (more[0].Bar.To - more[0].Bar.From) <= equal + 1e-9)
                    fewer.AddRange(Enumerable.Repeat(fewer[^1], more.Count - fewer.Count));
                foreach (var (a, b) in left.Zip(right))
                {
                    a.Retreat(0, 0);
                    b.Retreat(0, 0);
                    var single = Fuse(a, b);
                    placed.Remove(a);
                    placed.Remove(b);
                    Place(single, [.. placed, .. done]);
                    placed.Add(single);
                }

                Rows(placed);
                Untangle(placed, done, 8);
            }

            Untangle(placed, done, 60);
            result.AddRange(placed);
        }

        // As duas faces juntas: os ganchos de cima e de baixo dividem o mesmo pilar, e a de baixo se resolveu sem ver a de cima.
        // Insiste mais só onde sobra aperto que sai no aviso; cruzamento sem saída gastaria o tempo à toa.
        Untangle(result, [], 60);
        for (var seed = 1; seed <= 6 && result.Any(r => result.Any(o => Squeezed(r, o))); seed++)
            Untangle(result, [], 60, heat: 50, seed);
        Spread(result);
        Level(result);
        // A barra que corre vários vãos tem mais em que esbarrar: insiste também onde só sobrou cruzamento.
        for (var seed = 7; seed <= 12 && !result.Any(r => result.Any(o => Squeezed(r, o))) && result.Any(r => Cost(r, r.Bar.Y, r.Bar.Depth, result) >= Tight); seed++)
            Untangle(result, [], 60, heat: 50, seed);

        Even(result);

        return ids.ToDictionary(id => id, id => result.Where(r => r.Bar.Member.Id == id).Select(r => r.Bar).ToList());

        // Duas barras no mesmo lugar: a busca põe uma de cada vez na posição mais barata dela, e a vaga que sobra não cabe a outra.
        // Aqui as duas andam juntas pela largura, encostadas ou à folga uma da outra, e as vizinhas se acomodam; só fica se o total cai.
        void Spread(List<RunBar> all)
        {
            foreach (var (one, other) in all.SelectMany(a => all.Where(b => Overlaps(a, b)).Select(b => (a, b))).ToList())
            {
                if (!Overlaps(one, other))
                    continue;
                var reach = (one.Bar.Phi + other.Bar.Phi) / 2;
                var free = reach + ClearNeed(one.Bar.Phi, other.Bar.Phi, vertical: false, aggregate);
                double Away(RunBar o) => Math.Min(Math.Abs(o.Seat.Y - one.Seat.Y), Math.Abs(o.Seat.Y - other.Seat.Y));
                var moved = all.Where(o => o != one && o != other && o.Up == one.Up && Overlap(one, o) > 0.1 && Away(o) < 1.5 * free).OrderBy(Away).ToList();
                var still = all.Except(moved).ToList();
                var best = (Cost: Total(all), State: Snapshot([one, other, .. moved]));
                foreach (var mine in Retreats(one))
                foreach (var theirs in Retreats(other))
                for (var y = one.Bar.Low; y <= one.Bar.High + 1e-9; y += 0.001)
                foreach (var gap in new[] { reach, -reach, free, -free })
                {
                    Set(one, y, mine);
                    Set(other, other.Side * (one.Seat.Y + gap - other.Y0), theirs);
                    if (other.Bar.Y < other.Bar.Low - 1e-9 || other.Bar.Y > other.Bar.High + 1e-9)
                        continue;
                    if (Refit(moved, still, best.Cost) && Total(all, best.Cost) is var cost && cost < best.Cost - 1e-9)
                        best = (cost, Snapshot([one, other, .. moved]));
                }

                Restore(best.State);
            }

            static void Set(RunBar r, double y, (double From, double To) retreat)
            {
                (r.Bar.Y, r.Bar.Depth, r.Bar.Layer) = (y, r.IdealDepth, r.IdealLayer);
                r.Retreat(retreat.From, retreat.To);
            }
        }

        // O par igual que saiu em duas camadas: a busca, uma barra de cada vez, não acha o caminho de volta aos cantos. Aqui as duas vão juntas, na
        // mesma altura e com o mesmo recuo, e as da mesma face se acomodam depois; só fica se o total cai.
        // shortcut: refaz as vizinhas só nas disposições mais baratas para o par, porque recolocar todas em cada uma dobrava o tempo do detalhamento.
        void Level(List<RunBar> all)
        {
            nudge = true;
            // Num grupo de barras iguais, depois de três pares seguidos sem ganho os outros também não ganham: na viga-faixa são dezenas de pares.
            var vain = new List<RunBar>();
            foreach (var (one, other) in all.SelectMany((a, i) => all.Skip(i + 1).Where(b => Stacked(a, b)).Select(b => (a, b))).ToList())
            {
                if (!Stacked(one, other) || vain.Count(o => o == one || Twin(one, o)) >= 3)
                    continue;
                var free = one.Bar.Phi + ClearNeed(one.Bar.Phi, one.Bar.Phi, vertical: false, aggregate);
                var moved = all.Where(o => o != one && o != other && o.Up == one.Up && Overlap(one, o) > 0.1).OrderByDescending(o => o.Bar.Phi).ToList();
                var still = all.Except(moved).ToList();
                var rest = still.Where(o => o != one && o != other).ToList();
                var best = (Cost: Total(all), State: Snapshot([one, other, .. moved]));
                var before = best.Cost;
                var depths = Across(one).SelectMany(c => new[] { c.A.Z, c.B.Z }).Select(z => one.Up * (z - one.Z0) + (one.Bar.Phi + 0.008) / 2)
                    .Where(d => d > one.IdealDepth && d < one.IdealDepth + one.Bar.Pitch).Append(one.IdealDepth).Append(one.Bar.Depth).Append(other.Bar.Depth).DistinctBy(d => Math.Round(d, 3)).ToList();
                var tries = new List<(double Cost, double Y, double Gap, double Depth, (double From, double To) Retreat)>();
                foreach (var retreat in Retreats(one))
                foreach (var depth in depths)
                {
                    // O piso do custo de cada uma sem a outra: na viga larga são centenas de milhares de pares, e quase nenhum precisa da conta inteira.
                    Set(one.Bar.Low, 0, depth, retreat);
                    var floors = new List<double>();
                    for (var at = one.Bar.High; at >= one.Bar.Low + free - 0.002; at -= 0.004)
                        floors.Add(Cost(other, at, depth, rest, floor: true) - 1e-6);
                    for (var y = one.Bar.Low; y <= one.Bar.High - free + 1e-9; y += 0.002)
                    {
                        var mine = Cost(one, y, depth, rest, floor: true);
                        var k = 0;
                        for (var gap = one.Bar.High - y; gap >= free - 1e-9; gap -= 0.004, k++)
                        {
                            var worst = tries.Count < 12 ? double.MaxValue : tries[^1].Cost;
                            if (mine + floors[k] >= worst)
                                continue;
                            Set(y, gap, depth, retreat);
                            var cost = Cost(one, one.Bar.Y, depth, still) + Cost(other, other.Bar.Y, depth, still);
                            if (cost >= worst)
                                continue;
                            tries.Insert(tries.FindIndex(t => t.Cost > cost) is >= 0 and var i ? i : tries.Count, (cost, y, gap, depth, retreat));
                            if (tries.Count > 12)
                                tries.RemoveAt(12);
                        }
                    }
                }

                foreach (var (_, y, gap, depth, retreat) in tries)
                {
                    Set(y, gap, depth, retreat);
                    if (Refit(moved, still, best.Cost) && Total(all, best.Cost) is var cost && cost < best.Cost - 1e-9)
                        best = (cost, Snapshot([one, other, .. moved]));
                }

                Restore(best.State);
                if (best.Cost < before)
                    vain.RemoveAll(o => o == one || Twin(one, o));
                else
                    vain.Add(one);

                void Set(double y, double gap, double depth, (double From, double To) retreat)
                {
                    foreach (var (bar, at) in new[] { (one, y), (other, y + gap) })
                    {
                        (bar.Bar.Y, bar.Bar.Depth) = (at, depth);
                        bar.Bar.Layer = Math.Max(0, (int)Math.Round((depth - bar.IdealDepth) / bar.Bar.Pitch) + bar.IdealLayer);
                        bar.Retreat(retreat.From, retreat.To);
                    }
                }
            }

            nudge = false;
        }

        // Recoloca as barras uma a uma. Desiste quando as já postas, só entre elas e contra o que é fixo, custam mais que o limite: as que
        // faltam só somam. O braço e os cantos ficam fora dessa conta, porque uma barra a mais pode baixá-los.
        bool Refit(List<RunBar> moved, List<RunBar> still, double limit)
        {
            var others = still.ToList();
            var sum = Total(others, limit + 1e-6, floor: true);
            foreach (var bar in moved)
            {
                if (sum >= limit + 1e-6)
                    return false;
                Place(bar, others);
                // Só o que a barra nova soma, nela e nas já postas: refazer a soma toda a cada barra era quase todo o tempo da viga-faixa com mais de 100 barras.
                sum += Cost(bar, bar.Bar.Y, bar.Bar.Depth, others, floor: true) + others.Where(o => Near(o, bar)).Sum(o => Apart(o, bar, o.Seat.Z) + Pair(o, bar, o.Seat));
                others.Add(bar);
            }

            return true;
        }

        // Nenhum custo é negativo: a soma que já passou do limite não volta, e as barras que faltam não mudam a resposta.
        double Total(List<RunBar> all, double limit = double.MaxValue, bool floor = false)
        {
            var sum = 0.0;
            foreach (var r in all)
                if ((sum += Cost(r, r.Bar.Y, r.Bar.Depth, all, floor: floor)) >= limit)
                    break;
            return sum;
        }

        static bool Stacked(RunBar r, RunBar o) => r != o && Math.Abs(o.Seat.Z - r.Seat.Z) > 0.005 && SameRow(r, o);

        static double Overlap(RunBar r, RunBar o) => Math.Min(o.S1, r.S1) - Math.Max(o.S0, r.S0);

        bool Overlaps(RunBar r, RunBar o) => r != o && Overlap(r, o) > 0.1
            && Math.Sqrt(Math.Pow(o.Seat.Y - r.Seat.Y, 2) + Math.Pow(o.Seat.Z - r.Seat.Z, 2)) < (r.Bar.Phi + o.Bar.Phi) / 2 - 1e-4;

        bool Squeezed(RunBar r, RunBar o)
        {
            if (r == o || !Near(o, r))
                return false;
            var (dy, dz) = (o.Seat.Y - r.Seat.Y, o.Seat.Z - r.Seat.Z);
            var d = Math.Sqrt(dy * dy + dz * dz);
            var need = ClearNeed(r.Bar.Phi, o.Bar.Phi, vertical: Math.Abs(dz) > 0.7 * d, aggregate);
            return Gap(d - (r.Bar.Phi + o.Bar.Phi) / 2, need, Math.Min(o.S1, r.S1) - Math.Max(o.S0, r.S0), same: true) > 0;
        }

        List<RunBar> Bad(List<RunBar> placed, List<RunBar> done) => placed.Where(r => Cost(r, r.Bar.Y, r.Bar.Depth, [.. placed, .. done]) >= Tight).ToList();

        // A barra e as iguais a ela na mesma viga (mesma posição, mesmo trecho), ela primeiro.
        static bool Twin(RunBar r, RunBar o) => o.Bar.Member == r.Bar.Member && o.Up == r.Up && o.Bar.Mark == r.Bar.Mark && Math.Abs(o.Bar.Phi - r.Bar.Phi) < 1e-9
            && Math.Abs(o.Bar.From - o.Bar.RetreatFrom - r.Bar.From + r.Bar.RetreatFrom) < 1e-3 && Math.Abs(o.Bar.To + o.Bar.RetreatTo - r.Bar.To - r.Bar.RetreatTo) < 1e-3;

        // E devem ficar na mesma camada, se todas as iguais cabem numa só com a folga do vibrador do critério.
        static bool SameRow(RunBar r, RunBar o) => r.OneRow && o.OneRow && Twin(r, o);

        // As que se unem juntas: de mais de quatro que não cabem numa camada, uma de cada vez, só onde aperta; o feixe todo pelo apoio não teria lugar.
        static List<RunBar> Row(RunBar r, List<RunBar> all) => Twins(r, all) is var twins && (r.OneRow || twins.Count <= 4) ? twins : [r];

        void Rows(List<RunBar> face)
        {
            foreach (var r in face)
                r.OneRow = Twins(r, face).Count is > 1 and var n && (n == 2 || BarChoice.PerLayer(r.Bar.High - r.Bar.Low + r.Bar.Phi, r.Bar.Phi, aggregate, r.Bar.Bottom ? 0 : vibrator[r.Bar.Member.Id]) >= n);
        }

        static List<RunBar> Twins(RunBar r, List<RunBar> all) => [.. all.Where(o => Twin(r, o)).OrderBy(o => o == r ? 0 : 1)];

        // Emendadas sobre um apoio: vãos diferentes, mesma altura de face, uma faixa de largura comum, e a barra única cabe na comercial.
        bool Joinable(RunBar a, RunBar b) => !a.Bar.Spans.Intersect(b.Bar.Spans).Any()
            && Overlap(a, b) > 1e-6 && Math.Abs(a.Z0 - b.Z0) < 1e-3 && Room(a, b) is var (low, high) && low <= high
            && Fuse(a, b).Bar is var f && f.To - f.From + (f.HookFrom ? f.LegFrom : 0) + (f.HookTo ? f.LegTo : 0) <= stock + 1e-9;

        // Mesma bitola ou, em cima, bitolas com relação de áreas abaixo da do critério, como a "Agrupar bitolas" do Eberick: vale a maior.
        bool Alike(RunBar a, RunBar b) => Math.Abs(b.Bar.Phi - a.Bar.Phi) < 1e-9
            || !a.Bar.Bottom && Math.Pow(Math.Max(a.Bar.Phi, b.Bar.Phi) / Math.Min(a.Bar.Phi, b.Bar.Phi), 2) < ratio - 1e-9;

        // Pares de bitola parecida de vãos vizinhos viram um par só, de uma ponta da corrida para a outra, até a barra comercial: as duas
        // barras dos cantos saem iguais e sem emenda nos apoios do caminho. A barra que está sozinha na posição fica por vão.
        List<RunBar> Joined(List<RunBar> face)
        {
            Rows(face);
            while (face.OrderBy(r => r.S0).ThenByDescending(r => r.S1).Select(a => (A: Row(a, face), B: face.Where(b => b.S1 > a.S1 + 1e-6 && Alike(a, b) && Joinable(a, b))
                       .OrderBy(b => Math.Abs(b.Bar.Phi - a.Bar.Phi)).ThenByDescending(b => b.S1 - b.S0).Select(b => Row(b, face)).FirstOrDefault(t => t.Count > 1))).FirstOrDefault(p => p.A.Count > 1 && p.B is not null) is { A: not null } pairs)
                foreach (var (a, b) in pairs.A.Zip(pairs.B!).ToList())
                {
                    // No lugar da primeira das duas: as corridas escolhem o canto antes das outras.
                    face[Math.Min(face.IndexOf(a), face.IndexOf(b))] = a.Bar.Member.Id < b.Bar.Member.Id ? Fuse(a, b) : Fuse(b, a);
                    face.RemoveAll(r => r == a || r == b);
                    Rows(face);
                }

            return face;
        }

        // Par que pode virar uma barra: vãos diferentes, mesma altura de face, com pelo menos uma das barras apertada.
        (RunBar A, RunBar B)? Fusion(List<RunBar> placed, List<RunBar> bad)
        {
            var tight = bad.ToHashSet();
            var pairs = placed.SelectMany((a, i) => placed.Skip(i + 1).Select(b => a.Bar.Member.Id < b.Bar.Member.Id ? (A: a, B: b) : (A: b, B: a)))
                .Where(p => (tight.Contains(p.A) || tight.Contains(p.B)) && Joinable(p.A, p.B))
                .OrderBy(p => Twins(p.A, placed).Count == Twins(p.B, placed).Count ? 0 : 1).ThenBy(p => Math.Abs(p.A.Bar.Phi - p.B.Bar.Phi)).ThenBy(p => (tight.Contains(p.A) ? 0 : 1) + (tight.Contains(p.B) ? 0 : 1)).ToList();
            return pairs.Count > 0 ? pairs[0] : null;
        }

        // Faixa de y (no referencial de a) que cabe nas duas vigas.
        static (double Low, double High) Room(RunBar a, RunBar b)
        {
            var (p, q) = (a.Side * (b.At(b.Bar.Low, 0).Y - a.Y0), a.Side * (b.At(b.Bar.High, 0).Y - a.Y0));
            var thicker = Math.Max(a.Bar.Phi, b.Bar.Phi);
            return (Math.Max(a.Bar.Low + (thicker - a.Bar.Phi) / 2, Math.Min(p, q) + (thicker - b.Bar.Phi) / 2),
                Math.Min(a.Bar.High - (thicker - a.Bar.Phi) / 2, Math.Max(p, q) - (thicker - b.Bar.Phi) / 2));
        }

        RunBar Fuse(RunBar a, RunBar b)
        {
            var (low, high) = Room(a, b);
            var phi = Math.Max(a.Bar.Phi, b.Bar.Phi);
            var bend = Math.Max(BeamDetailing.MandrelDiameter(phi), Math.Max(a.Bar.Bend, b.Bar.Bend));
            // Ponta de cada lado (em s) com o gancho de quem chega mais longe; a perna de 8φ cresce com o φ.
            (double S, bool Hook, double Leg, (double Limit, double Spare, double Bed) Slack, double Free) End(bool start)
            {
                var far = start ? a.S0 <= b.S0 ? a : b : a.S1 >= b.S1 ? a : b;
                var s = start ? far.S0 : far.S1;
                var from = far.Along > 0 == start;
                var curve = bend / 2 + phi / 2 + 8 * phi;
                return (s, from ? far.Bar.HookFrom : far.Bar.HookTo, Math.Max((from ? far.Bar.LegFrom : far.Bar.LegTo) + (bend - far.Bar.Bend) / 2, curve), from ? far.Bar.SlackFrom : far.Bar.SlackTo, from ? far.Bar.Free.From : far.Bar.Free.To);
            }

            var (first, last) = a.Along > 0 ? (End(true), End(false)) : (End(false), End(true));
            var (start, end) = (a.Along * (first.S - a.Origin), a.Along * (last.S - a.Origin));
            var exact = end - start + (first.Hook ? first.Leg : 0) + (last.Hook ? last.Leg : 0);
            // O múltiplo de comprimento do critério, como em StraightBars, na ponta reta.
            if (lengthStep > 0 && Math.Ceiling(exact / lengthStep - 1e-6) * lengthStep - exact is var more && exact + more <= stock + 1e-9)
            {
                if (!last.Hook && more <= last.Free)
                    (end, last.Free) = (end + more, last.Free - more);
                else if (!first.Hook && more <= first.Free)
                    (start, first.Free) = (start - more, first.Free - more);
            }

            var bar = new BeamBar(a.Bar.Member, a.Bar.Mark, phi, a.Bar.Bottom, start, end, first.Hook, last.Hook, first.Leg, last.Leg)
            {
                Layer = Math.Min(a.IdealLayer, b.IdealLayer), Pitch = Math.Max(a.Bar.Pitch, b.Bar.Pitch), Y = Math.Clamp(a.Bar.Y, low, high),
                Depth = Math.Min(a.IdealDepth, b.IdealDepth) + (phi - Math.Min(a.Bar.Phi, b.Bar.Phi)) / 2, Low = low, High = high, SlackFrom = first.Slack, SlackTo = last.Slack, Free = (first.Free, last.Free), Spans = [.. a.Bar.Spans, .. b.Bar.Spans], Bend = bend,
            };
            return new RunBar(bar, a.Y0, a.Side, a.Z0, a.Up, a.Origin, a.Along);
        }

        List<(RunBar Run, double Y, double Depth, int Layer, double From, double To)> Snapshot(IEnumerable<RunBar> bars) =>
            [.. bars.Select(r => (r, r.Bar.Y, r.Bar.Depth, r.Bar.Layer, r.Bar.RetreatFrom, r.Bar.RetreatTo))];
        static void Restore(List<(RunBar Run, double Y, double Depth, int Layer, double From, double To)> state)
        {
            foreach (var (bar, y, depth, layer, from, to) in state)
            {
                (bar.Bar.Y, bar.Bar.Depth, bar.Bar.Layer) = (y, depth, layer);
                bar.Retreat(from, to);
            }
        }

        // A mesma barra com o mesmo recuo: a busca recua só a que bate no pilar, e a gêmea saía 6 cm maior, com outro comprimento na lista. Fica como
        // estava onde igualar aperta ou cruza alguma barra; a perna mais perto da barra do pilar só desempata, porque as duas se amarram.
        void Even(List<RunBar> all)
        {
            nearPost = TopLeg;
            double Worth() => all.Sum(r => Cost(r, r.Bar.Y, r.Bar.Depth, all) - 100 * (r.Bar.RetreatFrom + r.Bar.RetreatTo));
            static bool Uneven(List<RunBar> twins) =>
                twins.Any(r => Math.Abs(r.Bar.RetreatFrom - twins[0].Bar.RetreatFrom) > 1e-4 || Math.Abs(r.Bar.RetreatTo - twins[0].Bar.RetreatTo) > 1e-4);
            var groups = all.GroupBy(r => (r.Bar.Member, r.Bar.Mark, r.Bar.Phi, r.Bar.HookFrom, r.Bar.HookTo,
                         Math.Round(r.Bar.From - r.Bar.RetreatFrom, 3), Math.Round(r.Bar.To + r.Bar.RetreatTo, 3))).Select(g => g.ToList()).ToList();
            foreach (var twins in groups.Where(Uneven))
            {
                double[] Tries(Func<RunBar, double> retreat) => [.. twins.Select(retreat).Append(0).DistinctBy(d => Math.Round(d, 4)).Order()];
                if (Best([.. from a in Tries(r => r.Bar.RetreatFrom) from b in Tries(r => r.Bar.RetreatTo) select new[] { (twins, (a, b)) }]))
                    continue;
                // Uma face de cada vez não sai do lugar quando as duas têm uma barra em cada recuo: os ganchos de uma passam inteiros por dentro dos da outra.
                (double, double)[] Seen(List<RunBar> g) => [.. g.Select(r => (r.Bar.RetreatFrom, r.Bar.RetreatTo)).Append((0, 0)).DistinctBy(d => (Math.Round(d.Item1, 4), Math.Round(d.Item2, 4)))];
                if (!groups.Where(g => g[0].Bar.Member == twins[0].Bar.Member && g[0].Up != twins[0].Up && g.All(r => r.Bar.ShiftFrom + r.Bar.ShiftTo < 1e-9))
                        .Any(other => Best([.. from a in Seen(twins) from b in Seen(other) select new[] { (twins, a), (other, b) }])))
                    Shift(twins);
            }

            // O melhor dos recuos dados, um por grupo de gêmeas; falso, e tudo como estava, onde nenhum cabe.
            bool Best(List<(List<RunBar> Twins, (double From, double To) Retreat)[]> tries)
            {
                var limit = Worth() + Leg; // aceita sair da grade, nunca um cruzamento
                var before = Snapshot(tries[0].SelectMany(g => g.Twins));
                (double Cost, List<(RunBar, double, double, int, double, double)> State)? best = null;
                foreach (var groups in tries.Where(t => t.All(g => g.Twins.All(r => g.Retreat.From <= r.Bar.SlackFrom.Limit + 1e-9 && g.Retreat.To <= r.Bar.SlackTo.Limit + 1e-9))))
                {
                    // Primeiro sem sair do lugar na seção: refeitas uma por vez, a primeira pega o lugar que só servia à outra.
                    Restore(before);
                    foreach (var (twins, retreat) in groups)
                        foreach (var r in twins)
                            r.Retreat(retreat.From, retreat.To);
                    Keep();
                    Restore(before);
                    foreach (var (twins, retreat) in groups)
                        foreach (var r in twins)
                        {
                            var tried = r.Retreats;
                            r.Retreats = [retreat];
                            Place(r, all);
                            r.Retreats = tried;
                        }

                    Keep();
                }

                Restore(best?.State ?? before);
                return best is not null;

                void Keep()
                {
                    if (Worth() is var cost && cost <= limit && (best is null || cost < best.Value.Cost - 1e-9))
                        best = (cost, Snapshot(before.Select(b => b.Run)));
                }
            }
        }

        // Gêmeas com gancho numa ponta só que não couberam com o mesmo recuo: a que recuou avança a ponta reta o mesmo tanto. É a mesma barra, deslocada.
        void Shift(List<RunBar> twins)
        {
            var (hookFrom, hookTo) = (twins[0].Bar.HookFrom, twins[0].Bar.HookTo);
            if (hookFrom == hookTo)
                return;
            double Back(RunBar r) => hookFrom ? r.Bar.RetreatFrom : r.Bar.RetreatTo;
            var least = twins.Min(Back);
            var length = twins.Max(r => r.Bar.To - r.Bar.From) + twins.Max(r => hookFrom ? r.Bar.LegFrom : r.Bar.LegTo);
            if (length > stock + 1e-9 || twins.Any(r => Back(r) - least > (hookFrom ? r.Bar.Free.To : r.Bar.Free.From) + 1e-9))
                return;
            foreach (var r in twins)
            {
                (r.Bar.ShiftFrom, r.Bar.ShiftTo) = hookFrom ? (0.0, Back(r) - least) : (Back(r) - least, 0.0);
                r.Retreat(r.Bar.RetreatFrom, r.Bar.RetreatTo);
            }
        }

        // Refaz as que ficaram juntas demais: tira uma delas e algumas das vizinhas, recoloca em outra ordem e só aceita o que
        // não piora o total; com heat, aceita às vezes piorar (na proporção dele) para sair de um beco, e devolve o melhor que viu.
        // Semente fixa: o mesmo projeto dá sempre as mesmas barras.
        // shortcut: para em algumas tentativas sem ganho; o que sobra continua saindo em ESPACAMENTO_LIVRE.
        void Untangle(List<RunBar> placed, List<RunBar> done, int patience, double heat = 0, int seed = 1)
        {
            List<RunBar> all = [.. placed, .. done];
            var (random, costs, stuck) = (new Random(seed), placed.Select(r => Cost(r, r.Bar.Y, r.Bar.Depth, all)).ToList(), 0);
            var best = (Cost: costs.Sum(), State: Snapshot(placed));
            for (; stuck < patience; stuck++)
            {
                var bad = placed.Where((_, i) => costs[i] >= Leg).ToList();
                if (bad.Count == 0)
                    break;
                var one = bad[random.Next(bad.Count)];
                var moved = placed.Where(o => o != one && Near(o, one)).OrderBy(_ => random.Next()).Take(random.Next(1, 6)).Append(one).OrderBy(_ => random.Next()).ToList();
                var before = Snapshot(moved);
                var others = all.Except(moved).ToList();
                // O custo de uma barra só muda se ela saiu do lugar ou se uma das que saíram entra na conta dela (Cost), antes ou depois:
                // lado a lado, no caminho das laterais de torção (Tall), na área do mesmo vão (Short) ou nos cantos dele (Corners).
                bool Touches(RunBar r) => moved.Any(o => o == r || Near(o, r) || Tall(o) && Tall(r)
                    || r.Bar.Spans.Any(id => o.Bar.Spans.Contains(id) || extent[id] is var (from, to) && o.S0 < to && o.S1 > from));
                var touched = placed.Select(Touches).ToList();
                foreach (var bar in moved)
                {
                    Place(bar, others);
                    others.Add(bar);
                }

                var now = placed.Select((r, i) => touched[i] || Touches(r) ? Cost(r, r.Bar.Y, r.Bar.Depth, all) : costs[i]).ToList();
                if (now.Sum() > costs.Sum() + 1e-9 - heat * Math.Log(Math.Max(random.NextDouble(), 1e-9)))
                {
                    Restore(before);
                    continue;
                }

                costs = now;
                if (costs.Sum() < best.Cost - 1e-9)
                {
                    if (costs.Sum() < best.Cost - 1)
                        stuck = -1;
                    best = (costs.Sum(), Snapshot(placed));
                }
            }

            if (costs.Sum() > best.Cost + 1e-9)
                Restore(best.State);
        }

        Post[] Posts(RunBar r) => beside.TryGetValue(r, out var posts) ? posts
            : beside[r] = columns.Where(c => Math.Max(c.Low.X, c.High.X) > r.S0 - 0.1 && Math.Min(c.Low.X, c.High.X) < r.S1 + 0.1
                && c.High.Z > Math.Min(r.Z0, r.Z0 + 0.2 * r.Up) && c.Low.Z < Math.Max(r.Z0, r.Z0 + 0.2 * r.Up)
                || r.Legs.Any(l => Math.Abs(c.Low.X - l.S) < 0.2 && c.High.Z > Math.Min(r.Z0, r.Z0 + r.Up * (l.Length + 0.2)) && c.Low.Z < Math.Max(r.Z0, r.Z0 + r.Up * (l.Length + 0.2))))
                .Select(c => (c.Low, c.High, c.Phi, Reach: (r.Bar.Phi + c.Phi) / 2 + ClearNeed(r.Bar.Phi, c.Phi, vertical: false, aggregate) + 1e-6))
                .Select(c => new Post(c.Low, c.High, c.Phi, Math.Min(c.Low.Y, c.High.Y) - c.Reach, Math.Max(c.Low.Y, c.High.Y) + c.Reach,
                    Math.Abs(c.High.Y - c.Low.Y) < 1e-6 * (c.High.Z - c.Low.Z))).ToArray();

        List<(Vector3 A, Vector3 B, double Phi)> Flats(RunBar r) => lying.TryGetValue(r, out var flats) ? flats
            : lying[r] = topBends.Where(c => Math.Max(c.A.X, c.B.X) > r.S0 - 0.1 && Math.Min(c.A.X, c.B.X) < r.S1 + 0.1).ToList();

        List<(Vector3 A, Vector3 B, double Phi, double Hit)> Across(RunBar r) => across.TryGetValue(r, out var list) ? list
            : across[r] = crossing.Where(c => Math.Max(c.A.X, c.B.X) > r.S0 - 0.1 && Math.Min(c.A.X, c.B.X) < r.S1 + 0.1
                && Math.Max(c.A.Y, c.B.Y) > Math.Min(r.At(r.Bar.Low, 0).Y, r.At(r.Bar.High, 0).Y) - 0.02 && Math.Min(c.A.Y, c.B.Y) < Math.Max(r.At(r.Bar.Low, 0).Y, r.At(r.Bar.High, 0).Y) + 0.02).ToList();

        IReadOnlyList<(double From, double To)> Retreats(RunBar r)
        {
            if (r.Retreats.Count > 0)
                return r.Retreats;
            var z = r.At(0, r.IdealDepth).Z;
            // Recuo que deixa a perna à folga das barras do pilar vizinhas a ela, seja qual for o y.
            double Clear(double s, double leg, int inward, double d = 0)
            {
                foreach (var c in Posts(r).Where(c => c.High.Z > Math.Min(z, z + r.Up * leg) && c.Low.Z < Math.Max(z, z + r.Up * leg))
                             .Select(c => (X: Along(c.Low, c.High, z + r.Up * leg / 2).X, c.Phi)).OrderBy(c => c.X * inward))
                    if (Math.Abs(c.X - s - inward * d) is var away && away < (r.Bar.Phi + c.Phi) / 2 + ClearNeed(r.Bar.Phi, c.Phi, vertical: false, aggregate))
                        d = inward * (c.X - s) + (r.Bar.Phi + c.Phi) / 2 + ClearNeed(r.Bar.Phi, c.Phi, vertical: false, aggregate);
                return d;
            }

            r.Retreat(0, 0);
            var step = r.Bar.Phi + ClearNeed(r.Bar.Phi, r.Bar.Phi, vertical: false, aggregate);
            var from = r.Bar.HookFrom ? Clear(r.Origin + r.Along * r.Bar.From, r.Bar.LegFrom, r.Along) : 0;
            var to = r.Bar.HookTo ? Clear(r.Origin + r.Along * r.Bar.To, r.Bar.LegTo, -r.Along) : 0;
            // Vaga seguinte: além das barras do pilar que um passo a mais encontraria.
            var nextFrom = r.Bar.HookFrom ? Clear(r.Origin + r.Along * r.Bar.From, r.Bar.LegFrom, r.Along, from + step) : 0;
            var nextTo = r.Bar.HookTo ? Clear(r.Origin + r.Along * r.Bar.To, r.Bar.LegTo, -r.Along, to + step) : 0;
            double[] Of(bool hook, double clear, double next, double slack) => hook ? [.. new[] { 0, step, clear, clear + step, next }.Where(d => d <= slack + 1e-9).Append(0).Distinct()] : [0];
            var (starts, ends) = (Of(r.Bar.HookFrom, from, nextFrom, r.Bar.SlackFrom.Limit), Of(r.Bar.HookTo, to, nextTo, r.Bar.SlackTo.Limit));
            return r.Retreats = [.. Enumerable.Range(0, Math.Max(starts.Length, ends.Length)).Select(k => (starts[Math.Min(k, starts.Length - 1)], ends[Math.Min(k, ends.Length - 1)]))];
        }

        static bool Near(RunBar o, RunBar r) => Math.Min(o.S1, r.S1) - Math.Max(o.S0, r.S0) > -0.06;

        void Place(RunBar r, List<RunBar> others)
        {
            var bar = r.Bar;
            var near = others.Where(o => o != r && Near(o, r)).ToList();
            var first = r.IdealDepth - r.IdealLayer * bar.Pitch;
            var depths = Enumerable.Range(0, r.IdealLayer + 2).Select(k => first + k * bar.Pitch).ToList();
            depths.AddRange(near.Select(o => o.Bar.Phi).Distinct().Select(phi => r.IdealDepth + (bar.Phi + phi) / 2 + Math.Max(0, phi - bar.Phi) / 2).ToList());
            // Logo abaixo de cada barra vizinha, à folga vertical dela.
            depths.AddRange(near.Where(o => o.Up == r.Up).Select(o => r.Up * (o.Seat.Z - r.Z0) + (bar.Phi + o.Bar.Phi) / 2 + ClearNeed(bar.Phi, o.Bar.Phi, vertical: true, aggregate))
                .Where(d => d > r.IdealDepth && d < depths[r.IdealLayer + 1] + bar.Pitch));
            // E logo abaixo de cada barra da viga que cruza.
            depths.AddRange(Across(r).SelectMany(c => new[] { c.A.Z, c.B.Z }.Select(cz => r.Up * (cz - r.Z0) + (bar.Phi + c.Phi) / 2)).Where(d => d > r.IdealDepth && d < r.IdealDepth + 2 * bar.Pitch));
            depths = [.. depths.DistinctBy(d => Math.Round(d, 4)).Order()];
            var best = (Cost: double.MaxValue, Y: bar.Y, Depth: bar.Depth, Retreat: (0.0, 0.0));
            var ys = new List<(double Away, int Order, double Y)>();
            // Posições já na lista, de centésimo em centésimo de milímetro: a marca da vez, para não limpar a tabela a cada altura.
            var lowest = (int)Math.Round(bar.Low * 1e5) - 1;
            if ((int)Math.Round(bar.High * 1e5) - lowest + 2 is var size && size > marks.Length)
                marks = new int[size];
            var (left, right) = (Math.Min(r.At(bar.Low, 0).Y, r.At(bar.High, 0).Y) - 1e-3, Math.Max(r.At(bar.Low, 0).Y, r.At(bar.High, 0).Y) + 1e-3);
            blocker = null;
            var inLine = near.OrderBy(o => o.Seat.Y).ToArray();
            var seats = Array.ConvertAll(inLine, o => o.Seat.Y);
            var furthest = near.Select(o => (bar.Phi + o.Bar.Phi) / 2 + ClearNeed(bar.Phi, o.Bar.Phi, vertical: false, aggregate)).DefaultIfEmpty(0).Max() + 1e-6;
            foreach (var retreat in Retreats(r))
            foreach (var depth in depths)
            {
                r.Retreat(retreat.From, retreat.To);
                if (Leaving(r, r.IdealY, depth) >= best.Cost)
                    continue;
                // O custo só muda de rumo na posição da grade, nas laterais e onde a barra encosta em outra ou fica à folga dela.
                var z = r.At(0, depth).Z;
                var apart = near.Sum(o => Apart(r, o, z));
                if (Leaving(r, r.IdealY, depth) + apart >= best.Cost)
                    continue;
                ys.Clear();
                mark++;
                Try(r.IdealY);
                Try(bar.Low);
                Try(bar.High);
                void Try(double y)
                {
                    if (!(y >= bar.Low - 1e-9 && y <= bar.High + 1e-9))
                        return;
                    ref var last = ref marks[(int)Math.Round(y * 1e5) - lowest];
                    if (last != mark)
                        ys.Add((Math.Abs(y - r.IdealY), ys.Count, y));
                    last = mark;
                }

                void Beside(double y, double phi, double away)
                {
                    var reach = (bar.Phi + phi) / 2;
                    At(reach);
                    At(reach + ClearNeed(bar.Phi, phi, vertical: false, aggregate));

                    void At(double d)
                    {
                        if (!(d * d - away * away is >= 0 and var square))
                            return;
                        Try(r.Side * (y - r.Y0) - Math.Sqrt(square));
                        Try(r.Side * (y - r.Y0) + Math.Sqrt(square));
                    }
                }

                foreach (var o in near)
                {
                    Beside(o.Seat.Y, o.Bar.Phi, o.Seat.Z - z);
                    foreach (var (s, _) in r.Legs)
                        foreach (var (os, _) in o.Legs)
                            Beside(o.Seat.Y, o.Bar.Phi, s - os);
                }

                if (Tall(r))
                    foreach (var free in sideways.Where(f => f.Count > 0))
                    {
                        Beside(free[0], SideBar, 0);
                        Beside(free[^1], SideBar, 0);
                    }

                foreach (ref readonly var c in Posts(r).AsSpan())
                {
                    if (c.Plumb && (c.From > right || c.To < left))
                        continue;
                    Beside(Along(c.Low, c.High, z).Y, c.Phi, 0);
                    foreach (var (s, length) in r.Legs)
                        if (Along(c.Low, c.High, z + r.Up * length / 2) is var q)
                            Beside(q.Y, c.Phi, q.X - s);
                }

                foreach (var c in Flats(r))
                {
                    Beside(c.A.Y, c.Phi, c.A.Z - z);
                    if (r.Legs.Length > 0)
                        Beside(c.A.Y, c.Phi, 0);
                }

                ys.Sort(); // da mais perto da grade para a mais longe; no empate, a que entrou antes
                foreach (var (_, _, y) in ys)
                {
                    if (Leaving(r, y, depth) + apart >= best.Cost)
                        break;
                    // A barra que barrou a posição anterior costuma barrar esta também: sozinha ela já diz que não serve, sem a conta inteira.
                    if (blocker is not null && Near(blocker, r) && Leaving(r, y, depth) + apart + Pair(r, blocker, r.At(y, depth)) >= best.Cost)
                        continue;
                    var cost = Cost(r, y, depth, near, best.Cost, nearby: (inLine, seats, furthest, apart));
                    if (cost < best.Cost - 1e-9)
                        best = (cost, y, depth, retreat);
                }
            }

            (bar.Y, bar.Depth) = (best.Y, best.Depth);
            r.Retreat(best.Retreat.Item1, best.Retreat.Item2);
            bar.Layer = Math.Max(0, (int)Math.Round((best.Depth - first) / bar.Pitch));
        }

        // Sair da grade custa pouco; descer na altura custa braço de alavanca, e recuar o gancho, ancoragem.
        static double Leaving(RunBar r, double y, double depth) => 10 * Math.Abs(y - r.IdealY) / Math.Max(r.Bar.High - r.Bar.Low, 0.01)
            + 1000 * Math.Max(0, depth - r.IdealDepth) + 100 * (r.Bar.RetreatFrom + r.Bar.RetreatTo);

        // nearby: as vizinhas de Place na ordem da largura, para somar só as que alcançam a posição (na faixa larga são centenas), e o Apart delas.
        double Cost(RunBar r, double y, double depth, List<RunBar> others, double limit = double.MaxValue, bool floor = false, (RunBar[] Bars, double[] Y, double Reach, double Apart)? nearby = null)
        {
            var cost = Leaving(r, y, depth) + (nearby?.Apart ?? 0);
            var at = r.At(y, depth);
            if (nearby is { } sorted)
            {
                var k = Array.BinarySearch(sorted.Y, at.Y - sorted.Reach);
                for (k = k < 0 ? ~k : k; k < sorted.Y.Length && sorted.Y[k] <= at.Y + sorted.Reach; k++)
                {
                    if (cost >= limit)
                        return cost;
                    cost += Pair(r, sorted.Bars[k], at);
                    if (cost >= limit)
                        blocker = sorted.Bars[k];
                }
            }
            else
            {
                foreach (var o in others)
                {
                    if (cost >= limit)
                        return cost;
                    if (o != r && Near(o, r))
                        cost += Apart(r, o, at.Z) + Pair(r, o, at);
                }
            }

            foreach (var c in Across(r))
            {
                if (cost >= limit)
                    return cost;
                var reach = (r.Bar.Phi + c.Phi) / 2 - 1e-4;
                if (at.Y < Math.Min(c.A.Y, c.B.Y) - reach || at.Y > Math.Max(c.A.Y, c.B.Y) + reach)
                    continue;
                var p = c.A + (c.B - c.A) * Math.Clamp((at.Y - c.A.Y) / (c.B.Y - c.A.Y), 0, 1);
                if (Math.Abs(p.Z - at.Z) < reach && p.X > r.S0 && p.X < r.S1)
                    cost += c.Hit;
                foreach (var (s, length) in r.Legs)
                    if (Math.Abs(p.X - s) < reach && p.Z > Math.Min(at.Z, at.Z + r.Up * length) && p.Z < Math.Max(at.Z, at.Z + r.Up * length))
                        cost += c.Hit;
            }

            foreach (var c in Flats(r))
            {
                var along = Math.Min(Math.Max(c.A.X, c.B.X), r.S1) - Math.Max(Math.Min(c.A.X, c.B.X), r.S0);
                if (along > 1e-6)
                    cost += Gap(Math.Sqrt((c.A.Y - at.Y) * (c.A.Y - at.Y) + (c.A.Z - at.Z) * (c.A.Z - at.Z)) - (r.Bar.Phi + c.Phi) / 2,
                        ClearNeed(r.Bar.Phi, c.Phi, vertical: false, aggregate), along, same: false);
                foreach (var (s, length) in r.Legs)
                    if (Crosses(s, at.Z, r.Up * length, Math.Min(c.A.X, c.B.X), Math.Max(c.A.X, c.B.X), c.A.Z) && Math.Abs(c.A.Y - at.Y) < (r.Bar.Phi + c.Phi) / 2 - 1e-4)
                        cost += Tight;
            }

            foreach (ref readonly var c in Posts(r).AsSpan())
            {
                if (at.Y < c.From || at.Y > c.To)
                    continue;
                if (cost >= limit)
                    return cost;
                var reach = (r.Bar.Phi + c.Phi) / 2;
                if (at.Z > c.Low.Z && at.Z < c.High.Z && Along(c.Low, c.High, at.Z) is var p && p.X > r.S0 && p.X < r.S1 && reach - Math.Abs(p.Y - at.Y) is > 1e-4 and var into)
                    cost += nudge && into < Nudge ? 3 * Tight * into / Nudge : 3 * Tight;
                foreach (var (s, length) in r.Legs)
                {
                    var (from, to) = (Math.Max(c.Low.Z, Math.Min(at.Z, at.Z + r.Up * length)), Math.Min(c.High.Z, Math.Max(at.Z, at.Z + r.Up * length)));
                    if (to - from <= 0)
                        continue;
                    var q = Along(c.Low, c.High, (from + to) / 2);
                    var clear = Math.Sqrt((q.X - s) * (q.X - s) + (q.Y - at.Y) * (q.Y - at.Y)) - reach;
                    if (clear < -1e-4)
                        cost += 3 * Tight;
                    else if (clear > Contact - 1e-4 && clear < ClearNeed(r.Bar.Phi, c.Phi, vertical: false, aggregate) - 5e-5)
                        cost += nearPost;
                }
            }

            // A lateral é uma reta só: conta também as outras pernas do caminho dela.
            if (Tall(r) && Shut(r, at.Y, others))
                cost += Tight;
            return floor || cost >= limit ? cost : cost + Short(r, y, depth, others);
        }

        // O par igual fica na mesma camada: uma sobre a outra, as duas saíam do canto, que ia para a barra avulsa. Só depende da altura de r.
        static double Apart(RunBar r, RunBar o, double z) => Math.Abs(o.Seat.Z - z) > 0.005 && SameRow(r, o) ? Leg : 0;

        // O que a barra o custa a r posta com o centro em at, no mais: lado a lado e pernas dos ganchos.
        double Pair(RunBar r, RunBar o, (double Y, double Z) at)
        {
            var cost = 0.0;
            var overlap = Math.Min(o.S1, r.S1) - Math.Max(o.S0, r.S0);
            var need = ClearNeed(r.Bar.Phi, o.Bar.Phi, vertical: false, aggregate);
            var reach = (r.Bar.Phi + o.Bar.Phi) / 2;
            var (dy, dz) = (o.Seat.Y - at.Y, o.Seat.Z - at.Z);
            if (Math.Abs(dy) >= reach + need)
                return cost; // longe na largura: nem lado a lado nem pelas pernas uma alcança a outra
            if (overlap > 1e-6)
            {
                var d = Math.Sqrt(dy * dy + dz * dz);
                cost += Gap(d - reach, Math.Abs(dz) > 0.7 * d ? ClearNeed(r.Bar.Phi, o.Bar.Phi, vertical: true, aggregate) : need, overlap, o.Bar.Member == r.Bar.Member, LongestLap * Math.Max(r.Bar.Phi, o.Bar.Phi));
            }

            // Pernas dos ganchos: uma ao lado da outra, ou no caminho da barra.
            foreach (var (s, length) in r.Legs)
            {
                foreach (var (os, other) in o.Legs)
                {
                    var along = Math.Min(Math.Max(at.Z, at.Z + r.Up * length), Math.Max(o.Seat.Z, o.Seat.Z + o.Up * other))
                        - Math.Max(Math.Min(at.Z, at.Z + r.Up * length), Math.Min(o.Seat.Z, o.Seat.Z + o.Up * other));
                    if (along > 1e-6)
                        cost += Gap(Math.Sqrt((s - os) * (s - os) + dy * dy) - reach, need, along, o.Bar.Member == r.Bar.Member);
                }

                if (Crosses(s, at.Z, r.Up * length, o.S0, o.S1, o.Seat.Z) && Math.Abs(dy) < reach - 1e-4)
                    cost += 3 * Tight;
            }

            foreach (var (os, other) in o.Legs)
                if (Crosses(os, o.Seat.Z, o.Up * other, r.S0, r.S1, at.Z) && Math.Abs(dy) < reach - 1e-4)
                    cost += 3 * Tight;
            return cost;
        }

        // Nenhum lugar sobra para a lateral de uma das faces.
        bool Shut(RunBar r, double own, List<RunBar> others)
        {
            static bool Blocks(double phi, double leg, double y) => Math.Abs(y - leg) < (phi + SideBar) / 2 - 5e-4;
            return sideways.Any(f => f.Any(y => Blocks(r.Bar.Phi, own, y)) && f.All(y => Blocks(r.Bar.Phi, own, y) || others.Any(o => o != r && Tall(o) && Blocks(o.Bar.Phi, o.Seat.Y, y))));
        }

        // Barra com perna que desce pelas alturas das laterais.
        static bool Tall(RunBar r) => r.Legs.Any(l => l.Length > 0.20);

        // Barras que desceram tanto que a armadura da viga, no braço que sobrou, já não cobre a pedida: vale mais que qualquer aperto ou choque de barras, que se vê e se corrige na montagem.
        double Short(RunBar r, double y, double depth, List<RunBar> others)
        {
            var cost = 0.0;
            foreach (var id in r.Bar.Spans)
            {
                if (!needs.TryGetValue((id, r.Bar.Bottom), out var need))
                    continue;
                var (area, moment) = (0.0, 0.0);
                void Count(BeamBar bar, double at)
                {
                    var a = Math.PI * bar.Phi * bar.Phi / 4;
                    area += a;
                    moment += a * (need.Height - at);
                }

                Count(r.Bar, depth);
                foreach (var o in others)
                    if (o != r && o.Bar.Bottom == r.Bar.Bottom && o.Bar.Spans.Contains(id))
                        Count(o.Bar, o.Bar.Depth);
                // Enquanto a face não está completa não há o que comparar.
                if (area >= need.Area - 1e-9 && moment < need.Moment - 1e-12)
                    cost += 20 * Tight * (1 + 200 * (need.Moment - moment) / need.Moment); // a busca sobe uma barra por vez: cada uma tem de compensar sozinha o choque que aceita
                if (area >= need.Area - 1e-9 && corner.ContainsKey((id, r.Bar.Bottom)))
                    cost += Corners(id, r, y, depth, others);
            }

            return cost;
        }

        // Cantos do estribo sem barra no vão da viga: a busca juntava as barras de um lado só para fugir de um cruzamento, e o canto
        // sem barra não arma o estribo nem a torção, que pede uma em cada vértice (18.3.4).
        double Corners(int id, RunBar r, double y, double depth, List<RunBar> others)
        {
            var (from, to) = extent[id];
            var (a, b) = corner[(id, r.Bar.Bottom)];
            var own = r.At(y, depth).Y;
            var cost = 0.0;
            for (var k = 1; k <= 5; k++)
            {
                var s = from + (to - from) * k / 6;
                // Distância da barra mais próxima a cada canto; sem barra nenhuma na seção, 1 m.
                var (offA, offB) = (double.PositiveInfinity, double.PositiveInfinity);
                foreach (var o in others)
                    if (o != r && o.Up == r.Up)
                        Seen(o, o.Bar.Depth, o.Seat.Y);
                Seen(r, depth, own);
                cost += Empty(offA);
                cost += Empty(offB);

                void Seen(RunBar o, double at, double where)
                {
                    if (o.S0 < s && o.S1 > s && at < o.IdealDepth + CornerReach)
                        (offA, offB) = (Math.Min(offA, Math.Abs(where - a)), Math.Min(offB, Math.Abs(where - b)));
                }

                double Empty(double off) => Corner / 5 * Math.Clamp(((double.IsInfinity(off) ? 1 : off) - Math.Min(CornerReach, 0.35 * Math.Abs(b - a))) / 0.02, 0, 4);
            }

            return cost;
        }

        // Folga entre duas barras lado a lado por um comprimento: encostada (traspasse) ou livre; no meio, custa.
        static double Gap(double clear, double need, double along, bool same, double lap = double.MaxValue) => clear switch
        {
            < -1e-4 => 10 * Tight,
            <= Contact - 1e-4 => same || along > lap ? 2 * Tight : 0,
            _ when clear < need - 5e-5 && along >= 0.1 - 1e-6 => Squeeze * (1 + (need - clear) / need), // a norma cobra esta (18.3.2.2); o cruzamento se afasta na montagem
            _ => 0,
        };

        static bool Crosses(double s, double z, double leg, double s0, double s1, double at) =>
            s > s0 + 1e-6 && s < s1 - 1e-6 && at > Math.Min(z, z + leg) + 1e-6 && at < Math.Max(z, z + leg) - 1e-6;

        static Vector3 Along(Vector3 low, Vector3 high, double z) => low + (high - low) * ((z - low.Z) / (high.Z - low.Z));
    }

    // Custo de um par abaixo da folga: acima de qualquer desvio da grade.
    private const double Tight = 100;

    // Barra abaixo da folga da norma: vale mais que qualquer cruzamento ou canto vazio.
    private const double Squeeze = 8 * Tight;

    // Canto do estribo sem barra em todo o vão, por barra da face e a cada 2 cm além de CornerReach, até onde a barra ainda está no
    // canto (a da viga passa por dentro da do pilar).
    private const double Corner = 100;
    private const double CornerReach = 0.035;

    // Barra que entra menos que isto na do pilar se afasta na montagem: não vale pôr o par igual fora dos cantos no vão inteiro.
    private const double Nudge = 0.006;

    // Perna deitada do topo do pilar no caminho da barra: é a mais fácil de afastar na montagem, então só desempata.
    private const double TopLeg = 5;

    // Bitola de referência da lateral de torção ao guardar passagem para ela.
    private const double SideBar = 0.008;

    // Perna do gancho perto demais da barra do pilar: vale mudar de lugar na largura, não apertar outra barra.
    private const double Leg = 50;

    // Emenda mais comprida, em φ: duas ancoragens retas de má aderência no C25. Além disso as barras correm em feixe, sem emendar nada.
    private const double LongestLap = 130;

    // Barras encostadas: até 2 mm entre faces (traspasse por contato).
    private const double Contact = 0.002;

    /// <summary>Espaçamento livre mínimo entre duas barras longitudinais (18.3.2.2), m.</summary>
    private static double ClearNeed(double phi, double other, bool vertical, double aggregate) =>
        Math.Max(Math.Max(0.02, Math.Max(phi, other)), (vertical ? 0.5 : 1.2) * aggregate);

    // Barras retas da viga (as do detalhamento, com as passagens pelos apoios), na grade de posições da corrida.
    private static List<BeamBar> StraightBars(StructuralModel model, Member m, ConcreteBeamDetail detail, IDesignForces forces)
    {
        var (b, c, t) = (detail.Width, detail.Cover, detail.Stirrups.Diameter);
        var list = new List<BeamBar>();
        var aggregate = AggregateOf(model, m);
        var (stock, lengthStep, _, _) = BarLengthsOf(model, m);
        var concrete = new ConcreteDesignParameters(Fck(m.Material) ?? 25);
        // Apoio intermediário (outra viga de concreto alinhada no nó): as barras que chegam a ele passam sem gancho e
        // entram ℓb no vizinho; o vizinho faz o mesmo, e a sobreposição de 2ℓb ≥ ℓ0t emenda as duas sobre o apoio
        // (18.3.2.4.1: contínuas ou emendadas sobre o apoio quando pode haver momento positivo, como com vento).
        // Em cima, a negativa do apoio é uma barra só, como no Eberick: a do vão de número menor segue pelo vizinho até onde
        // a barra dele iria (com o gancho de lá), e o vizinho não a repete. Pares de mesmo φ, na ordem das marcas.
        // Fica o traspasse sobre o apoio quando a barra do vizinho passa por outro apoio do outro lado (corrida de 3 vãos ou
        // mais) ou quando a barra única passaria da barra comercial do critério (12 m se vazio).
        var (neighbourStart, neighbourEnd) = (ContinuesAt(model, m, m.Start), ContinuesAt(model, m, m.End));
        var (continuesStart, continuesEnd) = (neighbourStart is not null, neighbourEnd is not null);
        var cross = CrossOffsets(model, m, forces);
        var passes = new Dictionary<bool, int>(); // vizinha de cada lado, para as barras únicas
        var through = new Dictionary<bool, (bool Owner, IReadOnlyList<(int Mine, int Theirs)> Pairs, IReadOnlyList<TopBar> Theirs)>();
        foreach (var (atStart, other) in new[] { (true, neighbourStart), (false, neighbourEnd) })
        {
            if (other is not { } oid || SavedBeamDetail(model, oid, forces) is not { } od)
                continue;
            var o = model.GetMember(oid);
            var node = atStart ? m.Start : m.End;
            var mine = TopThrough(model, m, detail, atStart);
            var theirs = TopThrough(model, o, od, o.Start == node);
            var owner = m.Id < oid;
            var (left, right) = owner ? (mine, theirs) : (theirs, mine);
            var pairs = new List<(int, int)>();
            var used = new bool[right.Count];
            for (var k = 0; k < left.Count; k++)
            {
                // A barra única não passa da barra comercial (com as pernas dos ganchos); se passa, fica o traspasse.
                var (hl, hr) = owner ? (detail.Height - 2 * detail.Cover, od.Height - 2 * od.Cover) : (od.Height - 2 * od.Cover, detail.Height - 2 * detail.Cover);
                var j = Enumerable.Range(0, right.Count).FirstOrDefault(j => !used[j] && right[j].Pairable && Math.Abs(right[j].Phi - left[k].Phi) < 1e-9
                    && left[k].Reach + right[j].Reach + (left[k].FarHook ? hl : 0) + (right[j].FarHook ? hr : 0) <= stock + 1e-9, -1);
                if (j < 0) continue;
                used[j] = true;
                pairs.Add(owner ? (k, j) : (j, k));
            }

            through[atStart] = (owner, pairs, theirs);
            passes[atStart] = oid;
        }

        // Quanto o gancho pode recuar: no pilar ou na viga que apoia, sem sair dele, a folga da conferência de ancoragem (a do pior dos dois lados);
        // em cima, na ponta sem momento (balanço), 10 cm; no apoio sem pilar nem viga, que não tem largura no modelo nem conferência, só
        // o passo de uma camada, para o gancho de dentro caber no de fora. A perna de cima só desce a mais (dentro do que a
        // conferência conta) quando o recuo passa do que sobrava com a perna de 8φ.
        (double Limit, double Spare, double Bed) Slack(Member at, ConcreteBeamDetail d, Node node, bool bottom)
        {
            var atStart = node == at.Start;
            var support = EndSupportOf(model, at, node, forces);
            var width = support.Width;
            var bed = support.Beam ? d.Height - d.Cover - d.Stirrups.Diameter : double.MaxValue;
            var inside = width > 0 ? Math.Max(0, width - 2 * d.Cover - d.Stirrups.Diameter - 0.016) : double.MaxValue;
            if (!bottom && ContinuesAt(model, at, node) is null && -d.Envelope[atStart ? 0 : ^1].MNegative < 0.02 * -d.Envelope.Min(p => p.MNegative))
                return (Math.Min(0.10, inside), double.MaxValue, bed);
            if (width <= 0)
                return (0.05, double.MaxValue, bed);
            var checks = d.Result.Checks.Where(k => k.Id == (bottom ? "ANCORAGEM_APOIO" : "ANCORAGEM_APOIO_SUPERIOR") && double.IsFinite(k.Provided)).ToList();
            if (checks.Count == 0)
                return (0, 0, bed);
            var anchored = Math.Max(0, checks.Min(k => k.Provided - k.Required));
            var phi = d.Top?.Diameter ?? 0.008;
            var room = d.Height - 2 * d.Cover - 2 * d.Stirrups.Diameter - phi / 2 - (support.Beam ? phi / 2 + cross.Top : 0)
                - d.Result.Bars.Where(o => !o.Bottom).Select(o => o.Bend).DefaultIfEmpty(BeamDetailing.MandrelDiameter(phi)).Max() / 2;
            return (Math.Min(anchored, inside), bottom ? double.MaxValue : Math.Max(0, anchored - Math.Max(0, room - 8 * phi)), bed);
        }

        // Onde a linha de vigas de mesma largura acaba a menos de ℓb do nó (vizinha curta antes de uma mais estreita ou do último
        // apoio), a barra que passa para como as da última viga: na face de fora do apoio dela, com o gancho dela.
        (double Reach, bool Hook, double Leg, double Bend, (double Limit, double Spare, double Bed) Slack)? RunEnd(bool atStart, bool bottom, double lb)
        {
            var (current, node, length) = (m, atStart ? m.Start : m.End, 0.0);
            while (ContinuesAt(model, current, node) is { } id)
            {
                current = model.GetMember(id);
                node = current.Start == node ? current.End : current.Start;
                length += current.Length;
                if (length - c >= lb)
                    return null;
            }

            if (SavedBeamDetail(model, current.Id, forces) is not { } last)
                return (length - c, false, 0, 0, (0, 0, double.MaxValue));
            var first = node == current.Start;
            // A última segue reta pela viga alinhada de outra seção: esta também.
            var past = EndSupportOf(model, current, node, forces) is var at && bottom ? at.PastBottom : at.PastTop;
            if (past > 0 && last.Result.Bars.Any(o => o.Bottom == bottom && (first ? !o.HookStart && o.Start < -1e-9 : !o.HookEnd && o.End > current.Length + 1e-9)))
                return length + past >= lb ? null : (length + past, false, 0, 0, (0, 0, double.MaxValue));
            var end = last.Result.Bars.Where(o => o.Bottom == bottom && (first ? o.HookStart : o.HookEnd))
                .Select(o => (Reach: first ? length - o.Start : length + o.End - current.Length, Leg: first ? o.LegStart : o.LegEnd, o.Bend)).ToList();
            if (end.Count == 0)
                return (length - c, false, 0, 0, (0, 0, double.MaxValue));
            var (reach, leg, bend) = end.MinBy(o => o.Reach);
            return reach < lb ? (reach, true, leg, bend, Slack(current, last, node, bottom)) : null;
        }

        // Posições na seção por face, olhando todas as marcas: cada camada tem n posições igualmente espaçadas (o maior
        // número de barras da face numa mesma seção, até o que cabe com o espaçamento livre de 18.3.2.2, pelo maior φ);
        // cada barra, na ordem das marcas, fica na primeira posição livre no trecho dela, cantos primeiro, camada 1
        // (junto à face) antes da 2. Assim duas marcas que se sobrepõem no comprimento nunca caem no mesmo lugar.
        // A grade de posições é a da corrida toda (vigas alinhadas de mesma largura e cobrimento): maior φ e maior número de
        // barras da face entre elas. É só o ponto de partida: Arrange tira daqui as que ficam juntas demais.
        var run = RunMembers(model, m).Select(id => SavedBeamDetail(model, id, forces))
            .Where(d => d is not null && Math.Abs(d.Width - b) < 1e-9 && Math.Abs(d.Cover - c) < 1e-9 && Math.Abs(d.Stirrups.Diameter - t) < 1e-9)
            .Select(d => d!).DefaultIfEmpty(detail).ToList();
        static int Most(IReadOnlyCollection<DetailedBar> face) =>
            face.SelectMany(bar => new[] { bar.Start, bar.End }).Select(x => face.Where(o => o.Start <= x + 1e-9 && o.End >= x - 1e-9).Sum(o => o.Quantity)).DefaultIfEmpty(0).Max();
        foreach (var face in detail.Result.Bars.GroupBy(bar => bar.Bottom))
        {
            var bottom = face.Key;
            var runFace = run.SelectMany(d => d.Result.Bars.Where(o => o.Bottom == bottom)).ToList();
            var phiMax = Math.Max(face.Max(bar => bar.Diameter), runFace.Select(o => o.Diameter).DefaultIfEmpty(0).Max());
            var gap = Math.Max(Math.Max(0.020, phiMax), 1.2 * aggregate);
            var vibrator = bottom ? 0 : detail.VibratorGap;
            var free = b - 2 * (c + t) - phiMax; // entre os eixos das barras dos cantos
            // Quantas cabem: n·φ + (n − 1)·folga ≤ largura livre entre estribos, como na BarChoice (verificação CAMADAS).
            var perLayer = Math.Max(2, BarChoice.PerLayer(free + phiMax, phiMax, aggregate, vibrator));
            var most = Math.Max(Most([.. face]), run.Select(d => Most(d.Result.Bars.Where(o => o.Bottom == bottom).ToList())).DefaultIfEmpty(0).Max());
            var taken = new List<(int Layer, int Slot, double From, double To)>();
            int SlotsIn(int layer) => Math.Max(1, Math.Min(perLayer, most - layer * perLayer));
            // Cantos primeiro e depois de fora para dentro: 0, n−1, 1, n−2, …
            static IEnumerable<int> Order(int n) => Enumerable.Range(0, n).Select(i => i % 2 == 0 ? i / 2 : n - 1 - i / 2);
            var (countStart, countEnd) = (0, 0);
            foreach (var bar in face)
            {
                var phi = bar.Diameter;
                // Da linha da barra à ponta da perna: raio da dobra + perna (8φ do gancho ou a que desce pelo pilar de extremidade).
                double Leg(double straight, double bend) => bend / 2 + phi / 2 + (straight > 0 ? straight : 8 * phi);
                var lb = Anchorage.Basic(phi, concrete, goodBond: bottom);
                var (passStart, passEnd) = (bar.HookStart && continuesStart, bar.HookEnd && continuesEnd);
                var (stopStart, stopEnd) = (passStart ? RunEnd(true, bottom, lb) : null, passEnd ? RunEnd(false, bottom, lb) : null);
                var (from, to) = (passStart ? -(stopStart?.Reach ?? lb) : bar.Start, passEnd ? m.Length + (stopEnd?.Reach ?? lb) : bar.End);
                for (var i = 0; i < bar.Quantity; i++)
                {
                    var (layer, slot) = (0, 0);
                    for (; ; layer++)
                    {
                        var n = SlotsIn(layer);
                        var open = Order(n).Where(k => !taken.Any(o => o.Layer == layer && o.Slot == k && o.From < to - 1e-9 && o.To > from + 1e-9)).ToList();
                        if (open.Count > 0)
                        {
                            slot = open[0];
                            break;
                        }
                    }

                    taken.Add((layer, slot, from, to));
                    // Negativa única sobre o apoio: estende (dono) ou deixa de desenhar (vizinho de número maior).
                    var (barFrom, barTo, hookFrom, hookTo, skip) = (from, to, passStart ? stopStart?.Hook ?? false : bar.HookStart, passEnd ? stopEnd?.Hook ?? false : bar.HookEnd, false);
                    var spans = new List<int> { m.Id };
                    var (slackFrom, slackTo) = (stopStart?.Slack ?? Slack(m, detail, m.Start, bottom), stopEnd?.Slack ?? Slack(m, detail, m.End, bottom));
                    // Uma barra tem um pino só: o maior das pontas dela, também o da ponta que fica noutra viga.
                    var bend = Math.Max(bar.Bend, Math.Max(stopStart?.Bend ?? 0, stopEnd?.Bend ?? 0));
                    var (straightFrom, straightTo) = (stopStart?.Leg ?? bar.LegStart, stopEnd?.Leg ?? bar.LegEnd);
                    foreach (var (atStart, pass) in new[] { (true, passStart), (false, passEnd) })
                    {
                        if (bottom || !pass || !through.TryGetValue(atStart, out var shared))
                            continue;
                        var k = atStart ? countStart++ : countEnd++;
                        var pair = shared.Pairs.FirstOrDefault(p => p.Mine == k, (Mine: -1, Theirs: -1));
                        if (pair.Mine < 0)
                            continue;
                        if (!shared.Owner)
                        {
                            skip = true;
                            continue;
                        }

                        var far = shared.Theirs[pair.Theirs];
                        var o = model.GetMember(passes[atStart]);
                        spans.Add(o.Id);
                        var slack = Slack(o, SavedBeamDetail(model, o.Id, forces)!, o.Start == (atStart ? m.Start : m.End) ? o.End : o.Start, bottom);
                        (slackFrom, slackTo) = atStart ? (slack, slackTo) : (slackFrom, slack);
                        bend = Math.Max(bend, far.Bend);
                        if (atStart)
                            (barFrom, hookFrom, straightFrom) = (-far.Reach, far.FarHook, far.FarLeg);
                        else
                            (barTo, hookTo, straightTo) = (m.Length + far.Reach, far.FarHook, far.FarLeg);
                    }

                    if (skip)
                        continue;
                    var (legFrom, legTo) = (Leg(straightFrom, bend), Leg(straightTo, bend));
                    var lowest = barFrom < 0 && (neighbourStart ?? ContinuesAt(model, m, m.Start, anyWidth: true)) is { } ns ? c - model.GetMember(ns).Length : c;
                    var highest = m.Length - c + (barTo > m.Length && (neighbourEnd ?? ContinuesAt(model, m, m.End, anyWidth: true)) is { } ne ? model.GetMember(ne).Length : 0);
                    // Comprimento em múltiplo do critério: a ponta livre (sem gancho) se estende, sem sair da viga em que termina
                    // nem passar da barra comercial. Barra com gancho nas duas pontas fica como está: a medida é a da gaiola.
                    if (lengthStep > 0)
                    {
                        var exact = barTo - barFrom + (hookFrom ? legFrom : 0) + (hookTo ? legTo : 0);
                        var more = Math.Ceiling(exact / lengthStep - 1e-6) * lengthStep - exact;
                        if (exact + more <= stock + 1e-9)
                        {
                            if (!hookTo && barTo + more <= highest + 1e-9)
                                barTo += more;
                            else if (!hookFrom && barFrom - more >= lowest - 1e-9)
                                barFrom -= more;
                        }
                    }

                    var n0 = SlotsIn(layer);
                    var y = c + t + phiMax / 2 + BarChoice.Place(slot, n0, free, phiMax, vibrator);
                    var depth = c + t + phi / 2 + layer * (phiMax + gap) + (bottom ? cross.Bottom : cross.Top);
                    list.Add(new BeamBar(m, bar.Mark, phi, bottom, barFrom, barTo, hookFrom, hookTo, legFrom, legTo)
                        { Layer = layer, Pitch = phiMax + gap, Y = y, Depth = depth, Low = c + t + phi / 2, High = b - c - t - phi / 2,
                            SlackFrom = slackFrom, SlackTo = slackTo, Free = (barFrom - lowest, highest - barTo), Spans = spans, Bend = bend });
                }
            }
        }

        return list;
    }
}
