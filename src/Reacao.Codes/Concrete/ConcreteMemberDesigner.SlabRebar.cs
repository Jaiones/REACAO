using Reacao.Codes.Concrete.Detailing;
using Reacao.Core.Model;

namespace Reacao.Codes.Concrete;

/// <summary>Momentos fletores de cálculo da laje num ponto (centro de uma casca), kN·m/m, nos eixos da placa: o mínimo
/// (mais negativo) da envoltória das combinações últimas.</summary>
/// <param name="Vx">Maior cortante na direção x da placa, em módulo, kN/m, só na maciça: dá a força da barra de baixo a ancorar no apoio.</param>
/// <param name="Vy">O mesmo na direção y.</param>
public sealed record SlabMoment(Vector3 Point, double Mx, double My, double Vx = 0, double Vy = 0);

public sealed partial class ConcreteMemberDesigner
{
    /// <summary>
    /// Barras da laje para o Revit, nos eixos locais da placa (x = <see cref="Plate.LocalAxisX"/> projetado no plano, ou
    /// o X global projetado; z = normal do contorno), como conjuntos.
    /// <list type="bullet">
    /// <item>Inferiores no retângulo que envolve o contorno, 4 cm além dele (eixo dos apoios, 20.1), x por baixo da y. Se da face da
    /// viga até ali a barra reta não ancora (9.4.2.5), segue até a face de fora dela; se ainda falta, ou com
    /// <see cref="ConcreteCriteria.SlabBottomHooks"/>, dobra em gancho.</item>
    /// <item>Negativos sobre os apoios (superior x nas bordas paralelas a y, superior y nas paralelas a x): na borda
    /// comum com outra laje no mesmo plano, avançam <see cref="ConcreteCriteria.SlabNegativeReach"/> do maior lx das duas para cada lado
    /// (só a laje de menor número os gera); na borda sem continuidade, <see cref="ConcreteCriteria.SlabEdgeReach"/>·lx para dentro, com
    /// gancho de 90° para baixo no apoio. As pontas que acabam na laje maciça também descem até o cobrimento de baixo (Carvalho
    /// e Figueiredo Filho, fig. 7.19): a perna apoia a barra na altura certa; na nervurada e na de vigota, em que elas ficam na capa, param retas.</item>
    /// <item>Aberturas (pelo retângulo de cada uma): as barras que passam por ela são cortadas a um cobrimento da borda,
    /// e a área cortada volta como reforço no contorno (13.2.5): metade de cada lado, barras paralelas encostadas na
    /// abertura, com ℓb (9.4.2.4) além de cada canto.</item>
    /// </list>
    /// Na pré-laje, a barra de baixo que cruza as juntas corre sobre as placas, e as pernas param na face de cima delas.
    /// Na maciça, a borda livre e cada lado da abertura levam o U da Figura 20.1 (20.2): "N6", com o φ e o passo da malha de baixo que chega
    /// ali e pernas de máx(2h; ℓb), e "N7", a barra ao longo da borda por dentro do U em cima (e embaixo, onde a malha não a tem).
    /// Barra mais longa que a comercial sai em trechos emendados ("NT" é a armadura transversal da emenda, 9.5.2.4).
    /// Com <paramref name="moments"/>, cada negativo vai além do ponto em que o momento negativo zera, deslocado de
    /// a_ℓ = 1,5d (19.4.1 e 18.3.2.3.1) e mais ℓb,nec mínimo (9.4.2.5), com as regras práticas acima como mínimo.
    /// Cada marca tem um só φ e um só comprimento: conjuntos diferentes da mesma posição saem como "N1-2", "N1-3"...
    /// shortcut: contorno e aberturas pelos retângulos envolventes; o ponto de momento nulo sai dos centros das cascas
    /// (interpolação entre a última negativa e a primeira positiva), não de cada faixa.
    /// </summary>
    /// <param name="neighbours">Armadura exigida das outras lajes (como <paramref name="required"/>), para a borda comum sair
    /// com a maior das duas: sem ela, a laje que não sabe a da vizinha gera o negativo comum com a própria.</param>
    public static MemberRebars? SlabRebars(StructuralModel model, int plateId, (double BottomX, double BottomY, double TopX, double TopY)? required = null,
        IReadOnlyList<SlabMoment>? moments = null, IReadOnlyDictionary<int, (double BottomX, double BottomY, double TopX, double TopY)>? neighbours = null)
    {
        if (model.Plates.FirstOrDefault(p => p.Id == plateId) is not { Kind: PlateKind.Slab } plate || !IsConcrete(plate.Material))
            return null;
        var criteria = ConcreteCriteria.ForSlab(model, plate);
        var cover = criteria.NominalCover(ConcreteKind.Reinforced, CoverElement.Slab);

        var frame = Frame(plate);
        var (origin, ex, ey, ez) = frame;
        Vector3 G(double x, double y, double z) => origin + ex * x + ey * y + ez * z;
        var rect = Rect(frame, plate.Outline);
        var lx = Math.Min(rect.X1 - rect.X0, rect.Y1 - rect.Y0);
        var openings = (plate.Openings ?? []).Select(o => Rect(frame, o)).ToList();
        var h = plate.Thickness;
        // Até onde desce a perna do negativo: o cobrimento de baixo ou, na pré-laje, a face de cima da placa pronta.
        double Floor(Plate p) => Math.Max(cover, p.PlankThickness);
        var (bx, by, tx, ty) = SlabLayers(model, plateId, required);
        var lb = Fck(plate.Material) is { } fck ? new ConcreteDesignParameters(fck) : null;
        var list = new List<RebarPlacement>();

        // Malha numa direção: barra k em across = a0 + k·s, de "from" a "to"; cortada nas aberturas e agrupada em
        // conjuntos de barras seguidas com os mesmos trechos.
        // Borda do retângulo com apoio: viga de concreto ao longo dela, parede embaixo, apoio ou outra laje do mesmo plano
        // (continuidade). Na borda livre a barra para no cobrimento em vez de entrar no apoio que não existe.
        var others0 = model.Plates.Where(p => p.Id != plate.Id && p.Kind == PlateKind.Slab
            && p.Outline.All(q => Math.Abs(Vector3.Dot(q - origin, ez)) < 1e-3)).Select(p => Rect(frame, p.Outline)).ToList();
        bool Held(bool alongX, double line, bool slabs = true)
        {
            const double tol = 0.02;
            var (s0, s1) = alongX ? (rect.Y0, rect.Y1) : (rect.X0, rect.X1); // trecho da borda (perpendicular à barra)
            double Across((double X, double Y) q) => alongX ? q.X : q.Y;
            double Along((double X, double Y) q) => alongX ? q.Y : q.X;
            // Mais da metade da borda com viga ou laje vizinha, somando os trechos: a borda da escada do prédio de Paiva tem três
            // vigas seguidas e uma laje em parte, nenhuma com a metade sozinha, e saía como borda livre, sem negativo.
            double Overlap(double a, double b) => Math.Max(0, Math.Min(s1, Math.Max(a, b)) - Math.Max(s0, Math.Min(a, b)));
            var covered = model.Members.Where(m => IsConcrete(m.Material) && model.EffectiveDesign(m).Role != MemberRole.Column)
                .Select(m => (m, a: Local(frame, m.StartPoint), b: Local(frame, m.EndPoint), reach: (WebOf(m)?.B ?? 0.2) / 2 + tol))
                .Where(x => Math.Abs(Vector3.Dot(x.m.StartPoint - origin, ez)) < 1.0 && Math.Abs(Across(x.a) - line) <= x.reach && Math.Abs(Across(x.b) - line) <= x.reach)
                .Sum(x => Overlap(Along(x.a), Along(x.b)));
            if (slabs)
                covered += others0.Where(o => alongX ? Math.Abs(o.X1 - line) < tol || Math.Abs(o.X0 - line) < tol : Math.Abs(o.Y1 - line) < tol || Math.Abs(o.Y0 - line) < tol)
                    .Sum(o => alongX ? Overlap(o.Y0, o.Y1) : Overlap(o.X0, o.X1));
            if (covered > 0.5 * (s1 - s0))
                return true;
            if (model.Supports.Any(su => Math.Abs(Vector3.Dot(new Vector3(su.Node.X, su.Node.Y, su.Node.Z) - origin, ez)) < 1.0 && Math.Abs(Across(Local(frame, new Vector3(su.Node.X, su.Node.Y, su.Node.Z))) - line) <= tol))
                return true;
            return WallBelowLine(model, frame, alongX, line, s0, s1);
        }

        // Quanto a barra passa da borda apoiada: os 4 cm de praxe, mas sem outra laje do outro lado a ponta fica a um
        // cobrimento da face de fora da viga mais estreita da borda (viga de 12 cm na borda da escada: a ponta a 4 cm do eixo
        // ficava com 2 cm de cobrimento).
        double Beyond(bool alongX, double line, double extension) =>
            Continues(alongX, line) || EdgeBeam(alongX, line) is not { } b ? extension : Math.Min(extension, Math.Max(b / 2 - cover, 0));

        bool Continues(bool alongX, double line)
        {
            const double tol = 0.02;
            return others0.Any(o => alongX ? Math.Abs(o.X1 - line) < tol || Math.Abs(o.X0 - line) < tol : Math.Abs(o.Y1 - line) < tol || Math.Abs(o.Y0 - line) < tol);
        }

        // Largura da viga mais estreita ao longo da borda; nula sem viga.
        double? EdgeBeam(bool alongX, double line)
        {
            const double tol = 0.02;
            double Across((double X, double Y) q) => alongX ? q.X : q.Y;
            var widths = model.Members.Where(m => IsConcrete(m.Material) && model.EffectiveDesign(m).Role != MemberRole.Column
                    && Math.Abs(Vector3.Dot(m.StartPoint - origin, ez)) < 1.0 && WebOf(m) is var w && w is not null
                    && Math.Abs(Across(Local(frame, m.StartPoint)) - line) <= w.Value.B / 2 + tol && Math.Abs(Across(Local(frame, m.EndPoint)) - line) <= w.Value.B / 2 + tol)
                .Select(m => WebOf(m)!.Value.B).ToList();
            return widths.Count == 0 ? null : widths.Min();
        }

        // Maior cortante por metro na fileira de cascas junto da borda, na média de 4d ao longo dela (a mesma largura da região maciça da
        // nervurada), fora da largura da viga; 0 sem resultados.
        double EdgeShear(bool alongX, double line, double face, double d)
        {
            var near = (moments ?? []).Where(m => Math.Abs(Vector3.Dot(m.Point - origin, ez)) < Math.Max(h, 1e-3)).Select(m => (P: Local(frame, m.Point), V: alongX ? m.Vx : m.Vy))
                .Where(m => m.P.X > rect.X0 && m.P.X < rect.X1 && m.P.Y > rect.Y0 && m.P.Y < rect.Y1)
                .Select(m => (T: Math.Abs((alongX ? m.P.X : m.P.Y) - line), S: alongX ? m.P.Y : m.P.X, m.V)).Where(m => m.T > face && m.V > 0).ToList();
            if (near.Count == 0)
                return 0;
            var first = near.Min(m => m.T) + 1e-3;
            var row = near.Where(m => m.T <= first).ToList();
            return row.Max(m => row.Where(o => Math.Abs(o.S - m.S) <= 2 * d).Average(o => o.V));
        }

        // Ponta da barra de baixo no apoio: quanto passa do eixo e se dobra. A ancorar da face de dentro, FSd = (aℓ/d)·V com aℓ = 1,5d
        // (18.3.2.4-b e 18.3.2.3.1, como nas vigas). V é no mínimo a do momento da própria armadura na faixa biengastada com carga
        // uniforme, V = 12·M/ℓ (a biapoiada dá 4 e a engastada numa ponta 8,9): As,calc/As,ef = 1,5·12·0,9·d/ℓ. A cortante das cascas junto
        // da borda manda quando passa disso (força ou parede perto do apoio). No apoio com laje dos dois lados bastam 10φ (18.3.2.4.1).
        (double Beyond, bool Hook) Support(bool alongX, double line, SlabLayer layer, double extension)
        {
            var (phi, usual) = (layer.Diameter, Beyond(alongX, line, extension));
            if (EdgeBeam(alongX, line) is not { } b)
                return (usual, criteria.SlabBottomHooks && !Continues(alongX, line));
            if (Continues(alongX, line))
                return (Math.Max(usual, 10 * phi - b / 2), false);
            var span = alongX ? rect.X1 - rect.X0 : rect.Y1 - rect.Y0;
            var d = h - cover - phi / 2;
            var ratio = Math.Max(16.2 * d / span, 1.5 * EdgeShear(alongX, line, b / 2, d) / (Math.PI * phi * phi / 4 / layer.Spacing * Nbr6118.Fyd(500_000)));
            var need = lb is null ? Math.Max(10 * phi, 0.10) : Anchorage.Necessary(phi, lb, Math.Min(1, ratio), 1);
            var outer = b / 2 - cover;
            return criteria.SlabBottomHooks || need > b / 2 + outer + 1e-9 ? (outer - phi / 2, true) : (Math.Max(usual, need - b / 2), false);
        }

        // Laje sem viga, parede ou apoio em nenhuma borda (só placas no modelo): fica a regra dos 4 cm em todas as bordas.
        var anyHeld = Held(true, rect.X0, false) || Held(true, rect.X1, false) || Held(false, rect.Y0, false) || Held(false, rect.Y1, false);

        // Bordas livres e aberturas da maciça (20.2 e Figura 20.1). Laje lisa sobre pilares não tem borda apoiada, mas tem borda livre.
        var flat = !anyHeld && model.Members.Any(m => IsConcrete(m.Material));
        var looped = plate.System is null or { Type: SlabType.Solid } && new[] { bx, by, tx, ty }.Any(l => l is not null);
        bool FreeEdge(bool alongX, double line) => (anyHeld || flat) && !Held(alongX, line);
        // O φ e o passo da malha de baixo que chega à borda; sem ela, a mínima de distribuição.
        SlabLayer? LoopLayer(bool alongX) => !looped ? null : (alongX ? bx : by) ?? ChooseLayer(criteria, SecondaryMinimum, h, main: false);
        var (loopX, loopY) = (LoopLayer(true), LoopLayer(false));
        // O U ocupa um φ junto da borda: a barra paralela a ela entra para dentro dele.
        double LoopRoom(bool alongX, double line) => FreeEdge(alongX, line) ? (alongX ? loopX : loopY)?.Diameter ?? 0 : 0;

        // Gancho para cima na ponta da barra de baixo (9.4.2.3): 90° com 8φ retos se cabe na laje; na fina, semicircular com 2φ,
        // inclinado para side quando nem ele cabe em pé.
        IEnumerable<Vector3> Upturn(Vector3 end, Vector3 inward, Vector3 side, double phi, double z) =>
            HookPoints(end, inward, side, ez, phi, h - 2 * cover - phi - (z - (cover + phi / 2 - h / 2)));

        void Mesh(string mark, SlabLayer? layer, bool alongX, double z, double extension, bool bottomBars = false)
        {
            if (layer is null) return;
            var (lo, hi) = alongX ? (rect.X0, rect.X1) : (rect.Y0, rect.Y1);
            (double Beyond, bool Hook) End(double line) => !anyHeld ? (flat && !Held(alongX, line) ? -cover : extension, bottomBars && criteria.SlabBottomHooks && !Continues(alongX, line))
                : !Held(alongX, line) ? (-cover, false) : bottomBars ? Support(alongX, line, layer, extension) : (Beyond(alongX, line, extension), false);
            var ((e0, hook0), (e1, hook1)) = (End(lo), End(hi));
            var (from, to, a0, a1) = alongX ? (rect.X0 - e0, rect.X1 + e1, rect.Y0, rect.Y1) : (rect.Y0 - e0, rect.Y1 + e1, rect.X0, rect.X1);
            // A primeira e a última barra com a face, e não o eixo, a um cobrimento da borda (7.4.7.2).
            var edge = cover + layer.Diameter / 2;
            var (room0, room1) = (LoopRoom(!alongX, a0), LoopRoom(!alongX, a1));
            var count = (int)Math.Floor((a1 - a0 - 2 * edge - room0 - room1) / layer.Spacing + 1e-9) + 1;
            var cut = new int[openings.Count];
            var groups = new List<(int First, int Count, List<(double From, double To)> Pieces)>();
            for (var k = 0; k < count; k++)
            {
                var a = a0 + edge + room0 + k * layer.Spacing;
                var pieces = new List<(double From, double To)> { (from, to) };
                foreach (var (o, n) in openings.Select((o, n) => (o, n)))
                {
                    var (oa0, oa1, of0, of1) = alongX ? (o.Y0, o.Y1, o.X0, o.X1) : (o.X0, o.X1, o.Y0, o.Y1);
                    if (a < oa0 - 1e-9 || a > oa1 + 1e-9) continue;
                    cut[n]++;
                    pieces = [.. pieces.SelectMany(p => new[] { (p.From, Math.Min(p.To, of0 - cover)), (Math.Max(p.From, of1 + cover), p.To) })
                        .Where(p => p.Item2 - p.Item1 > 2 * cover)];
                }

                if (groups.Count > 0 && groups[^1].First + groups[^1].Count == k && groups[^1].Pieces.SequenceEqual(pieces))
                    groups[^1] = (groups[^1].First, groups[^1].Count + 1, groups[^1].Pieces);
                else
                    groups.Add((k, 1, pieces));
            }

            foreach (var (first, n, pieces) in groups)
            {
                var a = a0 + edge + room0 + first * layer.Spacing;
                foreach (var (f, t) in pieces)
                {
                    var (bar, u) = (Bar(mark, layer.Diameter, alongX, f, t, a, z, n, layer.Spacing), alongX ? ex : ey);
                    list.Add(bar with
                    {
                        Points = [.. hook0 && f == from ? Upturn(bar.Points[0], u, bar.Direction, layer.Diameter, z).Reverse() : [], .. bar.Points,
                            .. hook1 && t == to ? Upturn(bar.Points[1], u * -1, bar.Direction, layer.Diameter, z) : []],
                    });
                }
            }

            // Reforço no contorno da abertura: a área cortada, metade de cada lado, encostada na abertura.
            foreach (var (o, n) in openings.Select((o, n) => (o, n)).Where(x => cut[x.n] > 0))
            {
                var (oa0, oa1, of0, of1) = alongX ? (o.Y0, o.Y1, o.X0, o.X1) : (o.X0, o.X1, o.Y0, o.Y1);
                var phi = layer.Diameter;
                var perSide = (int)Math.Ceiling(cut[n] / 2.0);
                var anchor = lb is null ? 40 * phi : Anchorage.Basic(phi, lb);
                var (f, t) = (Math.Max(from, of0 - anchor), Math.Min(to, of1 + anchor));
                var gap = Math.Max(0.02, phi) + phi;
                var loop = (alongX ? loopY : loopX)?.Diameter ?? 0; // por dentro do U da abertura
                list.Add(Bar(mark + "R", phi, alongX, f, t, oa0 - edge - loop - (perSide - 1) * gap, z, perSide, gap));
                list.Add(Bar(mark + "R", phi, alongX, f, t, oa1 + edge + loop, z, perSide, gap));
            }
        }

        RebarPlacement Bar(string mark, double phi, bool alongX, double from, double to, double across, double z, int count, double spacing)
        {
            IReadOnlyList<Vector3> points = alongX ? [G(from, across, z), G(to, across, z)] : [G(across, from, z), G(across, to, z)];
            return new RebarPlacement(mark, RebarKind.Longitudinal, phi, points, 0, 0, BeamDetailing.MandrelDiameter(phi), count, spacing,
                alongX ? ey : ex);
        }

        var bottom = -h / 2 + cover;
        // Na pré-laje a barra ao longo das placas vem dentro delas, e a que cruza as juntas fica na obra, apoiada na face de cima.
        var onPlank = -h / 2 + plate.PlankThickness;
        Mesh("N1", bx, true, (plate.PlanksAlongX == false ? onPlank : bottom) + (bx?.Diameter ?? 0) / 2, SlabDetailing.SupportExtension, true);
        Mesh("N2", by, false, plate.PlanksAlongX switch { true => onPlank, false => bottom, _ => bottom + (bx?.Diameter ?? 0) } + (by?.Diameter ?? 0) / 2,
            SlabDetailing.SupportExtension, true);

        // Negativos por borda do contorno.
        var top = h / 2 - cover;
        var center = (X: (rect.X0 + rect.X1) / 2, Y: (rect.Y0 + rect.Y1) / 2);
        var outline = plate.Outline.Select(p => Local(frame, p)).ToList();
        var samples = (moments ?? []).Where(m => Math.Abs(Vector3.Dot(m.Point - origin, ez)) < Math.Max(h, 1e-3))
            .Select(m => (P: Local(frame, m.Point), m.Mx, m.My)).ToList();

        // Distância da borda até onde o negativo precisa ir pelo diagrama, para o lado "side" (+1 ou −1); 0 sem momento negativo.
        // Só os centros dentro das lajes do lado olhado (esta e a vizinha da borda): sem momentos na vizinha (nervurada, que
        // não sai em SlabChecks.Moments), o diagrama pulava para a sacada do outro lado do prédio, também negativa, e o
        // negativo atravessava a vizinha inteira (L1 do prédio de Paiva, 9,29 m).
        // Por faixa de casca ao longo da borda: a barra na posição s leva o maior alcance das duas faixas em volta dela. Antes o menor
        // momento de todas as faixas a cada distância valia para a borda inteira, e o pico junto a um pilar esticava todas as barras.
        Func<double, double> Diagram(bool parallelToY, double line, double s0, double s1, double side, double phi, params (double X0, double X1, double Y0, double Y1)[] within)
        {
            bool Inside((double X, double Y) q) => within.Any(r => q.X >= r.X0 - 1e-6 && q.X <= r.X1 + 1e-6 && q.Y >= r.Y0 - 1e-6 && q.Y <= r.Y1 + 1e-6);
            var d = h - cover - phi / 2;
            var beyond = 1.5 * d + (lb is null ? Math.Max(10 * phi, 0.10) : Anchorage.Necessary(phi, lb, 0, 1));
            var strips = samples.Where(x => Inside(x.P)).Select(x => (T: side * ((parallelToY ? x.P.X : x.P.Y) - line), S: parallelToY ? x.P.Y : x.P.X, M: parallelToY ? x.Mx : x.My))
                .Where(x => x.T > 0 && x.S >= s0 - 1e-9 && x.S <= s1 + 1e-9)
                .GroupBy(x => Math.Floor((x.S - s0) / 0.5 + 1e-6)).Select(g => (S: g.Average(x => x.S), Reach: Zero([.. g]) is > 0 and var zero ? zero + beyond : 0)).OrderBy(x => x.S).ToList();
            return at => strips.Count == 0 ? 0 : Math.Max(strips.LastOrDefault(x => x.S <= at, strips[0]).Reach, strips.FirstOrDefault(x => x.S >= at, strips[^1]).Reach);

            static double Zero(List<(double T, double S, double M)> strip)
            {
                var pts = strip.GroupBy(x => Math.Round(x.T, 3)).Select(g => (T: g.Key, M: g.Min(x => x.M))).OrderBy(x => x.T).ToList();
                // Só a zona negativa que começa no apoio: do ponto mais perto da borda até o primeiro momento ≥ 0.
                var run = pts.TakeWhile(x => x.M < 0).ToList();
                if (run.Count == 0) return 0;
                var last = run[^1];
                var next = pts.Skip(run.Count).FirstOrDefault();
                return next.T > 0 ? last.T + (next.T - last.T) * -last.M / (next.M - last.M) : last.T;
            }
        }

        // As n barras de uma borda em conjuntos seguidos: as que ficam na regra prática (low, high) e as que o diagrama manda ir além,
        // com o maior alcance do conjunto. Menos de 1 m de barras curtas entre duas longas vira longa.
        static IEnumerable<(double At, int Count, double Low, double High)> Lengths(double first, int n, double spacing, double low, double high, Func<double, double> needLow, Func<double, double> needHigh)
        {
            var bars = Enumerable.Range(0, Math.Max(n, 1)).Select(k => (At: first + k * spacing, Low: Math.Max(low, needLow(first + k * spacing)), High: Math.Max(high, needHigh(first + k * spacing)))).ToList();
            var isLong = bars.Select(b => b.Low > low + 1e-9 || b.High > high + 1e-9).ToList();
            for (var i = 0; i < isLong.Count; i++)
            {
                var end = isLong.IndexOf(true, i);
                if (isLong[i] || i == 0 || end < 0 || (end - i) * spacing >= 1)
                    continue;
                for (var k = i; k < end; k++)
                    isLong[k] = isLong[k - 1];
            }

            for (var i = 0; i < bars.Count;)
            {
                var end = isLong.IndexOf(!isLong[i], i) is >= 0 and var change ? change : bars.Count;
                var run = bars.GetRange(i, end - i);
                yield return (run[0].At, n <= 0 ? n : run.Count, run.Max(b => b.Low), run.Max(b => b.High));
                i = end;
            }
        }

        var others = model.Plates.Where(p => p.Id != plate.Id && p.Kind == PlateKind.Slab && IsConcrete(p.Material)
            && p.Outline.All(q => Math.Abs(Vector3.Dot(q - origin, ez)) < 1e-3)).ToList();
        for (var e = 0; e < outline.Count; e++)
        {
            var (p, q) = (outline[e], outline[(e + 1) % outline.Count]);
            var parallelToY = Math.Abs(q.Y - p.Y) > Math.Abs(q.X - p.X);
            var layer = parallelToY ? tx : ty;
            if (layer is null) continue;
            var phi = layer.Diameter;
            var z = parallelToY ? top - phi / 2 : top - (tx?.Diameter ?? 0) - phi / 2;
            // Posição da borda (x da borda paralela a y, ou y) e trecho ao longo dela.
            var (line, s0, s1) = parallelToY ? ((p.X + q.X) / 2, Math.Min(p.Y, q.Y), Math.Max(p.Y, q.Y)) : ((p.Y + q.Y) / 2, Math.Min(p.X, q.X), Math.Max(p.X, q.X));
            var inward = (parallelToY ? center.X : center.Y) > line ? 1.0 : -1.0;

            // Lajes vizinhas com borda colinear que se sobrepõem a esta; o resto da borda segue como borda sem continuidade.
            // Antes só a primeira vizinha contava e o resto da borda ficava sem negativo: a nervurada do prédio de Paiva junto
            // à escada (y 9,84) tinha a maciça L5 em 2,9 dos 8 m da borda e ficava só com a malha φ5 c/33 no resto.
            var neighbors = others.Select(o => (Plate: o, Overlap: Overlap(frame, o, parallelToY, line, s0, s1))).Where(x => x.Overlap is not null)
                .Select(x => (x.Plate, Overlap: x.Overlap!.Value)).OrderBy(x => x.Overlap.Item1).ToList();
            foreach (var (other, (o0, o1)) in neighbors)
            {
                // O negativo comum sai com a maior armadura de cima das duas lajes (a sacada pede mais que a vizinha): gera a
                // de maior As por metro, no empate a de menor número. Sem a armadura da vizinha (não gravada nem dada em
                // neighbours), esta gera também com a sua, a favor da segurança. Antes gerava sempre a de menor número,
                // com a armadura dela: a sacada L3 do prédio de Paiva pedia 5,13 cm²/m e saía com 1,96.
                static double PerMeter(SlabLayer? l) => l is null ? 0 : Math.PI * l.Diameter * l.Diameter / 4 / l.Spacing;
                var theirs = SlabLayers(model, other.Id, neighbours is not null && neighbours.TryGetValue(other.Id, out var nr) ? nr : null);
                var theirLayer = parallelToY ? theirs.TopX : theirs.TopY;
                if (theirLayer is not null && (PerMeter(theirLayer) > PerMeter(layer) + 1e-12 || Math.Abs(PerMeter(theirLayer) - PerMeter(layer)) <= 1e-12 && other.Id < plate.Id))
                    continue;
                var otherRect = Rect(Frame(plate), other.Outline);
                var reach = criteria.SlabNegativeReach * Math.Max(lx, Math.Min(otherRect.X1 - otherRect.X0, otherRect.Y1 - otherRect.Y0));
                var n = (int)Math.Floor((o1 - o0 - 2 * cover - phi) / layer.Spacing + 1e-9) + 1;
                // O negativo não passa da borda de fora das duas lajes: além dela pode não haver laje (vazio entre sacadas).
                var (lo, hi) = parallelToY
                    ? (Math.Min(rect.X0, otherRect.X0) + cover + phi / 2, Math.Max(rect.X1, otherRect.X1) - cover - phi / 2)
                    : (Math.Min(rect.Y0, otherRect.Y0) + cover + phi / 2, Math.Max(rect.Y1, otherRect.Y1) - cover - phi / 2);
                // Balanço: até a ponta, também sem o diagrama (a nervurada não o traz, e a barra parava a 1,5 m num balanço de 2 m).
                bool Free(double edge) => anyHeld && !Held(parallelToY, edge, false) && others0.Append(rect).Count(o => Math.Abs((parallelToY ? o.X0 : o.Y0) - edge) < 0.02 || Math.Abs((parallelToY ? o.X1 : o.Y1) - edge) < 0.02) == 1;
                var (far0, far1) = parallelToY ? (Math.Min(rect.X0, otherRect.X0), Math.Max(rect.X1, otherRect.X1)) : (Math.Min(rect.Y0, otherRect.Y0), Math.Max(rect.Y1, otherRect.Y1));
                foreach (var b in Lengths(o0 + cover + phi / 2, n, layer.Spacing, reach, reach, Diagram(parallelToY, line, o0, o1, -1, phi, rect, otherRect), Diagram(parallelToY, line, o0, o1, 1, phi, rect, otherRect)))
                    list.Add(Bar("N3", phi, parallelToY, Free(far0) ? lo : Math.Max(lo, line - b.Low), Free(far1) ? hi : Math.Min(hi, line + b.High), b.At, z, b.Count, layer.Spacing));
            }

            if (anyHeld && !Held(parallelToY, line))
                continue; // Borda livre (sacada): sem apoio não há negativo de borda; o da borda comum já cobre o balanço. Antes saía
                          // um N4 pelo balanço inteiro, por cima do N3 (41 kg a mais na L1 do prédio de Paiva).

            // Trechos da borda sem vizinha.
            var gaps = new List<(double From, double To)>();
            var at = s0;
            foreach (var (_, (o0, o1)) in neighbors)
            {
                if (o0 > at) gaps.Add((at, o0));
                at = Math.Max(at, o1);
            }

            if (s1 > at) gaps.Add((at, s1));
            foreach (var (g0, g1) in gaps.Where(g => g.To - g.From > 2 * cover + phi + 0.05))
            {
                // Sem continuidade: do apoio (4 cm além do eixo) para dentro, com gancho para baixo no apoio.
                var n = (int)Math.Floor((g1 - g0 - 2 * cover - phi) / layer.Spacing + 1e-9) + 1;
                var outer = line - inward * (flat && FreeEdge(parallelToY, line) ? -cover - phi / 2 : Beyond(parallelToY, line, SlabDetailing.SupportExtension));
                var (far0, far1) = parallelToY ? (rect.X0 + cover + phi / 2, rect.X1 - cover - phi / 2) : (rect.Y0 + cover + phi / 2, rect.Y1 - cover - phi / 2);
                foreach (var b in Lengths(g0 + cover + phi / 2, n, layer.Spacing, 0, criteria.SlabEdgeReach * lx, _ => 0, Diagram(parallelToY, line, g0, g1, inward, phi, rect)))
                {
                    var inner = Math.Clamp(line + inward * b.High, far0, far1);
                    var bar = Bar("N4", phi, parallelToY, Math.Min(outer, inner), Math.Max(outer, inner), b.At, z, b.Count, layer.Spacing);
                    var leg = z + h / 2 - Floor(plate) - phi / 2; // até o cobrimento de baixo, também na segunda camada
                    var hookAt = inward > 0 ? bar.Points[0] : bar.Points[1];
                    var free = inward > 0 ? bar.Points[1] : bar.Points[0];
                    list.Add(bar with { Points = [hookAt - ez * leg, hookAt, free] });
                }
            }
        }

        // Viga que cruza a laje por dentro (placa única sobre vários vãos ou com balanço): negativo para os dois lados, até a borda
        // livre quando depois dela não há outro apoio. Antes só as bordas do contorno recebiam negativo.
        foreach (var parallelToY in new[] { true, false })
        {
            if ((parallelToY ? tx : ty) is not { } layer)
                continue;
            var (lo, hi) = parallelToY ? (rect.X0, rect.X1) : (rect.Y0, rect.Y1);
            (double Line, double From, double To) Placed(Member m) => (Local(frame, m.StartPoint), Local(frame, m.EndPoint)) is var (a, b) && parallelToY
                ? ((a.X + b.X) / 2, Math.Max(Math.Min(a.Y, b.Y), rect.Y0), Math.Min(Math.Max(a.Y, b.Y), rect.Y1)) : ((a.Y + b.Y) / 2, Math.Max(Math.Min(a.X, b.X), rect.X0), Math.Min(Math.Max(a.X, b.X), rect.X1));
            var inner = model.Members.Where(m => IsConcrete(m.Material) && model.EffectiveDesign(m).Role != MemberRole.Column
                    && Math.Abs(Vector3.Dot(m.StartPoint - origin, ez)) < 1.0 && Math.Abs(Vector3.Dot(m.EndPoint - origin, ez)) < 1.0
                    && Math.Abs(Vector3.Dot((m.EndPoint - m.StartPoint).Normalized(), parallelToY ? ey : ex)) > 0.999)
                .Select(Placed).Where(b => b.Line > lo + 0.3 && b.Line < hi - 0.3 && b.To - b.From > 0.1).OrderBy(b => b.Line).ThenBy(b => b.From).ToList();
            var runs = new List<(double Line, double From, double To)>();
            foreach (var b in inner)
            {
                if (runs.Count > 0 && Math.Abs(runs[^1].Line - b.Line) < 0.02 && b.From <= runs[^1].To + 0.02)
                    runs[^1] = runs[^1] with { To = Math.Max(runs[^1].To, b.To) };
                else
                    runs.Add(b);
            }

            var phi = layer.Diameter;
            var z = parallelToY ? top - phi / 2 : top - (tx?.Diameter ?? 0) - phi / 2;
            foreach (var (line, s0, s1) in runs)
            {
                var reach = criteria.SlabNegativeReach * lx;
                double End(double edge, double side, double length) => !Held(parallelToY, edge) && !runs.Any(r => side * (r.Line - line) > 0.02) ? edge - side * (cover + phi / 2)
                    : side * Math.Min(side * (edge - side * (cover + phi / 2)), side * line + length);
                foreach (var b in Lengths(s0 + cover + phi / 2, (int)Math.Floor((s1 - s0 - 2 * cover - phi) / layer.Spacing + 1e-9) + 1, layer.Spacing, reach, reach,
                    Diagram(parallelToY, line, s0, s1, -1, phi, rect), Diagram(parallelToY, line, s0, s1, 1, phi, rect)))
                    list.Add(Bar("N3", phi, parallelToY, End(lo, -1, b.Low), End(hi, 1, b.High), b.At, z, b.Count, layer.Spacing));
            }
        }

        // Balanço (sacada): numa direção sem apoio nas duas bordas, a armadura de cima dessa direção é a de distribuição sobre o
        // balanço inteiro, com a maior entre a exigida, 20 % da principal e 0,9 cm²/m (20.1). Antes não saía nenhuma barra, e
        // junto do pilar a laje tem momento também nessa direção.
        if (anyHeld)
        {
            foreach (var alongX in new[] { true, false })
            {
                var (lo, hi, lo2, hi2) = alongX ? (rect.X0, rect.X1, rect.Y0, rect.Y1) : (rect.Y0, rect.Y1, rect.X0, rect.X1);
                if (Held(alongX, lo) || Held(alongX, hi) || !(Held(!alongX, lo2) || Held(!alongX, hi2)))
                    continue;
                var (own, main) = alongX ? (tx, ty) : (ty, tx);
                var need = Math.Max(Math.Max(own?.AreaPerMeter ?? 0, 0.2 * (main?.AreaPerMeter ?? 0)), SecondaryMinimum);
                var layer = own is not null && own.AreaPerMeter >= need - 1e-12 && own.Spacing <= SlabDetailing.MaxSpacing(h, own.Diameter, false)
                    ? own : ChooseLayer(criteria, need, h, main: false);
                if (layer is null) continue;
                var z = alongX ? top - layer.Diameter / 2 : top - (tx?.Diameter ?? 0) - layer.Diameter / 2;
                var first = list.Count;
                Mesh("N5", layer, alongX, z, SlabDetailing.SupportExtension);
                // Nas bordas livres a barra vira para baixo com gancho (9.4.2.3), para ancorar junto do pilar do canto.
                for (var i = first; i < list.Count; i++)
                    if (list[i].Mark == "N5")
                    {
                        var (p, room) = (list[i].Points, z + h / 2 - Floor(plate) - layer.Diameter / 2);
                        var along = (p[^1] - p[0]).Normalized();
                        list[i] = list[i] with { Points = [.. HookPoints(p[0], along, list[i].Direction, ez * -1, layer.Diameter, room).Reverse(), .. p,
                            .. HookPoints(p[^1], along * -1, list[i].Direction, ez * -1, layer.Diameter, room)] };
                    }
            }
        }

        // U da borda livre e das aberturas (Figura 20.1): "side" aponta da borda para dentro do concreto.
        void Loop(bool alongX, double line, double side, double s0, double s1, bool opening)
        {
            if ((alongX ? loopX : loopY) is not { } loop)
                return;
            var phi = loop.Diameter;
            var (lo, hi, l0, l1) = alongX ? (rect.X0, rect.X1, rect.Y0, rect.Y1) : (rect.Y0, rect.Y1, rect.X0, rect.X1);
            var anchor = lb is null ? 40 * phi : Anchorage.Basic(phi, lb);
            var reach = Math.Min(Math.Max(2 * h, anchor), (side > 0 ? hi - line : line - lo) - cover);
            var (at, end) = (line + side * (cover + phi / 2), line + side * reach);
            var (zb, zt) = alongX ? (bottom + phi / 2, top - phi / 2)
                : (bottom + Math.Max(bx?.Diameter ?? 0, loopX?.Diameter ?? 0) + phi / 2, top - Math.Max(tx?.Diameter ?? 0, loopX?.Diameter ?? 0) - phi / 2);
            var e = cover + phi / 2;
            if (reach < 2 * e || zt <= zb || s1 - s0 < 2 * e)
                return;
            // No meio do vão entre as barras da malha, que têm o mesmo passo.
            var origin0 = l0 + e + LoopRoom(!alongX, l0) + loop.Spacing / 2;
            var first = origin0 + Math.Ceiling((s0 + e - origin0) / loop.Spacing - 1e-9) * loop.Spacing;
            var n = (int)Math.Floor((s1 - e - first) / loop.Spacing + 1e-9) + 1;
            if (n < 1)
                (first, n) = ((s0 + s1) / 2, 1);
            // Em laje fina a dobra não cabe em pé e o U deita, como o gancho da malha.
            var (bend, tall) = (BeamDetailing.MandrelDiameter(phi) + phi, zt - zb);
            var lean = Math.Sqrt(Math.Max(0, bend * bend - tall * tall));
            Vector3 P(double t, double s, double z) => alongX ? G(t, s, z) : G(s, t, z);
            list.Add(new RebarPlacement("N6", RebarKind.Longitudinal, phi, [P(end, first, zb), P(at, first, zb), P(at, first + lean, zt), P(end, first + lean, zt)],
                0, 0, BeamDetailing.MandrelDiameter(phi), n, loop.Spacing, alongX ? ey : ex));

            // Uma barra ao longo da borda em cada canto do U: embaixo é a da malha paralela (ou o reforço da abertura), se houver.
            var (from, to) = opening ? (Math.Max(s0 - anchor, l0 + cover), Math.Min(s1 + anchor, l1 - cover)) : (s0 + cover, s1 - cover);
            var inner = line + side * (cover + 1.5 * phi);
            if ((alongX ? by : bx) is null)
                list.Add(Bar("N7", phi, !alongX, from, to, inner, zb + phi, 1, loop.Spacing));
            if (!list.Any(b => b.Mark == "N5" && Math.Abs(Vector3.Dot(b.Direction, alongX ? ex : ey)) > 0.5))
                list.Add(Bar("N7", phi, !alongX, from, to, inner, zt - phi, 1, loop.Spacing));
        }

        foreach (var alongX in new[] { true, false })
        {
            var (lo, hi, l0, l1) = alongX ? (rect.X0, rect.X1, rect.Y0, rect.Y1) : (rect.Y0, rect.Y1, rect.X0, rect.X1);
            if (FreeEdge(alongX, lo)) Loop(alongX, lo, 1, l0, l1, false);
            if (FreeEdge(alongX, hi)) Loop(alongX, hi, -1, l0, l1, false);
            foreach (var o in openings)
            {
                var (o0, o1, s0, s1) = alongX ? (o.X0, o.X1, o.Y0, o.Y1) : (o.Y0, o.Y1, o.X0, o.X1);
                Loop(alongX, o0, -1, s0, s1, true);
                Loop(alongX, o1, 1, s0, s1, true);
            }
        }

        // Perna de 90° nas pontas dos negativos que ainda não têm, na altura da laje mais fina em que a ponta cai. Sem
        // SlabTopLegs, só na que chega à borda de fora: ali a barra acaba antes de ancorar.
        RebarPlacement Legged(RebarPlacement b)
        {
            if (!IsNegative(b)) return b;
            var (first, last) = Run(b);
            var alongX = Math.Abs(Vector3.Dot((last - first).Normalized(), ex)) > 0.5;
            IEnumerable<Vector3> Leg(Vector3 end)
            {
                var at = Local(frame, end);
                var under = others.Append(plate).Where(o => Rect(frame, o.Outline) is var r && at.X >= r.X0 - 1e-6 && at.X <= r.X1 + 1e-6 && at.Y >= r.Y0 - 1e-6 && at.Y <= r.Y1 + 1e-6).ToList();
                var inside = !criteria.SlabTopLegs && under.Any(o => Rect(frame, o.Outline) is var r
                    && (alongX ? Math.Min(at.X - r.X0, r.X1 - at.X) : Math.Min(at.Y - r.Y0, r.Y1 - at.Y)) > cover + b.Diameter);
                var leg = inside || under.Count == 0 || under.Any(o => o.System is { Type: SlabType.Ribbed or SlabType.Lattice or SlabType.PrecastJoist }) ? 0
                    : Vector3.Dot(end - origin, ez) + under.Min(o => o.Thickness / 2 - Floor(o)) - b.Diameter / 2;
                return leg > 0.02 ? [end - ez * leg] : [];
            }

            return b with { Points = [.. b.Points[0] == first ? Leg(first) : [], .. b.Points, .. b.Points[^1] == last ? Leg(last) : []] };
        }

        // Na borda com apoio o negativo ancora com o gancho: a perna que não tem os 8φ retos dá lugar ao semicircular (9.4.2.3).
        RebarPlacement Anchored(RebarPlacement b)
        {
            if (!IsNegative(b)) return b;
            var (first, last) = Run(b);
            var alongX = Math.Abs(Vector3.Dot((last - first).Normalized(), ex)) > 0.5;
            var (lo, hi) = alongX ? (rect.X0, rect.X1) : (rect.Y0, rect.Y1);
            var points = b.Points.ToList();
            foreach (var atStart in new[] { true, false })
            {
                var end = atStart ? first : last;
                var at = alongX ? Local(frame, end).X : Local(frame, end).Y;
                var line = Math.Abs(at - lo) < Math.Abs(at - hi) ? lo : hi;
                var tip = atStart ? b.Points[0] : b.Points[^1];
                var leg = (tip - end).Length;
                if (leg < 1e-6 || Math.Min(at - lo, hi - at) > cover + b.Diameter || anyHeld && !Held(alongX, line) || Continues(alongX, line))
                    continue;
                var hook = HookPoints(end, (atStart ? last - first : first - last).Normalized(), b.Direction, ez * -1, b.Diameter, leg);
                points.RemoveAt(atStart ? 0 : points.Count - 1);
                points.InsertRange(atStart ? 0 : points.Count, atStart ? hook.Reverse() : hook);
            }

            return b with { Points = points };
        }

        // O gancho deitado da última barra não sai pela borda livre ao lado: o conjunto aperta o que ele avança.
        RebarPlacement Tucked(RebarPlacement b)
        {
            var lean = b.Points.Max(p => Vector3.Dot(p - b.Points[0], b.Direction)) - b.Points.Min(p => Vector3.Dot(p - b.Points[0], b.Direction));
            if (b.Kind != RebarKind.Longitudinal || b.Count < 2 || lean < 1e-6)
                return b;
            var acrossX = Math.Abs(Vector3.Dot(b.Direction, ex)) > 0.5;
            var forward = Vector3.Dot(b.Direction, acrossX ? ex : ey) > 0;
            var edge = acrossX ? (forward ? rect.X1 : rect.X0) : forward ? rect.Y1 : rect.Y0;
            var tip = b.Points.Select(p => Local(frame, p + b.Direction * ((b.Count - 1) * b.Spacing))).Select(p => acrossX ? p.X : p.Y).Select(v => forward ? v : -v).Max();
            var over = Math.Min(lean, tip + b.Diameter / 2 + cover - (forward ? edge : -edge));
            return over <= 1e-6 || Held(acrossX, edge) || Continues(acrossX, edge) ? b : b with { Spacing = b.Spacing - over / (b.Count - 1) };
        }

        // A malha que cruza a emenda é a da mesma face, do lado de dentro.
        (SlabLayer?, Vector3) Crossing(RebarPlacement b)
        {
            var (alongX, upper) = (Math.Abs(Vector3.Dot(b.Direction, ey)) > 0.5, b.Points.Max(p => Vector3.Dot(p - origin, ez)) > (top + bottom) / 2 && !b.Mark.StartsWith("N1", StringComparison.Ordinal) && !b.Mark.StartsWith("N2", StringComparison.Ordinal));
            return (upper ? alongX ? ty : tx : alongX ? by : bx, ez * (upper ? -1 : 1));
        }

        return new MemberRebars(plateId, cover, Distinct([.. Joined(list).Select(Legged).Select(Anchored).Select(Tucked).SelectMany(b => Stocked(b, criteria.StockLength, lb, Crossing(b)))]));
    }

