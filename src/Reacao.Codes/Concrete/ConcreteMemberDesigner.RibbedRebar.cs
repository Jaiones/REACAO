using Reacao.Codes.Concrete.Detailing;
using Reacao.Codes.Concrete.Slabs;
using Reacao.Core.Model;

namespace Reacao.Codes.Concrete;

/// <summary>
/// Mesa da nervurada entre as nervuras (13.2.4.2): momento (kN·m/m), armadura da malha (m²/m) e se a flexão atende; com força concentrada, a maior
/// delas (kN) e a punção, e a cortante junto à nervura, em aproveitamento.
/// </summary>
public readonly record struct RibFlange(double Md, double As, bool FlexureOk)
{
    public double Point { get; init; }
    public double Punching { get; init; }
    public double Shear { get; init; }
    public bool Ok => FlexureOk && Punching <= 1 && Shear <= 1;
}

public sealed partial class ConcreteMemberDesigner
{
    /// <summary>Bitolas da nervura, m (até duas barras por nervura).</summary>
    private static readonly double[] RibDiameters = [0.008, 0.010, 0.0125, 0.016, 0.020];

    /// <summary>
    /// Barras de baixo de uma nervura: uma ou duas, com a menor área que cobre a pedida até φ12,5 (uma φ12,5 no lugar de duas φ10
    /// para 1,1 cm²); acima disso, a menor bitola que cabe em duas, porque a fissura cresce com o diâmetro (17.3.3.2). Só entram
    /// as que cabem lado a lado em <paramref name="room"/> com o espaço livre de 18.3.2.2; <c>Fits</c> falso quando nenhuma cabe.
    /// </summary>
    /// <param name="area">Área pedida por nervura, m².</param>
    /// <param name="room">Menor largura da nervura menos os dois cobrimentos, m.</param>
    /// <param name="aggregate">Diâmetro máximo do agregado, m.</param>
    /// <param name="stirrup">Bitola do estribo da nervura, m: um ramo ao lado de uma barra só, dois por fora de duas.</param>
    public static (double Phi, int N, bool Fits) RibBars(double area, double room, double aggregate, double stirrup = 0)
    {
        var bars = RibDiameters.Select(d => (Phi: d, N: Math.Max((int)Math.Ceiling(area / (Math.PI * d * d / 4) - 1e-9), 1))).Where(x => x.N <= 2)
            .Select(x => (x.Phi, x.N, Fits: (x.N == 1 ? x.Phi : x.Phi + BeamDetailing.LayerPitch(x.Phi, aggregate)) + x.N * stirrup <= room + 1e-9)).ToList();
        var fits = bars.Any(x => x.Fits) ? bars.Where(x => x.Fits).ToList() : bars;
        return fits.Where(x => x.Phi <= 0.0125).OrderBy(x => x.N * x.Phi * x.Phi).Concat(fits).Append((Phi: RibDiameters[^1], N: 2, Fits: false)).First();
    }

    /// <summary><see cref="RibBars(double, double, double, double)"/> com a nervura, o cobrimento e o agregado da laje.</summary>
    public static (double Phi, int N, bool Fits) RibBars(StructuralModel model, Plate plate, double area) => ConcreteCriteria.ForSlab(model, plate) is var criteria
        ? RibBars(area, (plate.System is { } system ? SlabTypeDesign.MinimumWidth(system) ?? 0 : 0) - 2 * criteria.NominalCover(ConcreteKind.Reinforced, CoverElement.Slab), criteria.Aggregate, RibStirrup(plate)) : default;

    /// <summary>
    /// Bitola de referência do estribo da nervura, m: 5 mm com entre-eixo acima de 65 cm, em que ela é viga no cortante ou passa a ser quando a
    /// regra de laje não basta (13.2.4.2 b); 0 nas outras.
    /// </summary>
    public static double RibStirrup(Plate plate) =>
        plate.System is { Type: SlabType.Ribbed, RibSpacing: > 0.65 and var s, RibWidth: { } bw, Topping: not null } && bw < s ? 0.005 : 0;

    /// <summary>
    /// Estribos da nervura que é viga no cortante: fechados com duas barras embaixo; com uma só, grampo de um ramo que a envolve. Bitola de
    /// 5 mm a bw/10 e passo inteiro em cm até o de 18.3.3.2, com pelo menos 7 cm; <c>Fits</c> falso quando nenhuma bitola chega a isso.
    /// </summary>
    /// <param name="need">Área por metro de nervura (m²/m) e VSd/VRd2.</param>
    /// <param name="legs">Ramos: 2 no estribo, 1 no grampo.</param>
    public static (double Phi, double Spacing, bool Fits) RibStirrups(Plate plate, double cover, (double PerMeter, double Ratio) need, int legs)
    {
        var largest = BeamDetailing.MaxSpacing(plate.Thickness - cover - 0.010, need.Ratio, 1);
        var width = SlabTypeDesign.MinimumWidth(plate.System!)!.Value;
        var all = new[] { 0.005, 0.0063, 0.008 }.Where(t => t <= Math.Max(width / 10, 0.005) + 1e-9)
            .Select(t => (Phi: t, Spacing: Math.Floor(100 * Math.Min(largest, legs * Math.PI * t * t / 4 / need.PerMeter) + 1e-6) / 100)).ToList();
        var fits = all.Where(x => x.Spacing >= 0.07 - 1e-9).ToList();
        return fits.Count > 0 ? (fits[0].Phi, fits[0].Spacing, true) : (all[^1].Phi, Math.Max(all[^1].Spacing, 0.03), false);
    }

