using Reacao.Codes.Concrete.Beams;
using Reacao.Codes.Concrete.Detailing;
using Reacao.Codes.Design;
using Reacao.Codes.Trail;
using Reacao.Core.Model;

namespace Reacao.Codes.Concrete.Foundations;

public static partial class FoundationDesigner
{
    /// <summary>Esforços de cálculo da viga alavanca numa combinação (kN, m); X e Inner, da divisa à seção do maior momento e ao eixo do pilar interno; Below, o momento com tração embaixo, do pilar tracionado, e BelowX, a seção dele; Support, o lado do pilar interno que ancora.</summary>
    internal sealed record LeverLoad(string Combination, double EdgeShear, double SpanShear, double Moment, double X, double Inner, double Below = 0, double Support = 0.20, double BelowX = 0);

    private const double LeverStirrup = 0.008;

    /// <summary>
    /// O que a viga alavanca da sapata de divisa <paramref name="f"/> faz na fundação do pilar interno, kN: o maior alívio, (N1·e + |M|)/(ℓ − e), e a maior
    /// carga a mais, (|M| − N1·e)/(ℓ − e), com N1 e o momento na base no plano da viga. Zero no que não acontece.
    /// </summary>
    public static (double Relief, double Push) LeverReaction(Foundation f, FoundationLoad l, Func<int, (double X, double Y)> nodeXY)
    {
        ArgumentNullException.ThrowIfNull(f);
        ArgumentNullException.ThrowIfNull(l);
        ArgumentNullException.ThrowIfNull(nodeXY);
        if (f.Kind != FoundationKind.EdgeFooting || f.LeverNode is not { } inner)
            return default;
        var (p1, p2) = (nodeXY(f.Columns[0].Node), nodeXY(inner));
        var (dx, dy) = (p2.X - p1.X, p2.Y - p1.Y);
        var span = Math.Sqrt(dx * dx + dy * dy);
        var e = span > 0 ? Math.Abs(f.OffsetX * dx + f.OffsetY * dy) / span : 0;
        if (!(e < span))
            return default;
        var (cos, sin) = (Math.Cos(f.Rotation), Math.Sin(f.Rotation));
        var (ma, mb) = l.AtBase(f.H);
        var m = Math.Abs(Math.Abs(dx * cos + dy * sin) >= Math.Abs(-dx * sin + dy * cos) ? ma : mb);
        return (Math.Max((m + l.N * e) / (span - e), 0), Math.Max((m - l.N * e) / (span - e), 0));
    }

    /// <summary>Peso, kN, de metade do trecho da viga alavanca fora da sapata de divisa: o que pesa na fundação do pilar interno.</summary>
    public static double LeverHalfWeight(Foundation f, Func<int, (double X, double Y)> nodeXY)
    {
        ArgumentNullException.ThrowIfNull(f);
        ArgumentNullException.ThrowIfNull(nodeXY);
        if (f is not { LeverBeam: { } beam, LeverNode: { } inner })
            return 0;
        var (p1, p2) = (nodeXY(f.Columns[0].Node), nodeXY(inner));
        var (dx, dy, cos, sin) = (p2.X - p1.X, p2.Y - p1.Y, Math.Cos(f.Rotation), Math.Sin(f.Rotation));
        var length = Math.Abs(dx * cos + dy * sin) >= Math.Abs(-dx * sin + dy * cos) ? f.A : f.B;
        return ConcreteUnitWeight * beam.Width * beam.Height * Math.Max(Math.Sqrt(dx * dx + dy * dy) - length, 0) / 2;
    }