    /// <summary>Barra de laje mais longa que a comercial, em trechos iguais emendados por traspasse na mesma seção (9.5.2.2, 100 % das barras,
    /// na tensão fyd) e, em cada terço extremo da emenda, a armadura transversal que falta para metade da força de uma barra, a 15 cm no
    /// máximo (9.5.2.4.1). A malha que já cruza a emenda conta.</summary>
    internal static IEnumerable<RebarPlacement> Stocked(RebarPlacement bar, double stock, ConcreteDesignParameters? concrete, (SlabLayer? Layer, Vector3 Inner) crossing)
    {
        var pts = bar.Points;
        var lengths = pts.Zip(pts.Skip(1), (p, q) => (q - p).Length).ToList();
        var total = lengths.Sum();
        if (total <= stock + 1e-6)
            return [bar];
        var phi = bar.Diameter;
        var lap = concrete is null ? 80 * phi : Laps.Tension(phi, concrete, 100, 1, 1);
        var k = lengths.IndexOf(lengths.Max()); // só o trecho reto se divide; as pontas dobradas ficam nas peças de fora
        var axis = (pts[k + 1] - pts[k]).Normalized();
        var pieces = (int)Math.Ceiling((total - lap) / (stock - lap) - 1e-9);
        var step = (total + (pieces - 1) * lap) / pieces - lap;
        var before = lengths.Take(k).Sum();
        var list = new List<RebarPlacement>();
        for (var i = 0; i < pieces; i++)
        {
            // Encostada na vizinha: uma peça sim, outra não, um φ para o lado.
            var shift = bar.Direction * (i % 2 * phi);
            var (from, to) = (i * step - before, i * step + step + lap - before);
            List<Vector3> run = [.. i == 0 ? pts.Take(k + 1) : [pts[k] + axis * from], .. i == pieces - 1 ? pts.Skip(k + 1) : [pts[k] + axis * to]];
            list.Add(bar with { Points = [.. run.Select(p => p + shift)] });
        }

        var third = lap / 3;
        var cross = crossing.Layer ?? new SlabLayer(0.005, third);
        var there = crossing.Layer is null ? 0 : (int)Math.Floor(third / cross.Spacing + 1e-9);
        var more = Math.Max((int)Math.Ceiling(LapHoops(phi, cross.Diameter) - 1e-6), (int)Math.Ceiling(third / 0.15 - 1e-9)) - there;
        if (more <= 0)
            return list;
        for (var i = 1; i < pieces; i++)
            foreach (var at in new[] { i * step - before, i * step - before + 2 * third })
            {
                var p = pts[k] + axis * (at + third / (2 * more)) + crossing.Inner * ((phi + cross.Diameter) / 2);
                list.Add(new RebarPlacement("NT", RebarKind.Longitudinal, cross.Diameter, [p - bar.Direction * 0.05, p + bar.Direction * ((bar.Count - 1) * bar.Spacing + 0.05)],
                    0, 0, BeamDetailing.MandrelDiameter(cross.Diameter), more, third / more, axis));
            }

        return list;
    }

