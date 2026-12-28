using Reacao.Codes.Concrete.Fire;
using Reacao.Codes.Design;
using Reacao.Codes.Trail;
using Reacao.Core.Model;

namespace Reacao.Codes.Concrete;

// Situação de incêndio (NBR 15200) das vigas e dos pilares, só com o TRRF no critério.
public sealed partial class ConcreteMemberDesigner
{
    private static readonly NormReference FireNorm = new("ABNT NBR 15200", "2012");

    private static CriteriaIssue FirePending(int minutes, string why) => new(CriteriaIssueKind.Note, PendingChecks.Fire,
        $"Incêndio com TRRF de {minutes} min não verificado: {why}.", FireNorm);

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
        var (width, need) = FireDesign.Beam(minutes, b, continuous, bars.Layers == 1, bars.Area > 0 ? steel / bars.Area : 1);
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
    /// Pilar pelo método analítico (8.3), todas as faces expostas, NSd,fi = 0,7·NSd: NRd é a normal que esgota a seção com a
    /// excentricidade total (2ª ordem incluída) de cada combinação última, e governa a mais carregada.
    /// </summary>
    private static (MemberCheck? Check, CriteriaIssue? Note) ColumnFireCheck(StructuralModel model, Member m, double b, double h, double ac, double le,
        IReadOnlyList<(string Combination, double Nd, double Md1, double My, double Mz)> demands, Func<double, double, double, double> utilization, double steel, ConcreteCriteria criteria, int minutes, bool circle, double above)
    {
        if (demands.Where(d => d.Nd > 0).ToList() is not { Count: > 0 } loaded || demands.Any(d => d.Nd <= 0))
            return (null, FirePending(minutes, "pilar com tração em alguma combinação última"));
        if (Math.Max(b, h) >= 5 * Math.Min(b, h) - 1e-9)
            return (null, FirePending(minutes, "pilar-parede, que tem tabela própria na norma"));
        // μ = 1/λ, com λ o múltiplo dos esforços que esgota a seção; a combinação que cabe no λ já achado não governa.
        var (scale, worst) = (double.PositiveInfinity, loaded[0]);
        foreach (var d in loaded)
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
        var bars = saved?.Longitudinal is { } set ? new Detailing.AdoptedBars(set.Count, set.Diameter) : AutoColumnBars(b, h, circle, steel, criteria, above);
        if (bars is null || scale <= 0)
            return (null, FirePending(minutes, "sem barras que atendam à situação normal"));
        var c1 = cover + (saved?.Stirrups?.Diameter ?? criteria.StirrupDiameter) + bars.Diameter / 2;
        // A excentricidade de 1ª ordem em incêndio não leva o vento nem o sismo, quando há combinação sem eles.
        var quiet = loaded.Where(d => model.Combinations.FirstOrDefault(c => c.Name == d.Combination)?.Terms.Any(t => t.Factor != 0 && t.Case.Nature is LoadNature.Wind or LoadNature.Seismic) != true).ToList();
        var e = (quiet.Count > 0 ? quiet : loaded).Max(d => d.Md1 / d.Nd);
        var mu = 0.7 / scale;
        var r = FireDesign.Column(mu, c1, le, ac, Math.Min(b, h), Math.Max(b, h), bars.Count, bars.Area, e);
        if (r.OutOfRange is { } problem)
            return (null, FirePending(minutes, $"o método analítico não vale porque {problem}"));
        var u = r.Minutes > 0 ? minutes / r.Minutes : double.PositiveInfinity;
        return (new MemberCheck("INCENDIO", "Situação de incêndio (método analítico)", FireNorm with { Item = "8.3" }, worst.Combination, 0, u,
            Step("INCENDIO", "Tempo de resistência ao fogo do pilar, todas as faces expostas", "TRRF ≤ TRF = 120·[(Rμ + Ra + Rl + Rb + Rn)/120]^1,8", u,
                Sym("TRRF", minutes, "min", "tempo requerido de resistência ao fogo"), Sym("TRF", r.Minutes, "min", "tempo de resistência ao fogo"),
                Sym("μfi", mu, "", "0,7·NSd/NRd"), Sym("c1", c1 * 1000, "mm", "do eixo das barras à face"), Sym("ℓe,fi", le, "m", "comprimento equivalente, igual ao da situação normal"),
                Sym("Rμ", r.Rmu, "", "83·(1 − μfi)"), Sym("Ra", r.Ra, "", "1,6·(c1 − 30)"), Sym("Rl", r.Rl, "", "9,6·(5 − ℓe,fi)"), Sym("Rb", r.Rb, "", "0,09·b'"), Sym("Rn", r.Rn, "", "12 com mais de 4 barras"))), null);
    }
}
