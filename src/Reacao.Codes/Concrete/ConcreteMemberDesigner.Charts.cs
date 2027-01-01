using System.Runtime.CompilerServices;
using Reacao.Codes.Concrete.Beams;
using Reacao.Codes.Concrete.Columns;
using Reacao.Codes.Concrete.Detailing;
using Reacao.Codes.Design;
using Reacao.Codes.Trail;
using Reacao.Core.Model;
using ColumnDetailing = Reacao.Codes.Concrete.Detailing.ColumnDetailing;

namespace Reacao.Codes.Concrete;

/// <summary>
/// Esforço solicitante do pilar numa combinação (kN e kN·m, com a 2ª ordem; momentos em módulo, ou no sentido mais desfavorável quando as barras não são simétricas) e o aproveitamento contra
/// a seção com as barras adotadas; <paramref name="Minimum"/> = ponto da envoltória mínima de 11.3.3.4.3 e 15.3.2.
/// </summary>
public sealed record ColumnInteractionPoint(string Combination, double Nd, double My, double Mz, double Utilization, bool Minimum);

/// <summary>
/// Envoltória resistente do pilar (17.2.2) com as barras adotadas no lugar delas, e os esforços de todas as combinações
/// últimas, os mesmos da verificação de flexo-compressão.
/// </summary>
public sealed class ColumnInteraction(RectangularColumnSection section, IReadOnlyList<ColumnInteractionPoint> points)
{
    /// <summary>Os esforços, do maior aproveitamento ao menor.</summary>
    public IReadOnlyList<ColumnInteractionPoint> Points { get; } = [.. points.OrderByDescending(p => p.Utilization)];

    /// <summary>Contorno fechado (My, Mz) dos momentos resistentes sob <paramref name="nd"/>; vazio além da capacidade axial.</summary>
    public IReadOnlyList<(double My, double Mz)> Contour(double nd) =>
        [.. Enumerable.Range(0, 73).Select(i => section.Resistance(nd, 2 * Math.PI * i / 72)).OfType<(double Mx, double My)>().Select(p => (p.Mx, p.My))];

    /// <summary>
    /// Corte vertical (M, N) da envoltória na direção do momento (<paramref name="my"/>, <paramref name="mz"/>), da tração à
    /// compressão máximas; sem momento, em torno de y.
    /// </summary>
    public IReadOnlyList<(double M, double N)> AxialCut(double my, double mz)
    {
        var m = Math.Sqrt(my * my + mz * mz);
        var (ey, ez) = m > 1e-9 ? (my / m, mz / m) : (1.0, 0.0);
        var (low, high) = (section.MaxTension, section.MaxCompression);
        return [(0, low), .. Enumerable.Range(1, 47).Select(i => low + (high - low) * i / 48)
            .Select(n => (M: 1 / section.Utilization(n, ey, ez), N: n)).Where(p => p.M > 0), (0, high)];
    }
}

/// <summary>As ao longo da viga numa seção (m²): necessária, já com a decalagem e a torção, e efetiva, só a parte ancorada das barras.</summary>
public sealed record BeamSteelPoint(double X, double NeedBottom, double NeedTop, double HaveBottom, double HaveTop);

/// <summary>
/// As necessária e efetiva entre as faces dos apoios, a mínima da seção (17.3.5.2), as barras no lugar que vão para o Revit
/// (x da viga; as da vizinha que armam este vão têm a marca com o número dela) e as faces de fora e de dentro dos apoios.
/// </summary>
public sealed record BeamSteelChart(IReadOnlyList<BeamSteelPoint> Points, double MinimumBottom, double MinimumTop, IReadOnlyList<DetailedBar> Bars,
    (double Outer, double Inner) Start, (double Outer, double Inner) End);

public sealed partial class ConcreteMemberDesigner
{
    // Esforços da flexo-compressão de cada pilar, guardados pela trilha da verificação (que não muda nas cópias dela).
    private static readonly ConditionalWeakTable<CalcStep, IReadOnlyList<(string Combination, double Nd, Func<double, IReadOnlyList<ReinforcingBar>?, (double Y, double Z)[]?> Moments)>> ColumnDemands = [];