    // Gancho na ponta (9.4.2.3), para o lado "up": ângulo reto com 8φ retos se cabe em room; senão semicircular com 2φ, inclinado para
    // side quando nem ele cabe em pé.
    private static Vector3[] HookPoints(Vector3 end, Vector3 inward, Vector3 side, Vector3 up, double phi, double room)
    {
        var bend = BeamDetailing.MandrelDiameter(phi) + phi;
        if (bend / 2 + 8 * phi <= room + 1e-9)
            return [end + up * (bend / 2 + 8 * phi)];
        var top = end + up * Math.Min(bend, room) + side * Math.Sqrt(Math.Max(0, bend * bend - room * room));
        return [top, top + inward * (bend / 2 + 2 * phi)];
    }

    private static bool IsNegative(RebarPlacement b) => b.Mark.StartsWith("N3", StringComparison.Ordinal) || b.Mark.StartsWith("N4", StringComparison.Ordinal);

    // Trecho horizontal do negativo, sem as pernas.
    private static (Vector3 A, Vector3 B) Run(RebarPlacement b) => b.Points.Count switch
    {
        2 => (b.Points[0], b.Points[1]),
        4 => (b.Points[1], b.Points[2]),
        _ => (b.Points[0] - b.Points[1]).Length < (b.Points[^1] - b.Points[^2]).Length ? (b.Points[1], b.Points[^1]) : (b.Points[0], b.Points[^2]),
    };