    /// <summary>
    /// Barras da viga alavanca para os esforços da verificação VIGA_ALAVANCA_SECAO de <paramref name="check"/>: superior, inferior
    /// mínima, de pele acima de 60 cm e estribos na sapata e no vão. Vazia sem seção gravada, sem a verificação ou com a seção pequena demais.
    /// </summary>
    public static IReadOnlyList<FoundationBars> LeverBars(Foundation f, MemberCheckResult check, double aggregate = 0.019, IReadOnlyList<double>? diameters = null)
    {
        ArgumentNullException.ThrowIfNull(f);
        ArgumentNullException.ThrowIfNull(check);
        if (f.LeverBeam is not { } s || check.Checks.FirstOrDefault(c => c.Id == "VIGA_ALAVANCA_SECAO") is not { } governing)
            return [];
        double Of(string name) => governing.Trail.Symbols.First(x => x.Name == name).Value;
        var load = new LeverLoad("", Of("Vd,sapata"), Of("Vd,vão"), Of("Md"), Of("x"), Of("xi"), Of("Md,inf"), Of("ap,int"), Of("x,inf"));
        // Estribo mais grosso que o suposto encurta a altura útil: refaz com ele.
        var bars = LeverBars(f, s, load, LeverStirrup, aggregate, diameters);
        var thickest = bars.Where(b => b.Spacing is not null).Select(b => b.Diameter).DefaultIfEmpty(0).Max();
        return thickest > LeverStirrup + 1e-9 ? LeverBars(f, s, load, 0.0125, aggregate, diameters) : bars;
    }

    private static IReadOnlyList<FoundationBars> LeverBars(Foundation f, LeverSection s, LeverLoad load, double stirrup, double aggregate, IReadOnlyList<double>? diameters)
    {
        var concrete = new ConcreteDesignParameters(f.Fck / 1000);
        try
        {
            // Para cada bitola, a menor quantidade que cobre a área com a altura útil das camadas dela (até três) e ancora na ponta da
            // divisa, onde mais barras dividem a força, já cortada onde sobra. Até 5 % acima da mais leve, fica a de menos barras.
            // Lista do escritório sem bitola de viga (φ10 a φ25): vale a série.
            var sizes = (diameters ?? []).Where(p => p is >= 0.010 and <= 0.025).ToList();
            var options = new List<(AdoptedBars Top, IReadOnlyList<FoundationBars> Bars, double Steel)>();
            foreach (var phi in sizes.Count > 0 ? sizes : [.. BarChoice.Standard.Where(p => p is >= 0.010 and <= 0.025)])
            {
                for (var n = 2; n <= 3 * BeamDetailing.PerLayer(phi, s.Width, f.Cover, stirrup, aggregate); n++)
                {
                    var tried = new AdoptedBars(n, phi);
                    var need = LeverNeed(s, f.Cover, tried, stirrup, load, concrete, aggregate);
                    if (need.TooMuch || Math.Max(load.Moment, load.Below) > need.MRd || load.EdgeShear > need.VRd2 || tried.Area < need.Top - 1e-9 || CutTop(f, tried, stirrup, load, need.D, concrete) is not { } cut)
                        continue;
                    options.Add((tried, cut.Bars, cut.Steel));
                    break;
                }
            }

            if (options.Count == 0)
                return [];
            var lightest = options.Min(o => o.Steel);
            var (top, laid, _) = options.Where(o => o.Steel <= 1.05 * lightest).MinBy(o => o.Top.Count);
            var final = LeverNeed(s, f.Cover, top, stirrup, load, concrete, aggregate);
            var least = BarChoice.ForArea(final.Bottom, s.Width, f.Cover, stirrup, aggregate, diameters);
            var bottom = new AdoptedBars(least.Count, least.Diameter);
            // Pilar tracionado: mais barras até ancorar na divisa; se nenhuma cabe, fica a da área e a verificação reprova.
            if (BottomCoverage(f, bottom, top.Diameter, stirrup, load, final.D, concrete) > 1)
                bottom = (sizes.Count > 0 ? sizes : [.. BarChoice.Standard.Where(p => p is >= 0.010 and <= 0.025)])
                    .SelectMany(phi => Enumerable.Range(2, 2 * BeamDetailing.PerLayer(phi, s.Width, f.Cover, stirrup, aggregate) - 1).Select(n => new AdoptedBars(n, phi)))
                    .Where(b => b.Area >= final.Bottom - 1e-9 && BottomCoverage(f, b, top.Diameter, stirrup, load, final.D, concrete) <= 1).MinBy(b => b.Area) ?? bottom;
            var list = new List<FoundationBars>([.. laid, new(LeverPositions.Bottom, bottom.Diameter, bottom.Count)]);
            if (final.Skin > 0)
            {
                // Afastadas até 20 cm e d/3 (18.3.5).
                var count = Math.Max((int)Math.Ceiling((s.Height - 2 * f.Cover) / Math.Min(0.20, final.D / 3) - 1e-9) - 1, 1);
                var phi = new[] { 0.008, 0.010, 0.0125, 0.016 }.FirstOrDefault(p => count * Area(p) >= final.Skin - 1e-9, 0.016);
                list.Add(new(LeverPositions.Skin, phi, Math.Max(count, (int)Math.Ceiling(final.Skin / Area(phi) - 1e-9))));
            }

            foreach (var (position, asw, v) in new[] { (LeverPositions.EdgeStirrups, final.EdgeStirrups, load.EdgeShear), (LeverPositions.SpanStirrups, final.SpanStirrups, load.SpanShear) })
                if (Hoops(s.Width, f.Cover, final.D, asw, v, final.VRd2, 6) is { } st)
                    list.Add(new(position, st.Diameter, st.Legs, st.Spacing));
            return list.Count(b => b.Spacing is not null) == 2 ? list : [];
        }
        catch (ArgumentException)
        {
            return [];
        }
    }

