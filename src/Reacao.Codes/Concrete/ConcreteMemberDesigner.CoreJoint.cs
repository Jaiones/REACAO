using System.Globalization;
using Reacao.Codes.Concrete.Columns;
using Reacao.Codes.Concrete.Detailing;
using Reacao.Codes.Design;
using Reacao.Core.Model;

namespace Reacao.Codes.Concrete;

public sealed partial class ConcreteMemberDesigner
{
    // Um dos dois lances de uma emenda, nos eixos locais do de cima: lâminas (com os encontros repetidos) e retângulos sem sobreposição.
    private sealed record JointLift(Member Member, IReadOnlyList<(double Y0, double Y1, double Z0, double Z1)> Walls, IReadOnlyList<(double Y0, double Y1, double Z0, double Z1)> Parts,
        IReadOnlyList<(double Y, double Z, double SideY, double SideZ)> Bars, double Phi, double Edge)
    {
        public double Area => Parts.Sum(p => (p.Y1 - p.Y0) * (p.Z1 - p.Z0));
        public double Steel => Bars.Count * One(Phi);
    }

    /// <summary>
    /// Barra do lance de cima na emenda: centro da que emenda com ela (nos eixos locais do lance de cima), traspasse e a barra de baixo que
    /// segue até ali; nula quando a emenda é por espera própria, com a bitola de cima.
    /// </summary>
    private sealed record JointSplice(double Y, double Z, double Lap, int? Lower);

    // Beyond: quanto o lance de cima sai do contorno do de baixo, m.
    private sealed record ColumnSplices(JointLift Low, JointLift High, double Beyond, IReadOnlyList<JointSplice> Bars, Vector3 Origin, Vector3 Ey, Vector3 Ez, double Lap)
    {
        public Vector3 At(double y, double z) => Origin + Ey * y + Ez * z;
    }

    private static double One(double phi) => Math.PI * phi * phi / 4;

    private static bool DifferentWalls(Member a, Member b) => a.Section.Name != b.Section.Name && (CoreOf(a) is not null || CoreOf(b) is not null);

    // A emenda precisa casar as barras dos dois lances: seções diferentes ou a mesma com bitola ou espaçamento diferentes.
    private static bool Rearranged(StructuralModel model, Member a, Member b, IDesignForces forces) => DifferentWalls(a, b)
        || CoreOf(a) is { } one && CoreOf(b) is { } two && CoreCageOf(model, a, one, forces) is var (x, _) && CoreCageOf(model, b, two, forces) is var (y, _)
            && (Math.Abs(x.Diameter - y.Diameter) > 1e-9 || Math.Abs(x.Spacing - y.Spacing) > 1e-9);