    /// <summary>
    /// Mesa da nervurada, ou capa da treliçada e da de vigotas (sem contar o apoio no enchimento), entre as nervuras, exigida com entre-eixo acima de 65 cm (13.2.4.2 b e c) ou com força concentrada nela; nulo sem
    /// nenhum dos dois. Faixa de 1 m engastada nas nervuras, com vão livre ℓ0 = s − bw e uma malha só no meio da mesa (d = hf/2), nunca
    /// abaixo de 0,15 % (Tabela 19.1) e de 0,9 cm²/m (20.1). Somam-se, na pior combinação última:
    /// <list type="bullet">
    /// <item>carga por área: q·ℓ0²/12;</item>
    /// <item>parede (carga em linha) ao longo das nervuras e na pior posição do vão, a ℓ0/3: 4·p·ℓ0/27 na nervura e cortante p junto dela. A parede
    /// que atravessa o vão dá o mesmo (0,15·p·ℓ0 na placa engastada, com 7 a 10 cm de largura); em cantos e cruzamentos as duas somam;</item>
    /// <item>força concentrada em 5 × 5 cm: <see cref="FlangePointMoment"/>, e punção (19.5) nos contornos C e C'.</item>
    /// </list>
    /// Acima de 110 cm a mesa é laje maciça (13.2.4.2 c), com pelo menos 7 cm (13.2.4.1).
    /// shortcut: a posição das nervuras não está no modelo, então cada carga fica na pior; trocar quando a forma estiver nele. Momento aplicado num nó
    /// da mesa fica fora (pendência de quem chama).
    /// </summary>
    public static RibFlange? RibbedFlange(StructuralModel model, Plate plate)
    {
        if (plate.System is not { Type: SlabType.Ribbed or SlabType.Lattice or SlabType.PrecastJoist, RibSpacing: { } s, RibWidth: { } bw, Topping: { } hf } || !(bw < s) || Fck(plate.Material) is not { } fck)
            return null;
        var nodes = FlangeNodes(model, plate).ToList();
        if (nodes.Count == 0 && !SlabGeometry.Ribbed(s, bw, hf).FlangeBendingRequired)
            return null;
        var (span, d, normal) = (s - bw, hf / 2, PlaneGeometry.Normal(plate.Outline));
        var at = nodes.Select(n => new Vector3(n.X, n.Y, n.Z)).ToList();
        var lines = model.LoadCases.SelectMany(c => c.PlateLineLoads.Where(l => l.Plate == plate.Id).Select(l => (l.Start, l.End))).Distinct()
            .Where(l => Enumerable.Range(0, 21).Any(i => OnFlange(model, plate, l.Start + (l.End - l.Start) * (i / 20.0)))).ToList();
        // Em cada ponto das paredes, a passo de um quarto de vão, as que passam a menos de um vão dele, com o mesmo peso ℓ0²/(ℓ0² + r²) das forças concentradas na nervura
        // (com duas paredes paralelas no mesmo vão, a viga engastada dá no máximo isso).
        var wallPoints = lines.SelectMany(l => Enumerable.Range(0, (int)Math.Ceiling(4 * (l.End - l.Start).Length / span) + 1).Select(i => l.Start + (l.End - l.Start) * Math.Min(1, i * span / 4 / Math.Max((l.End - l.Start).Length, 1e-9))))
            .Where(p => OnFlange(model, plate, p)).Select(p => Enumerable.Range(0, lines.Count).Select(j => (Line: j, Distance: PointToSegment(p, lines[j].Start, lines[j].End)))
                .Where(x => x.Distance < span).Select(x => (x.Line, Weight: span * span / (span * span + x.Distance * x.Distance))).ToList()).ToList();
        var (md, vd, punch) = (0.0, 0.0, 0.0);
        foreach (var c in model.Combinations.Where(c => c.Kind is CombinationKind.User or CombinationKind.UltimateNormal or CombinationKind.UltimateSpecial or CombinationKind.UltimateExceptional
                && !(c.Kind == CombinationKind.User && c.Name.StartsWith("ELS", StringComparison.OrdinalIgnoreCase))))
        {
            var q = Math.Abs(c.Terms.Sum(t => t.Factor * ((t.Case.IncludeSelfWeight ? -t.Case.SelfWeightFactor * plate.Material.UnitWeight * hf : 0)
                + t.Case.PlatePressures.Where(p => p.Plate == plate.Id).Sum(p => p.Value))));
            var walls = lines.Select(l => Math.Abs(c.Terms.Sum(t => t.Factor * t.Case.PlateLineLoads.Where(x => x.Plate == plate.Id && x.Start == l.Start && x.End == l.End).Sum(x => x.Value)))).ToList();
            var points = nodes.Select(n => Math.Abs(c.Terms.Sum(t => t.Factor * t.Case.NodalLoads.Where(x => x.Node == n).Sum(x => Vector3.Dot(new(x.Fx, x.Fy, x.Fz), normal))))).ToList();
            var wall = wallPoints.Select(near => LineSum(near, walls)).DefaultIfEmpty(0).Max();
            var point = at.Select(p => (Field: at.Select((o, j) => points[j] * FlangePointMoment(span, (o - p).Length).Field).Sum(),
                Support: at.Select((o, j) => points[j] * FlangePointMoment(span, (o - p).Length).Support).Sum())).Select(x => Math.Max(x.Field, x.Support)).DefaultIfEmpty(0).Max();
            md = Math.Max(md, q * span * span / 12 + 4 * wall * span / 27 + point);
            vd = Math.Max(vd, q * span / 2 + wall);
            // Forças dentro do mesmo contorno C' furam juntas.
            punch = Math.Max(punch, at.Select(p => at.Select((o, j) => (o - p).Length <= 4 * d + FlangePatch ? points[j] : 0).Sum()).DefaultIfEmpty(0).Max());
        }

        // Trechos seguidos da mesma parede contam um só, o mais carregado.
        double LineSum(List<(int Line, double Weight)> near, List<double> loads)
        {
            var counted = new List<(int Line, double Weight)>();
            foreach (var x in near.OrderByDescending(x => x.Weight * loads[x.Line]))
                if (!counted.Any(k => Follows(lines[x.Line], lines[k.Line])))
                    counted.Add(x);
            return counted.Sum(x => x.Weight * loads[x.Line]);
        }

        static bool Follows((Vector3 Start, Vector3 End) a, (Vector3 Start, Vector3 End) b)
        {
            var (u, v) = ((b.End - b.Start).Normalized(), b.Start);
            double Off(Vector3 p) => (p - v - u * Vector3.Dot(p - v, u)).Length;
            var (from, to) = (Vector3.Dot(a.Start - v, u), Vector3.Dot(a.End - v, u));
            return Math.Max(Off(a.Start), Off(a.End)) < 0.05 && Math.Min(Math.Max(from, to), (b.End - b.Start).Length) - Math.Max(Math.Min(from, to), 0) < 0.05;
        }

        var (minimum, concrete) = (Math.Max(0.0015 * hf, SecondaryMinimum), new ConcreteDesignParameters(fck));
        var thick = !SlabGeometry.Ribbed(s, bw, hf).FlangeAsSolidSlab || hf >= 0.07 - 1e-9;
        try
        {
            var flexure = Beams.RectangularBeamFlexure.Design(1, hf, d, hf / 4, md, concrete);
            var steel = Math.Max(flexure.As, minimum);
            return new(md, steel, thick && !flexure.ExceedsMaximum && !flexure.DoubleReinforced)
            {
                Shear = vd / SlabShear.VRd1(1, d, steel, concrete),
                Point = punch,
                Punching = punch == 0 ? 0 : Math.Max(punch / (Punching.Perimeter(FlangePatch, FlangePatch, 0) * d) / Punching.TauRd2(concrete),
                    punch / (Punching.Perimeter(FlangePatch, FlangePatch, 2 * d) * d) / Punching.TauRd1(d, steel / d, steel / d, concrete)),
            };
        }
        catch (ArgumentException)
        {
            return new(md, minimum, false) { Point = punch };
        }
    }