    private static double Area(double phi) => Math.PI * phi * phi / 4;

    private static double MaxLeverSpacing(double d, double v, double vRd2) => v <= 0.67 * vRd2 ? Math.Min(0.6 * d, 0.300) : Math.Min(0.3 * d, 0.200);

    /// <summary>Áreas pedidas (m² e m²/m) e resistências, com a altura útil das barras de cima dadas; sem elas, uma camada de φ 20.</summary>
    private static (double D, double Top, double Bottom, double Skin, double EdgeStirrups, double SpanStirrups, double VRd2, double MRd, bool TooMuch) LeverNeed(
        LeverSection s, double cover, AdoptedBars? top, double stirrup, LeverLoad load, ConcreteDesignParameters concrete, double aggregate)
    {
        var edge = top is null ? cover + stirrup + 0.010 : BeamDetailing.FaceEdge(top, s.Width, cover, stirrup, aggregate);
        var d = s.Height - edge;
        var flexure = RectangularBeamFlexure.Design(s.Width, s.Height, d, cover + stirrup + 0.010, load.Moment, concrete);
        var minimum = RectangularBeamFlexure.MinimumSteel(s.Width, s.Height, d, concrete, Nbr6118.Fyd(500_000));
        // Com o pilar de divisa tracionado a viga inverte: a de baixo passa da mínima.
        var below = RectangularBeamFlexure.Design(s.Width, s.Height, d, cover + stirrup + 0.010, load.Below, concrete);
        var y = concrete.Lambda * flexure.XLimit;
        var (v1, v2) = (BeamShear.ModelI(s.Width, d, load.EdgeShear, concrete), BeamShear.ModelI(s.Width, d, load.SpanShear, concrete));
        return (d, flexure.As, Math.Max(minimum, load.Below > 0 ? below.As : 0), s.Height > 0.60 + 1e-9 ? 0.001 * s.Width * s.Height : 0, v1.AswPerS, v2.AswPerS, v1.VRd2,
            concrete.RectangleStress() * s.Width * y * (d - y / 2), flexure.ExceedsMaximum || below.ExceedsMaximum);
    }