    /// <summary>Envoltória resistente e esforços do pilar detalhado por <see cref="DetailColumn"/>; null sem f_ck ou com barra fora da seção.</summary>
    /// <param name="worstOnly">Deixa de fora as combinações que com certeza não são a pior: com milhares delas, a conta de todas leva perto de 1 s.</param>
    public static ColumnInteraction? InteractionOf(StructuralModel model, int memberId, ConcreteColumnDetail detail, bool worstOnly = false)
    {
        if (Fck(model.GetMember(memberId).Material) is not { } fck || !ColumnDemands.TryGetValue(detail.Check.Trail, out var demands))
            return null;
        var (b, h, bars) = (detail.Width, detail.Height, detail.Bars);
        // A longitudinal da torção sai das barras, como na verificação.
        var asl = detail.TorsionSteel;
        ReinforcingBar[] placed = [.. detail.Positions.Select(p => new ReinforcingBar(p.Y - b / 2, p.Z - h / 2, Math.Max(bars.Area - asl, 1e-9) / bars.Count))];
        var concrete = new ConcreteDesignParameters(fck);
        RectangularColumnSection section;
        try { section = detail.Circle ? RectangularColumnSection.Circular(b, placed, concrete) : new RectangularColumnSection(b, h, placed, concrete); }
        catch (ArgumentException) { return null; }
        ColumnInteractionPoint[] Points(string combination, double nd, (double Y, double Z)[]? cases) => cases is null
            ? [new ColumnInteractionPoint(combination, nd, double.NaN, double.NaN, double.PositiveInfinity, false)]
            : [.. cases.Select((c, i) => (Worst: section.Worst(nd, c.Y, c.Z), Minimum: i > 0)).Select(p => new ColumnInteractionPoint(combination, nd, p.Worst.Mx, p.Worst.My, p.Worst.Utilization, p.Minimum))];
        if (!worstOnly)
            return new ColumnInteraction(section, [.. demands.AsParallel().AsOrdered().SelectMany(d => Points(d.Combination, d.Nd, d.Moments(bars.Area, placed)))]);

        var (kept, most) = (new List<ColumnInteractionPoint>(), double.NegativeInfinity);
        foreach (var d in demands)
        {
            var cases = d.Moments(bars.Area, placed);
            if (cases is not null && cases.All(c => section.Senses.All(s => section.Below(d.Nd, s.X * c.Y, s.Y * c.Z, most))))
                continue;
            var points = Points(d.Combination, d.Nd, cases);
            kept.AddRange(points);
            most = Math.Max(most, points.Max(p => p.Utilization));
        }

        return new ColumnInteraction(section, kept);
    }