    /// <summary>Lado da área em que a força concentrada entra na mesa, m: 5 cm, o da carga concentrada de piso da EN 1991-1-1, 6.3.1.2.</summary>
    public const double FlangePatch = 0.05;

    /// <summary>
    /// Momento por metro na mesa, para força unitária a <paramref name="distance"/> do ponto: no vão, o da faixa infinita apoiada de
    /// vão <paramref name="span"/> com a força no meio, num círculo de raio c, P/(4π)·[(1 + ν)·ln(2ℓ/(π·c)) + 1] (TIMOSHENKO e WOINOWSKY-KRIEGER,
    /// Theory of Plates and Shells, 2ª ed., art. 35); na nervura, o limite da força junto ao engaste, P/π·cos²φ (placa semi-infinita engastada, art. 51). A mesa
    /// engastada dos dois lados fica abaixo dos dois: no meio do vão, 0,168·P na nervura (Tabela 37).
    /// </summary>
    public static (double Field, double Support) FlangePointMoment(double span, double distance = 0)
    {
        const double Poisson = 0.2;
        var c = Math.Max(distance, FlangePatch / Math.Sqrt(Math.PI));
        return (Math.Max(0, (1 + Poisson) * Math.Log(2 * span / (Math.PI * c)) + 1) / (4 * Math.PI), span * span / (span * span + distance * distance) / Math.PI);
    }

    /// <summary>
    /// Nós com força concentrada na mesa da laje de nervuras: no plano da laje, sem barra nem apoio no nó, fora da região maciça e das vigas.
    /// </summary>
    public static IEnumerable<Node> FlangeNodes(StructuralModel model, Plate plate)
    {
        var nodes = model.LoadCases.SelectMany(c => c.NodalLoads).Where(l => l.Fx != 0 || l.Fy != 0 || l.Fz != 0 || l.Mx != 0 || l.My != 0 || l.Mz != 0).Select(l => l.Node).Distinct().ToList();
        return nodes.Count == 0 ? nodes : nodes.Where(n => !model.Supports.Any(x => x.Node == n) && !model.Members.Any(m => m.Start == n || m.End == n) && OnFlange(model, plate, new(n.X, n.Y, n.Z)));
    }

    /// <summary>Ponto no contorno da laje.</summary>
    public static bool OnOutline(Plate plate, Vector3 p) => plate.Outline.Where((a, i) => PointToSegment(p, a, plate.Outline[(i + 1) % plate.Outline.Count]) <= 1e-3).Any();

    // Ponto da laje fora das regiões maciças e da largura das vigas.
    private static bool OnFlange(StructuralModel model, Plate plate, Vector3 p)
    {
        var normal = PlaneGeometry.Normal(plate.Outline);
        return Math.Abs(Vector3.Dot(p - plate.Outline[0], normal)) <= 1e-3 && (PlaneGeometry.Contains(plate.Outline, p, normal) || OnOutline(plate, p))
            && !(plate.Regions ?? []).Any(g => g.Kind == SlabRegionKind.Solid && PlaneGeometry.Contains(g.Outline, p, normal))
            && !model.Members.Any(m => WebOf(m) is var (b, _) && Math.Abs(m.Start.Z - p.Z) < 0.01 && Math.Abs(m.End.Z - p.Z) < 0.01
                && PointToSegment(new(p.X, p.Y, 0), new(m.StartPoint.X, m.StartPoint.Y, 0), new(m.EndPoint.X, m.EndPoint.Y, 0)) <= b / 2 + 1e-3);
    }