    // As de baixo com o pilar de divisa tracionado: gancho na divisa, por dentro da perna das de cima, e reta no pilar interno. Decalagem d (a favor da segurança).
    private static double BottomCoverage(Foundation f, AdoptedBars bottom, double topDiameter, double stirrup, LeverLoad load, double d, ConcreteDesignParameters concrete) =>
        load.Below > 0 ? LeverCoverage(f, [new(LeverPositions.Bottom, bottom.Diameter, bottom.Count)], stirrup,
            load with { Moment = load.Below, X = load.BelowX, EdgeShear = 0 }, d, concrete, topDiameter) : 0;

    /// <summary>
    /// Cobertura do diagrama pelas barras de cima, da face de dentro do pilar de divisa à do pilar interno: a força decalada
    /// (17.4.2.2 c) não passa do que as barras já ancoraram desde cada ponta (18.3.2.3.1 e 9.4.2.5; com gancho nas pontas da viga, α = 0,7 só com 3φ de
    /// cobrimento lateral; reta na ponta da barra curta, que passa 10φ do ponto em que deixa de ser pedida e ao menos ℓb da face do pilar). Devolve o maior pedido sobre o disponível.
    /// No pilar interno conta o menor entre o menor lado dele, o do pilar de divisa e 20 cm.
    /// Com <paramref name="below"/>, são as de baixo, que começam esse tanto para dentro e vão retas ao pilar interno.
    /// </summary>
    private static double LeverCoverage(Foundation f, IReadOnlyList<FoundationBars> top, double stirrup, LeverLoad load, double d, ConcreteDesignParameters concrete, double? below = null)
    {
        var side = AlongLever(f);
        var gap = Math.Max(side.Rim - side.Column / 2, 0);
        var support = Math.Min(side.Column, load.Support) / 2;
        var (from, near, far) = (gap + side.Column, load.Inner - support, load.Inner + support - f.Cover);
        var layers = top.Select(b =>
        {
            var basic = Anchorage.Basic(b.Diameter, concrete, goodBond: below is not null || f.LeverBeam!.Height - f.Cover <= 0.30);
            var hooked = basic * (f.Cover + stirrup >= 3 * b.Diameter - 1e-9 ? 0.7 : 1);
            return (Steel: b.Count * Area(b.Diameter), Start: hooked, End: b.Length is null && below is null ? hooked : basic, Tip: b.Length ?? far, b.Diameter, Short: b.Length is not null);
        }).ToList();
        // Decalagem do modelo I (17.4.2.2 c), entre 0,5d e d.
        var vc = 0.6 * 0.7 * concrete.Fctm / concrete.GammaC * f.LeverBeam!.Width * d;
        var shift = d * (load.EdgeShear > vc ? Math.Clamp(load.EdgeShear / (2 * (load.EdgeShear - vc)), 0.5, 1) : 1);
        // Diagrama parabólico até X, o máximo até a borda da sapata e a reta da reação do pilar interno daí em diante; em cada seção vale o momento decalado.
        double Moment(double x) => x < load.X ? load.Moment * (1 - Math.Pow((load.X - x) / Math.Max(load.X - gap, 1e-6), 2))
            : x < side.Length ? load.Moment : Math.Min(load.Moment, load.SpanShear * Math.Max(load.Inner - x, 0));
        double Steel(double x) => (x + shift < load.X ? Moment(x + shift) : x - shift > load.X ? Moment(x - shift) : load.Moment) / (0.9 * d * Nbr6118.Fyd(500_000));
        double Ratio(double need, double have) => need <= 0 ? 0 : have > 0 ? need / have : double.PositiveInfinity;
        var steps = Math.Max((int)Math.Ceiling((near - from) / 0.025), 20);
        var sections = Enumerable.Range(0, steps + 1).Select(i => from + (near - from) * i / steps).ToList();
        var worst = sections.Max(x => Ratio(Steel(x), layers.Sum(b => b.Steel * Math.Clamp(Math.Min((x - f.Cover - (below ?? 0)) / b.Start, (b.Tip - x) / b.End), 0, 1))));
        var full = layers.Where(b => !b.Short).Sum(b => b.Steel);
        return layers.Where(b => b.Short).Select(b => Math.Max(sections.Where(x => Steel(x) > full).DefaultIfEmpty(from).Max() + 10 * b.Diameter, from + b.End) / b.Tip).Append(worst).Max();
    }