    // Negativos de cima iguais (φ, passo, quantidade, mesma linha de barras e altura) que se sobrepõem viram uma barra só, de
    // ponta a ponta, com os ganchos das pontas: na laje estreita os das duas bordas cobriam a laje toda e caíam um dentro do
    // outro (laje 5 do prédio de Paiva, 2,7 m de barras no mesmo lugar).
    internal static List<RebarPlacement> Joined(List<RebarPlacement> bars)
    {
        var result = new List<RebarPlacement>(bars);
        for (var i = 0; i < result.Count; i++)
        {
            for (var j = i + 1; j < result.Count; j++)
            {
                var (p, q) = (result[i], result[j]);
                if (!IsNegative(p) || !IsNegative(q) || Math.Abs(p.Diameter - q.Diameter) > 1e-9 || Math.Abs(p.Spacing - q.Spacing) > 1e-9 || p.Count != q.Count)
                    continue;
                var ((a0, a1), (b0, b1)) = (Run(p), Run(q));
                var axis = (a1 - a0).Normalized();
                if (Math.Abs(Math.Abs(Vector3.Dot(axis, (b1 - b0).Normalized())) - 1) > 1e-6)
                    continue;
                var off = b0 - a0 - axis * Vector3.Dot(b0 - a0, axis); // mesma linha: sem desvio de lado nem de altura
                var (t0, t1, u0, u1) = (0.0, Vector3.Dot(a1 - a0, axis), Vector3.Dot(b0 - a0, axis), Vector3.Dot(b1 - a0, axis));
                if (off.Length > 1e-4 || Math.Min(t1, Math.Max(u0, u1)) - Math.Max(t0, Math.Min(u0, u1)) <= 1e-3)
                    continue;
                // Pontas do conjunto, com a perna do gancho que estava nelas.
                var ends = new[] { (T: t0, Leg: p.Points.Count > 2 && Run(p).A != p.Points[0] ? p.Points[0] : (Vector3?)null),
                                   (T: t1, Leg: p.Points.Count > 2 && Run(p).B != p.Points[^1] ? p.Points[^1] : null),
                                   (T: u0, Leg: q.Points.Count > 2 && Run(q).A != q.Points[0] ? q.Points[0] : null),
                                   (T: u1, Leg: q.Points.Count > 2 && Run(q).B != q.Points[^1] ? q.Points[^1] : null) };
                var (lo, hi) = (ends.MinBy(e => e.T), ends.MaxBy(e => e.T));
                var (s0, s1) = (a0 + axis * lo.T, a0 + axis * hi.T);
                IReadOnlyList<Vector3> points = [.. lo.Leg is { } l0 ? [l0] : Array.Empty<Vector3>(), s0, s1, .. hi.Leg is { } l1 ? [l1] : Array.Empty<Vector3>()];
                result[i] = p with { Mark = p.Mark.StartsWith("N3", StringComparison.Ordinal) ? p.Mark : q.Mark, Points = points };
                result.RemoveAt(j);
                j = i;
            }
        }

        return result;
    }

