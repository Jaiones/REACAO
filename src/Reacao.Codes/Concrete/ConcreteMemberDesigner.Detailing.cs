using Reacao.Catalogs.Profiles;
using Reacao.Catalogs.Sections;
using Reacao.Codes.Concrete.Beams;
using Reacao.Codes.Concrete.Columns;
using Reacao.Codes.Concrete.Detailing;
using Reacao.Codes.Design;
using Reacao.Core.Model;

namespace Reacao.Codes.Concrete;

/// <summary>Viga detalhada para a janela do elemento: seção, cobrimento, envoltória, armaduras adotadas e o resultado.</summary>
public sealed record ConcreteBeamDetail(double Width, double Height, double Cover, IReadOnlyList<BeamEnvelopePoint> Envelope,
    AdoptedBars Bottom, AdoptedBars? Top, AdoptedStirrups Stirrups, BeamDetailingResult Result)
{
    /// <summary>Preferência de espaçamento do critério da viga, para as faixas de estribo.</summary>
    public SpacingRule StirrupSpacing { get; init; } = new();

    /// <summary>Um espaçamento de estribo só no vão, pelo critério da viga.</summary>
    public bool SingleBand { get; init; }

    /// <summary>Menor comprimento de cada faixa de estribos, pelo critério da viga, m.</summary>
    public double MinBand { get; init; }

    /// <summary>Aço de torção somado ao da cortante e ao da flexão; zero sem torção que conte.</summary>
    public TorsionSteel Torsion { get; init; }

    /// <summary>Da face lateral ao eixo da barra longitudinal do canto usado na torção (c1 de 17.5.1.4.1), m; nulo sem armadura de torção.</summary>
    public double? TorsionCorner { get; init; }

    /// <summary>Até onde vai, a partir do nó, a faixa com estribos de suspensão de uma viga apoiada em cada ponta (18.3.6), m; zero sem ela.</summary>
    public (double Start, double End) HungZone { get; init; }

    /// <summary>Tirante da viga-parede (22.4), m²; zero na viga esbelta.</summary>
    public double DeepTie { get; init; }

    /// <summary>Parte da armadura do apoio da viga-parede contínua que vai nas laterais, nas duas somadas, de 0,2 a 0,8 da altura (22.4.4.1), m².</summary>
    public double DeepMiddle { get; init; }

    /// <summary>Barras das aberturas na alma que a verificação cobre (21.3); vazia sem abertura ou onde elas não cabem.</summary>
    public IReadOnlyList<OpeningSteel> Openings { get; init; } = [];

    /// <summary>Do nó à face do pilar em cada ponta, m: os estribos ficam entre as faces. Zero sem pilar.</summary>
    public (double Start, double End) Faces { get; init; }

    /// <summary>Pior seção da flexão oblíqua com estas barras (17.2.5) e o aproveitamento dela; nulo sem momento nos dois planos.</summary>
    internal (SectionForces Worst, double U)? Oblique { get; init; }

    /// <summary>Biela do modelo II do critério da viga, em graus; nulo = modelo I.</summary>
    public double? StrutAngle { get; init; }

    /// <summary>Diâmetro máximo do agregado do critério da viga, m.</summary>
    public double Aggregate { get; init; } = 0.019;

    /// <summary>Folga para o vibrador entre as barras de cima (critério), m.</summary>
    public double VibratorGap { get; init; }
}

public sealed partial class ConcreteMemberDesigner
{
    private static readonly double[] StirrupSeries = [0.005, 0.0063, 0.008, 0.010, 0.0125];

    /// <summary>
    /// Detalha uma viga de concreto com as armaduras dadas, ou, nas que vierem nulas, com as escolhidas a partir da
    /// envoltória das combinações últimas: longitudinais pela <see cref="BarChoice"/> nas bitolas do critério e estribo
    /// do critério com o maior espaçamento, em cm inteiros, que cobre Asw/s e smáx. Null se a barra não é viga de
    /// concreto com seção retangular, T ou L, ou não tem esforços.
    /// </summary>
    public static ConcreteBeamDetail? DetailBeam(StructuralModel model, int memberId, IDesignForces forces, AdoptedBars? bottom = null,
        AdoptedBars? top = null, AdoptedStirrups? stirrups = null)
    {
        // A bitola combinada com os vãos vizinhos vale onde o detalhamento com ela sai tão bem quanto o do vão sozinho.
        if (bottom is not null && top is not null || RunDiameters(model, memberId, forces) is not { } phi || phi == default)
            return DetailSpan(model, memberId, forces, bottom, top, stirrups, default);
        var own = DetailSpan(model, memberId, forces, bottom, top, stirrups, default);
        return own is null || DetailSpan(model, memberId, forces, bottom, top, stirrups, phi) is not { } common
            || own.Result.Checks.Count(k => !k.Ok) < common.Result.Checks.Count(k => !k.Ok) ? own : common;
    }

    // O detalhe do vão sem olhar os vizinhos; com phi, a bitola de cada face que vier. A automática que não ancora no apoio extremo dá lugar à
    // próxima mais fina que ancora, de comprimento básico menor (NBR 6118:2023, 9.4.2.4), ou a mais barras: antes era preciso limitar a biblioteca da viga à mão.
    private static ConcreteBeamDetail? DetailSpan(StructuralModel model, int memberId, IDesignForces forces, AdoptedBars? bottom, AdoptedBars? top, AdoptedStirrups? stirrups, (double? Bottom, double? Top) phi)
    {
        var detail = DetailWith(model, memberId, forces, bottom, top, stirrups, phi);
        foreach (var low in new[] { true, false })
        {
            static int Fails(ConcreteBeamDetail d) => d.Result.Checks.Count(k => !k.Ok);
            bool Loose(ConcreteBeamDetail d) => d.Result.Checks.Any(k => !k.Ok && !double.IsNaN(k.Provided) && (low ? k.Id == "ANCORAGEM_APOIO" : k.Id is "ANCORAGEM_APOIO_SUPERIOR" or "DOBRA_NO_PORTICO"));
            if ((low ? bottom ?? (object?)phi.Bottom : top ?? (object?)phi.Top) is not null || detail is null || !Loose(detail) || (low ? detail.Bottom : detail.Top) is not { } bars)
                continue;
            AdoptedBars? Of(ConcreteBeamDetail? d) => low ? d?.Bottom : d?.Top;
            var thinner = ConcreteCriteria.For(model, model.GetMember(memberId)).BarDiameters.Where(d => d < bars.Diameter - 1e-9).OrderDescending()
                .Select(d => DetailWith(model, memberId, forces, bottom, top, stirrups, low ? (d, phi.Top) : (phi.Bottom, d))).ToList();
            // Nenhuma mais fina serve: de uma a três barras a mais, da mesma bitola ou das mais finas, que baixam a tensão, o ℓb,nec (9.4.2.5) e o pino
            // da dobra (18.2.2). Fica a de menos aço entre as que deixam menos reprovações.
            var next = thinner.FirstOrDefault(d => d is not null && !Loose(d) && Fails(d) < Fails(detail))
                ?? thinner.Prepend(detail).Select(Of).Where(x => x is not null).SelectMany(x => Enumerable.Range(1, 3).Select(extra => x! with { Count = x.Count + extra }))
                    .Select(more => DetailWith(model, memberId, forces, low ? more : bottom, low ? top : more, stirrups, phi)).Concat(thinner)
                    .Where(d => d is not null && Fails(d) < Fails(detail)).OrderBy(d => Fails(d!)).ThenBy(d => Of(d)!.Area).FirstOrDefault();
            if (next is not null)
                (detail, bottom, top) = (next, low ? next.Bottom : bottom, low ? top : next.Top);
        }

        return detail;
    }

