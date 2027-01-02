using Reacao.Codes.Design;
using Reacao.Core.Model;

namespace Reacao.Codes.Concrete.Foundations;

/// <summary>Sapata redimensionada: a gravada, a proposta e a verificação da proposta (Ok se nada falha).</summary>
public sealed record FootingResize(Foundation Before, Foundation After, MemberCheckResult Check)
{
    public bool Ok => Check.Status != CheckStatus.Fails && Check.Status != CheckStatus.NotChecked;

    public bool Changed => Before != After;
}

/// <summary>Faixa de cada lado da sapata dimensionada (m): o máximo que o vizinho deixa, ou o lado que não pode mudar (mínimo igual ao máximo).</summary>
public sealed record FootingSides(double MinA = 0, double MinB = 0, double MaxA = double.PositiveInfinity, double MaxB = double.PositiveInfinity)
{
    public static FootingSides Free { get; } = new();

    public bool Holds(Foundation f) => f is not null && f.A <= MaxA + 1e-9 && f.B <= MaxB + 1e-9;
}

public static partial class FoundationDesigner
{
    // Lado maior até 2,5 vezes o menor quando um dos dois está preso (prática): mais comprida que isso, a saída é a sapata associada.
    private const double LongestRatio = 2.5;

    /// <summary>Menor altura de partida da sapata dimensionada do zero, m (prática); a rigidez e as esperas pedem mais.</summary>
    private const double MinimumHeight = 0.25;

    // NBR 6122:2019, 7.7.1: cobrado na sapata isolada; na de divisa e na associada, piso prático só do dimensionamento automático.
    private const double MinimumSide = 0.60;

    /// <summary>A sapata com as medidas mínimas e o múltiplo dos lados do escritório (<see cref="ConcreteCriteria.FootingMinSide"/>); a mesma se já os atende.</summary>
    public static Foundation WithOfficeSizes(Foundation f, ConcreteCriteria criteria)
    {
        ArgumentNullException.ThrowIfNull(f);
        ArgumentNullException.ThrowIfNull(criteria);
        var (a, b) = (Side(f.A, criteria), Side(f.B, criteria));
        var sized = a > f.A + 1e-9 || b > f.B + 1e-9 ? f with { A = a, B = b, Bars = Rebar(f, a, b, fewer: false) } : f;
        return sized.H < criteria.FootingMinHeight - 1e-9 ? sized with { H = criteria.FootingMinHeight } : sized;
    }

    /// <summary>A sapata com as medidas de <paramref name="model"/> e a malha dela estendida até elas, com o mesmo φ e espaçamento.</summary>
    public static Foundation SizedAs(Foundation f, Foundation model)
    {
        ArgumentNullException.ThrowIfNull(f);
        ArgumentNullException.ThrowIfNull(model);
        return f with { A = model.A, B = model.B, H = model.H, EdgeHeight = model.EdgeHeight, TopMargin = model.TopMargin, Bars = Rebar(f, model.A, model.B, fewer: false) };
    }

    private static double Side(double v, ConcreteCriteria criteria)
    {
        var side = Math.Max(v, criteria.FootingMinSide);
        return criteria.FootingSideStep is > 0 and var m ? Math.Round(Math.Ceiling(Math.Round(side / m, 6)) * m, 6) : side;
    }