    /// <summary>Armadura de distribuição mínima da laje armada numa direção, m²/m (20.1: 0,9 cm²/m).</summary>
    public const double SecondaryMinimum = 0.9e-4;

    // Uma marca = um φ e um comprimento (a folha do Revit ajusta o vergalhão pela marca): o primeiro conjunto de cada
    // marca a mantém e os de outro φ ou comprimento (ao cm) viram "N1-2", "N1-3"..., na ordem em que saem.
    private static List<RebarPlacement> Distinct(List<RebarPlacement> bars)
    {
        var seen = new Dictionary<string, List<(double Phi, double Length)>>();
        return [.. bars.Select(b =>
        {
            var key = (b.Diameter, Math.Round(Math.Round(b.Points.Zip(b.Points.Skip(1), (u, v) => (v - u).Length).Sum(), 6), 2)); // o resto da conta não separa iguais
            var kinds = seen.TryGetValue(b.Mark, out var l) ? l : seen[b.Mark] = [];
            var k = kinds.IndexOf(key);
            if (k < 0) { kinds.Add(key); k = kinds.Count - 1; }
            return k == 0 ? b : b with { Mark = $"{b.Mark}-{k + 1}" };
        })];
    }

    // Parede (cascas ou placa vertical) embaixo da borda: algum nó dela na linha, abaixo da laje.
    private static bool WallBelowLine(StructuralModel model, (Vector3 Origin, Vector3 Ex, Vector3 Ey, Vector3 Ez) frame, bool alongX, double line, double s0, double s1)
    {
        const double tol = 0.02;
        bool On(Vector3 v) => Vector3.Dot(v - frame.Origin, frame.Ez) is var z && z < -tol && Local(frame, v) is var q
            && Math.Abs((alongX ? q.X : q.Y) - line) <= tol && (alongX ? q.Y : q.X) is var t && t >= s0 - tol && t <= s1 + tol;
        return model.Shells.Any(e => e.Nodes.Any(n => On(new Vector3(n.X, n.Y, n.Z)))) || model.Plates.Any(p => p.Kind != PlateKind.Slab && p.Outline.Count(On) >= 1);
    }

