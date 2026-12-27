using Reacao.Codes.Concrete.Detailing;
using Reacao.Codes.Design;
using Reacao.Core.Model;

namespace Reacao.Codes.Concrete;

/// <summary>Pilar detalhado para a janela do elemento: seção, armaduras adotadas, As necessária e verificações.</summary>
/// <param name="Lap">Espera das barras para a emenda com o pilar de cima (m); zero no último lance.</param>
public sealed record ConcreteColumnDetail(double Width, double Height, double Cover, AdoptedBars Bars, AdoptedStirrups Stirrups,
    double RequiredArea, MemberCheck Check, IReadOnlyList<DetailingCheck> Checks, double Lap = 0, bool Circle = false)
{
    /// <summary>Flexo-compressão e detalhamento atendem.</summary>
    public bool Ok => Check.Ok && Checks.All(c => c.Ok);
}

/// <summary>Quantitativo de uma barra de concreto: volume, fôrma e lista de ferros; <c>Marks</c> vazia se não detalhou.</summary>
public sealed record ConcreteMemberQuantity(int MemberId, MemberRole Role, double Volume, double Formwork, IReadOnlyList<BarMark> Marks)
{
    public double SteelMass => Marks.Sum(m => m.Mass);
}

/// <summary>Quantitativo de uma laje ou fundação: volume, fôrma e as barras gravadas (vazio se não houver).</summary>
public sealed record ConcreteElementQuantity(int Id, double Volume, double Formwork, IReadOnlyList<BarMark> Marks)
{
    public double SteelMass => Marks.Sum(m => m.Mass);
}

/// <summary>Quantitativo do concreto do modelo: barras, lajes e fundações.</summary>
public sealed record ConcreteQuantities(IReadOnlyList<ConcreteMemberQuantity> Members)
{
    /// <summary>Lajes de concreto (placas do tipo laje).</summary>
    public IReadOnlyList<ConcreteElementQuantity> Slabs { get; init; } = [];

    /// <summary>Fundações gravadas (formato 24).</summary>
    public IReadOnlyList<ConcreteElementQuantity> Foundations { get; init; } = [];

    private IEnumerable<(double Volume, double Formwork, IReadOnlyList<BarMark> Marks)> All =>
        Members.Select(m => (m.Volume, m.Formwork, m.Marks)).Concat(Slabs.Concat(Foundations).Select(e => (e.Volume, e.Formwork, e.Marks)));

    public double Volume => All.Sum(e => e.Volume);

    public double Formwork => All.Sum(e => e.Formwork);

    public double SteelMass => All.SelectMany(e => e.Marks).Sum(m => m.Mass);

    /// <summary>Aço por bitola, somado no modelo.</summary>
    public IReadOnlyList<BarSummaryLine> Summary => BarSchedule.Summary(All.SelectMany(e => e.Marks));

    /// <summary>Volume das peças com barras (m³), a base de <see cref="Rate"/>.</summary>
    public double DetailedVolume => All.Where(e => e.Marks.Count > 0).Sum(e => e.Volume);

    /// <summary>Taxa de aço (kg/m³) das peças com barras.</summary>
    public double Rate => BarSchedule.Rate(All.SelectMany(e => e.Marks), DetailedVolume);

    /// <summary>Peças sem barras por tipo (Vigas, Pilares, Lajes, Fundações): quantas e o volume (m³). O aço delas fica fora de <see cref="SteelMass"/>.</summary>
    public IReadOnlyList<(string Kind, int Count, double Volume)> Undetailed =>
        Groups.Select(g => (g.Kind, Items: g.Items.Where(e => e.Marks.Count == 0 && e.Volume > 0).ToList()))
            .Where(g => g.Items.Count > 0).Select(g => (g.Kind, g.Items.Count, g.Items.Sum(e => e.Volume))).ToList();

    private (string Kind, IEnumerable<(double Volume, IReadOnlyList<BarMark> Marks)> Items)[] Groups =>
    [
        ("Vigas", Members.Where(m => m.Role != MemberRole.Column).Select(m => (m.Volume, m.Marks))),
        ("Pilares", Members.Where(m => m.Role == MemberRole.Column).Select(m => (m.Volume, m.Marks))),
        ("Lajes", Slabs.Select(e => (e.Volume, e.Marks))),
        ("Fundações", Foundations.Select(e => (e.Volume, e.Marks))),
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
        ["Fundações"] = (25, 100),
    };