    /// <summary>
    /// Divide <paramref name="top"/> entre as que vão ao pilar interno (duas ou mais) e as curtas, com o menor peso; ficam todas inteiras quando o
    /// corte não poupa 10 %. Nula se nem inteiras cobrem o diagrama.
    /// </summary>
    private static (IReadOnlyList<FoundationBars> Bars, double Steel)? CutTop(Foundation f, AdoptedBars top, double stirrup, LeverLoad load, double d, ConcreteDesignParameters concrete)
    {
        bool Covers(IReadOnlyList<FoundationBars> bars) => LeverCoverage(f, bars, stirrup, load, d, concrete) <= 1; // sem tolerância e com o comprimento gravado: a verificação também
        FoundationBars whole = new(LeverPositions.Top, top.Diameter, top.Count);
        if (!Covers([whole]))
            return null;
        (IReadOnlyList<FoundationBars> Bars, double Steel) best = ([whole], top.Area * load.Inner);
        var limit = 0.9 * best.Steel;
        for (var n = 2; n < top.Count; n++)
        {
            FoundationBars[] Cut(double length) => [whole with { Count = n }, new(LeverPositions.TopShort, top.Diameter, top.Count - n) { Length = Math.Round(length, 2) }];
            // Comprimentos de 5 em 5 cm; a barra mais comprida cobre mais, e a busca é por bisseção.
            var (low, high) = (0, (int)Math.Floor(load.Inner / 0.05));
            if (!Covers(Cut(high * 0.05)))
                continue;
            while (high - low > 1)
            {
                var mid = (low + high) / 2;
                (low, high) = Covers(Cut(mid * 0.05)) ? (low, mid) : (mid, high);
            }

            var length = Math.Round(high * 0.05, 2);
            if (Area(top.Diameter) * (n * load.Inner + (top.Count - n) * length) is var steel && steel <= limit && steel < best.Steel)
                best = (Cut(length), steel);
        }

        return best;
    }

    // As de cima gravadas: as que vão ao pilar interno e, se houver, as curtas.
    private static List<FoundationBars> TopBars(Foundation f) => [.. (f.Bars ?? []).Where(b => b.Position.Trim() is var p
        && (p.Equals(LeverPositions.Top, StringComparison.OrdinalIgnoreCase) || p.Equals(LeverPositions.TopShort, StringComparison.OrdinalIgnoreCase)))];

    // Lado da sapata e do pilar na direção da viga alavanca, que é a do deslocamento do centro, e a distância da borda na divisa ao nó.
    internal static (double Length, double Column, double Rim) AlongLever(Foundation f)
    {
        var (oa, ob) = OffsetAxes(f);
        var (c, alongA) = (f.Columns[0], Math.Abs(oa) >= Math.Abs(ob));
        var length = alongA ? f.A : f.B;
        var rim = length / 2 - Math.Sqrt(oa * oa + ob * ob);
        return (length, c.Equal is { } q ? Math.Min(alongA ? q.Ap : q.Bp, 2 * rim) : alongA ? c.Ap : c.Bp, rim);
    }

    /// <summary>Do nó à face do pilar do lado da divisa (m), ou à face de dentro com <paramref name="inner"/>.</summary>
    public static double OuterReach(Foundation f, FoundationColumn column, bool inner = false)
    {
        ArgumentNullException.ThrowIfNull(f);
        ArgumentNullException.ThrowIfNull(column);
        var (oa, ob) = OffsetAxes(f);
        var alongA = Math.Abs(oa) >= Math.Abs(ob);
        var ends = column.Ends(alongA);
        return (alongA ? oa : ob) >= 0 != inner ? -ends.From : ends.To;
    }