    /// <summary>
    /// Momento negativo que a malha da mesa resiste sozinha, kN·m/m: a área adotada menos a da flexão da própria mesa, no meio da capa,
    /// com z = 0,9·d. Dentro dele o negativo da nervura dispensa as barras N3 e N4. Zero fora da nervurada ou sem a malha.
    /// </summary>
    public static double FlangeMeshMoment(StructuralModel model, Plate plate)
    {
        if (plate.System is not { Type: SlabType.Ribbed, Topping: { } hf, TotalHeight: { } h } || Fck(plate.Material) is not { } fck)
            return 0;
        var flange = RibbedFlange(model, plate);
        if (flange is { Ok: false } || ChooseLayer(ConcreteCriteria.ForSlab(model, plate), flange?.As ?? SecondaryMinimum, hf, main: false) is not { } mesh)
            return 0;
        var own = flange is { } f ? Beams.RectangularBeamFlexure.Design(1, hf, hf / 2, hf / 4, f.Md, new ConcreteDesignParameters(fck)).As : 0;
        return Math.Max(0, mesh.AreaPerMeter - own) * (500_000 / 1.15) * 0.9 * (h - hf / 2 - mesh.Diameter);
    }

    /// <summary>
    /// Barras da laje nervurada para o Revit, no mesmo arranjo de <see cref="SlabRebars"/> (eixos da placa com x na direção
    /// das nervuras, conjuntos com o entre-eixo como espaçamento):
    /// <list type="bullet">
    /// <item>N1/N2: barras de baixo das nervuras (N2 só na nervurada em duas direções, por cima da N1), uma ou duas por
    /// nervura (<see cref="RibBars(double, double, double, double)"/>) que cobrem <paramref name="asPerRib"/>, 4 cm além do contorno (20.1) ou, na viga
    /// de borda, o que a ancoragem pede, com gancho quando a reta não cabe. Nervuras no meio de
    /// cada entre-eixo a partir da borda.</item>
    /// <item>N3/N4: negativos de <see cref="SlabRebars"/> com <paramref name="asTopPerRib"/> por entre-eixo, na capa.</item>
    /// <item>N5/N6: malha da mesa no meio da capa: 0,9 cm²/m (20.1) ou, com entre-eixo acima de 65 cm, a de <see cref="RibbedFlange"/>.</item>
    /// <item>N7/N8: superior de cada região maciça (<see cref="SlabRegionKind.Solid"/>) nas duas direções, com
    /// <paramref name="solidTopPerMeter"/>, do contorno da região.</item>
    /// <item>N11/N12: estribos das nervuras (<see cref="RibStirrups"/>), de face a face dos apoios, fora das aberturas e das regiões maciças.</item>
    /// </list>
    /// Nulo se a placa não é nervurada de concreto com entre-eixo, nervura, altura total e capa.
    /// Fora os negativos, as barras param nas aberturas.
    /// shortcut: nervuras pelo retângulo envolvente, sem corte nas regiões maciças nem reforço nas aberturas; trocar quando a grelha
    /// das nervuras da forma estiver no modelo.
    /// </summary>
    /// <param name="asPerRib">Armadura de baixo por nervura (RibbedSlabRow.AsPositive), m².</param>
    /// <param name="asTopPerRib">Armadura de cima por nervura sobre os apoios (RibbedSlabRow.AsNegative), m².</param>
    /// <param name="solidTopPerMeter">Armadura de cima da região maciça, m²/m; 0 sem região.</param>
    /// <param name="neighbours">As de cálculo das lajes vizinhas (como em <see cref="SlabRebars"/>): a borda comum fica com a maior.</param>
    /// <param name="solidBottomPerMeter">Armadura de baixo da região maciça, m²/m (N9/N10, nas duas direções); 0 sem positivo nela.</param>
    /// <param name="cross">Armadura por nervura das nervuras transversais (N2 e o negativo delas), m²; nula = a mesma das outras.
    /// A direção com mais armadura fica embaixo.</param>
    /// <param name="stirrups">Estribos por nervura, m²/m, e VSd/VRd2; nulo sem eles.</param>
    public static MemberRebars? RibbedRebars(StructuralModel model, int plateId, double asPerRib, double asTopPerRib, double solidTopPerMeter = 0,
        IReadOnlyList<SlabMoment>? moments = null, IReadOnlyDictionary<int, (double BottomX, double BottomY, double TopX, double TopY)>? neighbours = null,
        double solidBottomPerMeter = 0, (double Bottom, double Top)? cross = null, (double PerMeter, double Ratio)? stirrups = null)
    {
        if (model.Plates.FirstOrDefault(p => p.Id == plateId) is not { Kind: PlateKind.Slab } plate || !IsConcrete(plate.Material)
            || plate.System is not { Type: SlabType.Ribbed, RibSpacing: { } s, RibWidth: { } bw, Topping: { } hf } system || !(bw < s))
            return null;
        // Negativos como na maciça, com a área por nervura espalhada no entre-eixo.
        // As nervuras seguem a direção da laje ou, sem ela, o eixo local da placa (como na verificação); os negativos, o eixo da placa.
        var ribbed = plate with { LocalAxisX = system.Direction ?? plate.LocalAxisX ?? plate.Outline[1] - plate.Outline[0] };
        var (across, acrossTop) = cross ?? (asPerRib, asTopPerRib);
        var (topX, topY) = Math.Abs(Vector3.Dot(ribbed.DesignAxes().X, plate.DesignAxes().X)) switch
        {
            > 0.999 => (asTopPerRib, acrossTop),
            < 0.045 => (acrossTop, asTopPerRib),
            _ => (Math.Max(asTopPerRib, acrossTop), Math.Max(asTopPerRib, acrossTop)),
        };
        var top = topX > 0 || topY > 0 ? SlabRebars(model, plateId, (0, 0, topX / s, topY / s), moments, neighbours) : null;
        var criteria = ConcreteCriteria.ForSlab(model, plate);
        var cover = criteria.NominalCover(ConcreteKind.Reinforced, CoverElement.Slab);
        var list = top is null ? [] : top.Bars.Where(b => b.Mark.StartsWith("N3", StringComparison.Ordinal) || b.Mark.StartsWith("N4", StringComparison.Ordinal)).ToList();

        var frame = Frame(ribbed);
        var (origin, ex, ey, ez) = frame;
        Vector3 G(double x, double y, double z) => origin + ex * x + ey * y + ez * z;
        var rect = Rect(frame, plate.Outline);
        var h = plate.Thickness;

        RebarPlacement Bar(string mark, double phi, bool alongX, double from, double to, double across, double z, int count, double spacing)
        {
            IReadOnlyList<Vector3> points = alongX ? [G(from, across, z), G(to, across, z)] : [G(across, from, z), G(across, to, z)];
            return new RebarPlacement(mark, RebarKind.Longitudinal, phi, points, 0, 0, BeamDetailing.MandrelDiameter(phi), count, spacing,
                alongX ? ey : ex);
        }

        var lb = Fck(plate.Material) is { } fck ? new ConcreteDesignParameters(fck) : null;
        (double Beyond, bool Hook) End(bool alongX, double line, double phi, double span) =>
            RibEnd(model, plateId, frame, rect, alongX, line, phi, 16.2 * (h - cover - phi / 2) / span, cover, lb) is var e ? (e.Beyond, e.Hook) : default;

        // Barras de baixo: uma ou duas por nervura, conjunto com uma barra em cada nervura, por dentro do estribo quando há.
        var openings = (plate.Openings ?? []).Select(o => Rect(frame, o)).ToList();
        var (main, other) = (RibBars(model, plate, asPerRib), RibBars(model, plate, across));
        var web = SlabTypeDesign.MinimumWidth(system)!.Value;
        var tie = RibStirrup(plate);
        if (stirrups is { } shear)
            tie = Math.Max(tie, new[] { main.N, other.N }.Max(n => RibStirrups(plate, cover, shear, n).Phi));
        var bottom = -h / 2 + cover + tie;
        void Ribs(string mark, bool alongX, (double Phi, int N, bool Fits) bars, double z)
        {
            var (phi, n, _) = bars;
            var (from, to, a0, a1) = alongX ? (rect.X0, rect.X1, rect.Y0, rect.Y1) : (rect.Y0, rect.Y1, rect.X0, rect.X1);
            var count = (int)Math.Floor((a1 - a0) / s + 1e-9);
            if (count < 1) return;
            var first = a0 + (a1 - a0 - (count - 1) * s) / 2;
            var ((e0, hook0), (e1, hook1)) = (End(alongX, from, phi, to - from), End(alongX, to, phi, to - from));
            var offset = n == 1 ? 0 : web / 2 - cover - tie - phi / 2;
            foreach (var side in n == 1 ? [0.0] : new[] { -1.0, 1.0 })
            {
                var bar = Bar(mark, phi, alongX, from - e0, to + e1, first + side * offset, z, count, s);
                IEnumerable<Vector3> Upturn(Vector3 end, Vector3 inward) => HookPoints(end, inward, bar.Direction, ez, phi, h / 2 - cover - phi / 2 - z);
                var along = alongX ? ex : ey;
                list.Add(bar with { Points = [.. hook0 ? Upturn(bar.Points[0], along).Reverse() : [], .. bar.Points, .. hook1 ? Upturn(bar.Points[1], along * -1) : []] });
            }

            if (stirrups is { } shear)
                for (var k = 0; k < count; k++)
                    Hoops(alongX ? "N11" : "N12", alongX, first + k * s, from, to, n, phi, z, RibStirrups(plate, cover, shear, n));
        }

        // Estribos de uma nervura, centrados em cada trecho livre.
        void Hoops(string mark, bool alongX, double line, double from, double to, int n, double phi, double z, (double Phi, double Spacing, bool Fits) hoop)
        {
            var (t, step, _) = hoop;
            double Face(double at) => alongX ? EdgeBeamHalf(model, G(at, rect.Y0, 0), G(at, rect.Y1, 0)) : EdgeBeamHalf(model, G(rect.X0, at, 0), G(rect.X1, at, 0));
            List<(double From, double To)> free = [(from + Face(from), to - Face(to))];
            foreach (var r in openings.Concat((plate.Regions ?? []).Where(r => r.Kind == SlabRegionKind.Solid).Select(r => Rect(frame, r.Outline))))
                if ((alongX ? (r.Y0, r.Y1, r.X0, r.X1) : (r.X0, r.X1, r.Y0, r.Y1)) is var (c0, c1, f, e) && line + web / 2 > c0 + 1e-6 && line - web / 2 < c1 - 1e-6)
                    free = [.. free.SelectMany(x => new[] { (x.From, Math.Min(x.To, f)), (Math.Max(x.From, e), x.To) })];
            var (low, high) = (z - phi / 2 - t / 2, h / 2 - cover - t / 2);
            foreach (var (a, b) in free.Where(x => x.To - x.From > 2 * cover + t))
            {
                var count = (int)Math.Floor(Math.Max(0, b - a - 0.10) / step + 1e-9) + 1;
                var start = (a + b - (count - 1) * step) / 2;
                Vector3 At(double side, double level) => alongX ? G(start, line + side, level) : G(line + side, start, level);
                var half = web / 2 - cover - t / 2;
                IReadOnlyList<Vector3> points = n == 1 ? [At((phi + t) / 2, low), At((phi + t) / 2, high)] : [At(-half, high), At(half, high), At(half, low), At(-half, low)];
                list.Add(new RebarPlacement(mark, n == 1 ? RebarKind.Tie : RebarKind.Stirrup, t, points, 135, Math.Max(5 * t, 0.05), BeamDetailing.StirrupMandrel(t), count, step, alongX ? ex : ey));
            }
        }

        var crossBelow = system.TwoWay && across > asPerRib;
        Ribs("N1", true, main, bottom + (crossBelow ? other.Phi : 0) + main.Phi / 2);
        if (system.TwoWay)
            Ribs("N2", false, other, bottom + (crossBelow ? 0 : main.Phi) + other.Phi / 2);

        // Malha da mesa, no meio da capa.
        if (ChooseLayer(criteria, RibbedFlange(model, plate)?.As ?? SecondaryMinimum, hf, main: false) is { } mesh)
        {
            var z = h / 2 - hf / 2;
            var nx = (int)Math.Floor((rect.Y1 - rect.Y0 - 2 * cover) / mesh.Spacing + 1e-9) + 1;
            var ny = (int)Math.Floor((rect.X1 - rect.X0 - 2 * cover) / mesh.Spacing + 1e-9) + 1;
            list.Add(Bar("N5", mesh.Diameter, true, rect.X0 + cover, rect.X1 - cover, rect.Y0 + cover, z, nx, mesh.Spacing));
            list.Add(Bar("N6", mesh.Diameter, false, rect.Y0 + cover, rect.Y1 - cover, rect.X0 + cover, z - mesh.Diameter, ny, mesh.Spacing));
        }

        // Regiões maciças, nas duas direções: em cima (N7/N8), com gancho de 90° para baixo na ponta que fica na borda da laje
        // (sem ele a barra não ancorava até a face do pilar de borda: prédio de Paiva, 53,6 pedidos contra 35,9 kN·m/m), e
        // embaixo (N9/N10) com o positivo dentro da região.
        var layer = solidTopPerMeter > 0 ? SolidLayer(solidTopPerMeter, h) : null;
        var under = solidBottomPerMeter > 0 ? SolidLayer(solidBottomPerMeter, h) : null;
        foreach (var region in (plate.Regions ?? []).Where(r => r.Kind == SlabRegionKind.Solid))
        {
            var r = Rect(frame, region.Outline);
            // Na borda com viga a barra segue até a face de fora dela, com um cobrimento.
            var (w0, w1) = (HeldEdge(r.X0, rect.X0, G(r.X0, r.Y0, 0), G(r.X0, r.Y1, 0)), HeldEdge(r.X1, rect.X1, G(r.X1, r.Y0, 0), G(r.X1, r.Y1, 0)));
            var (v0, v1) = (HeldEdge(r.Y0, rect.Y0, G(r.X0, r.Y0, 0), G(r.X1, r.Y0, 0)), HeldEdge(r.Y1, rect.Y1, G(r.X0, r.Y1, 0), G(r.X1, r.Y1, 0)));
            double? HeldEdge(double side, double edge, Vector3 a, Vector3 b) => Math.Abs(side - edge) < 0.02 ? EdgeBeamHalf(model, a, b) : null;
            void Pair(string mx, string my, SlabLayer l, double z, double step, bool hooks)
            {
                // A primeira barra e a perna do gancho com a face, e não o eixo, a um cobrimento (7.4.7.2).
                var e = cover + l.Diameter / 2;
                double End(double? half) => hooks && half is { } w ? e - w : cover;
                var nx = (int)Math.Floor((r.Y1 - r.Y0 - 2 * e) / l.Spacing + 1e-9) + 1;
                var ny = (int)Math.Floor((r.X1 - r.X0 - 2 * e) / l.Spacing + 1e-9) + 1;
                list.Add(Hooked(Bar(mx, l.Diameter, true, r.X0 + End(w0), r.X1 - End(w1), r.Y0 + e, z, nx, l.Spacing), hooks && w0 is not null, hooks && w1 is not null, l.Diameter));
                list.Add(Hooked(Bar(my, l.Diameter, false, r.Y0 + End(v0), r.Y1 - End(v1), r.X0 + e, z + step, ny, l.Spacing), hooks && v0 is not null, hooks && v1 is not null, l.Diameter));
            }

            if (layer is not null)
                Pair("N7", "N8", layer, h / 2 - cover - layer.Diameter / 2, -layer.Diameter, true);
            if (under is not null)
                Pair("N9", "N10", under, -h / 2 + cover + under.Diameter / 2, under.Diameter, false);
        }

        RebarPlacement Hooked(RebarPlacement bar, bool atStart, bool atEnd, double phi)
        {
            var leg = ez * (h - 2 * cover - phi);
            return bar with { Points = [.. atStart ? [bar.Points[0] - leg] : Array.Empty<Vector3>(), bar.Points[0], bar.Points[1], .. atEnd ? [bar.Points[1] - leg] : Array.Empty<Vector3>()] };
        }

        return new MemberRebars(plateId, cover, Distinct([.. list.SelectMany(b => openings.Count == 0 || IsNegative(b) || b.Kind != RebarKind.Longitudinal ? [b] : CutAtOpenings(b, frame, openings, cover))]));
    }

