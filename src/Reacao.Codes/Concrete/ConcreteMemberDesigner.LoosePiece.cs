using System.Globalization;
using Reacao.Codes.Design;
using Reacao.Core.Model;

namespace Reacao.Codes.Concrete;

// Viga e pilar pré-moldados soltos, com as barras do detalhamento (NBR 9062:2017, 5.3.2).
public sealed partial class ConcreteMemberDesigner
{
    private static MemberCheckResult WithLoosePiece(MemberCheckResult result, StructuralModel model, Member m, IDesignForces forces)
    {
        if (m.Material.Kind != MaterialKind.PrecastConcrete)
            return result;
        MemberCheckResult Refused(string why) => result with { Notes = [.. result.Notes, new CriteriaIssue(CriteriaIssueKind.Error, "PECA_SOLTA_NAO_VERIFICADA",
            $"Saque, transporte e montagem da peça pré-moldada não verificados: {why}", Precast with { Item = "5.3.2" })] };
        var criteria = ConcreteCriteria.For(model, m);
        var early = Math.Min(criteria.EarlyFck, Fck(m.Material) ?? criteria.EarlyFck);
        var column = IsRole(model, m, MemberRole.Column);
        var gamma = m.Material.UnitWeight > 0 ? m.Material.UnitWeight : 25;
        var fyd = Nbr6118.Fyd(500_000);

        double length, g;
        Func<double, (double Positive, double Negative)> resistance; // em x da peça
        List<double> stations;
        if (column)
        {
            if (ColumnFrame(model, m.Id, forces)?.Detail is not { Circle: false } d)
                return Refused("a conta só existe para viga e para pilar retangular.");
            // A peça inteira: todos os lances alinhados, e o trecho dentro do cálice.
            var lifts = new List<Member> { m };
            while (Above(model, lifts[^1]) is { } up && !lifts.Contains(up))
                lifts.Add(up);
            while (model.Members.FirstOrDefault(o => !lifts.Contains(o) && IsRole(model, o, MemberRole.Column) && Above(model, o) == lifts[0]) is { } under)
                lifts.Insert(0, under);
            var foot = lifts[0].Start.Z <= lifts[0].End.Z ? lifts[0].Start : lifts[0].End;
            var deep = model.Foundations.FirstOrDefault(f => f.Columns.Any(c => c.Node == foot.Id))?.Socket?.Embedment ?? 0;
            length = deep + lifts.Sum(o => o.Length);
            g = gamma * lifts.Max(o => o.Section.Area);
            var from = lifts.TakeWhile(o => o != m).Sum(o => o.Length) + (m == lifts[0] ? 0 : deep);
            stations = Stations(from, from + m.Length + (m == lifts[0] ? deep : 0));
            // Nenhum lado de pé é garantido: vale o mais fraco, só com as barras da face tracionada, a 0,5·fyk (5.3.2.2).
            var bar = Math.PI * d.Bars.Diameter * d.Bars.Diameter / 4;
            double Side(Func<(double Y, double Z), double> at, double width, double depth) => d.Positions.Count == 0 ? 0 : d.Positions.Min(at) is var edge
                ? LoosePiece.Resistance(d.Positions.Count(p => at(p) < edge + 1e-3) * bar, width, depth - edge, early, 250_000) : 0;
            var weak = Math.Min(Side(p => p.Y, d.Height, d.Width), Side(p => p.Z, d.Width, d.Height));
            resistance = _ => (weak, weak);
        }
        else
        {
            if (SavedBeamDetail(model, m.Id, forces) is not { } d || SpanOf(model, m) is not { } span)
                return Refused("a viga não tem barras detalhadas.");
            var height = Math.Min(criteria.Precast?.Height ?? d.Height, d.Height);
            var (_, from, along) = PiecesOf(model, m, span).First(p => p.Member == m);
            length = span.Length;
            g = gamma * (m.Section.Area - d.Width * (d.Height - height));
            stations = Stations(from, from + m.Length);
            resistance = x =>
            {
                var own = along ? x - from : from + m.Length - x;
                // shortcut: a barra conta inteira até a ponta, sem o comprimento de ancoragem; descontá-lo se os cortes governarem.
                double Face(bool bottom) => d.Result.Bars.Where(b => b.Bottom == bottom && b.Start <= own + 1e-6 && b.End >= own - 1e-6).ToList() is { Count: > 0 } bars
                    ? LoosePiece.Resistance(bars.Sum(b => b.Quantity * Math.PI * b.Diameter * b.Diameter / 4), d.Width, height - d.Cover - d.Stirrups.Diameter - bars.Max(b => b.Diameter) / 2, early, fyd) : 0;
                // Com capa, as barras de cima ficam no concreto do local: o balanço da alça fica com o concreto simples (NBR 6118, 24.5).
                return (Face(true), height < d.Height - 1e-9 ? LoosePiece.PlainResistance(d.Width, height, early) : Face(false));
            };
        }

        static List<double> Stations(double from, double to) => [.. Enumerable.Range(0, 41).Select(i => from + (to - from) * i / 40)];
        var strength = stations.Select(x => (X: x, R: resistance(x))).ToList();
        (double U, double X, double M, double R) Worst(double a) => strength.Concat(new[] { a, length - a }.Select(x => (X: x, R: resistance(x))))
            .Where(s => s.X >= stations[0] - 1e-9 && s.X <= stations[^1] + 1e-9).Select(s =>
            {
                var (p, n) = LoosePiece.Moments(length, g, a, s.X, column);
                static double Ratio(double md, double mr) => md <= 1e-9 ? 0 : mr > 0 ? md / mr : double.PositiveInfinity;
                var (up, un) = (Ratio(p, s.R.Positive), Ratio(n, s.R.Negative));
                return up >= un ? (up, s.X, p, s.R.Positive) : (un, s.X, -n, s.R.Negative);
            }).MaxBy(s => s.Item1);
        if (criteria.LiftDistance is { } given && given >= length / 2)
            return Refused(string.Create(CultureInfo.GetCultureInfo("pt-BR"), $"a alça a {given:0.##} m da ponta passa do meio da peça de {length:0.##} m."));
        // Peça em várias barras do modelo: cada uma só conhece as próprias barras, e a alça tem de ser a mesma em todas. Vale a de menor momento.
        var whole = stations[0] < 1e-6 && stations[^1] > length - 1e-6;
        var lift = criteria.LiftDistance ?? LoosePiece.Best(length, a => whole ? Worst(a).U
            : Stations(0, length).Concat([a, length - a]).Max(x => LoosePiece.Moments(length, g, a, x, column) is var (p, n) ? Math.Max(p, n) : 0));
        var (u, at, moment, limit) = Worst(lift);
        return result with { Checks = [.. result.Checks, new MemberCheck("PECA_SOLTA", "Peça solta: saque, transporte e montagem", Precast with { Item = "5.3.2" }, "", at, u,
            Step("PECA_SOLTA", string.Create(CultureInfo.GetCultureInfo("pt-BR"), $"Peça de {length:0.##} m suspensa ou apoiada em dois pontos a {lift:0.##} m das pontas{(criteria.LiftDistance is null ? ", a distância que menos exige dela" : "")}{(column ? ", e levantada por um ponto só com o pé no chão" : "")}: essa posição tem de ir ao projeto"),
                "Md = γf·βa·M(g) ≤ MR", u, Sym("g", g, "kN/m", "peso próprio"), Sym("γf·βa", LoosePiece.LoadFactor * LoosePiece.Amplification, "", "1,3 · 1,3 (5.3.2.1 e 5.3.2.2)"), Sym("a", lift, "m", "das pontas às alças"),
                Sym("fck,j", early, "MPa", "concreto no saque, no mínimo 15 (8.2.2.2)"), Sym("σs", column ? 250 : fyd / 1000, "MPa", column ? "0,5·fyk no pilar (5.3.2.2)" : "fyd"),
                Sym("Md", moment, "kN·m", "negativo traciona a face de cima"), Sym("MR", limit, "kN·m", "com as barras da face tracionada"),
                Sym("Fd", LoosePiece.DeviceForce(length, g, lift, column), "kN", "vertical em cada ponto, com βa = 3, para dimensionar o dispositivo (5.3.3)")))] };
    }
}