    /// <summary>
    /// Flecha total da viga alavanca (17.3.2.1), com a rigidez de Branson da seção mais solicitada e a fluência, medida da reta entre o
    /// centro da sapata e o eixo do pilar interno: a ponta desce no pilar de divisa (vão equivalente 2e, balanço da Tabela 13.3) e o vão
    /// sobe (ℓ − e). Nula sem seção que passe em <paramref name="section"/>.
    /// shortcut: não conta a rigidez da sapata nem o recalque, e usa ℓ/250 porque a fundação não tem limite próprio de flecha.
    /// </summary>
    internal static MemberCheck? LeverDeflection(Foundation f, MemberCheck section, IEnumerable<(string Combination, double N, double M)> loads,
        double span, double length, double side, double gap, double creep)
    {
        double Of(string name) => section.Trail.Symbols.First(x => x.Name == name).Value;
        var (s, d) = (f.LeverBeam!, Of("d"));
        var steel = TopBars(f) is { Count: > 0 } top ? top.Sum(b => b.Count * Area(b.Diameter)) : Of("As,viga") / 1e4;
        if (!double.IsFinite(section.Utilization) || !(steel > 0))
            return null;
        var e = length / 2 - gap - side / 2;
        var concrete = new ConcreteDesignParameters(f.Fck / 1000);
        var ecs = Reacao.Catalogs.Materials.Concrete.FromFck(f.Fck / 1000).SecantModulus;
        var (tipLimit, spanLimit) = (2 * e / 250, (span - e) / 250);
        return Worst(loads.Select(l =>
        {
            var (moment, tip, rise) = AssociatedFootings.LeverBending(l.N, l.M, span, length, side, gap);
            var stiffness = BeamDeflection.Stiffness(s.Width, s.Height, d, steel, moment, concrete, ecs);
            var (down, up) = (tip / stiffness.EI * (1 + creep), rise / stiffness.EI * (1 + creep));
            // Pilar no centro da sapata: não há balanço.
            var u = Math.Max(e > 1e-6 ? down / tipLimit : 0, up / spanLimit);
            return new MemberCheck("VIGA_ALAVANCA_FLECHA", "Viga alavanca: flecha total", Norm with { Item = "17.3.2.1 e Tabela 13.3" }, l.Combination, 0, u,
                Step("VIGA_ALAVANCA_FLECHA", "Flecha total com fissuração e fluência", "δ = ∬M/(EI)eq·(1 + αf) ≤ δlim", u,
                    Sym("N1", l.N, "kN", "força normal de serviço do pilar de divisa"), Sym("M", l.M, "kN·m", "momento do pilar no plano da viga"),
                    Sym("Ma", moment, "kN·m", "maior momento de serviço, tração em cima"), Sym("Mr", stiffness.Mr, "kN·m", "momento de fissuração"),
                    Sym("As,viga", steel * 1e4, "cm²", "armadura de cima, a gravada ou, sem ela, a pedida"),
                    Sym("(EI)eq", stiffness.EI, "kN·m²", "rigidez de Branson na viga toda"), Sym("αf", creep, "", "fator da flecha diferida"),
                    Sym("δ,divisa", down, "m", "descida no eixo do pilar de divisa, em relação à reta entre o centro da sapata e o pilar interno"),
                    Sym("δlim,divisa", tipLimit, "m", "2·e/250, balanço"), Sym("δ,vão", up, "m", "subida entre o centro da sapata e o pilar interno"),
                    Sym("δlim,vão", spanLimit, "m", "(ℓ − e)/250")));
        }));
    }