    /// <summary>
    /// O conjunto <paramref name="bar"/> sem os trechos dentro das aberturas: cada barra para a um cobrimento delas e as seguidas com os
    /// mesmos trechos ficam num conjunto. O gancho fica na ponta que o tinha.
    /// </summary>
    private static IEnumerable<RebarPlacement> CutAtOpenings(RebarPlacement bar, (Vector3 Origin, Vector3 Ex, Vector3 Ey, Vector3 Ez) frame,
        IReadOnlyList<(double X0, double X1, double Y0, double Y1)> openings, double cover)
    {
        // O trecho reto é o mais comprido; os outros são os ganchos.
        var i = Enumerable.Range(0, bar.Points.Count - 1).MaxBy(k => (bar.Points[k + 1] - bar.Points[k]).Length);
        var (a, length, axis) = (bar.Points[i], (bar.Points[i + 1] - bar.Points[i]).Length, (bar.Points[i + 1] - bar.Points[i]).Normalized());
        List<(double From, double To)> Pieces(int k)
        {
            var (p, q) = (Local(frame, a + bar.Direction * (k * bar.Spacing)), Local(frame, a + bar.Direction * (k * bar.Spacing) + axis * length));
            var alongX = Math.Abs(q.X - p.X) > Math.Abs(q.Y - p.Y);
            var (at, start, sign) = alongX ? (p.Y, p.X, Math.Sign(q.X - p.X)) : (p.X, p.Y, Math.Sign(q.Y - p.Y));
            List<(double From, double To)> pieces = [(0, length)];
            foreach (var (c0, c1, f, t) in openings.Select(o => alongX ? (o.Y0, o.Y1, o.X0, o.X1) : (o.X0, o.X1, o.Y0, o.Y1)))
                if (at > c0 - cover && at < c1 + cover)
                {
                    var (lo, hi) = (Math.Round(Math.Min((f - start) * sign, (t - start) * sign) - cover, 9), Math.Round(Math.Max((f - start) * sign, (t - start) * sign) + cover, 9));
                    pieces = [.. pieces.SelectMany(x => new[] { (x.From, Math.Min(x.To, lo)), (Math.Max(x.From, hi), x.To) }).Where(x => x.Item2 - x.Item1 > 2 * cover)];
                }

            return pieces;
        }

        for (var (first, count) = (0, Math.Max(bar.Count, 1)); first < count;)
        {
            var (pieces, n) = (Pieces(first), 1);
            while (first + n < count && Pieces(first + n).SequenceEqual(pieces))
                n++;
            var shift = bar.Direction * (first * bar.Spacing);
            foreach (var (from, to) in pieces)
                yield return bar with { Count = n, Points = [.. from == 0 ? bar.Points.Take(i).Select(p => p + shift) : [], a + shift + axis * from, a + shift + axis * to,
                    .. to == length ? bar.Points.Skip(i + 2).Select(p => p + shift) : []] };
            first += n;
        }
    }

