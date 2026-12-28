using Reacao.Codes.Design;
using Reacao.Core.Model;

namespace Reacao.Codes.Concrete.Foundations;

/// <summary>Sapata redimensionada: a gravada, a proposta e a verificação da proposta (Ok se nada falha).</summary>
public sealed record FootingResize(Foundation Before, Foundation After, MemberCheckResult Check)
{
    public bool Ok => Check.Status != CheckStatus.Fails && Check.Status != CheckStatus.NotChecked;

    public bool Changed => Before != After;
}

public static partial class FoundationDesigner
{
    /// <summary>A sapata com as medidas mínimas e o múltiplo dos lados do escritório (<see cref="ConcreteCriteria.FootingMinSide"/>); a mesma se já os atende.</summary>
    public static Foundation WithOfficeSizes(Foundation f, ConcreteCriteria criteria)
    {
        ArgumentNullException.ThrowIfNull(f);
        ArgumentNullException.ThrowIfNull(criteria);
        var (a, b) = (Side(f.A, criteria), Side(f.B, criteria));
        var sized = a > f.A + 1e-9 || b > f.B + 1e-9 ? f with { A = a, B = b, Bars = Rebar(f, a, b) } : f;
        return sized.H < criteria.FootingMinHeight - 1e-9 ? sized with { H = criteria.FootingMinHeight } : sized;
    }

    private static double Side(double v, ConcreteCriteria criteria)
    {
        var side = Math.Max(v, criteria.FootingMinSide);
        return criteria.FootingSideStep is > 0 and var m ? Math.Round(Math.Ceiling(Math.Round(side / m, 6)) * m, 6) : side;
    }

