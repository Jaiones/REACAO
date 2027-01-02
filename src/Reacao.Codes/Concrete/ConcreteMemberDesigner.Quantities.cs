using Reacao.Codes.Concrete.Detailing;
using Reacao.Codes.Design;
using Reacao.Core.Model;
using ColumnSecondOrder = Reacao.Codes.Concrete.Columns.ColumnSecondOrder;
using RectangularColumnSection = Reacao.Codes.Concrete.Columns.RectangularColumnSection;
using ReinforcingBar = Reacao.Codes.Concrete.Columns.ReinforcingBar;

namespace Reacao.Codes.Concrete;

/// <summary>Pilar detalhado para a janela do elemento: seção, armaduras adotadas, As necessária e verificações.</summary>
/// <param name="LongFaces">Barras de fora dos cantos só nas faces maiores (<see cref="ConcreteCriteria.ColumnLongFaces"/>).</param>
/// <param name="Lap">Espera das barras para a emenda com o pilar de cima (m); zero no último lance.</param>
public sealed record ConcreteColumnDetail(double Width, double Height, double Cover, AdoptedBars Bars, AdoptedStirrups Stirrups,
    double RequiredArea, MemberCheck Check, IReadOnlyList<DetailingCheck> Checks, double Lap = 0, bool Circle = false, bool LongFaces = false)
{
    /// <summary>Armadura longitudinal que a torção usa das barras (m²); zero sem torção a verificar.</summary>
    public double TorsionSteel { get; init; }

    /// <summary>Centros das barras longitudinais onde são montadas, a partir do canto da seção: as do meio das faces saem do lugar das
    /// barras das vigas. As verificações e os desenhos usam estas.</summary>
    public IReadOnlyList<(double Y, double Z)> Positions { get; init; } = [];

    /// <summary>Flexo-compressão e detalhamento atendem.</summary>
    public bool Ok => Check.Ok && Checks.All(c => c.Ok);
}

/// <summary>Quantitativo de uma barra de concreto: volume, fôrma e lista de ferros; <c>Marks</c> vazia se não detalhou.</summary>
public sealed record ConcreteMemberQuantity(int MemberId, MemberRole Role, double Volume, double Formwork, IReadOnlyList<BarMark> Marks)
{
    public double SteelMass => Marks.Sum(m => m.Mass);
}

/// <summary>Quantitativo de uma laje, parede, fundação ou escada: volume, fôrma e as barras gravadas (vazio se não houver).</summary>
public sealed record ConcreteElementQuantity(int Id, double Volume, double Formwork, IReadOnlyList<BarMark> Marks)
{
    /// <summary>Conectores de punção da laje, à parte das barras: a laje só com eles segue sem detalhamento.</summary>
    public IReadOnlyList<BarMark> Studs { get; init; } = [];

    /// <summary>Barras e conectores.</summary>
    public IReadOnlyList<BarMark> Steel => [.. Marks, .. Studs];

    public double SteelMass => Steel.Sum(m => m.Mass);
}

/// <summary>Quantitativo do concreto do modelo: barras, lajes, paredes, fundações e escadas.</summary>
public sealed record ConcreteQuantities(IReadOnlyList<ConcreteMemberQuantity> Members)
{
    /// <summary>Lajes de concreto (placas do tipo laje).</summary>
    public IReadOnlyList<ConcreteElementQuantity> Slabs { get; init; } = [];

    /// <summary>Paredes de concreto; o volume do encontro de duas paredes conta nas duas.</summary>
    public IReadOnlyList<ConcreteElementQuantity> Walls { get; init; } = [];

    /// <summary>Fundações gravadas (formato 24).</summary>
    public IReadOnlyList<ConcreteElementQuantity> Foundations { get; init; } = [];

    /// <summary>Sapatas corridas sob parede (formato 69).</summary>
    public IReadOnlyList<ConcreteElementQuantity> StripFootings { get; init; } = [];

    /// <summary>Escadas do modelo; quem monta o quantitativo as acrescenta, pois o detalhe delas não depende dos esforços do pórtico.</summary>
    public IReadOnlyList<ConcreteElementQuantity> Stairs { get; init; } = [];

    private IEnumerable<(double Volume, double Formwork, bool Detailed, IReadOnlyList<BarMark> Steel)> All =>
        Members.Select(m => (m.Volume, m.Formwork, m.Marks.Count > 0, m.Marks))
            .Concat(Slabs.Concat(Walls).Concat(Foundations).Concat(StripFootings).Concat(Stairs).Select(e => (e.Volume, e.Formwork, e.Marks.Count > 0, e.Steel)));

    public double Volume => All.Sum(e => e.Volume);

    public double Formwork => All.Sum(e => e.Formwork);

    public double SteelMass => All.SelectMany(e => e.Steel).Sum(m => m.Mass);

    /// <summary>Aço por bitola, somado no modelo.</summary>
    public IReadOnlyList<BarSummaryLine> Summary => BarSchedule.Summary(All.SelectMany(e => e.Steel));

    /// <summary>Volume das peças com barras (m³), a base de <see cref="Rate"/>.</summary>
    public double DetailedVolume => All.Where(e => e.Detailed).Sum(e => e.Volume);

    /// <summary>Taxa de aço (kg/m³) das peças com barras.</summary>
    public double Rate => BarSchedule.Rate(All.Where(e => e.Detailed).SelectMany(e => e.Steel), DetailedVolume);

    /// <summary>Peças sem barras por tipo (Vigas, Pilares, Lajes, Paredes, Fundações, Escadas): quantas e o volume (m³). O aço delas fica fora de <see cref="SteelMass"/>.</summary>
    public IReadOnlyList<(string Kind, int Count, double Volume)> Undetailed =>
        Groups.Select(g => (g.Kind, Items: g.Items.Where(e => !e.Detailed && e.Volume > 0).ToList()))
            .Where(g => g.Items.Count > 0).Select(g => (g.Kind, g.Items.Count, g.Items.Sum(e => e.Volume))).ToList();

    private (string Kind, IEnumerable<(double Volume, bool Detailed, IReadOnlyList<BarMark> Steel)> Items)[] Groups =>
    [
        ("Vigas", Members.Where(m => m.Role != MemberRole.Column).Select(m => (m.Volume, m.Marks.Count > 0, m.Marks))),
        ("Pilares", Members.Where(m => m.Role == MemberRole.Column).Select(m => (m.Volume, m.Marks.Count > 0, m.Marks))),
        ("Lajes", Slabs.Select(e => (e.Volume, e.Marks.Count > 0, e.Steel))),
        ("Paredes", Walls.Select(e => (e.Volume, e.Marks.Count > 0, e.Steel))),
        ("Fundações", Foundations.Concat(StripFootings).Select(e => (e.Volume, e.Marks.Count > 0, e.Steel))),
        ("Escadas", Stairs.Select(e => (e.Volume, e.Marks.Count > 0, e.Steel))),
    ];

    /// <summary>
    /// Faixas usuais de taxa de aço por tipo de peça, kg/m³: valores indicativos da prática de projeto de prédios comuns
    /// (não são da norma), só para avisar resultado fora do comum. Ajuste com <c>with</c> se o tipo de obra pedir.
    /// </summary>
    public IReadOnlyDictionary<string, (double Low, double High)> Ranges { get; init; } = new Dictionary<string, (double, double)>
    {
        ["Vigas"] = (60, 160),
        ["Pilares"] = (80, 220),
        ["Lajes"] = (40, 110),
        ["Paredes"] = (40, 120),
        ["Fundações"] = (25, 100),
        ["Escadas"] = (30, 110),
    };