    /// <summary>Taxa de aço por tipo de peça (só as com barras) e o aviso quando sai da faixa usual de <see cref="Ranges"/>.</summary>
    public IReadOnlyList<SteelRate> Rates
    {
        get
        {
            var list = new List<SteelRate>();
            foreach (var (kind, items) in Groups)
            {
                var with = items.Where(e => e.Marks.Count > 0).ToList();
                var volume = with.Sum(e => e.Volume);
                if (volume <= 0)
                    continue;
                var (low, high) = Ranges.TryGetValue(kind, out var r) ? r : (0, double.PositiveInfinity);
                list.Add(new SteelRate(kind, with.SelectMany(e => e.Marks).Sum(m => m.Mass) / volume, low, high));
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
    /// Detalha um pilar retangular ou circular (Width = Height = D, <c>Circle</c>) de concreto com as barras dadas ou, nas nulas, com as automáticas: 8 barras iguais de
    /// φ ≥ 10 mm que cobrem a As da flexo-compressão e o estribo de <see cref="ColumnDetailing.AutoStirrups"/>. Null se
    /// a barra não é pilar retangular de concreto com verificação de flexo-compressão.
    /// </summary>
    public static ConcreteColumnDetail? DetailColumn(StructuralModel model, int memberId, IDesignForces forces, AdoptedBars? bars = null,
        AdoptedStirrups? stirrups = null)
    {
        var m = model.GetMember(memberId);
        var diameter = CircleOf(m);
        if (model.EffectiveDesign(m).Role != MemberRole.Column || !IsConcrete(m.Material)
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
            bars = AutoColumnBars(b, h, circle, required, criteria);
            if (bars is null)
                return null;
        }

        stirrups ??= ColumnDetailing.AutoStirrups(b, h, bars.Diameter, criteria.StirrupDiameter, circle ? 0 : bars.Count, criteria.StirrupSpacing);
        var cover = criteria.NominalCover(ConcreteKind.Reinforced, CoverElement.BeamOrColumn);
        try
        {
            // Espera para o lance de cima: traspasse comprimido de 9.5.2.3 (barra do pilar, boa aderência).
            var lap = ContinuesAbove(model, m) && Fck(m.Material) is { } fck
                ? Laps.Compression(bars.Diameter, new ConcreteDesignParameters(fck), double.IsFinite(required) ? required : bars.Area, bars.Area)
                : 0;
            var checks = circle
                ? ColumnDetailing.CheckCircular(b, cover, required, bars, stirrups, criteria.Aggregate)
                : ColumnDetailing.Check(b, h, cover, required, bars, stirrups, criteria.Aggregate);
            // Último lance sob vigas: as barras sobem até a face de cima delas e dobram para dentro (9.4.2.1, 9.4.2.5); a
            // ancoragem conta da face de baixo da viga mais funda, onde a seção do pilar ainda pede o aço todo.
            if (lap <= 0 && !circle && Fck(m.Material) is { } fckTop)
            {
                var concrete = new ConcreteDesignParameters(fckTop);
                var asCalc = double.IsFinite(required) ? Math.Min(required, bars.Area) : bars.Area;
                var lbNec = Anchorage.Necessary(bars.Diameter, concrete, asCalc, bars.Area);
                var lbHook = Anchorage.Necessary(bars.Diameter, concrete, asCalc, bars.Area, AnchorageEnd.Hook);
                if (TopAnchor(model, m, b, h, cover, stirrups.Diameter, bars.Diameter, lbNec) is { } t)
                    checks = [.. checks, new DetailingCheck("ANCORAGEM_TOPO_PILAR", "Ancoragem das barras no topo do último lance (sobem pela viga e dobram para dentro)",
                        "9.4.2.1 e 9.4.2.5", lbNec, Math.Max(t.Straight + t.Leg, t.Straight * lbNec / lbHook), "m",
                        t.Straight >= lbHook - 1e-9 || t.Straight + t.Leg >= lbNec - 1e-9)];
            }

            // Primeiro lance: a fundação precisa de altura para ancorar as esperas (22.6.4.1.2 e 22.7.4.1.4). Barra comprimida
            // ancora reta (9.4.2.1), das malhas ao topo da fundação; o gancho do pé é de montagem. A compressão transversal
            // que a flexão da sapata dá às barras não é contada, a favor da segurança.
            var foot = m.Start.Z <= m.End.Z ? m.Start : m.End;
            if (model.Foundations.FirstOrDefault(x => x.Columns.Any(c => c.Node == foot.Id)) is { } f)
            {
                var mesh = f.Bars is { Count: > 0 } laid ? laid.GroupBy(x => x.Position.Trim().ToLowerInvariant()).Sum(g => g.Max(x => x.Diameter)) : 0.02;
                var need = Anchorage.Necessary(bars.Diameter, new ConcreteDesignParameters(f.Fck / 1000), double.IsFinite(required) ? Math.Min(required, bars.Area) : bars.Area, bars.Area);
                var room = f.H - f.Cover - mesh;
                checks = [.. checks, new DetailingCheck("ANCORAGEM_FUNDACAO", "Altura da fundação para ancorar as esperas do pilar (barras retas, das malhas ao topo)",
                    f.Kind == FoundationKind.PileCap ? "22.7.4.1.4 e 9.4.2.5" : "22.6.4.1.2 e 9.4.2.5", need, room, "m", room >= need - 1e-9)];
            }

            return new ConcreteColumnDetail(b, h, cover, bars, stirrups, required, check, checks, lap, circle);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    // Menor quantidade par (≥ 8) de barras no contorno que deixa os eixos a no máximo 2·menor lado e 40 cm (18.4.2.2).
    /// <summary>
    /// Barras automáticas do pilar: a menor quantidade (8, ou as que o espaçamento máximo de 18.4.2.2 pede: 2·menor lado ≤
    /// 40 cm) com o menor φ ≥ 10 mm que cobre <paramref name="required"/> e passa no detalhamento; sem nenhuma que passe, a
    /// primeira que cobre a As (o detalhamento acusa).
    /// </summary>
    private static AdoptedBars? AutoColumnBars(double b, double h, bool circle, double required, ConcreteCriteria criteria)
    {
        var cover = criteria.NominalCover(ConcreteKind.Reinforced, CoverElement.BeamOrColumn);
        var stirrup = criteria.StirrupDiameter;
        var least = circle ? 8 : RectangularCount(b, h, stirrup, cover);
        AdoptedBars? first = null;
        for (var count = least; count <= (circle ? least : 64); count += 2)
            foreach (var phi in criteria.BarDiameters.Where(d => d >= 0.010))
            {
                var candidate = new AdoptedBars(count, phi);
                if (candidate.Area < required - 1e-12)
                    continue;
                if (circle || ColumnDetailing.Check(b, h, cover, required, candidate, ColumnDetailing.AutoStirrups(b, h, phi, stirrup, circle ? 0 : count, criteria.StirrupSpacing), criteria.Aggregate).All(c => c.Ok))
                    return candidate;
                first ??= candidate;
            }

        return first;
    }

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

    private static int RectangularCount(double b, double h, double stirrup, double cover)
    {
        var spacing = Reacao.Codes.Concrete.Columns.ColumnDetailing.MaxAxisSpacing(Math.Min(b, h));
        for (var count = 8; ; count += 2)
        {
            var (nw, nh) = ColumnDetailing.Layout(b, h, count);
            if ((b - 2 * (cover + stirrup)) / (nw - 1) <= spacing + 1e-9 && (h - 2 * (cover + stirrup)) / (nh - 1) <= spacing + 1e-9)
                return count;
        }
    }

    // Outro pilar de concreto sai do nó de cima desta barra e sobe.
    // Topo do último lance sob vigas: a ponta sobe até a face de cima delas e a perna dobra para dentro do pilar. Rise: do
    // topo do eixo do pilar à linha da perna de cima; Straight: da face de baixo da viga mais funda ao início da dobra da de baixo.
    internal readonly record struct ColumnTop(double Rise, double Straight, double Leg);

    // shortcut: estribo da viga de 5 mm e uma camada de barras de cima de até 25 mm acima da perna; vigas com o z local vertical.
    private static ColumnTop? TopAnchor(StructuralModel model, Member m, double b, double h, double cover, double stirrup, double phi, double lbNec)
    {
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
        var bend = BeamDetailing.MandrelDiameter(phi) / 2 + phi / 2;
        var tip = upper - cover - 0.005 - 0.025 - phi / 2;
        if (tip - topZ <= 1e-3)
            return null;
        var core = Math.Min(b, h) - 2 * (cover + stirrup) - phi;
        var straight = tip - phi - bend - lower; // pela perna de baixo: as de lados opostos ficam um φ abaixo (ColumnRebars)
        return new(tip - topZ, straight, Math.Clamp(lbNec - straight, 8 * phi, Math.Max(core - bend, 8 * phi)));
    }

    private static bool ContinuesAbove(StructuralModel model, Member m)
    {
        var top = m.End.Z >= m.Start.Z ? m.End : m.Start;
        return model.Members.Any(o => o.Id != m.Id && IsConcrete(o.Material) && model.EffectiveDesign(o).Role == MemberRole.Column
            && ((o.Start.Id == top.Id && o.End.Z > top.Z + 1e-6) || (o.End.Id == top.Id && o.Start.Z > top.Z + 1e-6)));
    }

    /// <summary>
    /// Quantitativo das vigas e pilares de concreto com as armaduras gravadas (formato 26) ou automáticas: volume e
    /// fôrma da alma (fundo e lados na viga, contorno no pilar, sem descontar encontros) e a lista de ferros do
    /// detalhamento. Barra que não se detalha entra só com volume e fôrma.
    /// </summary>
    /// <param name="slabSteel">Armadura de flexão exigida por laje (m²/m), para a laje sem armadura gravada entrar com a malha
    /// automática, como na tela das lajes; sem ela, só as lajes gravadas têm barras.</param>
    /// <param name="slabMoments">Momentos das lajes, para os negativos sobre os apoios, como na tela das lajes.</param>
    public static ConcreteQuantities Quantities(StructuralModel model, IDesignForces forces, CancellationToken cancellationToken = default,
        IReadOnlyDictionary<int, (double BottomX, double BottomY, double TopX, double TopY)>? slabSteel = null,
        IReadOnlyList<SlabMoment>? slabMoments = null,
        IReadOnlyDictionary<int, (double AsPerRib, double AsTopPerRib, double SolidTop, double SolidBottom)>? ribbedSteel = null)
    {
        // Em paralelo como as verificações (MemberChecksRunner): o detalhe de cada pilar refaz a verificação dele.
        ConcreteMemberQuantity? Member(Member m)
        {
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

            return new ConcreteMemberQuantity(m.Id, role, section * m.Length, formwork, marks);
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
        var slabs = model.Plates.Where(p => p.Kind == PlateKind.Slab && IsConcrete(p.Material)).OrderBy(p => p.Id).Select(p =>
        {
            var area = PlaneGeometry.Area(p.Outline) - (p.Openings ?? []).Sum(o => PlaneGeometry.Area(o));
            // Nervurada com a nervura calculada: as barras de RibbedRebars, como no Revit (sem isso o aço dela ficava fora do total).
            var bars = ribbedSteel?.TryGetValue(p.Id, out var rib) == true
                ? RibbedRebars(model, p.Id, rib.AsPerRib, rib.AsTopPerRib, rib.SolidTop, slabMoments, slabSteel, rib.SolidBottom)
                : SlabRebars(model, p.Id, slabSteel?.TryGetValue(p.Id, out var need) == true ? need : null, slabMoments, slabSteel);
            return new ConcreteElementQuantity(p.Id, SlabConcreteVolume(p, area), area, bars is { } r ? ScheduleOf(r) : []);
        }).ToList();

        // Fundações: volume (tronco de pirâmide na piramidal), fôrma das faces laterais até h0 e as mesmas barras que vão para o Revit (sem as esperas,
        // que são do pilar).
        var foundations = model.Foundations.OrderBy(f => f.Id).Select(f => new ConcreteElementQuantity(f.Id, Foundations.FoundationDesigner.Volume(f),
            2 * (f.A + f.B) * (f.IsSloped ? f.EdgeHeight!.Value : f.H), FoundationRebars(model, f.Id) is { } r ? ScheduleOf(r) : [])).ToList();

        return new ConcreteQuantities(list) { Slabs = slabs, Foundations = foundations };
    }
}