    /// <summary>
    /// Propõe dimensões para a sapata isolada que não atende (a flexível primeiro sobe h até ficar rígida): cresce a e b de <paramref name="step"/> em
    /// <paramref name="step"/> com balanços iguais (a − ap = b − bp, a prática que iguala as armaduras nas duas
    /// direções) e h subindo de 5 em 5 cm até ficar rígida (h ≥ (a − ap)/3, 22.6.1), até todas as verificações
    /// atenderem. As barras gravadas mantêm φ e espaçamento, com a quantidade refeita para a nova largura e, se o tirante da nova sapata pedir mais, mais barras do mesmo φ. Não grava
    /// nada; o cobrimento abaixo do mínimo em contato com o solo sobe para ele; sapata que já atende volta igual. Sem solução até <paramref name="maxSide"/>, devolve a última tentativa
    /// com <see cref="FootingResize.Ok"/> falso (pede bloco sobre estacas ou outra solução). Com pilarete, os esforços
    /// descem até a sapata como em <see cref="Check"/>. <paramref name="starters"/> é a altura acima do cobrimento que ancora as
    /// barras do pilar (<see cref="ConcreteMemberDesigner.StarterHeight"/>). As medidas do escritório (<see cref="WithOfficeSizes"/>)
    /// são o ponto de partida; com o múltiplo, os balanços podem diferir até ele.
    /// </summary>
    public static FootingResize Resize(Foundation f, Func<int, IReadOnlyList<FoundationLoad>> loadsAt, Func<int, (double X, double Y)> nodeXY,
        double step = 0.05, double maxSide = 6, (double Height, bool PlateBuried) pedestal = default, ConcreteCriteria? criteria = null, bool seismic = false, double starters = 0)
    {
        ArgumentNullException.ThrowIfNull(f);
        if (f.Kind != FoundationKind.Footing || f.Columns.Count != 1 || !(step > 0))
            throw new ArgumentException("Redimensiona só sapata isolada de um pilar, com passo maior que zero.");
        var column = f.Columns[0];
        // Sapata flexível sobe h primeiro: sem isso nem chega a ser verificada pelo modelo de bielas.
        // Cobrimento abaixo do mínimo sobe para ele: crescer a sapata não o resolve, e ela ia até o maior lado.
        var cover = Nbr6118.NominalCover(ConcreteKind.Reinforced, CoverElement.SoilContact, (criteria ?? ConcreteCriteria.Default).Exposure, (criteria ?? ConcreteCriteria.Default).RigorousControl);
        cover = Math.Max(f.Cover, cover);
        var office = criteria ?? ConcreteCriteria.Default;
        var sized = WithOfficeSizes(f, office);
        var tall = sized.H;
        while (tall < cover + starters - 1e-9)
            tall = Math.Round(tall + 0.05, 6);
        var current = sized with { H = Rigid(sized.A, sized.B, tall), Cover = cover };
        var check = Check(current, loadsAt, nodeXY, criteria, seismic: seismic, pedestal: pedestal);
        while (Short(check) && current.A + step <= maxSide + 1e-9)
        {
            // Balanço comum: o maior dos dois, mais um passo.
            var overhang = Math.Max(current.A - column.Ap, current.B - column.Bp) + step;
            var (a, b) = (Side(Math.Round(column.Ap + overhang, 6), office), Side(Math.Round(column.Bp + overhang, 6), office));
            current = current with { A = a, B = b, H = Rigid(a, b, current.H), Bars = Rebar(current, a, b) };
            check = Check(current, loadsAt, nodeXY, criteria, seismic: seismic, pedestal: pedestal);
        }

        // A malha gravada que não cobre o tirante da nova sapata ganha barras (mesmo φ, espaçamento menor).
        if (current.Bars is { Count: > 0 } && check.Checks.FirstOrDefault(c => c.Trail.Symbols.Any(x => x.Name == "As,a")) is { } tie)
        {
            var bars = current.Bars;
            List<FoundationBars> more = [.. bars.Select(bar => bar.Position.Trim().ToLowerInvariant() is "a" or "b" && Need(tie, bar.Position.Trim().ToLowerInvariant()) is var need
                && Have(bars, bar.Position) is var have && have > 0 && need > have
                ? Spread(bar with { Count = (int)Math.Ceiling(bar.Count * need / have - 1e-9) }, current) : bar)];
            if (!more.SequenceEqual(bars))
            {
                current = current with { Bars = more };
                check = Check(current, loadsAt, nodeXY, criteria, seismic: seismic, pedestal: pedestal);
            }
        }

        return new FootingResize(f, current, check);

        static double Need(MemberCheck tie, string position) =>
            tie.Trail.Symbols.First(x => x.Name == "As," + position).Value is var v && double.IsFinite(v) ? v / 1e4 : 0;
        static double Have(IReadOnlyList<FoundationBars> bars, string position) => bars
            .Where(x => x.Position.Trim().Equals(position.Trim(), StringComparison.OrdinalIgnoreCase)).Sum(x => x.Count * Math.PI * x.Diameter * x.Diameter / 4);
        static FoundationBars Spread(FoundationBars bar, Foundation g) => bar.Spacing is null || bar.Count < 2 ? bar
            : bar with { Spacing = Math.Floor(((bar.Position.Trim() == "a" ? g.B : g.A) - 2 * g.Cover) / (bar.Count - 1) * 100) / 100 };

        // A malha gravada não se resolve crescendo a sapata: ela é refeita no fim.
        static bool Short(MemberCheckResult c) => c.Checks.Any(k => k.Id != "ARMADURA_ADOTADA" && k.Utilization > 1);

        double Rigid(double a, double b, double h)
        {
            while (!SpreadFooting.IsRigid(a, b, column.Ap, column.Bp, h))
                h = Math.Round(h + 0.05, 6);
            return h;
        }
    }

    // Mesmo φ e espaçamento das barras gravadas na nova largura: "a" se distribui ao longo de b e "b" ao longo de a.
    private static IReadOnlyList<FoundationBars>? Rebar(Foundation f, double a, double b) => f.Bars?.Select(bar =>
    {
        var (oldWidth, width) = bar.Position == "a" ? (f.B, b) : (f.A, a);
        var spacing = bar.Spacing ?? (bar.Count > 1 ? (oldWidth - 2 * f.Cover) / (bar.Count - 1) : oldWidth);
        return bar with { Count = Math.Max(bar.Count, (int)Math.Floor((width - 2 * f.Cover) / spacing + 1e-9) + 1) };
    }).ToList();
}