    private static (Vector3 Origin, Vector3 Ex, Vector3 Ey, Vector3 Ez) Frame(Plate plate)
    {
        var (ex, ey, ez) = plate.DesignAxes();
        return (plate.Outline[0], ex, ey, ez);
    }

    private static (double X, double Y) Local((Vector3 Origin, Vector3 Ex, Vector3 Ey, Vector3 Ez) f, Vector3 p) =>
        (Vector3.Dot(p - f.Origin, f.Ex), Vector3.Dot(p - f.Origin, f.Ey));

    private static (double X0, double X1, double Y0, double Y1) Rect((Vector3 Origin, Vector3 Ex, Vector3 Ey, Vector3 Ez) f, IReadOnlyList<Vector3> polygon)
    {
        var pts = polygon.Select(p => Local(f, p)).ToList();
        return (pts.Min(p => p.X), pts.Max(p => p.X), pts.Min(p => p.Y), pts.Max(p => p.Y));
    }

    // Trecho em comum (ao longo da borda) de uma borda da outra laje sobre a mesma linha; nulo se não há.
    private static (double, double)? Overlap((Vector3 Origin, Vector3 Ex, Vector3 Ey, Vector3 Ez) f, Plate other, bool parallelToY,
        double line, double s0, double s1)
    {
        var pts = other.Outline.Select(p => Local(f, p)).ToList();
        for (var i = 0; i < pts.Count; i++)
        {
            var (p, q) = (pts[i], pts[(i + 1) % pts.Count]);
            var (lp, lq, a, b) = parallelToY ? (p.X, q.X, p.Y, q.Y) : (p.Y, q.Y, p.X, q.X);
            if (Math.Abs(lp - line) > 1e-3 || Math.Abs(lq - line) > 1e-3) continue;
            var (o0, o1) = (Math.Max(s0, Math.Min(a, b)), Math.Min(s1, Math.Max(a, b)));
            if (o1 - o0 > 0.01) return (o0, o1);
        }

        return null;
    }
}