    /// <summary>
    /// Propõe a menor sapata isolada que atende a todas as verificações. A base cresce de
    /// <paramref name="step"/> em <paramref name="step"/> com balanços iguais (a − ap = b − bp, a prática que iguala as
    /// armaduras nas duas direções; Bastos, "Sapatas de fundação", UNESP, 2023, 1.6.3.1); em cada base, h parte da menor
    /// rígida (h ≥ (a − ap)/3, 22.6.1) que ancora o pilar e sobe de 5 em 5 cm quando o que falta não é solo. Fica a primeira
    /// base que atende; uma maior só entra se poupar mais de 10 % do concreto (a menor precisou de altura extra). As barras
    /// gravadas mantêm φ e espaçamento, com a quantidade refeita para a nova largura e, se o tirante da nova sapata pedir mais, mais barras do mesmo φ. Não grava
    /// nada; o cobrimento abaixo do mínimo em contato com o solo sobe para ele. Sem solução até <paramref name="maxSide"/>, devolve a última tentativa
    /// com <see cref="FootingResize.Ok"/> falso (pede bloco sobre estacas ou outra solução). Com pilarete, os esforços
    /// descem até a sapata como em <see cref="Check"/>. <paramref name="starters"/> é a altura acima do cobrimento que ancora as
    /// barras do pilar (<see cref="ConcreteMemberDesigner.StarterHeight"/>). As medidas do escritório (<see cref="WithOfficeSizes"/>)
    /// são o ponto de partida; com o múltiplo, os balanços podem diferir até ele.
    /// </summary>
    /// <param name="trim">Falso: as medidas gravadas são o mínimo, e a sapata que já atende volta igual. Verdadeiro: as
    /// medidas gravadas não contam, a sapata é dimensionada do zero com lados múltiplos de 5 cm (ou do múltiplo do escritório) e, se for piramidal, a borda
    /// é refeita por <see cref="Slope"/>.</param>
    /// <param name="sides">Com <paramref name="trim"/>, a faixa dos lados: o que para no limite deixa o outro crescer sozinho, até 2,5 vezes.</param>
    public static FootingResize Resize(Foundation f, Func<int, IReadOnlyList<FoundationLoad>> loadsAt, Func<int, (double X, double Y)> nodeXY,
        double step = 0.05, double maxSide = 6, (double Height, bool PlateBuried) pedestal = default, ConcreteCriteria? criteria = null, bool seismic = false, double starters = 0,
        bool trim = false, FootingSides? sides = null)
    {
        ArgumentNullException.ThrowIfNull(f);
        if (f.Kind != FoundationKind.Footing || f.Columns.Count != 1 || !(step > 0))
            throw new ArgumentException("Redimensiona só sapata isolada de um pilar, com passo maior que zero.");
        var recorded = f;
        // O pilarete que reprova cresce antes da sapata, 5 cm em cada lado, até 30 cm a mais: a seção dele não depende dela.
        for (var i = 1; i <= 6 && pedestal.Height > 0 && f.Socket is null
            && Check(f, loadsAt, nodeXY, criteria, seismic: seismic, pedestal: pedestal).Checks.Any(c => c.Id is "PILARETE" or "FLEXAO_PILARETE" or "CORTANTE_PILARETE" && !c.Ok); i++)
            f = recorded with { Columns = [recorded.Columns[0] with { Ap = Math.Round(recorded.Columns[0].Ap + 0.05 * i, 6), Bp = Math.Round(recorded.Columns[0].Bp + 0.05 * i, 6) }] };
        var column = f.Outline(f.Columns[0]);
        // Cobrimento abaixo do mínimo sobe para ele: crescer a sapata não o resolve, e ela ia até o maior lado.
        var cover = Nbr6118.NominalCover(ConcreteKind.Reinforced, CoverElement.SoilContact, (criteria ?? ConcreteCriteria.Default).Exposure, (criteria ?? ConcreteCriteria.Default).RigorousControl);
        cover = Math.Max(f.Cover, cover);
        var office = criteria ?? ConcreteCriteria.Default;
        var sized = WithOfficeSizes(f, office);
        var wide = Math.Max(sized.A - column.Ap, sized.B - column.Bp);
        // Com o pilar fora do centro, a rigidez vem da aba maior dos dois lados (FootingData.Mirrored).
        var (offA, offB) = OffsetAxes(f);
        var range = trim && sides is not null ? sides : FootingSides.Free;
        (Foundation Footing, MemberCheckResult Check)? found = null, last = null;
        for (var k = trim ? 1 : 0; ; k++)
        {
            var (a, b) = trim ? (Scratch(column.Ap + k * step), Scratch(column.Bp + k * step))
                : k == 0 ? (sized.A, sized.B) : (Side(Math.Round(column.Ap + wide + k * step, 6), office), Side(Math.Round(column.Bp + wide + k * step, 6), office));
            (a, b) = (Math.Min(Math.Max(a, range.MinA), range.MaxA), Math.Min(Math.Max(b, range.MinB), range.MaxB));
            if (last is not null && (Math.Max(a, b) > maxSide + 1e-9 || a >= range.MaxA && b > LongestRatio * a + 1e-9 || b >= range.MaxB && a > LongestRatio * b + 1e-9))
                break;
            if (last is { } previous && previous.Footing.A == a && previous.Footing.B == b)
            {
                if (a >= range.MaxA && b >= range.MaxB)
                    break;
                continue; // o múltiplo do escritório é maior que o passo
            }

            var h = Lowest(a, b);
            var smaller = true;
            for (var i = 0; i <= 12; i++, h = Math.Round(h + 0.05, 6))
            {
                var g = sized with { A = a, B = b, H = h, Cover = cover };
                if (trim || k > 0)
                    g = g with { Bars = Rebar(f with { Cover = cover }, a, b, trim) };
                if (trim && f.EdgeHeight is not null)
                    g = Slope(g);
                if (found is { } best && Volume(g) > 0.9 * Volume(best.Footing))
                {
                    smaller = i > 0; // nem a menor altura desta base compensa: as bases seguintes também não
                    break;
                }

                var tried = Check(g, loadsAt, nodeXY, criteria, seismic: seismic, pedestal: pedestal);
                if (i == 0)
                    last = (g, tried);
                if (!Short(tried))
                {
                    found = (g, tried);
                    break;
                }

                // Solo e lado mínimo só se resolvem com base maior; o resto (ancoragem, biela, peso) também com altura.
                if (tried.Checks.Any(c => c.Id is "SOLO" or "DIMENSAO_MINIMA" && c.Utilization > 1))
                    break;
            }

            if (!smaller)
                break;
        }

        var (current, check) = found ?? last!.Value;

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

        return new FootingResize(recorded, current, check);

        static double Need(MemberCheck tie, string position) =>
            tie.Trail.Symbols.First(x => x.Name == "As," + position).Value is var v && double.IsFinite(v) ? v / 1e4 : 0;
        static double Have(IReadOnlyList<FoundationBars> bars, string position) => bars
            .Where(x => x.Position.Trim().Equals(position.Trim(), StringComparison.OrdinalIgnoreCase)).Sum(x => x.Count * Math.PI * x.Diameter * x.Diameter / 4);
        static FoundationBars Spread(FoundationBars bar, Foundation g) => bar.Spacing is null || bar.Count < 2 ? bar
            : bar with { Spacing = Math.Floor(((bar.Position.Trim() == "a" ? g.B : g.A) - 2 * g.Cover) / (bar.Count - 1) * 100) / 100 };

        // A malha gravada não se resolve crescendo a sapata (ela é refeita no fim), nem a seção do pilarete, que já cresceu até o limite.
        // A base que não cobre o pilar em L, T ou U também cresce.
        static bool Short(MemberCheckResult c) => c.Checks.Count == 0 && c.Notes.Any(n => n.Id == "SAPATA_DESLOCADA") || c.Checks.Any(k => k.Id is not ("ARMADURA_ADOTADA" or "PILARETE" or "FLEXAO_PILARETE" or "CORTANTE_PILARETE") && k.Utilization > 1);

        double Scratch(double v) => Side(office.FootingSideStep > 0 ? v : Up(v), office);

        double Lowest(double a, double b)
        {
            var h = Math.Max(Math.Max(trim ? MinimumHeight : f.H, office.FootingMinHeight), f.Socket is null ? 0 : 0.20);
            while (h < cover + starters - 1e-9 || !SpreadFooting.IsRigid(a + 2 * Math.Abs(offA), b + 2 * Math.Abs(offB), column.Equal?.Ap ?? column.Ap, column.Equal?.Bp ?? column.Bp, h))
                h = Math.Round(h + 0.05, 6);
            return h;
        }
    }