    /// <summary>Taxa de aço por tipo de peça (só as com barras) e o aviso quando sai da faixa usual de <see cref="Ranges"/>.</summary>
    public IReadOnlyList<SteelRate> Rates
    {
        get
        {
            var list = new List<SteelRate>();
            foreach (var (kind, items) in Groups)
            {
                var with = items.Where(e => e.Detailed).ToList();
                var volume = with.Sum(e => e.Volume);
                if (volume <= 0)
                    continue;
                var (low, high) = Ranges.TryGetValue(kind, out var r) ? r : (0, double.PositiveInfinity);
                list.Add(new SteelRate(kind, with.SelectMany(e => e.Steel).Sum(m => m.Mass) / volume, low, high));
            }

            return list;
        }
    }
}

/// <summary>Taxa de aço de um tipo de peça, kg/m³, com a faixa usual; <see cref="Unusual"/> pede conferência.</summary>
public sealed record SteelRate(string Kind, double Rate, double Low, double High)
{
    public bool Unusual => Rate < Low || Rate > High;
}

public sealed partial class ConcreteMemberDesigner
{
    /// <summary>
    /// Altura acima do cobrimento que a sapata precisa para ancorar as esperas dos pilares dela, com as barras gravadas ou as
    /// automáticas (a conferência ANCORAGEM_FUNDACAO de <see cref="DetailColumn"/>), m; 0 sem pilar de concreto em cima. Com a fundação baixa, as
    /// automáticas mudam com a altura: vale a menor, de 5 em 5 cm, em que as barras que saem nela ancoram.
    /// </summary>
    public static double StarterHeight(StructuralModel model, Foundation f, IDesignForces forces)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(f);
        var starters = Starters(model, f, forces);
        if (ColumnsOn(model, f).All(m => model.Reinforcements.Any(r => r.Member == m.Id && r.Longitudinal is not null)))
            return starters;
        for (var step = (int)Math.Floor(f.H / 0.05 + 1e-6) + 1; 0.05 * step < HeightToAnchor(f, starters) - 1e-6; step++)
        {
            var taller = f with { H = 0.05 * step };
            var other = Starters(model.WithFoundations([.. model.Foundations.Select(x => x.Id == f.Id ? taller : x)]), taller, forces);
            if (taller.H >= f.Cover + other - 1e-9)
                return other;
        }