    private static ConcreteBeamDetail? DetailWith(StructuralModel model, int memberId, IDesignForces forces, AdoptedBars? bottom, AdoptedBars? top, AdoptedStirrups? stirrups, (double? Bottom, double? Top) phi)
    {
        // O aço de torção depende de onde fica a barra do canto (c1, 17.5.1.4.1), e a barra e o estribo, do aço de torção: detalha
        // com um c1 de partida e de novo com o das barras achadas. Da terceira volta em diante c1 só cresce, e o laço fecha.
        ConcreteBeamDetail? detail = null;
        double? c1 = null;
        for (var i = 0; i < 6; i++)
        {
            if (DetailWithCorner(model, memberId, forces, bottom, top, stirrups, c1, phi) is not { } next)
                return detail;
            detail = next;
            if (detail.TorsionCorner is not { } used)
                return detail;
            var real = detail.Cover + detail.Stirrups.Diameter + Math.Max(detail.Bottom.Diameter, detail.Top?.Diameter ?? 0) / 2;
            if (Math.Abs(real - used) < 1e-6 || (i >= 2 && real < used))
                return detail;
            c1 = real;
        }

        return detail;
    }

    private static ConcreteBeamDetail? DetailWithCorner(StructuralModel model, int memberId, IDesignForces forces, AdoptedBars? bottom, AdoptedBars? top, AdoptedStirrups? stirrups, double? corner, (double? Bottom, double? Top) common)
    {
        var m = model.GetMember(memberId);
        if (model.EffectiveDesign(m).Role == MemberRole.Column || !IsConcrete(m.Material) || Fck(m.Material) is not { } fck || fck is < 20 or > 90)
            return null;
        if (WebOf(m) is not var (b, h))
            return null;
        ConcreteCriteria criteria;
        try
        {
            criteria = ConcreteCriteria.For(model, m);
        }
        catch (FormatException)
        {
            return null;
        }

        var ultimate = UltimateStations(model, m, forces, forces.Combinations.Where(c => c.Ultimate).Select(c => c.Name), criteria).Lists.Select(l => l.Stations).Where(s => s.Count > 0).ToList();
        if (ultimate.Count == 0)
            return null;
        var concrete = new ConcreteDesignParameters(fck);
        var cover = criteria.NominalCover(ConcreteKind.Reinforced, CoverElement.BeamOrColumn);
        var envelope = BeamDetailing.Envelope(ultimate, f => BeamShear.FullTension(f.N, f.My, b, h, h / 2 - cover - 0.015, concrete), h / 2 - 0.1 * (h - cover - 0.015));
        if (envelope.Count < 2)
            return null;
        var phiT = stirrups?.Diameter ?? criteria.StirrupDiameter;
        var autoStirrups = stirrups is null;
        TorsionSteel torsion;
        var c1 = corner ?? cover + phiT + Math.Max(bottom?.Diameter ?? 0.010, top?.Diameter ?? 0) / 2;
        try { torsion = BeamTwist(m.Length, b, h, FlangeOf(m), c1, ultimate.SelectMany(s => s).Max(f => Math.Abs(f.T)), concrete, criteria).Steel; }
        catch (ArgumentException) { return null; }
        var cross = CrossOffsets(model, m, forces);
        // Viga-parede: a que a verificação calcula leva o tirante das bielas; a que ela recusa não sai com as barras de viga esbelta.
        // Na contínua a armadura do apoio vai em faixas da altura: em cima só a parte dela, e não a da viga esbelta.
        var (deepTie, deepTop, deepMiddle, inBands) = (0.0, 0.0, 0.0, false);
        var (issue, deepSpan) = DeepBeam(model, m, h, h - cover - 0.015 - Math.Max(cross.Bottom, cross.Top));
        if (issue?.Kind == CriteriaIssueKind.Error || deepSpan is { Detailed: false })
            return null;
        if (deepSpan is not null)
        {
            var cases = DeepCases(deepSpan, b, h, concrete, b, b, o => UltimateStations(model, o, forces, forces.Combinations.Where(c => c.Ultimate).Select(c => c.Name), criteria).Lists
                .SelectMany(l => l.Stations.Select(f => (l.Combination, f)))); // a largura do apoio não entra no tirante
            (deepTie, deepTop) = (cases.Select(c => c.As).DefaultIfEmpty(0).Max(), cases.Select(c => c.TopAs).DefaultIfEmpty(0).Max());
            if (!double.IsFinite(deepTie + deepTop))
                return null;
            if (deepSpan.ContinuousEnds > 0 && deepTop > 0)
            {
                var (tall, share) = (Math.Min(h, deepSpan.Length), Beams.DeepBeam.TopShare(deepSpan.Length, h));
                deepTop = Math.Max(deepTop, RectangularBeamFlexure.MinimumSteel(b, tall, 0.925 * tall, concrete, Nbr6118.Fyd(500_000)));
                (deepTop, deepMiddle, inBands) = (share * deepTop, (1 - share) * deepTop, true);
            }
        }

        var holes = m.WebOpenings.Count == 0 || deepSpan is not null ? [] : OpeningNeeds(m, b, h, cover, concrete, criteria,
            [.. UltimateStations(model, m, forces, forces.Combinations.Where(c => c.Ultimate).Select(c => c.Name), criteria).Lists.SelectMany(l => l.Stations.Select(f => (l.Combination, f)))], forces);
        // A face de fora de cada banzo é a da viga: as barras dela cobrem também o banzo.
        double ChordNeed(bool low, double at) => holes.Select(o => (low ? o.Lower : o.Upper).FaceAt(at)).DefaultIfEmpty(0).Max();

        var hung = HungBeams(model, m, h, forces).ToList();
        var suspension = hung.GroupBy(x => x.Node.Id).Select(g => g.Sum(x => x.Area / x.Zone)).DefaultIfEmpty(0).Max();
        double HungReach(Node n) => Math.Max(hung.Where(x => x.Node.Id == n.Id).Select(x => x.Reach).DefaultIfEmpty(0).Max(), PunchingReach(model, m, n, b, h - cover - 0.0063 - 0.010));
        double staged; // viga com capa: estribos da montagem e do contato
        try { staged = StageHoops(model, m, forces, criteria, b, h, concrete); }
        catch (ArgumentException) { return null; }
        double Hoops(BeamShearResult shear, int legs) => (deepTie > 0 ? DeepHoops(b, legs, concrete) + legs * torsion.A90PerS : Math.Max(shear.Hoops(legs, torsion.A90PerS), staged)) + suspension;
        try
        {
            // Antes das barras, porque o φ do estribo muda a altura útil delas. Do φ do critério para cima (até bw/10,
            // 18.3.3.2), o primeiro que não aperta o passo abaixo do mínimo; se nenhum resolve, o do critério.
            // Dois ramos, ou os que a largura da viga pede (18.3.3.2 e o critério); mais ramos só quando nenhum φ resolve com
            // eles, até 8 cm entre ramos, para a agulha do vibrador passar.
            var least = 2;
            while (LegGap(phiT, least) > MostGap(phiT) + 1e-9 || (least < 4 && b > criteria.StirrupTwoLegWidth + 1e-9))
                least += 2;
            var fits = Enumerable.Range(0, 4).Select(i => least + 2 * i).Where(n => n == least || LegGap(phiT, n) >= 0.08 - 1e-9)
                .SelectMany(n => new[] { phiT }.Concat(StirrupSeries.Where(t => t > phiT + 1e-9 && t <= b / 10 + 1e-9)).Select(t => (Phi: t, Legs: n, S: Allowed(t, n))))
                .Where(x => criteria.StirrupSpacing.Preferred(x.S) >= criteria.StirrupSpacing.Min - 1e-9).Append((Phi: phiT, Legs: least, S: Allowed(phiT, least)))
                .Select(x => new AdoptedStirrups(x.Phi, criteria.StirrupSpacing.Round(x.S), x.Legs)).ToList();
            // Passo perto da fração de h do critério (ou do maior passo dele), com os mesmos ramos; sem φ que chegue lá, o menor.
            var wanted = Math.Min(criteria.StirrupHeightRatio * h, criteria.StirrupSpacing.Max ?? double.PositiveInfinity);
            stirrups ??= fits.FirstOrDefault(x => x.Legs == fits[0].Legs && x.Spacing >= wanted - criteria.StirrupSpacing.Step) ?? fits[0];
        }
        catch (ArgumentException)
        {
            return null;
        }

        phiT = stirrups.Diameter;
        criteria = criteria with { StirrupDiameter = phiT };
        var d = h - cover - phiT - 0.01 - Math.Max(cross.Bottom, cross.Top);

        double LegGap(double t, int legs) => BeamDetailing.LegSpacing(b, cover, new(t, 1, legs));

        double MostGap(double t)
        {
            var (dt, v) = (h - cover - t - 0.01 - Math.Max(cross.Bottom, cross.Top), envelope.Max(p => Math.Abs(p.V)));
            return BeamDetailing.MaxLegSpacing(dt, v, BeamShear.Design(b, dt, v, concrete, criteria.StrutAngle).VRd2);
        }

        double Allowed(double t, int legs)
        {
            var dt = h - cover - t - 0.01 - Math.Max(cross.Bottom, cross.Top);
            var vMax = envelope.Max(p => Math.Abs(p.V));
            var shear = BeamShear.Design(b, dt, vMax, concrete, criteria.StrutAngle, envelope.Max(p => p.VPulled));
            var sMax = BeamDetailing.MaxSpacing(dt, vMax, shear.VRd2);
            return Math.Min(sMax, legs * Math.PI * t * t / 4 / Hoops(shear, legs));
        }

        // Momento da combinação frequente por face, para as barras atenderem também a abertura de fissuras (como a verificação).
        var frequent = model.Combinations.Where(c => c.Kind == CombinationKind.ServiceFrequent
            && forces.Combinations.Any(f => !f.Ultimate && f.Name == c.Name)).SelectMany(fc => ServiceWithErection(model, m, forces, criteria, forces.Stations(m.Id, fc.Name))).ToList();
        var limit = criteria.CrackWidthLimit;

        // As de cada face pela flexão com a normal e a mesa, como na verificação, com os centros reais das barras: a tração de um
        // sinal e a compressão do outro. Os esforços que governam saem uma vez, com o d de uma barra de 20 mm.
        var flange = FlangeOf(m);
        double Edge(AdoptedBars bars, bool low) => BeamDetailing.FaceEdge(bars, b, cover, phiT, criteria.Aggregate, low ? 0 : criteria.VibratorGap) + Math.Max(cross.Bottom, cross.Top);
        var nominal = h - d;
        double Need(SectionForces f, bool low, double bottomEdge, double topEdge) =>
            BeamBend(f, b, h, flange, bottomEdge, topEdge, concrete) is var r && f.My >= 0 == low ? r.As : r.AsCompression;
        var all = ultimate.SelectMany(s => s).ToList();
        SectionForces[] Governing(bool low)
        {
            // A seção sem esforço dá a mínima embaixo.
            SectionForces[] ends = [all.MaxBy(f => f.My)!, all.MinBy(f => f.My)!, .. low ? [new SectionForces(0, 0, 0, 0, 0, 0, 0)] : Array.Empty<SectionForces>()];
            return all.Where(f => f.N > 0).MaxBy(f => Need(f, low, nominal, nominal)) is { } pulled ? [.. ends, pulled] : ends;
        }

        double TopNeed(double slender) => inBands ? deepTop : Math.Max(deepTop, slender);

        // Escolha com d de uma barra de 20 mm e de novo com o centro das barras achadas, até elas cobrirem a As do próprio d.
        AdoptedBars Choose(SectionForces[] governing, bool low, double other)
        {
            var vibrator = low ? 0 : criteria.VibratorGap;
            var face = low ? 1 : -1;
            var (ms, nt) = frequent.MaxBy(f => Pull(f, face, h)) is { } s && Pull(s, face, h) > 0 ? (face * s.My * (inBands && !low ? deepTop / (deepTop + deepMiddle) : 1), Math.Max(s.N, 0)) : (0, 0);
            // Barra fina comprimida flamba entre os estribos: na face que precisa de compressão vale o φ mínimo do critério.
            IReadOnlyList<double> Sizes(double at)
            {
                IReadOnlyList<double> all = (low ? common.Bottom : common.Top) is { } one ? [one] : criteria.BarDiameters;
                if (criteria.CompressionDiameter <= 0 || !governing.Any(f => f.My >= 0 != low && Need(f, low, low ? at : other, low ? other : at) > 1e-9))
                    return all;
                List<double> thick = [.. all.Where(p => p >= criteria.CompressionDiameter - 1e-9)];
                return thick.Count > 0 ? thick : [.. criteria.BarDiameters.Where(p => p >= criteria.CompressionDiameter - 1e-9).DefaultIfEmpty(criteria.BarDiameters.Max())];
            }

            AdoptedBars For(double at)
            {
                var sizes = Sizes(at);
                var steel = torsion.Face + Math.Max(ChordNeed(low, at), low ? Math.Max(deepTie, governing.Max(f => Need(f, low, at, other))) : TopNeed(governing.Max(f => Need(f, low, other, at))));
                var c = BarChoice.ForArea(steel, b, cover, phiT, criteria.Aggregate, sizes, criteria.MaxLayers, criteria.BeamFewestBars, vibrator);
                var place = new BarPlace(cover, phiT, Math.Max(cross.Bottom, cross.Top), criteria.Aggregate, vibrator);
                if (ms + nt > 0 && CrackWidth(c, ms, nt, b, b, h, place, concrete).Wk > limit
                    && CrackBars(steel, ms, nt, b, b, h, place, criteria with { BarDiameters = sizes }, concrete, limit) is { } better)
                    c = better;
                return new AdoptedBars(Math.Max(2, c.Count), c.Diameter);
            }

            var bars = For(nominal);
            for (var i = 0; i < 6; i++)
            {
                var next = For(Edge(bars, low));
                if (next == bars || next.Area < bars.Area - 1e-12)
                    break;
                bars = next;
            }

            return bars;
        }

        // Momento nos dois planos (17.2.5): as barras escolhidas só pela flexão em y sobem, a face que mais ajuda de cada vez, até
        // a seção passar. Se nem com 4 % de Ac passa, ficam as da flexão, e a verificação reprova. Devolve também a pior seção.
        (AdoptedBars Bottom, AdoptedBars? Top, SectionForces Worst, double U) ForOblique(AdoptedBars low, AdoptedBars? up, bool growLow, bool growUp)
        {
            RectangularColumnSection Placed(AdoptedBars x, AdoptedBars? y) =>
                ObliqueSection(b, h, cover, phiT, Math.Max(cross.Bottom, cross.Top), criteria.Aggregate, x, y, torsion, concrete, criteria.VibratorGap);
            static double Used(RectangularColumnSection section, SectionForces f) => section.Utilization(-f.N, f.My, f.Mz);
            AdoptedBars Next(double area, double vibrator)
            {
                var c = BarChoice.ForArea(area * (1 + 1e-6), b, cover, phiT, criteria.Aggregate, criteria.BarDiameters, criteria.MaxLayers, criteria.BeamFewestBars, vibrator);
                return new AdoptedBars(c.Count, c.Diameter);
            }

            // As mais carregadas primeiro: a que reprova aparece logo, e a varredura inteira sai quase sempre uma vez só.
            var (myMax, mzMax) = (all.Max(f => Math.Abs(f.My)) + 1e-9, all.Max(f => Math.Abs(f.Mz)) + 1e-9);
            var ordered = all.OrderByDescending(f => Math.Abs(f.My) / myMax + Math.Abs(f.Mz) / mzMax).ToList();
            var hard = new List<SectionForces>(); // as que já reprovaram: só elas pesam na escolha das barras
            var (x, y) = (low, up);
            while (true)
            {
                var section = Placed(x, y);
                var (worst, u) = (ordered[0], -1.0);
                foreach (var f in ordered)
                {
                    if (!section.Below(-f.N, f.My, f.Mz, u) && Used(section, f) is var v && v > u) (worst, u) = (f, v);
                    if (u > 1 && (growLow || growUp)) break;
                }

                if (u <= 1 || !(growLow || growUp))
                    return (x, y, worst, u);
                hard.Add(worst);
                do
                {
                    var tries = new List<(AdoptedBars X, AdoptedBars? Y)>();
                    if (growLow) tries.Add((Next(x.Area, 0), y));
                    if (growUp) tries.Add((x, Next(y?.Area ?? 0, criteria.VibratorGap)));
                    var best = tries.Select(t => (t.X, t.Y, U: hard.Max(f => Used(Placed(t.X, t.Y), f)))).MinBy(t => t.U);
                    if (best.X.Area + (best.Y?.Area ?? 0) > 0.04 * b * h)
                    {
                        (x, y, growLow, growUp) = (low, up, false, false);
                        break;
                    }

                    (x, y, u) = best;
                }
                while (u > 1);
            }
        }

        try
        {
            var (below, above) = (Governing(true), Governing(false));
            var (autoBottom, autoTop) = (bottom is null, top is null);
            (SectionForces Worst, double U)? oblique = null;
            bottom ??= Choose(below, true, nominal);
            var constructive = new AdoptedBars(2, criteria.HangerDiameter ?? 0.008);
            top ??= envelope.Min(p => p.MNegative) < -1e-6 || torsion.Face + Math.Max(ChordNeed(false, nominal), TopNeed(above.Max(f => Need(f, false, nominal, nominal)))) > constructive.Area ? Choose(above, false, Edge(bottom, true))
                : criteria.HangerDiameter is null ? null : constructive;
            // As camadas de uma face mudam o braço da outra (compressão embaixo no apoio, em cima no vão): as automáticas sobem até
            // as duas cobrirem a As com os centros reais.
            for (var i = 0; i < 6 && (autoBottom || autoTop) && top is not null; i++)
            {
                var (low, up) = (autoBottom ? Choose(below, true, Edge(top, false)) : bottom, autoTop && top != constructive ? Choose(above, false, Edge(bottom, true)) : top);
                (low, up) = (low.Area > bottom.Area ? low : bottom, up.Area > top.Area ? up : top);
                if (low == bottom && up == top)
                    break;
                (bottom, top) = (low, up);
            }

            if (flange is null && all.Max(f => Math.Abs(f.Mz)) > 0.05 * Math.Max(all.Max(f => Math.Abs(f.My)), 1e-9))
                (bottom, top, oblique) = ForOblique(bottom, top, autoBottom, autoTop) is var o ? (o.Bottom, o.Top, (o.Worst, o.U)) : default;
            var (bottomEdge, topEdge) = (Edge(bottom, true), Edge(top ?? constructive, false));
            var needs = (Math.Max(ChordNeed(true, bottomEdge), Math.Max(deepTie, below.Max(f => Need(f, true, bottomEdge, topEdge)))), Math.Max(ChordNeed(false, topEdge), TopNeed(above.Max(f => Need(f, false, bottomEdge, topEdge)))));
            // Estribos só entre as faces dos pilares: dentro do nó quem cinta é o estribo do pilar, e o da viga bateria nas barras dele.
            var faces = (Start: Math.Max(0, ColumnFace(model, m, m.Start)), End: Math.Max(0, ColumnFace(model, m, m.End)));
            if (faces.Start + faces.End >= m.Length - Math.Max(stirrups.Spacing, 2 * cover))
                faces = default;
            BeamDetailingResult Detailed(AdoptedStirrups hoops) => BeamDetailing.Detail(m.Length, b, h, cover, envelope, bottom, top, hoops, concrete,
                    EndSupportOf(model, m, m.Start, forces), EndSupportOf(model, m, m.End, forces), cross.Bottom, cross.Top, criteria.Aggregate, criteria.StrutAngle,
                    // A folga nunca fica menor que dois arredondamentos: as duas pontas ainda se estendem (BeamRebars).
                    Math.Max(criteria.SplitNegatives, 2 * criteria.BarLengthStep), criteria.FullBottomBars, torsion, needs, criteria.MaxLayers, criteria.VibratorGap, fireNegatives: criteria.FireMinutes >= 90,
                    openings: [.. holes.Select(o => (o.Opening.Position - o.Opening.Width / 2 - o.Upper.Height, o.Opening.Position + o.Opening.Width / 2 + o.Upper.Height, false, o.Upper.FaceAt(topEdge))),
                        .. holes.Select(o => (o.Opening.Position - o.Opening.Width / 2 - o.Lower.Height, o.Opening.Position + o.Opening.Width / 2 + o.Lower.Height, true, o.Lower.FaceAt(bottomEdge)))],
                    deepTie: deepTie, runningTop: inBands ? (top!.Count + 1) / 2 : 2, transverse: deepTie > 0 || suspension > 0 || staged > 0 ? Hoops : null, equalWithin: criteria.EqualBars, hanger: constructive.Diameter,
                    pinDiameters: criteria.BarDiameters.SequenceEqual(BarChoice.Standard) ? null : criteria.BarDiameters);
            var detailed = Detailed(stirrups);
            // O passo saiu com o d de uma barra de 20 mm; onde o centro real das camadas pede mais estribo, ele fecha até cobrir.
            if (autoStirrups && detailed.Checks.Where(k => !k.Ok).Select(k => k.Id == "ESTRIBOS" ? stirrups.Spacing * k.Provided / k.Required : k.Id == "ESPACAMENTO" ? k.Required : double.PositiveInfinity)
                    .DefaultIfEmpty(double.PositiveInfinity).Min() is var closer && closer < stirrups.Spacing && criteria.StirrupSpacing.Round(closer) is var step && step < stirrups.Spacing)
                detailed = Detailed(stirrups = stirrups with { Spacing = step });
            if (faces != default)
            {
                // Entre dois pilares, o que sobra nas pontas não passa de um passo: o primeiro estribo fica a até s/2 da face. Na ponta sem pilar ele guarda o cobrimento.
                var clear = m.Length - faces.Start - faces.End;
                detailed = detailed with { StirrupCount = faces.Start > 0 && faces.End > 0
                    ? Math.Max(1, (int)Math.Ceiling(clear / stirrups.Spacing - 1e-9))
                    : (int)Math.Floor((clear - 2 * cover) / stirrups.Spacing + 1e-9) + 1 };
            }
            var result = new ConcreteBeamDetail(b, h, cover, envelope, bottom, top, stirrups, detailed) { Faces = faces, HungZone = (HungReach(m.Start), HungReach(m.End)), DeepTie = deepTie, DeepMiddle = deepMiddle, Torsion = torsion, TorsionCorner = torsion == default ? null : c1, StirrupSpacing = criteria.StirrupSpacing, SingleBand = criteria.StirrupSingleBand || deepTie > 0, MinBand = criteria.StirrupMinBand, StrutAngle = criteria.StrutAngle, Aggregate = criteria.Aggregate, VibratorGap = criteria.VibratorGap, Oblique = oblique };
            var (outerLow, outerHigh) = OuterLayers(result);
            return result with { Openings = [.. holes.Select(o => OpeningBars(o, m.Length, b, h, cover, concrete, criteria, stirrups, outerLow, outerHigh, Math.Min(bottom.Diameter, top?.Diameter ?? 0.008))).OfType<OpeningSteel>()] };
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    // Viga-faixa (sobra de pelo menos d/2 de cada lado do pilar) sob laje: o passo da ponta vai até o contorno C' da punção, a 2d do pilar, porque os
    // estribos dela contam na resistência dele (19.5.3.3). Zero nas outras.
    private static double PunchingReach(StructuralModel model, Member m, Node node, double b, double d)
    {
        if (!model.Plates.Any(p => p.Kind == PlateKind.Slab) || model.Members.FirstOrDefault(o => (o.Start == node || o.End == node) && IsConcrete(o.Material)
                && model.EffectiveDesign(o).Role == MemberRole.Column && o.Section.Bounds is not null) is not { Section.Bounds: { } r } column)
            return 0;
        var side = new Vector3(m.Start.Y - m.End.Y, m.End.X - m.Start.X, 0).Normalized();
        var axes = column.LocalAxes();
        var (c1, c2) = (r.YMax - r.YMin, r.ZMax - r.ZMin);
        var across = Math.Abs(Vector3.Dot(side, new(axes[1, 0], axes[1, 1], axes[1, 2]))) * c1 + Math.Abs(Vector3.Dot(side, new(axes[2, 0], axes[2, 1], axes[2, 2]))) * c2;
        return (b - across) / 2 >= d / 2 ? Math.Max(c1, c2) / 2 + 2 * d : 0;
    }

    /// <summary>
    /// Pilar de concreto no apoio extremo da viga (nenhuma viga alinhada continua do outro lado): distâncias do nó às
    /// faces de fora e de dentro ao longo do eixo da viga, com a seção girada e o ponto de inserção do pilar. A face de fora
    /// fica recuada do estribo e da barra mais grossa do pilar, para a ponta da viga ficar dentro da gaiola dele. Zero sem pilar.
    /// </summary>
    internal static EndSupport ColumnSupport(StructuralModel model, Member m, Node node, IDesignForces forces)
    {
        if (ContinuesAt(model, m, node) is not null)
            return default;
        var column = model.Members.FirstOrDefault(o => (o.Start == node || o.End == node) && IsConcrete(o.Material)
            && model.EffectiveDesign(o).Role == MemberRole.Column && o.Section.Bounds is not null && Holds(model, o, node));
        if (column is null)
            return default;
        var into = (node == m.Start ? m.EndPoint - m.StartPoint : m.StartPoint - m.EndPoint).Normalized();
        var axes = column.LocalAxes();
        var (ey, ez) = (new Vector3(axes[1, 0], axes[1, 1], axes[1, 2]), new Vector3(axes[2, 0], axes[2, 1], axes[2, 2]));
        var r = column.Section.Bounds!;
        var half = (Math.Abs(Vector3.Dot(into, ey)) * (r.YMax - r.YMin) + Math.Abs(Vector3.Dot(into, ez)) * (r.ZMax - r.ZMin)) / 2;
        var (offStart, offEnd) = AxisOffsets(column);
        var shift = Vector3.Dot(column.Start == node ? offStart : offEnd, into);
        var cage = ColumnCage(model, column.Id, forces)?.Bars is { } bars
            ? bars.Where(x => x.Kind == RebarKind.Longitudinal).Select(x => x.Diameter).DefaultIfEmpty(0).Max()
              + bars.Where(x => x.Kind == RebarKind.Stirrup).Select(x => x.Diameter).DefaultIfEmpty(0).Max()
            : 0;
        // Pilar em L, T ou U: o concreto no eixo da viga, e não a caixa da seção; sem contar concreto ao lado da barra.
        if (CoreFaces(column, m, node) is var (near, far))
            return near > 0 ? new EndSupport(-far - cage, near, Beside: 0) : default;
        var outer = Math.Max(half - shift - cage, 0);
        return new EndSupport(outer, Math.Max(half + shift, 0), Beside: Beside(1) is var one && Beside(-1) is var other ? Math.Min(one, other) : 0);

        // Concreto além da lateral da viga de um lado do nó: o que sobra do pilar ou, sem fim, a viga que chega por ali, se cobre
        // a altura desta e vai até a barra de fora do pilar, onde fica o gancho.
        double Beside(int sign)
        {
            var side = new Vector3(-into.Y, into.X, 0) * sign;
            var own = AxisOffsets(m) is var (s, e) && node == m.Start ? s : e;
            var low = own.Z + (m.Section.Bounds?.ZMin ?? 0);
            if (model.Members.Any(o => o.Id != m.Id && (o.Start == node || o.End == node) && IsConcrete(o.Material) && WebOf(o) is { } web && o.Section.Bounds is { } r2
                    && (o.Start == node ? o.EndPoint - o.StartPoint : o.StartPoint - o.EndPoint) is var away && Vector3.Dot(away.Normalized(), side) > 0.9
                    && (AxisOffsets(o) is var (os, oe) && o.Start == node ? os : oe) is var off && off.Z + r2.ZMin <= low + 0.01
                    && web.B / 2 - Vector3.Dot(off, into) >= outer - 1e-3))
                return double.PositiveInfinity;
            var reach = (Math.Abs(Vector3.Dot(side, ey)) * (r.YMax - r.YMin) + Math.Abs(Vector3.Dot(side, ez)) * (r.ZMax - r.ZMin)) / 2;
            return Math.Max(0, reach + Vector3.Dot((column.Start == node ? offStart : offEnd) - own, side) - (WebOf(m)?.B ?? 0) / 2);
        }
    }

    /// <summary>Apoio extremo da viga para ancorar as barras: o pilar ou, sem pilar no nó, a viga que a recebe.</summary>
    internal static EndSupport EndSupportOf(StructuralModel model, Member m, Node node, IDesignForces forces)
    {
        // As outras vigas que acabam no nó também podem pedir grampos, um de cada por vez na ordem de Inner (ver o desenho deles).
        var ending = model.Members.Where(o => o != m && (o.Start == node || o.End == node) && IsConcrete(o.Material) && model.EffectiveDesign(o).Role == MemberRole.Beam
            && ContinuesAt(model, o, node) is null).ToList();
        return Width(model, m, node, forces) with { Ahead = ending.Count(o => (Inner(o), o.Id).CompareTo((Inner(m), m.Id)) < 0), Others = ending.Count };
    }

    private static EndSupport Width(StructuralModel model, Member m, Node node, IDesignForces forces) =>
        (ColumnSupport(model, m, node, forces) is { Width: > 0 } column ? column : BeamSupport(model, m, node, forces)) is { Width: > 0 } at
            ? at with { PastTop = Past(model, m, node, bottom: false), PastBottom = Past(model, m, node, bottom: true) } : new EndSupport(0, 0, Unknown: Carrier(model, m, node, forces) is not null);

    /// <summary>Peça de concreto em que a viga descarrega no nó: o pilar que a segura ou a viga que a cruza; nulo onde ela segue, está livre ou é ela que recebe a carga.</summary>
    private static Member? Carrier(StructuralModel model, Member m, Node node, IDesignForces forces)
    {
        if (ContinuesAt(model, m, node) is not null || m.Section.Bounds is null || EndShear(m, node, forces) <= 0)
            return null;
        var dir = (m.EndPoint - m.StartPoint).Normalized();
        var others = model.Members.Where(o => o.Id != m.Id && (o.Start == node || o.End == node) && IsConcrete(o.Material)).ToList();
        return others.FirstOrDefault(o => IsRole(model, o, MemberRole.Column) && Holds(model, o, node))
            ?? (model.GetSupport(node.Id) is not null ? null : others.Where(o => !IsRole(model, o, MemberRole.Column) && WebOf(o) is not null && Math.Abs(Vector3.Dot((o.EndPoint - o.StartPoint).Normalized(), dir)) < 0.5)
                .MinBy(o => WebOf(o)!.Value.H));
    }

    // A maior cortante da ponta diz o sentido da carga: num apoio o momento cresce para dentro do vão (V > 0 no início, V < 0 no fim).
    private static double EndShear(Member m, Node node, IDesignForces forces) =>
        forces.Combinations.Where(c => c.Ultimate).Select(c => forces.Stations(m.Id, c.Name)).Where(s => s.Count > 0)
            .Select(s => node == m.Start ? s.MinBy(f => f.X)!.Vz : -s.MaxBy(f => f.X)!.Vz).DefaultIfEmpty(0).MaxBy(Math.Abs);

    // Quanto as barras de uma face podem seguir depois do nó pela viga alinhada de outra largura: o comprimento dela menos um
    // cobrimento, se o retângulo interno do estribo desta, no nível da face, cabe dentro do daquela (3 mm, a folga
    // da amarração, cobrem estribos de φ diferente com as faces alinhadas). Na mais estreita, zero.
    private static double Past(StructuralModel model, Member m, Node node, bool bottom)
    {
        if (ContinuesAt(model, m, node, anyWidth: true) is not { } id || model.GetMember(id) is not { Section.Bounds: { } theirs } o || m.Section.Bounds is not { } own || WebOf(o) is null)
            return 0;
        double Inset(Member x) => ConcreteCriteria.For(model, x) is var k ? k.NominalCover(ConcreteKind.Reinforced, CoverElement.BeamOrColumn)
            + (model.Reinforcements.FirstOrDefault(r => r.Member == x.Id)?.Stirrups?.Diameter ?? k.StirrupDiameter) : 0;
        Vector3 Axis(Member x) => x.Start == node ? x.StartPoint + AxisOffsets(x).Start : x.EndPoint + AxisOffsets(x).End;
        var a = m.LocalAxes();
        var gap = Axis(m) - Axis(o);
        var (side, up) = (Math.Abs(Vector3.Dot(gap, new(a[1, 0], a[1, 1], a[1, 2]))), Vector3.Dot(gap, new(a[2, 0], a[2, 1], a[2, 2])));
        var (mine, other) = (Inset(m), Inset(o));
        var level = up + (bottom ? -1 : 1) * ((own.ZMax - own.ZMin) / 2 - mine);
        return side + WebOf(m)!.Value.B / 2 - mine <= WebOf(o)!.Value.B / 2 - other + 3e-3 && Math.Abs(level) <= (theirs.ZMax - theirs.ZMin) / 2 - other + 3e-3
            ? o.Length - Inset(o) : 0;
    }

    /// <summary>
    /// Viga de concreto que segue pelos dois lados do nó, ou acaba nele em balanço, e recebe a carga desta (apoio indireto): do eixo dela às faces, a de fora
    /// recuada do estribo e da barra dela, como em <see cref="ColumnSupport"/>. Zero se há pilar no nó, se é esta que recebe a carga
    /// (ponta de balanço que leva outra viga) ou se a outra não cobre a altura desta.
    /// shortcut: a armadura automática de quem apoia entra como φ 12,5 e o estribo do critério, porque pedir o detalhamento dela
    /// daqui pode dar volta (vigas em catavento); barra mais grossa sai em BARRAS_CRUZADAS.
    /// </summary>
    private static EndSupport BeamSupport(StructuralModel model, Member m, Node node, IDesignForces forces)
    {
        if (ContinuesAt(model, m, node) is not null || m.Section.Bounds is not { } own
            || model.Members.Any(o => (o.Start == node || o.End == node) && IsRole(model, o, MemberRole.Column) && Holds(model, o, node)))
            return default;
        var into = (node == m.Start ? m.EndPoint - m.StartPoint : m.StartPoint - m.EndPoint).Normalized();
        Vector3 Offset(Member o) => AxisOffsets(o) is var (start, end) && o.Start == node ? start : end;
        var half = (own.ZMax - own.ZMin) / 2;
        var carriers = model.Members.Where(o => o.Id != m.Id && (o.Start == node || o.End == node) && IsConcrete(o.Material) && WebOf(o) is not null
            && Math.Abs(Vector3.Dot((o.EndPoint - o.StartPoint).Normalized(), into)) < 0.5 && Math.Abs(o.EndPoint.Z - o.StartPoint.Z) < 0.1 * o.Length
            && (ContinuesAt(model, o, node, anyWidth: true) is not null || EndShear(o, node, forces) < 0)).ToList();
        if (carriers.Count == 0 || carriers.Any(o => Math.Abs(Offset(o).Z - Offset(m).Z) + half > (o.Section.Bounds!.ZMax - o.Section.Bounds.ZMin) / 2 + 0.01))
            return default;
        if (EndShear(m, node, forces) <= 0)
            return default;
        var sides = carriers.Select(o =>
        {
            var saved = model.Reinforcements.FirstOrDefault(r => r.Member == o.Id);
            var phi = new[] { saved?.Bottom?.Diameter, saved?.Top?.Diameter }.Max() ?? 0.0125;
            var (width, shift) = (WebOf(o)!.Value.B / 2, Vector3.Dot(Offset(o), into));
            return new EndSupport(Math.Max(width - shift - phi - (saved?.Stirrups?.Diameter ?? ConcreteCriteria.For(model, o).StirrupDiameter), 0), Math.Max(width + shift, 0));
        }).ToList();
        // No canto em que as duas acabam não há concreto ao lado do gancho (9.4.2.5).
        return new EndSupport(sides.Min(x => x.Outer), sides.Min(x => x.Inner), Beam: true, Beside: carriers.All(o => ContinuesAt(model, o, node, anyWidth: true) is null) ? 0 : double.PositiveInfinity);
    }

    /// <summary>
    /// Vigas que se cruzam num nó: as barras de uma direção passam por baixo (em cima) e por cima (embaixo) das da outra.
    /// Passa por dentro a viga mais alinhada com Y global; a de X fica junto às faces. Devolve quanto as camadas de baixo e
    /// de cima desta viga descem/sobem: o maior φ da face correspondente das vigas de X que a cruzam nos nós da corrida dela.
    /// </summary>
    internal static (double Bottom, double Top) CrossOffsets(StructuralModel model, Member m, IDesignForces forces)
    {
        if (!Inner(m))
            return (0, 0);
        var dir = (m.EndPoint - m.StartPoint).Normalized();
        double bottom = 0, top = 0;
        // Os nós da corrida toda: barra que passa pelo apoio (negativa única, traspasse) cruza também os nós dos vizinhos,
        // e a corrida inteira fica na mesma altura.
        var nodes = RunNodes(model, m);

        // Cota das faces da viga no nó: a barra de baixo da viga mais alta passa longe da desta, e não a desloca.
        static (double Low, double High) Faces(Member o, Node n)
        {
            var (z, h) = (n.Z + (o.Start == n ? AxisOffsets(o).Start : AxisOffsets(o).End).Z, WebOf(o)!.Value.H);
            return (z - h / 2, z + h / 2);
        }

        // Quanto a camada desta sai da face para passar pela da outra, que está "inside" para dentro da face desta (negativo = para fora) e
        // ocupa "taken"; bem para dentro, esta passa por fora dela sem sair do canto.
        static double Clear(double inside, double taken) => inside >= 0.025 ? 0 : Math.Max(0, inside + taken);

        foreach (var n in nodes)
        {
            var mine = Faces(m, n);
            foreach (var k in model.Members.Where(o => o.Id != m.Id && (o.Start == n || o.End == n) && IsConcrete(o.Material)
                         && model.EffectiveDesign(o).Role == MemberRole.Beam && !Inner(o)
                         && Math.Abs(Vector3.Dot((o.EndPoint - o.StartPoint).Normalized(), dir)) < 0.5))
            {
                if (SavedBeamDetail(model, k.Id, forces) is not { } other)
                    continue;
                // A viga de X que leva o traspasse por contato (posição ímpar na corrida) pode ter descido a barra um passo
                // (o maior φ dela e dos vizinhos) por falta de espaço ao lado: conta esse passo também.
                var (kb, kt) = (other.Bottom.Diameter, other.Top?.Diameter ?? 0.008);
                if (RunPosition(model, k) % 2 == 1)
                {
                    var near = new[] { ContinuesAt(model, k, k.Start), ContinuesAt(model, k, k.End) }.OfType<int>()
                        .Select(id => SavedBeamDetail(model, id, forces)).OfType<ConcreteBeamDetail>().ToList();
                    (kb, kt) = (kb + near.Select(o => o.Bottom.Diameter).Append(kb).Max(), kt + near.Select(o => o.Top?.Diameter ?? 0.008).Append(kt).Max());
                }

                var (low, high) = Faces(k, n);
                bottom = Math.Max(bottom, Clear(low - mine.Low, kb));
                top = Math.Max(top, Clear(mine.High - high, kt));
            }
        }

        return (bottom, top);
    }

    // Viga cujas barras passam por dentro das da que a cruza.
    private static bool Inner(Member o) => Math.Abs(o.EndPoint.Y - o.StartPoint.Y) > Math.Abs(o.EndPoint.X - o.StartPoint.X) + 1e-9;

    // Nós da corrida de vigas alinhadas a que a viga pertence (os dela e os dos vizinhos, andando pelos dois lados), também de outra largura:
    // o par que corre por elas (BeamLayout.Joined) cruza as vigas de todos os nós na mesma cota.
    private static List<Node> RunNodes(StructuralModel model, Member m)
    {
        var nodes = new List<Node> { m.Start, m.End };
        foreach (var from in new[] { m.Start, m.End })
        {
            var (current, node) = (m, from);
            var seen = new HashSet<int> { m.Id };
            while (ContinuesAt(model, current, node, anyWidth: true) is { } id && seen.Add(id))
            {
                current = model.GetMember(id);
                node = current.Start == node ? current.End : current.Start;
                nodes.Add(node);
            }
        }

        return nodes;
    }

    // Vigas da corrida (esta e as alinhadas que continuam dos dois lados; anyWidth inclui as de outra largura).
    private static List<int> RunMembers(StructuralModel model, Member m, bool anyWidth = false)
    {
        var ids = new List<int> { m.Id };
        foreach (var from in new[] { m.Start, m.End })
        {
            var (current, node) = (m, from);
            while (ContinuesAt(model, current, node, anyWidth) is { } id && !ids.Contains(id))
            {
                ids.Add(id);
                current = model.GetMember(id);
                node = current.Start == node ? current.End : current.Start;
            }
        }

        return ids;
    }

    /// <summary>Diâmetro da barra de seção circular (caixa quadrada com área πD²/4, 1 %); nulo nas outras.</summary>
    public static double? CircleOf(Member m) =>
        m.Section.Bounds is { } r && r.YMax - r.YMin is var d && d > 0 && Math.Abs(r.ZMax - r.ZMin - d) <= 1e-3 * d
            && Math.Abs(m.Section.Area - Math.PI * d * d / 4) <= 0.01 * m.Section.Area ? d : null;

    /// <summary>Seção T ou L do catálogo de concreto, com mesa.</summary>
    public static bool HasFlange(Member m) => FlangeOf(m) is not null;

    // Mesa da viga T ou L pela designação do catálogo; nulo no retângulo.
    private static Flange? FlangeOf(Member m) => m.Section.Bounds is { } r && Math.Abs(m.Section.Area - (r.YMax - r.YMin) * (r.ZMax - r.ZMin)) <= 0.01 * m.Section.Area
        || !ConcreteSections.TryParse(m.Section.Name, out var p) || p!.Shape is not (ProfileShape.ConcreteTee or ProfileShape.ConcreteL) ? null
        : new Flange(p.Dimensions["bf"] / 1000, p.Dimensions["hf"] / 1000, p.Shape == ProfileShape.ConcreteL);

    /// <summary>
    /// Torção da viga pelo maior TSd da barra: a parte da alma (T e L pela rigidez dos retângulos, 17.5.1.4.2), o cálculo de
    /// 17.5.1 e o aço que entra nas barras. Abaixo de <see cref="BeamTorsion.Threshold"/>, em viga de mais de 2h, o aço é zero (Neglected).
    /// </summary>
    private static (double Share, BeamTorsionResult? Result, TorsionSteel Steel, bool Neglected) BeamTwist(double length, double b, double h, Flange? flange, double c1, double tMax,
        ConcreteDesignParameters concrete, ConcreteCriteria criteria)
    {
        if (tMax <= 1e-3)
            return (1, null, default, false);
        var share = flange is null ? 1
            : BeamTorsion.Share(1, flange.OneSide ? [(b, h), (flange.Width - b, flange.Thickness)]
                : BeamTorsion.TeeRectangles(flange.Width, flange.Thickness, b, h))[0];
        var r = BeamTorsion.Design(b, h, c1, share * tMax, concrete, criteria.StrutAngle ?? 45);
        // Trecho de até 2h não tem como se adaptar torcendo: 17.5.1.2 pede nele a armadura mínima mesmo desprezando a torção.
        if (share * tMax <= BeamTorsion.Threshold(b, h, concrete) && length > 2 * h)
            return (share, r, default, true);
        // Asl repartida pelo perímetro ue: cada face e cada lateral levam a parte do lado de Ae (b − 2a e h − 2a).
        var a = (b + h - r.Ue / 2) / 2;
        return (share, r, new TorsionSteel(r.A90PerS, r.Asl * (b - a) / r.Ue, r.Asl * (h - a) / r.Ue), false);
    }

    // Alma da viga: o retângulo da seção ou bw × h da designação T ou L do catálogo.
    public static (double B, double H)? WebOf(Member m)
    {
        if (m.Section.Bounds is { } r && Math.Abs(m.Section.Area - (r.YMax - r.YMin) * (r.ZMax - r.ZMin)) <= 0.01 * m.Section.Area)
            return (r.YMax - r.YMin, r.ZMax - r.ZMin);
        if (ConcreteSections.TryParse(m.Section.Name, out var p) && p!.Shape is ProfileShape.ConcreteTee or ProfileShape.ConcreteL)
            return (p.Dimensions["bw"] / 1000, p.Dimensions["h"] / 1000);
        return null;
    }
}