    /// <summary>
    /// Ponta da barra de baixo da nervura ou da vigota na borda <paramref name="line"/>: quanto passa do eixo e se dobra, como na maciça
    /// (SlabRebars, Support). Na viga de borda ancora da face de dentro a parte <paramref name="ratio"/> da armadura (18.3.2.4 e 9.4.2.5);
    /// com laje dos dois lados, 10φ (18.3.2.4.1). <c>Half</c>: a meia largura da viga onde a barra termina; 0 nos outros apoios.
    /// </summary>
    private static (double Beyond, bool Hook, double Half) RibEnd(StructuralModel model, int plateId, (Vector3 Origin, Vector3 Ex, Vector3 Ey, Vector3 Ez) frame,
        (double X0, double X1, double Y0, double Y1) rect, bool alongX, double line, double phi, double ratio, double cover, ConcreteDesignParameters? lb)
    {
        var (origin, ex, ey, ez) = frame;
        Vector3 G(double x, double y) => origin + ex * x + ey * y;
        var (a, b) = alongX ? (G(line, rect.Y0), G(line, rect.Y1)) : (G(rect.X0, line), G(rect.X1, line));
        var usual = SlabDetailing.SupportExtension;
        if (EdgeBeamHalf(model, a, b) is var half && half <= 0)
            return (usual, false, 0);
        if (model.Plates.Any(o => o.Id != plateId && o.Kind == PlateKind.Slab && IsConcrete(o.Material) && o.Outline.All(q => Math.Abs(Vector3.Dot(q - origin, ez)) < 0.5)
            && Overlap(frame, o, alongX, line, alongX ? rect.Y0 : rect.X0, alongX ? rect.Y1 : rect.X1) is not null))
            return (Math.Max(usual, 10 * phi - half), false, 0);
        var need = lb is null ? Math.Max(10 * phi, 0.10) : Anchorage.Necessary(phi, lb, Math.Min(1, ratio), 1);
        return need > 2 * half - cover + 1e-9 ? (half - cover - phi / 2, true, half) : (Math.Max(usual, need - half), false, half);
    }