    /// <summary>
    /// Emenda entre lances de seções diferentes em que um deles é L, T ou U: cada barra de cima emenda com a de baixo mais perto, desviada a
    /// 1:6 até <see cref="MaxColumnBarOffset"/>, ou com espera própria, dentro do concreto comum aos dois. Nulo quando um dos lances não tem
    /// barras escolhidas, é circular ou está girado, ou quando a parte de cima sem pilar embaixo passa de <see cref="MaxColumnBarOffset"/>.
    /// </summary>
    private static ColumnSplices? SplicesOf(StructuralModel model, Member lower, Member upper, IDesignForces forces)
    {
        static (Vector3 Bottom, Vector3 Top) Ends(Member m) => AxisOffsets(m) is var (s, e) && m.StartPoint.Z <= m.EndPoint.Z
            ? (m.StartPoint + s, m.EndPoint + e) : (m.EndPoint + AxisOffsets(m).End, m.StartPoint + AxisOffsets(m).Start);
        static (Vector3 Y, Vector3 Z) Axes(Member m) => m.LocalAxes() is var a ? (new(a[1, 0], a[1, 1], a[1, 2]), new(a[2, 0], a[2, 1], a[2, 2])) : default;
        var ((ey, ez), (ly, lz)) = (Axes(upper), Axes(lower));
        if (Math.Max(Math.Abs(Vector3.Dot(ey, ly)), Math.Abs(Vector3.Dot(ey, lz))) < 0.9999)
            return null;
        var origin = Ends(upper).Bottom;

        JointLift? Lift(Member m, Vector3 centre, Vector3 my, Vector3 mz)
        {
            (double Y, double Z) Local(double y, double z) => centre + my * y + mz * z - origin is var p ? (Vector3.Dot(p, ey), Vector3.Dot(p, ez)) : default;
            (double, double, double, double) Box(double y0, double y1, double z0, double z1) => (Local(y0, z0), Local(y1, z1)) is var (a, b)
                ? (Math.Min(a.Item1, b.Item1), Math.Max(a.Item1, b.Item1), Math.Min(a.Item2, b.Item2), Math.Max(a.Item2, b.Item2)) : default;
            (double, double, double, double) Bar(double y, double z, double sy, double sz) =>
                (Local(y, z).Y, Local(y, z).Z, Vector3.Dot(my * sy + mz * sz, ey), Vector3.Dot(my * sy + mz * sz, ez));
            if (CoreOf(m) is { } core)
                return CoreCageOf(model, m, core, forces) is not var (cage, cover) ? null
                    : new(m, [.. core.Walls.Select(w => Box(w.Y0, w.Y1, w.Z0, w.Z1))], [.. core.Parts.Select(p => Box(p.Y0, p.Y1, p.Z0, p.Z1))],
                        [.. cage.Bars.Select(b => Bar(b.Y, b.Z, b.SideY, b.SideZ))], cage.Diameter, cover + cage.Stirrups.Diameter);
            if (CircleOf(m) is not null || ColumnFrame(model, m.Id, forces) is not { } frame)
                return null;
            var (d, t) = (frame.Detail, frame.Detail.Stirrups.Diameter);
            (double, double, double, double)[] box = [Box(-d.Width / 2, d.Width / 2, -d.Height / 2, d.Height / 2)];
            return new(m, box, box, [.. frame.Positions.Select(p => (Y: p.Y - d.Width / 2, Z: p.Z - d.Height / 2)).Select(p =>
            {
                var away = Math.Max(Math.Sqrt(p.Y * p.Y + p.Z * p.Z), 1e-9);
                return Bar(p.Y, p.Z, -p.Y / away, -p.Z / away);
            })], d.Bars.Diameter, d.Cover + t);
        }

        if (Lift(lower, Ends(lower).Top, ly, lz) is not { } low || Lift(upper, origin, ey, ez) is not { } high)
            return null;
        static double Outside((double Y0, double Y1, double Z0, double Z1) r, double y, double z) => Math.Max(Math.Max(r.Y0 - y, y - r.Y1), Math.Max(r.Z0 - z, z - r.Z1));
        var beyond = Math.Max(0, high.Walls.Max(w => Enumerable.Range(0, 21).Max(i => Enumerable.Range(0, 21).Max(j =>
            low.Walls.Min(r => Outside(r, w.Y0 + i * (w.Y1 - w.Y0) / 20, w.Z0 + j * (w.Z1 - w.Z0) / 20))))));
        if (beyond > MaxColumnBarOffset + 1e-9)
            return null;

        // A de baixo mais fina não serve de espera; a própria sai com a bitola de cima.
        var continues = low.Phi >= high.Phi - 1e-9;
        var common = Cross(low.Walls, high.Walls);
        var edge = Math.Max(low.Edge, high.Edge);
        (double Y, double Z) Spot((double Y, double Z, double SideY, double SideZ) bar, double phi)
        {
            var gap = (phi + high.Phi) / 2;
            var (y, z) = (bar.Y + bar.SideY * gap, bar.Z + bar.SideZ * gap);
            static double Into(double v, double from, double to) => from > to ? (from + to) / 2 : Math.Clamp(v, from, to);
            var into = common.Select(k => (Y: Into(y, k.Y0 + edge + phi / 2, k.Y1 - edge - phi / 2), Z: Into(z, k.Z0 + edge + phi / 2, k.Z1 - edge - phi / 2)))
                .MinBy(p => Away(p.Y - y, p.Z - z));
            return Away(into.Y - bar.Y, into.Z - bar.Z) < gap - 1e-9 ? (y, z) : into;
        }

        var lap = CoreOf(upper) is { } shape ? CoreLap(model, upper, shape, forces, continues ? low.Phi : 0)
            : UpperLap(model, ColumnFrame(model, upper.Id, forces)!, forces, continues ? low.Phi : high.Phi, 1, high.Steel);
        // 9.5.2.2.1: barras a mais de 4φ uma da outra somam a distância livre ao traspasse.
        double LapAt(int j, double y, double z, double phi) => lap + (Away(y - high.Bars[j].Y, z - high.Bars[j].Z) - (phi + high.Phi) / 2 is var clear && clear > 4 * Math.Max(phi, high.Phi) ? clear : 0);
        var (match, used) = (new int?[high.Bars.Count], new HashSet<int>());
        if (continues)
            foreach (var (i, j, _) in high.Bars.SelectMany((b, j) => Spot(b, low.Phi) is var s ? low.Bars.Select((a, i) => (i, j, D: Away(a.Y - s.Y, a.Z - s.Z))) : [])
                .Where(x => x.D <= MaxColumnBarOffset).OrderBy(x => x.D))
                if (match[j] is null && used.Add(i))
                    match[j] = i;
        var bars = high.Bars.Select((b, j) => match[j] is { } i ? Spot(b, low.Phi) is var s ? new JointSplice(s.Y, s.Z, LapAt(j, s.Y, s.Z, low.Phi), i) : null!
            : Spot(b, high.Phi) is var o ? new JointSplice(o.Y, o.Z, LapAt(j, o.Y, o.Z, high.Phi), null) : null!).ToList();
        return new(low, high, beyond, bars, origin, ey, ez, lap);

        static double Away(double y, double z) => Math.Sqrt(y * y + z * z);
    }