    /// <summary>Verificação da seção da viga alavanca e, com as barras gravadas, delas; os esforços são os máximos de cada um entre as combinações.</summary>
    internal static (IReadOnlyList<MemberCheck> Checks, CriteriaIssue? Pending) LeverChecks(Foundation f, IReadOnlyList<LeverLoad> loads, IReadOnlyList<LeverLoad> pulled, double aggregate)
    {
        var (s, concrete) = (f.LeverBeam!, new ConcreteDesignParameters(f.Fck / 1000));
        var worst = loads.MaxBy(l => l.Moment)!;
        var lifted = pulled.MaxBy(l => l.Moment);
        var load = new LeverLoad(worst.Combination, loads.Concat(pulled).Max(l => l.EdgeShear), loads.Concat(pulled).Max(l => l.SpanShear), worst.Moment, worst.X, worst.Inner,
            lifted?.Moment ?? 0, Math.Min(f.Columns[0].LeverSupport ?? 0.20, 0.20), lifted?.X ?? 0);
        AdoptedBars? Longitudinal(string position) => f.Bars?.FirstOrDefault(b => Is(b, position)) is { } b ? new(b.Count, b.Diameter) : null;
        AdoptedStirrups? Hoops(string position) => f.Bars?.FirstOrDefault(b => Is(b, position)) is { Spacing: { } gap } b ? new(b.Diameter, gap, b.Count) : null;
        var (top, bottom, edge, span) = (Longitudinal(LeverPositions.Top) is not null && TopBars(f) is var laid ? new AdoptedBars(laid.Sum(b => b.Count), laid.Max(b => b.Diameter)) : null, Longitudinal(LeverPositions.Bottom), Hoops(LeverPositions.EdgeStirrups), Hoops(LeverPositions.SpanStirrups));
        var stirrup = edge is null && span is null ? LeverStirrup : Math.Max(edge?.Diameter ?? 0, span?.Diameter ?? 0);
        var norm = Norm with { Item = "17.2.2, 17.4.2.2 e 17.3.5.2" };
        (double D, double Top, double Bottom, double Skin, double EdgeStirrups, double SpanStirrups, double VRd2, double MRd, bool TooMuch) need;
        try { need = LeverNeed(s, f.Cover, top, stirrup, load, concrete, aggregate); }
        catch (ArgumentException) { need = (double.NaN, double.NaN, double.NaN, 0, double.NaN, double.NaN, double.NaN, double.NaN, true); }
        // Só armadura simples: a comprimida não entra no detalhamento da viga alavanca.
        var u = need.TooMuch ? double.PositiveInfinity : Math.Max(load.EdgeShear / need.VRd2, Math.Max(load.Moment, load.Below) / need.MRd);
        var section = new MemberCheck("VIGA_ALAVANCA_SECAO", "Viga alavanca: flexão e bielas", norm, load.Combination, 0, u,
            Step("VIGA_ALAVANCA_SECAO", "Seção da viga alavanca com armadura simples", "Md ≤ MRd,lim, Vd ≤ VRd2", u,
                Sym("bw", s.Width, "m", "largura"), Sym("h", s.Height, "m", "altura"), Sym("d", need.D, "m", "altura útil"),
                Sym("Md", load.Moment, "kN·m", "maior momento, tração em cima, onde a cortante se anula"), Sym("Md,inf", load.Below, "kN·m", "maior momento com tração embaixo, com o pilar de divisa tracionado"), Sym("x,inf", load.BelowX, "m", "da divisa à seção de Md,inf"), Sym("x", load.X, "m", "da divisa à seção de Md"), Sym("xi", load.Inner, "m", "da divisa ao eixo do pilar interno"), Sym("ap,int", load.Support, "m", "menor lado do pilar interno, até 20 cm, para a ancoragem"),
                Sym("Vd,sapata", load.EdgeShear, "kN", "cortante na face de dentro do pilar de divisa"), Sym("Vd,vão", load.SpanShear, "kN", "cortante da sapata ao pilar interno"),
                Sym("MRd,lim", need.MRd, "kN·m", "momento com x no limite de 14.6.4.3"), Sym("VRd2", need.VRd2, "kN", "bielas, modelo I"),
                Sym("As,viga", need.Top * 1e4, "cm²", "armadura de cima"), Sym("As,inf", need.Bottom * 1e4, "cm²", "armadura de baixo, a mínima ou a de Md,inf"),
                Sym("As,pele", need.Skin * 1e4, "cm²", "de pele, por face (17.3.5.2.3), com h > 60 cm"),
                Sym("Asw/s,sapata", need.EdgeStirrups * 1e4, "cm²/m", "estribos no comprimento da sapata"),
                Sym("Asw/s,vão", need.SpanStirrups * 1e4, "cm²/m", "estribos da sapata ao pilar interno")));
        var skin = f.Bars?.FirstOrDefault(b => Is(b, LeverPositions.Skin));
        if (top is null || bottom is null || edge is null || span is null || (need.Skin > 0 && skin is null) || !double.IsFinite(u))
            return ([section], new(CriteriaIssueKind.Note, "VIGA_ALAVANCA",
                "Viga alavanca com a seção gravada e sem todas as barras: sugira ou digite as barras dela no Detalhamento e grave.", Norm with { Item = "22.6" }));

        double Spacing(AdoptedStirrups t, double v) => Math.Max(t.Spacing / MaxLeverSpacing(need.D, v, need.VRd2),
            t.Legs < 2 ? double.PositiveInfinity : BeamDetailing.LegSpacing(s.Width, f.Cover, t) / BeamDetailing.MaxLegSpacing(need.D, v, need.VRd2));
        var (uTop, uBottom, uSkin) = (need.Top / TopBars(f).Sum(b => b.Count * Area(b.Diameter)), need.Bottom / bottom.Area, need.Skin > 0 ? need.Skin / (skin!.Count * Area(skin.Diameter)) : 0);
        var (uEdge, uSpan) = (need.EdgeStirrups / (edge.Legs * Area(edge.Diameter) / edge.Spacing), need.SpanStirrups / (span.Legs * Area(span.Diameter) / span.Spacing));
        var (gaps, anchorage) = (Math.Max(Spacing(edge, load.EdgeShear), Spacing(span, load.SpanShear)), LeverCoverage(f, TopBars(f), stirrup, load, need.D, concrete));
        var low = BottomCoverage(f, bottom, top.Diameter, stirrup, load, need.D, concrete);
        var bars = new[] { uTop, uBottom, uSkin, uEdge, uSpan, gaps, anchorage, low }.Max();
        return ([section, new MemberCheck("VIGA_ALAVANCA_BARRAS", "Viga alavanca: barras gravadas", Norm with { Item = "17.3.5.2, 17.4.2.2, 18.3.2.3, 18.3.3.2 e 9.4.2.5" }, load.Combination, 0, bars,
            Step("VIGA_ALAVANCA_BARRAS", "Barras gravadas contra as pedidas, espaçamentos e cobertura do diagrama", "pedido ≤ gravado", bars,
                Sym("superior", uTop, "", "As pedida sobre a gravada, em cima"), Sym("inferior", uBottom, "", "As pedida sobre a gravada, embaixo"),
                Sym("pele", uSkin, "", "As de pele sobre a gravada, por face"), Sym("estribo sapata", uEdge, "", "Asw/s pedida sobre a gravada, na sapata"),
                Sym("estribo vão", uSpan, "", "Asw/s pedida sobre a gravada, no vão"), Sym("espaçamento", gaps, "", "maior espaçamento ou distância entre ramos sobre o máximo (18.3.3.2)"),
                Sym("ancoragem", anchorage, "", "força decalada sobre a ancorada desde as pontas das barras (9.4.2.5 e 18.3.2.3.1)"),
                Sym("ancoragem inferior", low, "", "o mesmo nas de baixo, com o pilar de divisa tracionado")))], null);

        static bool Is(FoundationBars b, string position) => b.Position.Trim().Equals(position, StringComparison.OrdinalIgnoreCase);
    }
}