    /// <summary>
    /// As necessária e efetiva ao longo da viga, com a armadura gravada ou a automática. Necessária: flexão (17.2.2) sob a
    /// envoltória decalada de aℓ (18.3.2.3), mais a de compressão da outra face e a parte da torção. Efetiva: as barras da
    /// corrida toda, cada uma com a fração que a ancoragem mobiliza na seção (ℓb de 9.4.2.4; 0,7·ℓb com gancho, 9.4.2.5).
    /// </summary>
    public static BeamSteelChart? SteelAlong(StructuralModel model, int memberId, IDesignForces forces)
    {
        var m = model.GetMember(memberId);
        if (SavedBeamDetail(model, memberId, forces) is not { } detail || Fck(m.Material) is not { } fck)
            return null;
        var concrete = new ConcreteDesignParameters(fck);
        var (b, h, c, t, length) = (detail.Width, detail.Height, detail.Cover, detail.Stirrups.Diameter, m.Length);
        var cross = CrossOffsets(model, m, forces);
        var upper = detail.Top ?? new AdoptedBars(2, 0.008);
        double Edge(bool bottom) => BeamDetailing.FaceEdge(bottom ? detail.Bottom : upper, b, c, t, detail.Aggregate, bottom ? 0 : detail.VibratorGap) + (bottom ? cross.Bottom : cross.Top);
        var flange = FlangeOf(m);
        BeamFlexureResult Flexure(bool bottom, double moment) => FlangedFlexure(flange, bottom, b, h, h - Edge(bottom), Edge(!bottom), moment, concrete);

        // A face de fora do pilar sem descontar a gaiola dele, que é o que o desenho mostra; na viga que apoia, a do detalhamento.
        (double Outer, double Inner) Side(Node node)
        {
            var (face, support) = (Math.Max(0, ColumnFace(model, m, node)), EndSupportOf(model, m, node, forces));
            return (support.Beam ? support.Outer : Math.Max(0, ColumnFace(model, m, node, outside: true)), Math.Max(face, support.Inner));
        }

        var (start, end) = (Side(m.Start), Side(m.End));
        var (x0, x1) = start.Inner + end.Inner < 0.9 * length ? (start.Inner, length - end.Inner) : (0, length);
        var bars = SpanBars(model, m, forces).ToList();
        // Grampos do apoio extremo: dois ramos cada um, por dentro dos ganchos das barras de baixo.
        foreach (var pin in detail.Result.Hairpins)
        {
            var tip = c + detail.Bottom.Diameter + pin.Diameter / 2 - EndSupportOf(model, m, pin.AtStart ? m.Start : m.End, forces).Outer;
            bars.Add(pin.AtStart ? new("", true, 2 * pin.Count, pin.Diameter, tip, pin.Reach, true, false, 0, "")
                : new("", true, 2 * pin.Count, pin.Diameter, length - pin.Reach, length - tip, false, true, 0, ""));
        }

        // Ponta em que nada passa do nó e sem apoio reconhecido: a largura não está no modelo e a ANCORAGEM_APOIO não compara;
        // o gráfico começa a a_ℓ dela.
        var free = Math.Min(detail.Result.Shift, 0.4 * length);
        if (start.Inner <= 0 && bars.All(k => k.Start > 0)) x0 = Math.Max(x0, free);
        if (end.Inner <= 0 && bars.All(k => k.End < length)) x1 = Math.Min(x1, length - free);

        // α do gancho com as barras dos cantos a menos de 3φ da lateral (9.4.2.5); grampo deitado ou apoio que não está no modelo, 0,7.
        double Beside(Node node) => EndSupportOf(model, m, node, forces) is { Width: > 0 } support ? support.Beside : double.PositiveInfinity;
        var (besideStart, besideEnd) = (Beside(m.Start), Beside(m.End));
        double Alpha(DetailedBar bar, bool first) => bar.Mark.Length == 0 ? 0.7
            : Anchorage.HookAlpha(bar.Diameter, c + t + (first ? besideStart : besideEnd), bars.Where(k => k.Bottom == bar.Bottom && k.Mark.Length > 0 && (first ? k.HookStart : k.HookEnd)).Sum(k => k.Quantity), 2);

        double Anchored(DetailedBar bar, double x)
        {
            var lb = Anchorage.Basic(bar.Diameter, concrete, goodBond: bar.Bottom || h - c - t - bar.Diameter / 2 < 0.30);
            // A perna vem do vértice: a dobra encurta o caminho de 2·r para π/2·r.
            var corner = (2 - Math.PI / 2) * (bar.Bend + bar.Diameter) / 2;
            double End(double straight, bool hook, double leg, bool first) => straight <= 0 ? 0
                : !hook ? straight / lb : Math.Max(straight / (Alpha(bar, first) * lb), bar.Bottom ? 0 : (straight + leg - corner) / lb);
            return Math.Clamp(Math.Min(End(x - bar.Start, bar.HookStart, bar.LegStart, true), End(bar.End - x, bar.HookEnd, bar.LegEnd, false)), 0, 1);
        }

        double Have(bool bottom, double x) => bars.Where(k => k.Bottom == bottom).Sum(k => k.Quantity * Math.PI * k.Diameter * k.Diameter / 4 * Anchored(k, x));
        try
        {
            const int n = 200;
            var points = Enumerable.Range(0, n + 1).Select(i => x0 + (x1 - x0) * i / n).Select(x =>
            {
                double Moment(Func<BeamEnvelopePoint, double> value) => Math.Max(0, BeamDetailing.Shifted(detail.Envelope, x, detail.Result.Shift, value));
                // A tração normal, com o mesmo z = 0,9·d do corte das barras.
                double Pulled(Func<BeamEnvelopePoint, double> value, bool bottom) => Moment(value) / (0.9 * (h - Edge(bottom)) * Nbr6118.Fyd(500_000));
                var (positive, negative) = (Flexure(true, Moment(p => p.MPositive)), Flexure(false, Moment(p => -p.MNegative)));
                return new BeamSteelPoint(x, Math.Max(positive.AsRequired, negative.AsCompression) + detail.Torsion.Face + Pulled(p => p.BottomPull, true),
                    Math.Max(negative.AsRequired, positive.AsCompression) + detail.Torsion.Face + Pulled(p => p.TopPull, false), Have(true, x), Have(false, x));
            }).ToList();
            return new BeamSteelChart(points, Flexure(true, 0).AsMin, Flexure(false, 0).AsMin, [.. bars.Where(k => k.Mark.Length > 0)], start, end);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    // Barras de cima e de baixo da corrida que passam por esta viga, no x dela, as iguais numa linha só. As dela primeiro.
    private static IEnumerable<DetailedBar> SpanBars(StructuralModel model, Member m, IDesignForces forces)
    {
        var dir = (m.EndPoint - m.StartPoint).Normalized();
        return RunMembers(model, m, anyWidth: true).SelectMany(id =>
        {
            var o = model.GetMember(id);
            var origin = Vector3.Dot(o.StartPoint - m.StartPoint, dir);
            var same = Vector3.Dot(o.EndPoint - o.StartPoint, dir) >= 0;
            // A marca é a da lista de ferros, que abre com estas barras na mesma ordem (NewBeamRebars).
            var listed = BeamRebars(model, id, forces)?.Bars;
            return RunLayout(model, o, forces).Select((k, i) =>
            {
                var mark = listed?[i].Mark ?? k.Mark;
                var (hookFrom, hookTo) = (k.HookFrom ? k.LegFrom : 0, k.HookTo ? k.LegTo : 0);
                var bar = new DetailedBar(id == m.Id ? mark : $"V{id}·{mark}", k.Bottom, 1, k.Phi, 0, 0, false, false, k.To - k.From + hookFrom + hookTo, "") { Bend = k.Bend };
                return same
                    ? bar with { Start = origin + k.From, End = origin + k.To, HookStart = k.HookFrom, HookEnd = k.HookTo, LegStart = hookFrom, LegEnd = hookTo }
                    : bar with { Start = origin - k.To, End = origin - k.From, HookStart = k.HookTo, HookEnd = k.HookFrom, LegStart = hookTo, LegEnd = hookFrom };
            });
        }).Where(k => k.End > 0 && k.Start < m.Length)
            .GroupBy(k => (k.Mark, k.Bottom, k.Diameter, Start: Math.Round(k.Start, 2), End: Math.Round(k.End, 2), k.HookStart, k.HookEnd))
            .Select(g => g.First() with { Quantity = g.Count() }).ToList();
    }
}