    private static double Up(double v) => Math.Round(Math.Ceiling(Math.Round(v / 0.05, 6)) * 0.05, 2);

    /// <summary>
    /// Sapata piramidal com as medidas de <paramref name="f"/>: h0 ≥ h/3 e rampa de até 30°, que dispensa fôrma em cima
    /// (Bastos, "Sapatas de fundação", UNESP, 2023, 1.6.2, que pede h0 ≥ 15 cm; aqui 20 cm, para caber o gancho da malha), e
    /// mesa de 5 cm em volta do pilar. Com menos de 10 cm de rampa, volta com altura constante.
    /// </summary>
    public static Foundation Slope(Foundation f)
    {
        ArgumentNullException.ThrowIfNull(f);
        var margin = f.TopMargin ?? 0.05;
        var run = Math.Min(f.A - f.Columns[0].Ap, f.B - f.Columns[0].Bp) / 2 - margin;
        var h0 = Up(Math.Max(Math.Max(f.H / 3, f.H - run * Math.Tan(Math.PI / 6)), Math.Max(0.20, f.Cover + 0.05)));
        return run > 0 && f.H - h0 > 0.10 - 1e-9 ? f with { EdgeHeight = h0, TopMargin = margin } : f with { EdgeHeight = null, TopMargin = null };
    }

    // Mesmo φ e espaçamento das barras gravadas na nova largura: "a" se distribui ao longo de b e "b" ao longo de a.
    private static IReadOnlyList<FoundationBars>? Rebar(Foundation f, double a, double b, bool fewer) => f.Bars?.Where(bar => !LeverPositions.IsLever(bar) && !CombinedPositions.IsCombined(bar)).Select(bar =>
    {
        var (oldWidth, width) = bar.Position == "a" ? (f.B, b) : (f.A, a);
        var spacing = bar.Spacing ?? (bar.Count > 1 ? (oldWidth - 2 * f.Cover) / (bar.Count - 1) : oldWidth);
        return bar with { Count = Math.Max(fewer ? 2 : bar.Count, (int)Math.Floor((width - 2 * f.Cover) / spacing + 1e-9) + 1) };
    }).ToList();
}