    /// <summary>
    /// Área das barras de baixo de uma nervura ou vigota que ancora na pior viga de borda (9.4.2.5, com as barras como saem em
    /// <see cref="PlateRebars"/>), m²; nula sem viga de borda. O aço que já vem na vigota entra reto até a face de fora da viga, com um
    /// cobrimento: é a peça que tem de trazê-lo para fora da ponta. <c>Span</c>: o lado da laje na direção da nervura, m.
    /// <c>Short</c>: trecho reto que a viga deixa ao gancho e o mínimo de 9.4.2.5, m, quando não chega a ele.
    /// </summary>
    /// <param name="asPerRib">Armadura de baixo por nervura, m².</param>
    /// <param name="cross">As nervuras transversais (N2), e não as principais.</param>
    public static (double Area, double Span, (double Room, double Minimum)? Short)? RibAnchored(StructuralModel model, Plate plate, double asPerRib, bool cross = false)
    {
        if (plate.System is not { } system || Fck(plate.Material) is not { } fck || !(asPerRib > 0))
            return null;
        var frame = Frame(plate with { LocalAxisX = system.Direction ?? plate.LocalAxisX ?? (system.Type == SlabType.Ribbed ? plate.Outline[1] - plate.Outline[0] : null) });
        var (rect, lb) = (Rect(frame, plate.Outline), new ConcreteDesignParameters(fck));
        var cover = ConcreteCriteria.ForSlab(model, plate).NominalCover(ConcreteKind.Reinforced, CoverElement.Slab);
        var chord = system.Type == SlabType.Ribbed ? null : JoistChord(plate);
        var bars = system.Type == SlabType.Ribbed ? RibBars(model, plate, asPerRib) is var r ? (r.Phi, r.N) : default : JoistExtra(model, plate, asPerRib, frame, rect, cover, lb) ?? (0, 0);
        var span = cross ? rect.Y1 - rect.Y0 : rect.X1 - rect.X0;
        double? worst = null;
        (double Room, double Minimum)? tight = null;
        foreach (var line in cross ? new[] { rect.Y0, rect.Y1 } : [rect.X0, rect.X1])
        {
            var (phi, n) = bars;
            var ratio = system.Type == SlabType.Ribbed ? 16.2 * (plate.Thickness - cover - phi / 2) / span : JoistSupportRatio(plate, asPerRib, bars, cover, span);
            var end = RibEnd(model, plate.Id, frame, rect, !cross, line, phi > 0 ? phi : chord?.Diameter ?? 0.005, ratio, cover, lb);
            if (end.Half <= 0)
                continue;
            var room = 2 * end.Half - cover;
            var anchored = n == 0 ? 0 : n * Math.PI * phi * phi / 4 * Math.Min(1, (end.Hook ? room / 0.7 : end.Half + end.Beyond) / Anchorage.Basic(phi, lb));
            if (n > 0 && end.Hook && Anchorage.Necessary(phi, lb, 0, 1) is var minimum && room < minimum - 1e-9 && !(tight?.Room <= room))
                tight = (room, minimum);
            if (chord is var (area, diameter, _))
                anchored += area * Math.Min(1, room / Anchorage.Basic(diameter, lb));
            worst = Math.Min(worst ?? double.PositiveInfinity, anchored);
        }

        return worst is { } least ? (least, span, tight) : null;
    }

