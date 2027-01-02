using System.Globalization;
using Reacao.Codes.Concrete.Detailing;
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

        double length, g, depth;
        AdoptedStirrups hoops;
        List<Func<double, (PieceFace Positive, PieceFace Negative)>> sides; // em x da peça; no pilar, um por posição deitado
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
            Func<double, (PieceFace, PieceFace)> Side(Func<(double Y, double Z), double> at, double width, double height)
            {
                var edge = d.Positions.Count == 0 ? height / 2 : d.Positions.Min(at);
                var face = new PieceFace(d.Positions.Count(p => at(p) < edge + 1e-3) * bar, d.Bars.Diameter, width, height, height - edge, 250_000);
                return _ => (face, face);
            }

            sides = [Side(p => p.Y, d.Height, d.Width), Side(p => p.Z, d.Width, d.Height)];
            (hoops, depth) = (d.Stirrups, Math.Min(d.Width, d.Height) - d.Cover);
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
            (hoops, depth) = (d.Stirrups, height - d.Cover);
            sides = [x =>
            {
                var own = along ? x - from : from + m.Length - x;
                // shortcut: a barra conta inteira até a ponta, sem o comprimento de ancoragem; descontá-lo se os cortes governarem.
                PieceFace Face(bool bottom) => d.Result.Bars.Where(b => b.Bottom == bottom && b.Start <= own + 1e-6 && b.End >= own - 1e-6).ToList() is { Count: > 0 } bars
                    ? new(bars.Sum(b => b.Quantity * Math.PI * b.Diameter * b.Diameter / 4), bars.Max(b => b.Diameter), d.Width, height, height - d.Cover - d.Stirrups.Diameter - bars.Max(b => b.Diameter) / 2, fyd)
                    : new(0, 0, d.Width, height, height - d.Cover, fyd);
                // Com capa, as barras de cima ficam no concreto do local: o balanço da alça fica com o concreto simples (NBR 6118, 24.5).
                return (Face(true), height < d.Height - 1e-9 ? new(0, 0, d.Width, height, height - d.Cover, fyd, Plain: true) : Face(false));
            }];
        }

        double Strength(PieceFace f) => f.Plain ? LoosePiece.PlainResistance(f.B, f.H, early) : LoosePiece.Resistance(f.Steel, f.B, f.D, early, f.Stress);

        static List<double> Stations(double from, double to) => [.. Enumerable.Range(0, 41).Select(i => from + (to - from) * i / 40)];
        // Em cada seção, face tracionada e posição: o momento e a face que o recebe.
        IEnumerable<(double X, double M, double Sign, PieceFace Face)> Demands(double a) => stations.Concat([a, length - a])
            .Where(x => x >= stations[0] - 1e-9 && x <= stations[^1] + 1e-9).SelectMany(x =>
            {
                var (p, n) = LoosePiece.Moments(length, g, a, x, column);
                return sides.Select(side => side(x)).SelectMany(f => new[] { (x, p, 1.0, f.Positive), (x, n, -1.0, f.Negative) });
            });
        static double Ratio(double md, double mr) => md <= 1e-9 ? 0 : mr > 0 ? md / mr : double.PositiveInfinity;
        (double U, double X, double M, double R) Worst(double a) => Demands(a).Select(s => (Ratio(s.M, Strength(s.Face)), s.X, s.Sign * s.M, Strength(s.Face))).MaxBy(s => s.Item1);
        if (criteria.LiftDistance is { } given && given >= length / 2)
            return Refused(string.Create(CultureInfo.GetCultureInfo("pt-BR"), $"a alça a {given:0.##} m da ponta passa do meio da peça de {length:0.##} m."));
        // Peça em várias barras do modelo: cada uma só conhece as próprias barras, e a alça tem de ser a mesma em todas. Vale a de menor momento.
        var whole = stations[0] < 1e-6 && stations[^1] > length - 1e-6;
        var lift = criteria.LiftDistance ?? LoosePiece.Best(length, a => whole ? Worst(a).U
            : Stations(0, length).Concat([a, length - a]).Max(x => LoosePiece.Moments(length, g, a, x, column) is var (p, n) ? Math.Max(p, n) : 0));
        var (u, at, moment, limit) = Worst(lift);
        var pt = CultureInfo.GetCultureInfo("pt-BR");
        var vertical = LoosePiece.DeviceForce(length, g, lift, column);

        // Cortante: o maior da peça, na menor das seções.
        var vd = LoosePiece.Shear(length, g, lift, column);
        var (vr, thin) = sides.Select(side => side(stations[0]).Positive).Select(f => (LoosePiece.ShearStrength(f.B, f.D, hoops.AreaPerLength, early), f)).MinBy(v => v.Item1);

        // Fissuração, com βa e sem γf: ou a seção não fissura, ou a abertura fica no limite do critério.
        var crack = Demands(lift).Select(s =>
        {
            var ms = s.M / LoosePiece.LoadFactor;
            var (mr, wk) = LoosePiece.Cracks(ms, s.Face.Steel, s.Face.Diameter, s.Face.B, s.Face.H, s.Face.D, early);
            return (U: ms <= mr ? ms / mr : wk / criteria.CrackWidthLimit, s.X, Ms: s.Sign * ms, Mr: mr, Wk: ms <= mr ? 0 : wk);
        }).MaxBy(s => s.U);

        List<MemberCheck> checks =
        [
            new("PECA_SOLTA", "Peça solta: saque, transporte e montagem", Precast with { Item = "5.3.2" }, "", at, u,
                Step("PECA_SOLTA", string.Create(pt, $"Peça de {length:0.##} m suspensa ou apoiada em dois pontos a {lift:0.##} m das pontas{(criteria.LiftDistance is null ? ", a distância que menos exige dela" : "")}{(column ? ", e levantada por um ponto só com o pé no chão" : "")}: essa posição tem de ir ao projeto"),
                    "Md = γf·βa·M(g) ≤ MR", u, Sym("g", g, "kN/m", "peso próprio"), Sym("γf·βa", LoosePiece.LoadFactor * LoosePiece.Amplification, "", "1,3 · 1,3 (5.3.2.1 e 5.3.2.2)"), Sym("a", lift, "m", "das pontas às alças"),
                    Sym("fck,j", early, "MPa", "concreto no saque, no mínimo 15 (8.2.2.2)"), Sym("σs", column ? 250 : fyd / 1000, "MPa", column ? "0,5·fyk no pilar (5.3.2.2)" : "fyd"),
                    Sym("Md", moment, "kN·m", "negativo traciona a face de cima"), Sym("MR", limit, "kN·m", "com as barras da face tracionada"),
                    Sym("Fd", vertical, "kN", "vertical em cada ponto, com βa = 3, para dimensionar o dispositivo (5.3.3)"))),
            new("PECA_SOLTA_CORTANTE", "Peça solta: cortante", Norm with { Item = "17.4.2.2" }, "", lift, vd / vr,
                Step("PECA_SOLTA_CORTANTE", $"Cortante junto ao ponto de içamento, com o concreto do saque e os estribos da peça, {hoops}", "VSd ≤ mín(VRd2; Vc0 + Vsw)", vd / vr,
                    Sym("VSd", vd, "kN", "γf·βa·V(g) (NBR 9062, 5.3.2)"), Sym("VRd", vr, "kN", "modelo I, sem armadura inclinada"), Sym("b", thin.B, "m", "largura"), Sym("d", thin.D, "m", "altura útil"),
                    Sym("fck,j", early, "MPa", "concreto no saque"))),
            new("PECA_SOLTA_FISSURACAO", "Peça solta: fissuração", Norm with { Item = "17.3.1 e 17.3.3.2" }, "", crack.X, crack.U,
                Step("PECA_SOLTA_FISSURACAO", crack.Wk > 0 ? "A peça fissura, e a abertura é conferida" : "A seção não fissura no içamento", "Ms ≤ Mr, ou wk ≤ wk,lim", crack.U,
                    Sym("Ms", crack.Ms, "kN·m", "βa·M(g), sem γf"), Sym("Mr", crack.Mr, "kN·m", "momento de fissuração, com fctk,inf do saque"),
                    Sym("wk", crack.Wk * 1000, "mm", "abertura característica, zero sem fissura"), Sym("wk,lim", criteria.CrackWidthLimit * 1000, "mm", "limite do critério (Tabela 13.4)"))),
        ];
        List<CriteriaIssue> notes = [];
        var sling = criteria.SlingAngle;
        var pull = vertical / 3 * LoosePiece.Amplification / Math.Tan(sling * Math.PI / 180);
        if (LoosePiece.Loop(vertical, sling, early) is { } loop)
            checks.Add(new("ALCA", "Alça de içamento", Precast with { Item = "5.3.3" }, "", lift, loop.Leg / loop.Strength,
                Step("ALCA", string.Create(pt, $"Uma alça em U por ponto, φ{loop.Diameter * 1000:0.#} liso de aço ASTM A36, com {Math.Ceiling(loop.Anchorage * 100 - 1e-6):0} cm de cada perna no concreto e gancho na ponta{(loop.Anchorage > depth ? string.Create(pt, $": a peça tem {depth * 100:0} cm de fundo, e o resto da perna vai dobrado ao longo dela") : "")}"),
                    "F = Fd/(2·sen β) ≤ k·As·fyd", loop.Leg / loop.Strength, Sym("Fd", vertical, "kN", "vertical no ponto, com γf·βa = 1,3·3"), Sym("β", sling, "°", "do cabo com a peça, no mínimo 45 (5.3.3.2)"),
                    Sym("F", loop.Leg, "kN", "em cada perna"), Sym("k·As·fyd", loop.Strength, "kN", "com a redução da dobra (El Debs, 2000, Tabela 3.9)"), Sym("ℓb", loop.Anchorage, "m", "barra lisa com gancho (NBR 6118, 9.4.2.5)"))));
        else
            notes.Add(new(CriteriaIssueKind.Note, "ALCA_ESPECIAL", string.Create(pt, $"Nem uma alça de φ25 em aço ASTM A36 basta para {vertical:0} kN por ponto com o cabo a {sling:0}°: use cabo de aço, cordoalha ou dispositivo de fabricante para essa força, ou aumente o ângulo do cabo. Essa alça não é dimensionada."), Precast with { Item = "5.3.3" }));
        notes.Add(new(CriteriaIssueKind.Note, "PECA_SOLTA_PENDENTE", string.Create(pt, $"Falta conferir à mão no içamento: as tensões do concreto junto à alça e a armadura de reforço dela (5.3.3.3){(pull > 0.05 ? string.Create(pt, $", e a estabilidade da peça com os {pull:0.#} kN de compressão que o cabo a {sling:0}° traz (5.3.3.2)") : "")}."), Precast with { Item = "5.3.3" }));
        return result with { Checks = [.. result.Checks, .. checks], Notes = [.. result.Notes, .. notes] };
    }

    // Face tracionada da peça solta numa seção: aço, bitola, largura, altura, altura útil e a tensão que o aço pode levar.
    private sealed record PieceFace(double Steel, double Diameter, double B, double H, double D, double Stress, bool Plain = false);
}
