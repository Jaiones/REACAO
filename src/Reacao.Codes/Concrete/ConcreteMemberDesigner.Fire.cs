using Reacao.Codes.Concrete.Fire;
using Reacao.Codes.Design;
using Reacao.Codes.Trail;
using Reacao.Core.Model;

namespace Reacao.Codes.Concrete;

// Situação de incêndio (NBR 15200) das vigas e dos pilares, só com o TRRF no critério.
public sealed partial class ConcreteMemberDesigner
{
    private static readonly NormReference FireNorm = new("ABNT NBR 15200", "2024");

    private static CriteriaIssue FirePending(int minutes, string why) => new(CriteriaIssueKind.Note, PendingChecks.Fire,
        $"Incêndio com TRRF de {minutes} min não verificado: {why}.", FireNorm);

    // A norma vale para concretos do grupo I (seção 1).
    private static bool AboveFireScope(ConcreteDesignParameters concrete) => concrete.FckMPa > 50 + 1e-9;

    private const string StrongConcrete = "concreto acima de C50, fora do alcance da norma";

    /// <summary>
    /// Viga pelo método tabular (8.2), aquecida nas laterais e em baixo: largura e c1 das barras de baixo. Contínua (ou de
    /// pórtico) quando os dois apoios do vão têm continuidade e momento negativo; senão, a tabela das biapoiadas.
    /// </summary>
    private static MemberCheck BeamFire(StructuralModel model, Member m, double b, double steel, ConcreteCriteria criteria, int minutes, IDesignForces forces, IEnumerable<string> combinations)
    {
        var cover = criteria.NominalCover(ConcreteKind.Reinforced, CoverElement.BeamOrColumn);
        var saved = model.Reinforcements.FirstOrDefault(r => r.Member == m.Id);
        var stirrup = saved?.Stirrups?.Diameter ?? criteria.StirrupDiameter;
        Detailing.ChosenBars bars;
        if (saved?.Bottom is { } set)
        {
            var gap = Math.Max(Math.Max(0.020, set.Diameter), 1.2 * criteria.Aggregate);
            bars = new(set.Count, set.Diameter, (int)Math.Ceiling(set.Count / Math.Max(1, Math.Floor((b - 2 * (cover + stirrup) + gap) / (set.Diameter + gap) + 1e-9))));
        }
        else
            try { bars = Detailing.BarChoice.ForArea(steel, b, cover, stirrup, criteria.Aggregate, criteria.BarDiameters, criteria.MaxLayers, criteria.BeamFewestBars); }
            catch (ArgumentException) { bars = new(2, criteria.BarDiameters.Min(), 1); }

        var continuous = ContinuousSpan(model, m, forces, combinations);
        // Com mais de uma camada vale o c1 da primeira, a mais quente: a média das camadas que a norma admite é maior.
        var c1 = cover + stirrup + bars.Diameter / 2;
        var (width, need) = FireDesign.Beam(minutes, b, continuous, bars.Layers == 1);
        var u = Math.Max(width / b, need / c1);
        return new MemberCheck("INCENDIO", "Situação de incêndio (método tabular)", FireNorm with { Item = "8.2" }, "", 0, u,
            Step("INCENDIO", continuous ? "Dimensões mínimas da viga contínua ou de pórtico" : "Dimensões mínimas da viga biapoiada", "bmín ≤ b e c1,mín ≤ c1", u,
                Sym("TRRF", minutes, "min", "tempo requerido de resistência ao fogo"), Sym("b", b * 1000, "mm", "largura"), Sym("bmín", width * 1000, "mm", "largura mínima da tabela"),
                Sym("c1", c1 * 1000, "mm", $"do eixo das barras de baixo (φ{(bars.Diameter * 1000).ToString("0.#", System.Globalization.CultureInfo.GetCultureInfo("pt-BR"))}) à face exposta"),
                Sym("c1,mín", need * 1000, "mm", bars.Layers == 1 ? "mínimo, com os 10 mm da barra de canto quando a largura pede" : "mínimo")));
    }

    // Os dois apoios do vão com momento negativo em alguma combinação e sem rótula. Balanço fica como biapoiada, a favor da segurança.
    private static bool ContinuousSpan(StructuralModel model, Member m, IDesignForces forces, IEnumerable<string> combinations)
    {
        if (SpanOf(model, m) is not { FreeEnd: false } span)
            return false;
        var names = combinations.ToList();
        return Hogging(span.From, m.Start) && Hogging(span.To, m.End);

        bool Hogging(Node support, Node at)
        {
            var current = m;
            while (!ReferenceEquals(at, support))
            {
                if (ContinuesAt(model, current, at) is not { } next)
                    return false;
                current = model.GetMember(next);
                at = ReferenceEquals(current.Start, at) ? current.End : current.Start;
            }

            var start = ReferenceEquals(current.Start, support);
            return names.Any(c => forces.Stations(current.Id, c) is { Count: > 0 } s
                && -(start ? s[0] : s[^1]).My is var hog && hog > 0.05 * s.Max(f => Math.Abs(f.My)) && hog > 1e-6);
        }
    }

    /// <summary>
    /// Pilar com todas as faces expostas e 70 % dos esforços de cálculo, sem vento nem sismo quando há combinação sem eles (8.1):
    /// método analítico (8.3.2) e, fora do alcance dele ou sem passar nele, o tabular geral (Anexo E); pilar-parede pela Tabela 13.
    /// NRd é a normal que esgota a seção com a excentricidade total (2ª ordem incluída); governa a combinação mais carregada.
    /// </summary>
    /// <param name="demands">Um item por caso de momentos: 1ª ordem (<c>First</c>, em y e z) e o total (<c>My</c>, <c>Mz</c>).</param>
    private static (MemberCheck? Check, CriteriaIssue? Note) ColumnFireCheck(StructuralModel model, Member m, double b, double h, double ac, double leY, double leZ,
        IReadOnlyList<(string Combination, double Nd, (double Y, double Z) First, double My, double Mz)> demands, Func<double, double, double, double> utilization,
        ConcreteDesignParameters concrete, ConcreteCriteria criteria, int minutes, bool circle, Detailing.AdoptedBars? chosen)
    {
        if (AboveFireScope(concrete))
            return (null, FirePending(minutes, StrongConcrete));
        var quiet = demands.Where(d => model.Combinations.FirstOrDefault(c => c.Name == d.Combination)?.Terms.Any(t => t.Factor != 0 && t.Case.Nature is LoadNature.Wind or LoadNature.Seismic) != true).ToList();
        var acting = quiet.Count > 0 ? quiet : demands;
        if (acting.Count == 0 || acting.Any(d => d.Nd <= 0))
            return (null, FirePending(minutes, "pilar com tração em alguma combinação última"));
        // μ = 1/λ, com λ o múltiplo dos esforços que esgota a seção; a combinação que cabe no λ já achado não governa.
        var (scale, worst) = (double.PositiveInfinity, acting[0]);
        foreach (var d in acting)
        {
            bool Fits(double k) => utilization(k * d.Nd, k * d.My, k * d.Mz) <= 1;
            if (double.IsFinite(scale) && Fits(scale))
                continue;
            var (low, high) = (0.0, 1.0);
            while (Fits(high) && high < 1e3)
                (low, high) = (high, 2 * high);
            for (var i = 0; i < 25; i++)
                if ((low + high) / 2 is var mid && Fits(mid)) low = mid; else high = mid;
            (scale, worst) = (low, d);
        }

        var saved = model.Reinforcements.FirstOrDefault(r => r.Member == m.Id);
        var cover = criteria.NominalCover(ConcreteKind.Reinforced, CoverElement.BeamOrColumn);
        var bars = saved?.Longitudinal is { } set ? new Detailing.AdoptedBars(set.Count, set.Diameter) : chosen;
        if (bars is null || scale <= 0)
            return (null, FirePending(minutes, "sem barras que atendam à situação normal"));
        var c1 = cover + (saved?.Stirrups?.Diameter ?? criteria.StirrupDiameter) + bars.Diameter / 2;
        var (mu, least) = (0.7 / scale, Math.Min(b, h));
        TrailSymbol[] common = [Sym("TRRF", minutes, "min", "tempo requerido de resistência ao fogo"), Sym("μfi", mu, "", "0,7·NSd/NRd"), Sym("c1", c1 * 1000, "mm", "do eixo das barras à face")];

        if (!circle && Math.Max(b, h) >= 5 * least - 1e-9)
        {
            var wall = FireDesign.Wall(minutes, mu, m.Length / least);
            if (wall.Problem is { } outside)
                return (null, FirePending(minutes, $"a tabela do pilar-parede não vale porque {outside}"));
            var uw = Math.Max(wall.Width / least, wall.C1 / c1);
            return (new MemberCheck("INCENDIO", "Situação de incêndio (método tabular, pilar-parede)", FireNorm with { Item = "8.2.4, Tabela 13" }, worst.Combination, 0, uw,
                Step("INCENDIO", "Dimensões mínimas do pilar-parede com duas ou mais faces expostas", "bmín ≤ b e c1,mín ≤ c1", uw,
                    [.. common, Sym("b", least * 1000, "mm", "espessura"), Sym("bmín", wall.Width * 1000, "mm", "espessura mínima da tabela"), Sym("c1,mín", wall.C1 * 1000, "mm", "mínimo da tabela")])), null);
        }

        // e ≤ 0,15·b só com a da análise: a mínima (1,5 cm + 0,03·b) passa disso só abaixo de b = 12,5 cm.
        var r = FireDesign.Column(mu, c1, Math.Max(leY, leZ), ac, least, Math.Max(b, h), bars.Count, bars.Area, acting.Max(d => Math.Max(d.First.Y, d.First.Z) / d.Nd));
        var analytic = r.OutOfRange is not null ? null : (r.Minutes > 0 ? minutes / r.Minutes : double.PositiveInfinity) is var u
            ? new MemberCheck("INCENDIO", "Situação de incêndio (método analítico)", FireNorm with { Item = "8.3.2" }, worst.Combination, 0, u,
                Step("INCENDIO", "Tempo de resistência ao fogo do pilar, todas as faces expostas", "TRRF ≤ TRF = 120·[(Rμ + Ra + Rl + Rb + Rn)/120]^1,8", u,
                    [.. common, Sym("TRF", r.Minutes, "min", "tempo de resistência ao fogo"), Sym("ℓe,fi", Math.Max(leY, leZ), "m", "comprimento equivalente, igual ao da situação normal"),
                    Sym("Rμ", r.Rmu, "", "83·(1 − μfi)"), Sym("Ra", r.Ra, "", "1,6·(c1 − 30)"), Sym("Rl", r.Rl, "", "9,6·(5 − ℓe,fi)"), Sym("Rb", r.Rb, "", "0,09·b'"), Sym("Rn", r.Rn, "", "12 com mais de 4 barras")])) : null;
        if (analytic is { Ok: true })
            return (analytic, null);

        var (general, why) = ColumnFireTables(b, h, ac, leY, leZ, acting, concrete, criteria, minutes, circle, bars, c1, common);
        return general is not null && !(analytic?.Utilization <= general.Utilization) ? (general, null)
            : analytic is not null ? (analytic, null)
            : (null, FirePending(minutes, $"o método analítico não vale porque {r.OutOfRange}, nem o do Anexo E, porque {why}"));
    }

    // Anexo E em cada eixo e em cada combinação; N e M de 1ª ordem a 70 %, de onde νfi = NSd/(Ac·fcd + As·fyd).
    private static (MemberCheck? Check, string? Problem) ColumnFireTables(double b, double h, double ac, double leY, double leZ,
        IReadOnlyList<(string Combination, double Nd, (double Y, double Z) First, double My, double Mz)> acting, ConcreteDesignParameters concrete,
        ConcreteCriteria criteria, int minutes, bool circle, Detailing.AdoptedBars bars, double c1, TrailSymbol[] common)
    {
        if (minutes >= 90 && bars.Area >= 0.02 * ac && !circle && (bars.Count <= 4 || criteria.ColumnLongFaces))
            return (null, "com 2 % de armadura ou mais as barras precisam estar distribuídas nos quatro lados (E.2)");
        var (least, steel) = (Math.Min(b, h), bars.Area * Nbr6118.Fyd(500_000));
        var omega = steel / (ac * concrete.Fcd);
        MemberCheck? worst = null;
        foreach (var (combination, nd, first) in acting.Select(d => (d.Combination, d.Nd, d.First)).Distinct())
            foreach (var (axis, le, depth, moment) in new[] { ("y", leY, h, first.Y), ("z", leZ, b, first.Z) })
            {
                var nu = nd / (ac * concrete.Fcd + steel);
                var lambda = le / (circle ? b / 4 : depth / Math.Sqrt(12));
                var e = Math.Max(moment / nd, 0.015 + 0.03 * depth);
                var need = FireDesign.General(minutes, omega, nu, lambda, e, least, c1);
                if (need.Problem is { } problem)
                {
                    // Nenhuma linha das tabelas aceita menos de 150/25: reprova, qualquer que seja o limite que faltou.
                    if (least >= 0.15 - 1e-9)
                        return (null, problem);
                    need = new(0.15, 0.025);
                }

                var u = Math.Max(need.Width / least, need.C1 / c1);
                if (u <= worst?.Utilization)
                    continue;
                worst = new MemberCheck("INCENDIO", "Situação de incêndio (método tabular geral)", FireNorm with { Item = "Anexo E" }, combination, 0, u,
                    Step("INCENDIO", $"Dimensões mínimas do pilar, todas as faces expostas (em torno de {axis})", "bmín ≤ b e c1,mín ≤ c1", u,
                        [.. common, Sym("b", least * 1000, "mm", circle ? "diâmetro" : "menor dimensão"), Sym("bmín", need.Width * 1000, "mm", "largura mínima com este c1, interpolada nas Tabelas E.1 a E.9"),
                        Sym("c1,mín", need.C1 * 1000, "mm", "menor c1 das tabelas"), Sym("ω", omega, "", "As·fyd/(Ac·fcd)"), Sym("νfi", nu, "", "0,7·N0Sd/[0,7·(Ac·fcd + As·fyd)]"),
                        Sym("λfi", lambda, "", "ℓe,fi/r, com ℓe,fi igual ao da situação normal"), Sym("e", e * 1000, "mm", "excentricidade de 1ª ordem, com a mínima da NBR 6118")]));
            }

        return (worst, null);
    }
}