    /// <summary>
    /// Meia largura da viga de concreto ao longo da borda <paramref name="a"/>–<paramref name="b"/> da laje, m: a menor, se são
    /// várias seguidas; 0 sem viga na borda inteira.
    /// </summary>
    public static double EdgeBeamHalf(StructuralModel model, Vector3 a, Vector3 b)
    {
        var (length, dir) = ((b - a).Length, (b - a).Normalized());
        var (covered, half) = (0.0, double.PositiveInfinity);
        foreach (var m in model.Members.Where(m => IsConcrete(m.Material) && model.EffectiveDesign(m).Role != MemberRole.Column))
        {
            var (p, q) = (m.StartPoint - a, m.EndPoint - a);
            var (t0, t1) = (Vector3.Dot(p, dir), Vector3.Dot(q, dir));
            var overlap = Math.Min(Math.Max(t0, t1), length) - Math.Max(Math.Min(t0, t1), 0);
            if (overlap < 1e-6 || (p - dir * t0).Length > 0.02 || (q - dir * t1).Length > 0.02 || WebOf(m) is not { } web)
                continue;
            (covered, half) = (covered + overlap, Math.Min(half, web.B / 2));
        }

        return covered >= length - 0.02 ? half : 0;
    }

    /// <summary>Barras da região maciça de altura <paramref name="h"/> (m) para <paramref name="perMeter"/> (m²/m); φ20 c/8 quando nenhuma bitola cobre.</summary>
    public static SlabLayer SolidLayer(double perMeter, double h) =>
        SolidBars(perMeter, h) ?? new SlabLayer(0.020, SolidSpacing.Min);

    private static SlabLayer? SolidBars(double perMeter, double h) => SlabDetailing.Choose(perMeter, h, main: true, [.. SlabDetailing.Standard, 0.020], SolidSpacing);

    /// <summary>Alguma bitola da região maciça de altura <paramref name="h"/> (m) cobre <paramref name="perMeter"/> (m²/m) no menor espaçamento.</summary>
    public static bool SolidBarsFit(double perMeter, double h) => SolidBars(perMeter, h) is not null;

    // Sobre o pilar as barras vão até 8 cm (os outros painéis param em 10): mais barras finas ancoram onde uma grossa não cabe.
    private static readonly SpacingRule SolidSpacing = new(Min: 0.08);

    /// <summary>
    /// Armadura de cima da região maciça com gancho na borda (9.4.2.5): ℓb,nec = 0,7·ℓb·As,calc/As,ef cabe em <paramref name="room"/>
    /// (da ponta da barra à face de dentro do pilar de borda), aumentando As,ef; <c>Fits</c> falso quando nem o mínimo
    /// máx(0,3·ℓb; 10φ; 10 cm) cabe ou nenhuma bitola, no menor espaçamento, cobre a área.
    /// </summary>
    /// <param name="required">As,calc na face do pilar de borda, m²/m.</param>
    /// <param name="h">Altura da região, m.</param>
    /// <param name="room">Comprimento disponível, m.</param>
    /// <param name="concrete">Concreto.</param>
    /// <param name="minimum">As que a barra já tem de cobrir pela flexão em outro ponto da região, m²/m.</param>
    public static (double PerMeter, bool Fits) HookedSolidTop(double required, double h, double room, ConcreteDesignParameters concrete, double minimum = 0)
    {
        // A bitola menor ancora em menos: a primeira que cabe no espaçamento com a área que ela mesma pede, como SolidLayer escolhe.
        (double Need, bool Fits) last = (required, false);
        foreach (var phi in SlabDetailing.Standard.Append(0.020))
        {
            var lb = Anchorage.Basic(phi, concrete);
            var need = Math.Max(Math.Max(required, minimum), 0.7 * lb * required / Math.Max(room, 1e-3));
            last = (need, room >= Math.Max(Math.Max(0.3 * lb, 10 * phi), 0.10) - 1e-9);
            if (last.Fits && SlabDetailing.Choose(need, h, main: true, [phi], SolidSpacing) is not null)
                return last;
        }

        return last with { Fits = false };
    }
}