        return starters;
    }

    private static IEnumerable<Member> ColumnsOn(StructuralModel model, Foundation f) => f.Columns
        .SelectMany(c => model.Members.Where(m => IsConcrete(m.Material) && (m.Start.Id == c.Node || m.End.Id == c.Node) && model.EffectiveDesign(m).Role == MemberRole.Column));

    private static double Starters(StructuralModel model, Foundation f, IDesignForces forces) => ColumnsOn(model, f)
        .Select(m =>
        {
            var saved = model.Reinforcements.FirstOrDefault(r => r.Member == m.Id);
            var detail = DetailColumn(model, m.Id, forces, saved?.Longitudinal is { } l ? new AdoptedBars(l.Count, l.Diameter) : null,
                saved?.Stirrups is { } st ? new AdoptedStirrups(st.Diameter, st.Spacing, st.Legs) : null);
            // O pilar em L, T ou U não tem detalhe de barras: o comprimento vem da verificação dele.
            var needed = detail?.Checks.FirstOrDefault(c => c.Id == "ANCORAGEM_FUNDACAO")?.Required ?? (CoreOf(m) is null ? null
                : new ConcreteMemberDesigner().Check(model, forces, [m.Id]).FirstOrDefault()?.Checks.FirstOrDefault(c => c.Id == "ANCORAGEM_FUNDACAO")?.Trail.Symbols.First(s => s.Name == "limite").Value);
            return needed + MeshHeight(f) ?? 0;
        }).DefaultIfEmpty(0).Max();

    /// <summary>Menor altura, de 5 em 5 cm, que ancora as barras do pilar com <paramref name="starters"/> (<see cref="StarterHeight"/>) acima do cobrimento, m.</summary>
    public static double HeightToAnchor(Foundation f, double starters) => Math.Round(Math.Ceiling((f.Cover + starters) / 0.05 - 1e-6) * 0.05, 2);

    // As duas malhas de baixo; sem barras gravadas, duas de φ10. No bloco de uma estaca, os horizontais e os dois verticais de φ 6,3.
    private static double MeshHeight(Foundation f) =>
        f.Bars is { Count: > 0 } laid ? laid.Where(x => !Foundations.CapBars.Is(x, Foundations.CapBars.TopA) && !Foundations.CapBars.Is(x, Foundations.CapBars.TopB) && !Foundations.CapBars.Is(x, CombinedPositions.Top) && !LeverPositions.IsLever(x)).GroupBy(x => x.Position.Trim().ToLowerInvariant()).Sum(g => g.Max(x => x.Diameter) + (Foundations.CapBars.Is(g.First(), Foundations.CapBars.Hoops) ? 2 * 0.0063 : 0)) : 0.02;

    /// <summary>
    /// Detalha um pilar retangular ou circular (Width = Height = D, <c>Circle</c>) de concreto com as barras dadas ou, nas nulas, com as automáticas: barras iguais de
    /// φ ≥ 10 mm que cobrem a As da flexo-compressão, as mais leves que atendem, e o estribo de <see cref="ColumnDetailing.AutoStirrups"/>. Null se
    /// a barra não é pilar retangular de concreto com verificação de flexo-compressão.
    /// </summary>
    public static ConcreteColumnDetail? DetailColumn(StructuralModel model, int memberId, IDesignForces forces, AdoptedBars? bars = null,
        AdoptedStirrups? stirrups = null)
    {
        var m = model.GetMember(memberId);
        var diameter = CircleOf(m);
        if (model.EffectiveDesign(m).Role != MemberRole.Column || !IsConcrete(m.Material) || CoreOf(m) is not null
            || (diameter is { } dd ? (dd, dd) : WebOf(m)) is not var (b, h))
            return null;
        var circle = diameter is not null;
        var result = new ConcreteMemberDesigner().Check(model, forces, [memberId]).FirstOrDefault();
        if (result?.Checks.FirstOrDefault(c => c.Id == "FLEXO_COMPRESSAO") is not { } check)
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

        var required = check.Trail.Symbols.FirstOrDefault(s => s.Name == "As")?.Value / 1e4 ?? double.NaN;
        // Pilar-parede: a faixa mais comprimida (15.9.3) pede mais por metro que a seção inteira com 8 barras.
        if (result.Checks.FirstOrDefault(c => c.Id == "PILAR_PAREDE") is { } wall && WallSteel(wall, m) is var w && double.IsFinite(w))
            required = Math.Max(required, w);
        if (bars is null)
        {
            if (!double.IsFinite(required))
                return null;
            // As que a verificação escolheu e conferiu no lugar delas; a faixa do pilar-parede pode pedir mais que elas.
            bars = model.Reinforcements.Any(r => r.Member == memberId && r.Longitudinal is not null) ? null : ColumnBars(check);
            if (bars is null || bars.Area < required - 1e-12)
                bars = AutoColumnBars(model, m, b, h, circle, required, criteria, SteelAbove(model, m, forces));
            if (bars is null)
                return null;
        }

        var leg = result.Checks.FirstOrDefault(c => c.Id == "TORCAO")?.Trail.Symbols.First(s => s.Name == "Aramo/s").Value / 1e4 ?? 0;
        // 17.4.2.2: a cortante sozinha, nos dois ramos do estribo de fora.
        var shearLeg = result.Checks.Where(c => c.Id == "CORTANTE").Select(c => c.Trail.Symbols.First(s => s.Name == "Asw/s").Value / 2e4).DefaultIfEmpty(0).Max();
        // 18.4.3: onde a cortante passa de Vc vale também o passo máximo dos estribos de viga (18.3.3.2), com a altura útil dessa direção;
        // com torção, com a da maior, como na viga de mesma seção.
        var directions = result.Checks.Where(c => c.Id == "CORTANTE").Select(c =>
        {
            double At(string name) => c.Trail.Symbols.First(s => s.Name == name).Value;
            return (D: At("d"), Shear: At("VSd") > At("Vc"), Step: BeamDetailing.MaxSpacing(At("d"), At("VSd"), At("VRd2")));
        }).OrderByDescending(x => x.D).ToList();
        var shearStep = directions.Where((x, i) => x.Shear || leg > 0 && i == 0).Select(x => x.Step).DefaultIfEmpty(double.PositiveInfinity).Min();
        stirrups ??= ColumnDetailing.AutoStirrups(b, h, bars.Diameter, criteria.StirrupDiameter, circle ? 0 : bars.Count, criteria.StirrupSpacing, criteria.ColumnLongFaces, Math.Max(leg, shearLeg), shearStep, Fck(m.Material) > 50);
        var cover = criteria.NominalCover(ConcreteKind.Reinforced, CoverElement.BeamOrColumn);
        try
        {
            // Espera para o lance de cima, onde ela emenda com as barras dele (UpperLap).
            var above = Above(model, m);
            var up = above is null ? null : ColumnFrame(model, above.Id, forces);
            var lap = above is null || Fck(m.Material) is not { } fck ? 0
                : up is null ? Laps.Compression(bars.Diameter, new ConcreteDesignParameters(fck), criteria.ColumnReducedLap && double.IsFinite(required) ? required : bars.Area, bars.Area)
                : UpperLap(model, up, forces, bars.Diameter, double.IsFinite(required) ? required / bars.Area : 1,
                    circle || up.Detail.Circle ? bars.Area : StarterArea(bars.Diameter, up.Detail));
            var positions = ColumnBarPositions(model, m, circle, b, h, cover, stirrups.Diameter, bars.Diameter, bars.Count, criteria.ColumnLongFaces);
            var checks = circle
                ? ColumnDetailing.CheckCircular(b, cover, required, bars, stirrups, criteria.Aggregate)
                : ColumnDetailing.Check(b, h, cover, required, bars, stirrups, criteria.Aggregate, criteria.ColumnLongFaces, positions);
            // No retangular a barra de baixo que não cobre a de cima dá lugar a uma espera própria; no circular ela segue como está.
            if (up is not null && (circle || up.Detail.Circle) && double.IsFinite(up.Detail.RequiredArea))
                checks = [.. checks, new DetailingCheck("ESPERA_LANCE_DE_CIMA", "As esperas cobrem a armadura que o lance de cima pede no pé",
                    "17.2.5 e 9.5.2.3", up.Detail.RequiredArea * 1e4, bars.Area * 1e4, "cm²", bars.Area >= up.Detail.RequiredArea - 1e-12)];
            // 17.3.5.3.2 vale também na emenda: no pé do lance de cima ficam as barras dele e uma espera para cada uma (daqui, ou própria
            // para as que daqui não alcançam); no topo deste, as barras daqui e as esperas próprias.
            // shortcut: conta pelo número de barras; a daqui que fica longe demais e dá lugar a uma espera da bitola de cima entra com a dela.
            if (up is not null)
            {
                var alike = circle || up.Detail.Circle;
                var extra = alike ? 0 : OwnStarters(bars.Diameter, up.Detail) ? up.Detail.Bars.Count : Math.Max(0, up.Detail.Bars.Count - bars.Count);
                double One(AdoptedBars x) => x.Area / x.Count;
                var rising = alike ? bars.Area : (up.Detail.Bars.Count - extra) * One(bars);
                var onFoot = (Steel: up.Detail.Bars.Area + rising + extra * One(up.Detail.Bars), Ac: Gross(up.Detail.Circle, up.Detail.Width, up.Detail.Height));
                var onTop = (Steel: bars.Area + extra * One(up.Detail.Bars), Ac: Gross(circle, b, h));
                var full = onFoot.Steel / onFoot.Ac >= onTop.Steel / onTop.Ac ? onFoot : onTop;
                checks = [.. checks, new DetailingCheck("AS_MAXIMA_EMENDA", "Armadura máxima na emenda com o lance de cima (barras dos dois lances e esperas ≤ 8 % de Ac)",
                    "17.3.5.3.2", 0.08 * full.Ac * 1e4, full.Steel * 1e4, "cm²", full.Steel <= 0.08 * full.Ac + 1e-12)];
            }

            var ram = Math.PI * stirrups.Diameter * stirrups.Diameter / 4 / stirrups.Spacing;
            if (shearLeg > 0)
                checks = [.. checks, new DetailingCheck("ESTRIBO_CORTANTE", "Um ramo do estribo cobre metade da cortante, com a mínima", "17.4.2.2 e 17.4.1.1.1", shearLeg * 1e4, ram * 1e4, "cm²/m", ram >= shearLeg - 1e-12)];
            if (double.IsFinite(shearStep))
                checks = [.. checks, new DetailingCheck("ESPACAMENTO_ESTRIBO_CORTANTE", "Espaçamento dos estribos ≤ o das vigas, com a cortante acima de Vc ou torção", "18.4.3 e 18.3.3.2", shearStep, stirrups.Spacing, "m", stirrups.Spacing <= shearStep + 1e-9)];
            if (leg > 0)
                checks = [.. checks, new DetailingCheck("ESTRIBO_TORCAO", "Um ramo do estribo cobre a torção e metade da cortante", "17.7.2.3", leg * 1e4, ram * 1e4, "cm²/m", ram >= leg - 1e-12)];
            if (CornerTies(model, m, b, h, circle, cover + 0.015, forces) is { Area: > 0 } corner
                && CornerPitch(corner.Area, corner.Height, stirrups) is var tied)
                checks = [.. checks, new DetailingCheck("ESTRIBOS_NO_CANTO", "Estribos no nó do canto de cobertura", "21.4 e 22.3.3", corner.Area * 1e4, tied.Area * 1e4, "cm²", tied.Area >= corner.Area - 1e-12)];
            checks = [.. checks, .. ColumnAnchorage(model, m, circle, b, h, cover, stirrups.Diameter, bars, required, last: lap <= 0)];
            return new ConcreteColumnDetail(b, h, cover, bars, stirrups, required, check, checks, lap, circle, criteria.ColumnLongFaces)
                { Positions = positions, TorsionSteel = (result.Checks.FirstOrDefault(c => c.Id == "TORCAO")?.Trail.Symbols.First(s => s.Name == "Asl").Value ?? 0) / 1e4 };
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    // Ancoragem das barras do pilar nas pontas: no topo do último lance e na fundação do primeiro.
    private static IEnumerable<DetailingCheck> ColumnAnchorage(StructuralModel model, Member m, bool circle, double b, double h, double cover, double stirrup,
        AdoptedBars bars, double required, bool last, IReadOnlyList<CoreBar>? walls = null)
    {
        var asCalc = double.IsFinite(required) ? Math.Min(required, bars.Area) : bars.Area;
        // Último lance sob vigas: as barras sobem até a face de cima delas e dobram para dentro (9.4.2.1, 9.4.2.5); a
        // ancoragem conta da face de baixo da viga mais funda, onde a seção do pilar ainda pede o aço todo.
        if (last && !circle && Fck(m.Material) is { } fckTop)
        {
            if (TopAnchor(model, m, b, h, cover, stirrup, bars, asCalc, new ConcreteDesignParameters(fckTop), walls) is var (t, lbNec, lbHook))
            {
                yield return new DetailingCheck("ANCORAGEM_TOPO_PILAR", "Ancoragem das barras no topo do último lance (sobem pela viga ou pelo pilar ao lado dela e dobram para dentro)",
                    "9.4.2.1 e 9.4.2.5", lbNec, t.Far ? t.Leg : Math.Max(t.Straight + t.Leg, t.Straight * lbNec / lbHook), "m",
                    t.Far ? t.Leg >= lbNec - 1e-9 : t.Straight >= lbHook - 1e-9 || t.Straight + t.Leg >= lbNec - 1e-9);
                if (t.Bend > BeamDetailing.MandrelDiameter(bars.Diameter) + 1e-9)
                    yield return new DetailingCheck("DOBRA_NO_PORTICO", "Diâmetro do pino da barra que dobra tracionada no topo do último lance", "18.2.2", t.Bend, t.Bend, "m", true);
            }
        }

        // Pilar que nasce em viga: as esperas ancoram retas nela, da face de cima às barras de baixo; o gancho do pé é de montagem (9.4.2.1).
        if (StartersOnBeam(model, m, cover, bars.Diameter) is { } rest && Fck(rest.Beam.Material) is { } fckBeam)
        {
            var need = Anchorage.Necessary(bars.Diameter, new ConcreteDesignParameters(fckBeam), asCalc, bars.Area);
            var (offS, offE) = AxisOffsets(m);
            var origin = m.Start.Z <= m.End.Z ? m.StartPoint + offS : m.EndPoint + offE;
            var axes = m.LocalAxes();
            var far = !circle && (walls?.Select(p => (p.Y, p.Z)) ?? ColumnDetailing.Positions(b, h, cover, stirrup, bars.Diameter, 4).Select(p => (Y: p.Y - b / 2, Z: p.Z - h / 2))).Any(p => rest.Far(origin
                + new Vector3(axes[1, 0], axes[1, 1], axes[1, 2]) * p.Y + new Vector3(axes[2, 0], axes[2, 1], axes[2, 2]) * p.Z));
            yield return new DetailingCheck("ANCORAGEM_PILAR_NA_VIGA", far
                    ? "Esperas do pilar na viga em que ele nasce: há barra fora da largura da viga, que não ancora nela"
                    : "Altura da viga em que o pilar nasce para ancorar as esperas (barras retas, da face de cima às barras de baixo)",
                "9.4.2.1 e 9.4.2.5", need, far ? 0 : rest.Room, "m", !far && rest.Room >= need - 1e-9);
        }

        // Primeiro lance: a fundação precisa de altura para ancorar as esperas (22.6.4.1.2 e 22.7.4.1.4). Barra comprimida
        // ancora reta (9.4.2.1), das malhas ao topo da fundação; o gancho do pé é de montagem. A compressão transversal
        // que a flexão da sapata dá às barras não é contada, a favor da segurança.
        var foot = m.Start.Z <= m.End.Z ? m.Start : m.End;
        var f = model.Foundations.FirstOrDefault(x => x.Columns.Any(c => c.Node == foot.Id));
        if (f?.Socket is { } socket && Fck(m.Material) is { } own)
        {
            // Pilar no cálice: as próprias barras descem até o fundo, sem esperas.
            var (need, room) = Foundations.FoundationDesigner.SocketAnchorage(socket, bars.Diameter, new ConcreteDesignParameters(own), asCalc, bars.Area);
            yield return new DetailingCheck("ANCORAGEM_CALICE", (socket.Interface == SocketInterface.Keyed ? "Emenda das barras do pilar com as do colarinho, no embutimento do cálice" : "Ancoragem das barras do pilar na metade do embutimento do cálice")
                    + (room >= need - 1e-9 ? "" : "; aumente o embutimento ou use barras mais finas"), "9.4.2.5 e NBR 9062, 7.7.2.4", need, room, "m", room >= need - 1e-9);
        }
        else if (f is not null)
        {
            var need = Anchorage.Necessary(bars.Diameter, new ConcreteDesignParameters(f.Fck / 1000), asCalc, bars.Area);
            var room = f.H - f.Cover - MeshHeight(f);
            yield return new DetailingCheck("ANCORAGEM_FUNDACAO", "Altura da fundação para ancorar as esperas do pilar (barras retas, das malhas ao topo)"
                    + (room >= need - 1e-9 ? "" : $": a fundação {f.Id} tem {100 * f.H:0} cm e com estas barras ancora com {100 * HeightToAnchor(f, need + MeshHeight(f)):0} cm"),
                f.Kind == FoundationKind.PileCap ? "22.7.4.1.4 e 9.4.2.5" : "22.6.4.1.2 e 9.4.2.5", need, room, "m", room >= need - 1e-9);
        }
    }

    // Aço a mais que se aceita para ter menos barras: poucas barras grossas pedem menos ganchos e estribos mais espaçados.
    private const double FewerBarsWorth = 1.10;

    // Aço a mais que se aceita, quando nenhum arranjo ancora, para faltar menos altura de fundação ou de viga.
    private const double CloserAnchorageWorth = 1.25;

    /// <summary>
    /// Barras automáticas do pilar: entre as que cobrem <paramref name="required"/> e passam no detalhamento, a menor área e, até
    /// 10 % acima dela, o menor número de barras (<see cref="ConcreteCriteria.ColumnLeastSteel"/>: a menor área sem mais). Parte de
    /// <see cref="ConcreteCriteria.ColumnMinBars"/> ou das que o espaçamento máximo de 18.4.2.2 pede, com φ ≥ 10 mm, e prefere as que
    /// ancoram na fundação, na viga em que o pilar nasce e no topo; se nenhuma ancora, até 25 % acima da menor área, a que chega mais perto (a fundação
    /// ou a viga cresce menos). Sem nenhuma que passe no detalhamento, a de menos barras que cobre a As (o detalhamento acusa).
    /// </summary>
    /// <param name="above">As que o lance de cima pede no pé dele e quantas barras ele tem: quando cabem, as daqui a cobrem e não são
    /// menos, para servirem de espera e o nó não levar barras a mais.</param>
    /// <param name="inPlace">Área mínima e teste das barras no lugar delas: com ele, <paramref name="required"/> só vale para a ancoragem.</param>
    /// <param name="full">As barras trabalham cheias: a ancoragem não conta a folga entre a As pedida e a delas.</param>
    private static AdoptedBars? AutoColumnBars(StructuralModel model, Member m, double b, double h, bool circle, double required, ConcreteCriteria criteria, (double Area, int Count) above = default, bool full = false,
        (double Least, Func<AdoptedBars, bool> Resists)? inPlace = null)
    {
        var cover = criteria.NominalCover(ConcreteKind.Reinforced, CoverElement.BeamOrColumn);
        var least = circle ? Math.Max(6, criteria.ColumnMinBars) : RectangularCount(b, h, criteria.StirrupDiameter, cover, criteria);
        var floor = inPlace?.Least ?? required;
        if ((above.Area > floor || above.Count > least) && Math.Max(above.Area, floor) is var starters
            && AutoColumnBars(model, m, b, h, circle, inPlace is null ? starters : required, criteria with { ColumnMinBars = Math.Max(least, above.Count) },
                inPlace: inPlace is { } p ? (starters, p.Resists) : null) is { } both
            && both.Area <= 0.04 * (circle ? Math.PI * b * b / 4 : b * h)
            && ColumnChecks(b, h, circle, starters, both, cover, criteria).All(c => c.Ok))
            return both;
        var enough = Enumerable.Range(0, Math.Max(1, (64 - least) / 2 + 1)).SelectMany(k => criteria.BarDiameters.Where(d => d >= 0.010).Select(phi => new AdoptedBars(least + 2 * k, phi)))
            .Where(x => x.Area >= floor - 1e-12).ToList();
        var last = Above(model, m) is null;
        List<DetailingCheck> Anchorages(AdoptedBars x) => [.. ColumnAnchorage(model, m, circle, b, h, cover, criteria.StirrupDiameter, x, full ? x.Area : required, last)];
        // Comprimento pedido sobre o que há, na ponta em que mais falta.
        double Shortfall(AdoptedBars x) => Anchorages(x).Where(c => !c.Ok).Select(c => c.Required / c.Provided).DefaultIfEmpty(0).Max();
        var fits = enough.OrderBy(x => x.Area).Where(x => ColumnChecks(b, h, circle, floor, x, cover, criteria).All(c => c.Ok) && (inPlace is not { } i || i.Resists(x)));
        return Pick(fits.Where(x => Anchorages(x).All(c => c.Ok))) ?? Pick(fits, Shortfall) ?? (inPlace is null ? enough.FirstOrDefault() : null);

        AdoptedBars? Pick(IEnumerable<AdoptedBars> lightestFirst, Func<AdoptedBars, double>? worst = null)
        {
            AdoptedBars? pick = null;
            var (limit, closest) = (double.PositiveInfinity, double.PositiveInfinity);
            foreach (var x in lightestFirst.TakeWhile(x => x.Area <= limit))
            {
                if (pick is null)
                    limit = x.Area * (criteria.ColumnLeastSteel ? 1 + 1e-9 : worst is null ? FewerBarsWorth : CloserAnchorageWorth);
                var w = worst?.Invoke(x) ?? 0;
                if (pick is null || w < closest - 1e-9 || w <= closest + 1e-9 && x.Count < pick.Count)
                    (pick, closest) = (x, w);
            }

            return pick;
        }
    }

    private static IReadOnlyList<DetailingCheck> ColumnChecks(double b, double h, bool circle, double required, AdoptedBars bars, double cover, ConcreteCriteria criteria)
    {
        var stirrups = ColumnDetailing.AutoStirrups(b, h, bars.Diameter, criteria.StirrupDiameter, circle ? 0 : bars.Count, criteria.StirrupSpacing, criteria.ColumnLongFaces);
        return circle ? ColumnDetailing.CheckCircular(b, cover, required, bars, stirrups, criteria.Aggregate)
            : ColumnDetailing.Check(b, h, cover, required, bars, stirrups, criteria.Aggregate, criteria.ColumnLongFaces);
    }

    private static double Gross(bool circle, double b, double h) => circle ? Math.PI * b * b / 4 : b * h;

    // As pedida pelo lance de cima e as barras dele (zero no último, ou quando ele não se detalha).
    private static (double Area, int Count) SteelAbove(StructuralModel model, Member m, IDesignForces forces) =>
        Above(model, m) is { } up && ColumnFrame(model, up.Id, forces)?.Detail is { } d && double.IsFinite(d.RequiredArea) ? (d.RequiredArea, d.Bars.Count) : default;

    /// <summary>
    /// Volume de concreto da laje: maciça, área × espessura; nervurada, treliçada e de vigota, a capa mais as nervuras
    /// (hf + (h − hf)·bw/s numa direção; nas duas, sem contar o cruzamento duas vezes: hf + (h − hf)·(2·bw/s − (bw/s)²)),
    /// com as regiões maciças na altura delas. Sem entre-eixo ou largura da nervura, ou em alveolar e protendida (peça
    /// pronta), fica área × espessura.
    /// shortcut: a nervura vale com a largura média (sem a inclinação da fôrma); a vigota pré-moldada entra como concreto da obra.
    /// </summary>
    internal static double SlabConcreteVolume(Plate p, double area)
    {
        if (p.System is not { Type: SlabType.Ribbed or SlabType.Lattice or SlabType.PrecastJoist, RibSpacing: > 0, RibWidth: > 0 } sys)
            return area * p.Thickness;
        var h = sys.TotalHeight ?? p.Thickness;
        var hf = Math.Min(sys.Topping ?? 0, h);
        var r = Math.Min(1, sys.RibWidth!.Value / sys.RibSpacing!.Value);
        var equivalent = hf + (h - hf) * (sys.TwoWay ? 2 * r - r * r : r);
        var solid = (p.Regions ?? []).Where(x => x.Kind == SlabRegionKind.Solid)
            .Sum(x => PlaneGeometry.Area(x.Outline) * ((x.Thickness ?? h) - equivalent));
        return area * equivalent + solid;
    }

    // Menor quantidade par (≥ o mínimo do critério) de barras no contorno que deixa os eixos a no máximo 2·menor lado e 40 cm (18.4.2.2).
    private static int RectangularCount(double b, double h, double stirrup, double cover, ConcreteCriteria criteria)
    {
        var spacing = Reacao.Codes.Concrete.Columns.ColumnDetailing.MaxAxisSpacing(Math.Min(b, h));
        for (var count = criteria.ColumnMinBars; ; count += 2)
        {
            var (nw, nh) = ColumnDetailing.Layout(b, h, count, criteria.ColumnLongFaces);
            if ((b - 2 * (cover + stirrup)) / (nw - 1) <= spacing + 1e-9 && (h - 2 * (cover + stirrup)) / (nh - 1) <= spacing + 1e-9)
                return count;
        }
    }

    // Outro pilar de concreto sai do nó de cima desta barra e sobe.
    // Topo do último lance sob vigas: a ponta sobe até a face de cima delas e a perna dobra para dentro do pilar. Rise: do
    // topo do eixo do pilar à linha da perna de cima; Straight: da face de baixo da viga mais funda ao início da dobra da de baixo.
    // Shift: deslocamento em planta que leva uma barra do pilar para dentro da largura de alguma viga do topo (zero se
    // já está dentro); o pilar mais largo que a viga desvia as barras de fora a 1:6 antes da face de baixo dela.
    // Far: alguma barra de canto fica longe demais da viga para desviar (MaxColumnBarOffset) e para embaixo dela, sem ancorar.
    // FarRise: até onde sobe a barra longe da viga, do topo do eixo do pilar à perna, quando o pilar segue ao lado da viga: ela
    // fica reta no concreto dele, e o Straight é o menor dos dois.
    // Bend: pino da dobra, o do gancho quando o trecho reto já ancora como gancho e o de 18.2.2 quando a perna entra na conta.
    // LegAlong: direção da perna de cima que não sai da faixa da viga em que a barra está (para dentro; se sair, ao longo da viga).
    internal readonly record struct ColumnTop(double Rise, double Straight, double Leg, double Lower, Func<Vector3, Vector3> Shift, bool Far,
        Func<Vector3, Vector3, double, Vector3> LegAlong, double Bend, double? FarRise);

    // shortcut: estribo da viga de 5 mm e uma camada de barras de cima de até 25 mm acima da perna (mais 35 mm onde vigas se cruzam); vigas com o z local vertical.
    // walls: barras do pilar em L, T ou U, todas junto à face da lâmina (o gancho corre no plano dela). b e h são então a folga das pernas: o lado do retângulo que dá nelas.
    private static (ColumnTop Top, double Needed, double Hooked)? TopAnchor(StructuralModel model, Member m, double b, double h, double cover, double stirrup, AdoptedBars bars, double asCalc, ConcreteDesignParameters concrete,
        IReadOnlyList<CoreBar>? walls = null)
    {
        var phi = bars.Diameter;
        var lbNec = Anchorage.Necessary(phi, concrete, asCalc, bars.Area);
        var lbHook = Anchorage.Necessary(phi, concrete, asCalc, bars.Area, AnchorageEnd.Hook, hookAlpha: Anchorage.HookAlpha(phi, cover + stirrup, bars.Count, walls is null ? 4 : bars.Count));
        var top = m.End.Z >= m.Start.Z ? m.End : m.Start;
        var (offS, offE) = AxisOffsets(m);
        var topZ = (top == m.End ? m.EndPoint + offE : m.StartPoint + offS).Z;
        var beams = model.Members.Where(o => (o.Start == top || o.End == top) && IsConcrete(o.Material) && model.EffectiveDesign(o).Role == MemberRole.Beam
            && o.Section.Bounds is not null).ToList();
        if (beams.Count == 0)
            return null;
        double AxisZ(Member o)
        {
            var (s, e) = AxisOffsets(o);
            return (o.Start == top ? o.StartPoint + s : o.EndPoint + e).Z;
        }

        var (upper, lower) = (beams.Max(o => AxisZ(o) + o.Section.Bounds!.ZMax), beams.Min(o => AxisZ(o) + o.Section.Bounds!.ZMin));
        var tip = upper - cover - 0.005 - 0.025 - phi / 2;
        // Viga de Y cruzada por uma de X na corrida: as barras de cima dela já descem o φ das de X e o passo do traspasse delas (CrossOffsets); a perna desce junto.
        if (beams.Any(o => Inner(o) && RunNodes(model, o) is var nodes && model.Members.Any(k => (nodes.Contains(k.Start) || nodes.Contains(k.End))
                && IsConcrete(k.Material) && model.EffectiveDesign(k).Role == MemberRole.Beam && !Inner(k))))
            tip -= 0.035;
        if (tip - lower <= 1e-3)
            return null;
        var core = Math.Min(b, h) - 2 * (cover + stirrup) - phi;
        var strips = BarStrips(beams, top, cover, phi);
        Vector3 Shift(Vector3 q) => IntoStrips(strips, q);
        Vector3 LegAlong(Vector3 q, Vector3 inward, double length)
        {
            foreach (var x in strips)
            {
                var d = Vector3.Dot(new Vector3(q.X - x.Origin.X, q.Y - x.Origin.Y, 0), x.Normal);
                if (Math.Abs(d) > x.Half + 1e-6)
                    continue;
                if (Math.Abs(d + Vector3.Dot(inward, x.Normal) * length) <= x.Half + 1e-6)
                    return inward;
                var along = Vector3.Dot(inward, x.Span);
                return Math.Abs(along) > 1e-6 ? x.Span * Math.Sign(along) : x.Span;
            }

            return inward;
        }

        var axes = m.LocalAxes();
        var (ey, ez) = (new Vector3(axes[1, 0], axes[1, 1], axes[1, 2]), new Vector3(axes[2, 0], axes[2, 1], axes[2, 2]));
        var at = top == m.End ? m.EndPoint + offE : m.StartPoint + offS;
        var inset = cover + stirrup + phi / 2;
        var corners = walls is not null ? [.. walls.Select(q => (At: at + ey * q.Y + ez * q.Z, In: ey * q.SideY + ez * q.SideZ))]
            : m.Section.Bounds is { } r
            ? new[] { (r.YMin + inset, r.ZMin + inset), (r.YMin + inset, r.ZMax - inset), (r.YMax - inset, r.ZMin + inset), (r.YMax - inset, r.ZMax - inset) }
                .Select(q => at + ey * q.Item1 + ez * q.Item2).Select(q => (At: q, In: new Vector3(at.X - q.X, at.Y - q.Y, 0))).ToList()
            : [];
        var outside = corners.Any(q => Shift(q.At).Length > MaxColumnBarOffset);
        // Perna ao longo da viga corre paralela às barras de cima dela: todas descem mais 25 mm para a folga de 18.3.2.2
        // (a perna para dentro só cruza essas barras).
        if (corners.Any(q => q.In.Length > 1e-9 && Vector3.Dot(LegAlong(q.At + Shift(q.At), q.In.Normalized(), core), q.In.Normalized()) < 1 - 1e-6))
            tip -= 0.025;
        // Pela perna de baixo: as de lados opostos ficam um φ abaixo (ColumnRebars). Com o pino maior de 18.2.2 o trecho reto encurta, mas o
        // arco, que não entra na conta, cresce mais: vale o trecho com o pino do gancho.
        double Straight(double z) => z - phi - (BeamDetailing.MandrelDiameter(phi) + phi) / 2 - lower;
        // O pilar tem a seção inteira até o topo do eixo dele: ao lado da viga a barra sobe no concreto do próprio pilar.
        var beside = Math.Min(tip, topZ - cover - phi / 2);
        var far = outside && Straight(beside) <= 0;
        var straight = outside && !far ? Straight(beside) : Straight(tip);
        var pin = far || straight < lbHook - 1e-9 ? BeamDetailing.FrameBend(phi, asCalc / bars.Area) : BeamDetailing.MandrelDiameter(phi);
        return (new(tip - topZ, straight, Math.Clamp(lbNec - straight, 8 * phi, Math.Max(core - (pin + phi) / 2, 8 * phi)), lower - topZ, Shift, far, LegAlong, pin, outside && !far ? beside - topZ : null), lbNec, lbHook);
    }

    // Faixa de cada viga em planta: eixo e meia largura menos o cobrimento e o estribo dela (5 mm) e meia barra. Span: do nó para o vão.
    private static List<(Vector3 Origin, Vector3 Normal, Vector3 Span, double Half)> BarStrips(IEnumerable<Member> beams, Node node, double cover, double phi) => beams.Select(o =>
    {
        var (s, e) = AxisOffsets(o);
        var (a, z) = (o.StartPoint + s, o.EndPoint + e);
        var dir = new Vector3(z.X - a.X, z.Y - a.Y, 0).Normalized();
        return (Origin: a, Normal: new Vector3(-dir.Y, dir.X, 0), Span: o.Start == node ? dir : dir * -1, Half: Math.Min(-o.Section.Bounds!.YMin, o.Section.Bounds.YMax) - cover - 0.005 - phi / 2);
    }).Where(x => x.Half > 0).ToList();

    // Deslocamento em planta que leva a barra em q para dentro da faixa mais perto; zero se já está numa.
    private static Vector3 IntoStrips(List<(Vector3 Origin, Vector3 Normal, Vector3 Span, double Half)> strips, Vector3 q) => strips.Count == 0 ? Vector3.Zero : strips.Select(x =>
    {
        var d = Vector3.Dot(new Vector3(q.X - x.Origin.X, q.Y - x.Origin.Y, 0), x.Normal);
        return Math.Abs(d) <= x.Half + 1e-6 ? Vector3.Zero : x.Normal * (-(Math.Abs(d) - x.Half) * Math.Sign(d));
    }).MinBy(v => v.Length);

    // Vigas de concreto em que o pilar nasce, sem apoio, fundação nem pilar embaixo; vazia nos outros casos.
    private static List<Member> CarryingBeams(StructuralModel model, Member m)
    {
        var foot = m.Start.Z <= m.End.Z ? m.Start : m.End;
        if (model.Supports.Any(s => s.Node.Id == foot.Id) || model.Foundations.Any(f => f.Columns.Any(c => c.Node == foot.Id)))
            return [];
        var here = model.Members.Where(o => o.Id != m.Id && (o.Start.Id == foot.Id || o.End.Id == foot.Id)).ToList();
        return here.Any(o => IsRole(model, o, MemberRole.Column) && Math.Min(o.Start.Z, o.End.Z) < foot.Z - 1e-3) ? []
            : [.. here.Where(o => IsRole(model, o, MemberRole.Beam) && o.Section.Bounds is not null)];
    }

    /// <summary>
    /// Esperas do pilar que nasce em viga: Upper é a face de cima da viga mais funda que recebe as barras na largura dela; Rest, o nível em que elas pousam (sobre as barras de
    /// baixo dela); Place leva a barra do pilar, em planta, ao lugar da espera e dá o sentido do gancho, ao longo da viga; Far, a que
    /// fica fora da largura da viga por mais de <see cref="MaxColumnBarOffset"/>.
    /// shortcut: estribo da viga de 5 mm e uma camada de barras de baixo de até 25 mm; vigas com o z local vertical.
    /// </summary>
    private sealed record BeamStarters(Member Beam, double Upper, double Rest, Func<Vector3, (Vector3 At, Vector3 Leg)> Place, Func<Vector3, bool> Far)
    {
        public double Room => Upper - Rest;
    }

    private static BeamStarters? StartersOnBeam(StructuralModel model, Member m, double cover, double phi)
    {
        var beams = CarryingBeams(model, m);
        if (beams.Count == 0)
            return null;
        var foot = m.Start.Z <= m.End.Z ? m.Start : m.End;
        double AxisZ(Member o) => (o.Start == foot ? o.StartPoint + AxisOffsets(o).Start : o.EndPoint + AxisOffsets(o).End).Z;
        double Bottom(Member o) => AxisZ(o) + o.Section.Bounds!.ZMin;
        // Só as vigas que descem até o nível recebem a espera inteira.
        List<(Vector3 Origin, Vector3 Normal, Vector3 Span, double Half)> Strips(Member deepest) => BarStrips(beams.Where(o => Bottom(o) <= Bottom(deepest) + 0.01), foot, cover, phi);
        // Viga funda que cruza o pilar de lado deixa barras fora da largura dela: vale a mais funda cuja largura, com a das que
        // descem mais, recebe as quatro barras de canto; sem nenhuma, a mais funda de todas.
        var order = beams.OrderBy(Bottom).ThenBy(o => o.Id).ToList();
        var (offS, offE) = AxisOffsets(m);
        var (centre, axes, box) = (foot == m.Start ? m.StartPoint + offS : m.EndPoint + offE, m.LocalAxes(), m.Section.Bounds);
        var inset = cover + 0.005 + phi / 2;
        var corners = box is null ? [] : new[] { box.YMin + inset, box.YMax - inset }.SelectMany(y => new[] { box.ZMin + inset, box.ZMax - inset }
            .Select(z => centre + new Vector3(axes[1, 0], axes[1, 1], axes[1, 2]) * y + new Vector3(axes[2, 0], axes[2, 1], axes[2, 2]) * z)).ToList();
        var deep = order.FirstOrDefault(o => Strips(o) is { Count: > 0 } x && corners.All(c => IntoStrips(x, c).Length <= MaxColumnBarOffset)) ?? order[0];
        var (upper, lower) = (AxisZ(deep) + deep.Section.Bounds!.ZMax, Bottom(deep));
        var strips = Strips(deep);
        var axis = new Vector3(foot.X, foot.Y, 0);
        (Vector3, Vector3) Place(Vector3 bar)
        {
            // Um φ para dentro, encostada na barra do pilar, que nasce na posição de projeto; na faixa da viga, com o gancho para o vão do lado dela.
            var radial = Flat(bar - axis);
            var at = Flat(bar) - (radial.Length > 1e-9 ? radial.Normalized() * phi : Vector3.Zero);
            at += IntoStrips(strips, at);
            var leg = strips.Where(x => Math.Abs(Vector3.Dot(at - Flat(x.Origin), x.Normal)) <= x.Half + 1e-5).Select(x => x.Span)
                .OrderByDescending(s => Math.Round(Vector3.Dot(s, radial), 6)).FirstOrDefault(new Vector3(1, 0, 0));
            return (at, leg);
        }

        return new(deep, upper, lower + cover + 0.005 + 0.025, Place, bar => strips.Count == 0 || IntoStrips(strips, bar).Length > MaxColumnBarOffset);
    }

    // Área das esperas do pilar retangular, uma por barra do lance de cima. A barra de baixo mais fina serve de espera enquanto
    // cobre a As que o lance de cima pede no pé; quando não cobre, a espera sai com a bitola de cima (OwnStarters).
    private static double StarterArea(double diameter, ConcreteColumnDetail up) =>
        OwnStarters(diameter, up) ? up.Bars.Area : up.Bars.Count * Math.PI * Math.Pow(Math.Min(diameter, up.Bars.Diameter), 2) / 4;

    private static bool OwnStarters(double diameter, ConcreteColumnDetail up) => diameter < up.Bars.Diameter - 1e-9
        && !(up.Bars.Count * Math.PI * diameter * diameter / 4 >= up.RequiredArea - 1e-12);

    /// <summary>
    /// Traspasse das esperas no pé do lance <paramref name="up"/>, pela maior das duas bitolas e o concreto dele: o comprimido
    /// (9.5.2.3) inteiro, ou com a maior relação As,calc/As,ef dos dois lances se o critério do lance deixa reduzir, e, se alguma combinação última traciona barras ali, o
    /// tracionado (9.5.2.2) com 100 % das barras na mesma seção (α0t = 2) e a tensão que elas têm.
    /// </summary>
    private static double UpperLap(StructuralModel model, ColumnGeometry up, IDesignForces forces, double diameter, double ratio, double starters)
    {
        var d = up.Detail;
        var concrete = new ConcreteDesignParameters(Fck(up.Member.Material)!.Value);
        var phi = Math.Max(diameter, d.Bars.Diameter);
        var least = Math.Min(starters, d.Bars.Area);
        var used = !ConcreteCriteria.For(model, up.Member).ColumnReducedLap ? 1 : Math.Min(1, Math.Max(ratio, double.IsFinite(d.RequiredArea) ? d.RequiredArea / least : 1));
        var compression = Laps.Compression(phi, concrete, used, 1);
        var tension = Math.Min(1, FootTension(up, forces, concrete) * d.Bars.Area / least);
        return tension > 0 ? Math.Max(compression, Laps.Tension(phi, concrete, 100, tension, 1)) : compression;
    }

    // Maior tração nas barras no pé do pilar, como fração de fyd, nas combinações últimas.
    private static double FootTension(ColumnGeometry up, IDesignForces forces, ConcreteDesignParameters concrete)
    {
        var (m, d) = (up.Member, up.Detail);
        ReinforcingBar[] bars = [.. up.Positions.Select(p => new ReinforcingBar(p.Y - d.Width / 2, p.Z - d.Height / 2, d.Bars.Area / d.Bars.Count))];
        var section = d.Circle ? RectangularColumnSection.Circular(d.Width, bars, concrete, fibers: 20) : new RectangularColumnSection(d.Width, d.Height, bars, concrete, fibers: 20);
        double gammaN;
        try { gammaN = ColumnSecondOrder.GammaN(Math.Min(d.Width, d.Height)); }
        catch (ArgumentOutOfRangeException) { return 1; }
        return section.SteelTension(forces.Combinations.Where(c => c.Ultimate).Select(c => forces.Stations(m.Id, c.Name)).Where(s => s.Count > 0)
            .Select(s => m.Start.Z <= m.End.Z ? s[0] : s[^1])
            .SelectMany(f => section.Senses.Select(q => (-gammaN * f.N, q.X * gammaN * f.My, q.Y * gammaN * f.Mz))));
    }

    /// <summary>
    /// Quantitativo das vigas e pilares de concreto com as armaduras gravadas (formato 26) ou automáticas: volume e
    /// fôrma da alma (fundo e lados na viga, contorno no pilar, sem descontar encontros) e a lista de ferros do
    /// detalhamento. Barra que não se detalha entra só com volume e fôrma.
    /// </summary>
    /// <param name="slabSteel">Armadura de flexão exigida por laje (m²/m), para a laje sem armadura gravada entrar com a malha
    /// automática, como na tela das lajes; sem ela, só as lajes gravadas têm barras.</param>
    /// <param name="slabMoments">Momentos das lajes, para os negativos sobre os apoios, como na tela das lajes.</param>
    /// <param name="slabStuds">Conectores de punção por laje, da verificação dos pilares sem viga no nó.</param>
    /// <param name="wallLayers">Barras, cobrimento e se há grampos em cada parede, da verificação dela; a que falta entra só com volume e fôrma.</param>
    public static ConcreteQuantities Quantities(StructuralModel model, IDesignForces forces, CancellationToken cancellationToken = default,
        IReadOnlyDictionary<int, (double BottomX, double BottomY, double TopX, double TopY)>? slabSteel = null,
        IReadOnlyList<SlabMoment>? slabMoments = null,
        IReadOnlyDictionary<int, RibSteelNeed>? ribbedSteel = null,
        IReadOnlyDictionary<int, IReadOnlyList<BarMark>>? slabStuds = null,
        IReadOnlyDictionary<int, (IReadOnlyList<SlabLayer?> Layers, double Cover, bool Tied)>? wallLayers = null)
    {
        // Em paralelo como as verificações (MemberChecksRunner): o detalhe de cada pilar refaz a verificação dele.
        ConcreteMemberQuantity? Member(Member m)
        {
            if (model.EffectiveDesign(m).Role == MemberRole.Column && CoreOf(m) is { } core)
                return new ConcreteMemberQuantity(m.Id, MemberRole.Column, core.Area * m.Length, core.Perimeter * m.Length, ColumnRebars(model, m.Id, forces) is { } k ? ScheduleOf(k) : []);
            var diameter = CircleOf(m);
            if ((diameter is { } dd ? (dd, dd) : WebOf(m)) is not var (b, h))
                return null;
            var section = diameter is null ? b * h : Math.PI * b * b / 4;
            var role = model.EffectiveDesign(m).Role;
            IReadOnlyList<BarMark> marks = [];
            double formwork;
            if (role == MemberRole.Column)
            {
                formwork = (diameter is null ? 2 * (b + h) : Math.PI * b) * m.Length;
                if (ColumnRebars(model, m.Id, forces) is { } c)
                    marks = ScheduleOf(c);
            }
            else
            {
                formwork = (b + 2 * h) * m.Length;
                if (BeamRebars(model, m.Id, forces) is { } d)
                    marks = ScheduleOf(d);
            }

            var volume = section * m.Length;
            if (role == MemberRole.Column)
            {
                // Consolos e o trecho dentro do cálice, que o comprimento entre nós não tem.
                foreach (var k in CorbelPieces(model, m, forces))
                    (volume, formwork) = (volume + k.Volume, formwork + k.Formwork);
                if (model.Foundations.FirstOrDefault(f => f.Columns.Any(c => c.Node == (m.Start.Z <= m.End.Z ? m.Start : m.End).Id))?.Socket is { Embedment: var deep })
                    (volume, formwork) = (volume + section * deep, formwork + (diameter is null ? 2 * (b + h) : Math.PI * b) * deep);
            }

            return new ConcreteMemberQuantity(m.Id, role, volume, formwork, marks);
        }

        List<ConcreteMemberQuantity> list;
        try
        {
            list = [.. model.Members.Where(m => IsConcrete(m.Material)).OrderBy(m => m.Id).ToList()
                .AsParallel().AsOrdered().WithCancellation(cancellationToken).Select(Member).OfType<ConcreteMemberQuantity>()];
        }
        catch (AggregateException e)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(e.InnerExceptions[0]);
            throw;
        }

        // Lajes: área do contorno menos as aberturas × espessura; fôrma do fundo; barras gravadas ou automáticas como vão para o Revit.
        var plateSteel = WithJoists(model, slabSteel, ribbedSteel);
        var slabs = model.Plates.Where(p => p.Kind == PlateKind.Slab && IsConcrete(p.Material)).OrderBy(p => p.Id).Select(p =>
        {
            var area = PlaneGeometry.Area(p.Outline) - (p.Openings ?? []).Sum(o => PlaneGeometry.Area(o));
            var bars = PlateRebars(model, p.Id, plateSteel, slabMoments, ribbedSteel);
            return new ConcreteElementQuantity(p.Id, SlabConcreteVolume(p, area), area, bars is { } r ? ScheduleOf(r) : []) { Studs = slabStuds?.GetValueOrDefault(p.Id) ?? [] };
        }).ToList();

        // Fundações: volume (tronco de pirâmide na piramidal), fôrma das faces laterais até h0 e as mesmas barras que vão para o Revit (sem as esperas,
        // que são do pilar).
        var foundations = model.Foundations.OrderBy(f => f.Id).Select(f => new ConcreteElementQuantity(f.Id, FoundationVolume(model, f),
            2 * (f.A + f.B) * (f.IsSloped ? f.EdgeHeight!.Value : f.H) + LeverExcess(model, f).Formwork, FoundationRebars(model, f.Id, forces, starters: false) is { } r ? ScheduleOf(r) : [])).ToList();

        // Paredes: fôrma nas duas faces.
        var walls = model.Plates.Where(p => p.Kind == PlateKind.Wall && IsConcrete(p.Material)).OrderBy(p => p.Id).Select(p =>
        {
            var area = PlaneGeometry.Area(p.Outline) - (p.Openings ?? []).Sum(o => PlaneGeometry.Area(o));
            return new ConcreteElementQuantity(p.Id, area * p.Thickness, 2 * area, wallLayers?.TryGetValue(p.Id, out var w) == true ? WallSchedule(model, p, w.Layers, w.Cover, w.Tied) : []);
        }).ToList();

        return new ConcreteQuantities(list) { Slabs = slabs, Walls = walls, Foundations = foundations,
            StripFootings = [.. model.StripFootings.OrderBy(f => f.Id).Select(f => f.On(model)).Select(f => new ConcreteElementQuantity(f.Id, f.Length * f.B * f.H + Foundations.FoundationDesigner.TieRun(f) * (f.Tie?.Width * f.Tie?.Height ?? 0),
                2 * (f.Length + f.B) * f.H + 2 * Foundations.FoundationDesigner.TieRun(f) * (f.Tie?.Height ?? 0), global::Reacao.Codes.Concrete.Foundations.FoundationDesigner.StripSchedule(f)))] };
    }
}