    // O que duas listas de retângulos têm em comum, aos pares.
    private static List<(double Y0, double Y1, double Z0, double Z1)> Cross(IReadOnlyList<(double Y0, double Y1, double Z0, double Z1)> a, IReadOnlyList<(double Y0, double Y1, double Z0, double Z1)> b) =>
        [.. a.SelectMany(p => b.Select(q => (Y0: Math.Max(p.Y0, q.Y0), Y1: Math.Min(p.Y1, q.Y1), Z0: Math.Max(p.Z0, q.Z0), Z1: Math.Min(p.Z1, q.Z1))))
            .Where(r => r.Y1 - r.Y0 > 1e-3 && r.Z1 - r.Z0 > 1e-3)];

    /// <summary>
    /// Emendas do pilar em L, T ou U com os lances de outra seção ou de outras barras: a de cima e, quando o de baixo é retangular, também a de baixo, que ele
    /// não acusa. Confere a armadura máxima na emenda (17.3.5.3.2) e, com o lance de cima saindo do de baixo, a seção comum com as
    /// esperas (17.2.2) e a tração do alargamento, 0,25·Nd·(1 − a0/a), no concreto simples (21.2 e 24.5.2).
    /// </summary>
    private static MemberCheckResult WithCoreJoints(StructuralModel model, Member m, MemberCheckResult result, IDesignForces forces, IReadOnlyList<string> combinations)
    {
        foreach (var o in Neighbours(model, m).Where(o => Rearranged(model, m, o, forces)).ToList())
        {
            var (lower, upper) = Above(model, m)?.Id == o.Id ? (m, o) : (o, m);
            // Entre dois compostos, a emenda fica no de baixo.
            if (lower.Id != m.Id && CoreOf(lower) is not null)
                continue;
            if (SplicesOf(model, lower, upper, forces) is not { } s || JointCheck(m, s, forces, combinations) is not { } check)
                result = result with { Notes = [.. result.Notes, new CriteriaIssue(CriteriaIssueKind.Error, "EMENDA_PILAR_COMPOSTO",
                    $"Emenda das barras não verificada entre este pilar ({m.Section.Name}) e o lance {o.Id} ({o.Section.Name}): ela só é calculada com os dois lances dentro da resistência, alinhados, sem seção circular e com o de cima saindo até {(MaxColumnBarOffset * 100).ToString("0.#", CultureInfo.GetCultureInfo("pt-BR"))} cm do de baixo. Alinhe as faces dos dois lances, aumente o de baixo ou confira à mão.", Norm with { Item = "9.5.2" })] };
            else
                result = result with { Checks = [.. result.Checks, check] };
        }

        return result;
    }

    private static MemberCheck? JointCheck(Member m, ColumnSplices s, IDesignForces forces, IReadOnlyList<string> combinations)
    {
        var (low, high) = (s.Low, s.High);
        if (Fck(low.Member.Material) is not { } below || Fck(high.Member.Material) is not { } above)
            return null;
        var own = s.Bars.Count(b => b.Lower is null);
        var splices = (s.Bars.Count - own) * One(low.Phi) + own * One(high.Phi);
        var (foot, top) = (high.Steel + splices, low.Steel + own * One(high.Phi));
        var (steel, limit) = foot / high.Area >= top / low.Area ? (foot, 0.08 * high.Area) : (top, 0.08 * low.Area);
        var (u, worst, name, spread, resistance) = (steel / limit, default(SectionForces), combinations.FirstOrDefault() ?? "", 0.0, 0.0);
        var eta = 0.0;
        if (s.Beyond > 0.005)
        {
            var common = Cross(low.Parts, high.Parts);
            var concrete = new ConcreteDesignParameters(Math.Min(below, above));
            RectangularColumnSection section;
            try
            {
                section = RectangularColumnSection.Composite(common, [.. s.Bars.Select(b => new ReinforcingBar(b.Y, b.Z, Math.Min(One(high.Phi), One(b.Lower is null ? high.Phi : low.Phi))))], concrete);
            }
            catch (ArgumentException) { return null; }
            var area = common.Sum(r => (r.Y1 - r.Y0) * (r.Z1 - r.Z0));
            var thinnest = high.Walls.Min(w => Math.Min(w.Y1 - w.Y0, w.Z1 - w.Z0));
            var (width, height) = (high.Walls.Max(w => w.Y1) - high.Walls.Min(w => w.Y0), high.Walls.Max(w => w.Z1) - high.Walls.Min(w => w.Z0));
            double gammaN;
            try { gammaN = ColumnSecondOrder.GammaN(thinnest); }
            catch (ArgumentOutOfRangeException) { return null; }
            resistance = 0.85 * 0.7 * new ConcreteDesignParameters(Math.Min(40, concrete.FckMPa)).Fctm / (1.2 * 1.4); // o concreto simples vai até o C40 (24.3)
            foreach (var combination in combinations)
            {
                if (forces.Stations(high.Member.Id, combination) is not { Count: > 0 } list)
                    continue;
                var f = high.Member.Start.Z <= high.Member.End.Z ? list[0] : list[^1];
                var nd = -gammaN * f.N;
                // Momento da análise e, comprimido, o mínimo de 1ª ordem (11.3.3.4.3) em toda a volta.
                var (minY, minZ) = (ColumnSecondOrder.MinimumMoment(Math.Max(nd, 0), height), ColumnSecondOrder.MinimumMoment(Math.Max(nd, 0), width));
                var v = Enumerable.Range(0, nd > 0 ? 16 : 0).Select(i => i * Math.PI / 8).Select(t => (Y: minY * Math.Cos(t), Z: minZ * Math.Sin(t)))
                    .Append((Y: gammaN * f.My, Z: gammaN * f.Mz)).Max(c => section.Utilization(nd, c.Y, c.Z));
                // a0/a pela lâmina mais fina, a favor da segurança.
                var pulled = 0.25 * Math.Max(nd, 0) / area * Math.Min(1, s.Beyond / thinnest);
                if (v > eta || worst is null)
                    (eta, worst, name) = (v, f, combination);
                spread = Math.Max(spread, pulled);
            }

            u = Math.Max(u, Math.Max(eta, spread / resistance));
        }

        var other = low.Member.Id == m.Id ? high.Member : low.Member;
        return new MemberCheck("EMENDA_LANCES", $"Emenda com o lance {other.Id}, de outra seção ou com outras barras", Norm with { Item = s.Beyond > 0.005 ? "17.3.5.3.2, 17.2.2 e 24.5.2" : "17.3.5.3.2 e 9.5.2" }, name,
            low.Member.Id == m.Id == (m.Start.Z <= m.End.Z) ? m.Length : 0, u,
            Step("EMENDA_LANCES", "Barras dos dois lances na emenda e passagem do lance de cima para o de baixo", "As ≤ 0,08·Ac, Sd ≤ Rd na seção comum e σct ≤ σct,Rd", u,
                Sym("As,emenda", steel * 1e4, "cm²", "barras do lance mais as da emenda, na seção de maior taxa"), Sym("8 % de Ac", limit * 1e4, "cm²", "17.3.5.3.2"),
                Sym("ℓ0c", s.Lap, "m", "traspasse (9.5.2)"), Sym("n,seguem", s.Bars.Count - own, "", "barras de baixo que seguem para a emenda"), Sym("n,esperas", own, "", "esperas próprias, com a bitola de cima"),
                Sym("fora", s.Beyond, "m", "quanto o lance de cima sai do de baixo"), Sym("η", eta > 0 ? eta : double.NaN, "", "esforço sobre a resistência da seção comum, com as esperas"),
                Sym("σct", spread > 0 ? spread : double.NaN, "kN/m²", "tração do alargamento, 0,25·Nd·(1 − a0/a)/Ac"), Sym("σct,Rd", resistance > 0 ? resistance : double.NaN, "kN/m²", "concreto simples, 0,85·fctk,inf/(1,2·γc)"))) { Forces = worst };
    }

    // Traçado das barras de um lance que emendam com o de outra seção: as que seguem (pelo índice) e as esperas próprias, com a bitola delas.
    private static (Func<int, Vector3, Vector3, Vector3, IReadOnlyList<Vector3>> Bar, IReadOnlyList<(double Phi, IReadOnlyList<Vector3> Points)> Starters)? JointBars(StructuralModel model, Member m, IDesignForces forces)
    {
        if (Above(model, m) is not { } up || !Rearranged(model, m, up, forces) || SplicesOf(model, m, up, forces) is not { } s || Fck(m.Material) is not { } fck)
            return null;
        var rising = s.Bars.Where(b => b.Lower is not null).ToDictionary(b => b.Lower!.Value);
        // ex: do pé ao topo. Desvio a 1:6 até a emenda; sem par em cima, a barra termina no topo.
        IReadOnlyList<Vector3> Bar(int i, Vector3 from, Vector3 to, Vector3 ex) => !rising.TryGetValue(i, out var b) ? [from, to]
            : Flat(s.At(b.Y, b.Z) - to) is var shift ? [from, to - ex * (6 * Math.Max(shift.Length, 1e-9)), to + shift, to + shift + ex * b.Lap] : [];
        var axis = new Vector3(0, 0, 1);
        var depth = Math.Max(Anchorage.Basic(s.High.Phi, new ConcreteDesignParameters(fck), goodBond: true), s.Lap);
        return (Bar, [.. s.Bars.Where(b => b.Lower is null).Select(b => (s.High.Phi, (IReadOnlyList<Vector3>)[s.At(b.Y, b.Z) - axis * depth, s.At(b.Y, b.Z) + axis * b.Lap]))]);
    }
}
