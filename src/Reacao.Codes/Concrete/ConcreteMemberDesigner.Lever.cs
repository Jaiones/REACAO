using Reacao.Codes.Concrete.Detailing;
using Reacao.Codes.Concrete.Foundations;
using Reacao.Core.Model;

namespace Reacao.Codes.Concrete;

public sealed partial class ConcreteMemberDesigner
{
    /// <summary>Barra da viga alavanca em <see cref="FoundationRebars"/>: "F{id}.AS" de cima, ".AC" as de cima curtas, ".AI" de baixo, ".AP" de pele, ".AE1" e ".AE2" os estribos.</summary>
    public static bool IsLeverMark(string mark)
    {
        ArgumentNullException.ThrowIfNull(mark);
        return mark.Contains(".A", StringComparison.Ordinal);
    }

    /// <summary>
    /// Viga alavanca em planta: ponto na divisa (no eixo da viga, na cota do nó), direção até o pilar interno, comprimento da sapata nela,
    /// e a distância da divisa às duas faces do pilar interno. Nula sem a seção gravada ou sem os dois nós.
    /// shortcut: viga horizontal na cota da sapata de divisa; o pilar interno em outra cota pede ajuste no projeto.
    /// </summary>
    public static (Vector3 Start, Vector3 Direction, double Footing, double Near, double Far)? LeverAxis(StructuralModel model, Foundation f)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(f);
        if (f.LeverBeam is null || f.LeverNode is not { } inner || model.FindNode(f.Columns[0].Node) is not { } n1 || model.FindNode(inner) is not { } n2)
            return null;
        var along = new Vector3(n2.X - n1.X, n2.Y - n1.Y, 0);
        if (!(along.Length > 1e-6))
            return null;
        var dir = along * (1 / along.Length);
        var axis = FoundationDesigner.AlongLever(f).Length / 2 - Math.Sqrt(f.OffsetX * f.OffsetX + f.OffsetY * f.OffsetY);
        // O lado do pilar interno sai da fundação dele; sem ela, a viga para no eixo.
        var half = model.Foundations.SelectMany(o => o.Columns).Where(c => c.Node == inner).Select(c => Math.Min(c.Ap, c.Bp) / 2).DefaultIfEmpty(0).First();
        return (new Vector3(n1.X, n1.Y, n1.Z) - dir * axis, dir, FoundationDesigner.AlongLever(f).Length, axis + along.Length - half, axis + along.Length + half);
    }

    /// <summary>
    /// Elevação da viga alavanca para desenho, com x da divisa ao pilar interno e z a partir da base da sapata (m): as barras deitadas de
    /// perfil, a posição de cada estribo e, na seção, os estribos (faces t e z) e o centro das barras. Nula sem a viga.
    /// </summary>
    public static LeverDrawing? DrawLever(StructuralModel model, Foundation f, IReadOnlyList<RebarPlacement> bars, double baseZ)
    {
        ArgumentNullException.ThrowIfNull(bars);
        if (LeverAxis(model, f) is not { } axis)
            return null;
        return Drawn(new(f.LeverBeam!.Width, f.LeverBeam.Height, f.H, axis.Footing, axis.Near, axis.Far, Math.Max(f.H, f.LeverBeam.Height),
            FoundationDesigner.AlongLever(f).Column, axis.Footing / 2 - Math.Sqrt(f.OffsetX * f.OffsetX + f.OffsetY * f.OffsetY), [], [], [], []),
            axis.Start, axis.Direction, [.. bars.Where(b => IsLeverMark(b.Mark))], baseZ);
    }

    /// <summary>
    /// Elevação e seção da sapata associada ao longo dos pilares, com as barras de cima, os estribos e a malha nessa direção; nula se as
    /// barras de cima ou os estribos não estão gravados.
    /// </summary>
    public static LeverDrawing? DrawCombined(StructuralModel model, Foundation f, IReadOnlyList<RebarPlacement> bars, double baseZ)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(f);
        ArgumentNullException.ThrowIfNull(bars);
        if (f.Bars?.Any(CombinedPositions.IsCombined) != true || model.FindNode(f.Columns[0].Node) is not { } n1
            || CombinedAxis(model, f, new(n1.X + f.OffsetX, n1.Y + f.OffsetY, baseZ)) is not { } axis || model.FindNode(f.Columns[1].Node) is not { } n2)
            return null;
        double X(Node n) => (n.X - axis.Start.X) * axis.Direction.X + (n.Y - axis.Start.Y) * axis.Direction.Y;
        double Side(FoundationColumn c) => axis.AlongA ? c.Ap : c.Bp;
        var marks = f.Bars.Select((b, i) => (b.Position, Mark: $"F{f.Id}.{i + 1}"))
            .Where(b => !b.Position.Trim().Equals(axis.AlongA ? "b" : "a", StringComparison.OrdinalIgnoreCase)).Select(b => b.Mark).ToHashSet();
        var half = Side(f.Columns[1]) / 2;
        return Drawn(new(axis.Width, f.H, f.H, axis.Length, X(n2) - half, X(n2) + half, f.H, Side(f.Columns[0]), X(n1), [], [], [], []) { Combined = true },
            axis.Start, axis.Direction, [.. bars.Where(b => marks.Contains(b.Mark))], baseZ);
    }

    // As barras da peça postas na elevação (x a partir de start, na direção dir) e na seção.
    private static LeverDrawing Drawn(LeverDrawing blank, Vector3 start, Vector3 dir, IReadOnlyList<RebarPlacement> own, double baseZ)
    {
        var across = new Vector3(-dir.Y, dir.X, 0);
        double X(Vector3 p) => (p.X - start.X) * dir.X + (p.Y - start.Y) * dir.Y;
        double T(Vector3 p) => (p.X - start.X) * across.X + (p.Y - start.Y) * across.Y;
        var straight = own.Where(b => b.Kind == RebarKind.Longitudinal).ToList();
        var hoops = own.Where(b => b.Kind == RebarKind.Stirrup).ToList();
        IEnumerable<Vector3> Each(RebarPlacement b, Vector3 p) => Enumerable.Range(0, b.Count).Select(k => p + b.Direction * (k * b.Spacing));
        // O ponto da barra que corta a seção é o primeiro do trecho mais comprido, fora dos ganchos.
        Vector3 Cut(RebarPlacement b) => b.Points.Zip(b.Points.Skip(1)).MaxBy(s => (s.Second - s.First).Length).First;
        return blank with
        {
            Bars = [.. straight.SelectMany(b => (b.Direction.Z > 0.5 ? Each(b, new(0, 0, 0)) : [new(0, 0, 0)]).Select(d => (b.Mark, (IReadOnlyList<(double, double)>)[.. b.Points.Select(p => (X(p), p.Z + d.Z - baseZ))])))],
            Stirrups = [.. hoops.DistinctBy(b => b.Mark).SelectMany(b => Each(b, b.Points[0]).Select(p => (b.Mark, X(p), p.Z - baseZ, b.Points[2].Z - baseZ)))],
            Hoops = [.. hoops.Where(b => b.Mark == hoops[0].Mark).Select(b => (T(b.Points[0]), T(b.Points[1]), b.Points[0].Z - baseZ, b.Points[2].Z - baseZ))],
            Cut = [.. straight.SelectMany(b => Each(b, Cut(b)).Select(p => (b.Mark, T(p), p.Z - baseZ, b.Diameter)))],
        };
    }

    /// <summary>Volume de concreto da fundação com a viga alavanca, m³.</summary>
    public static double FoundationVolume(StructuralModel model, Foundation f) => FoundationDesigner.Volume(f) + LeverExcess(model, f).Volume + f.SocketVolume;

    /// <summary>Concreto (m³) e fôrma lateral (m²) da viga alavanca que passam da sapata, até a face do pilar interno.</summary>
    internal static (double Volume, double Formwork) LeverExcess(StructuralModel model, Foundation f)
    {
        if (LeverAxis(model, f) is not { } axis)
            return default;
        var (s, clear) = (f.LeverBeam!, Math.Max(axis.Near - axis.Footing, 0));
        var side = s.Height * clear + Math.Max(s.Height - f.H, 0) * axis.Footing;
        return (s.Width * side, 2 * side);
    }

    /// <summary>
    /// Barras gravadas da viga alavanca (<see cref="LeverPositions"/>): as de cima da divisa ao pilar interno, com gancho nas duas pontas, e as curtas até o comprimento gravado;
    /// as de baixo, com gancho só na divisa e por dentro da perna das de cima, e as de pele no mesmo comprimento; estribos fechados com um passo na sapata e outro no vão. A viga fica com o fundo no da
    /// sapata quando é mais alta que ela, com as barras por cima da malha (<paramref name="mesh"/>, da base ao topo da malha), e com o topo no da sapata quando é mais baixa.
    /// </summary>
    private static IEnumerable<RebarPlacement> LeverRebars(StructuralModel model, Foundation f, double baseZ, double mesh, double aggregate)
    {
        if (LeverAxis(model, f) is not { } axis || f.Bars is not { } bars)
            yield break;
        FoundationBars? Of(string position) => bars.FirstOrDefault(b => b.Position.Trim().Equals(position, StringComparison.OrdinalIgnoreCase));
        var (s, c, dir) = (f.LeverBeam!, f.Cover, axis.Direction);
        var (across, up) = (new Vector3(-dir.Y, dir.X, 0), new Vector3(0, 0, 1));
        var (edge, span) = (Of(LeverPositions.EdgeStirrups), Of(LeverPositions.SpanStirrups));
        var stirrup = Math.Max(edge?.Diameter ?? 0, span?.Diameter ?? 0);
        var top = Math.Max(f.H, s.Height) - c;
        var low = Math.Max(Math.Max(f.H - s.Height, 0) + c, mesh);
        Vector3 At(double x, double t, double z) => new Vector3(axis.Start.X, axis.Start.Y, baseZ) + dir * x + across * t + up * z;

        if (Of(LeverPositions.Top) is { } whole && Of(LeverPositions.TopShort) is { Length: { } length } cut)
        {
            // As duas dividem as camadas: as inteiras tomam os cantos, de fora para dentro a partir da de cima, e as curtas o que sobra.
            var phi = Math.Max(whole.Diameter, cut.Diameter);
            var perLayer = BeamDetailing.PerLayer(phi, s.Width, c, stirrup, aggregate);
            var free = s.Width - 2 * (c + stirrup) - phi;
            var total = whole.Count + cut.Count;
            var slots = Enumerable.Range(0, total).Select(i => (Layer: i / perLayer, Place: i % perLayer, Row: Math.Min(perLayer, total - i / perLayer * perLayer)))
                .Select(p => (p.Layer, T: p.Row > 1 ? -free / 2 + free * p.Place / (p.Row - 1) : 0.0)).OrderBy(p => p.Layer).ThenByDescending(p => Math.Abs(p.T)).ToList();
            foreach (var (slot, i) in slots.Select((p, i) => (p, i)))
            {
                var bar = i < whole.Count ? whole : cut;
                var z = top - stirrup - bar.Diameter / 2 - slot.Layer * BeamDetailing.LayerPitch(phi, aggregate);
                var leg = Math.Min(BeamDetailing.MandrelDiameter(bar.Diameter) / 2 + bar.Diameter / 2 + 12 * bar.Diameter, z - low - stirrup);
                var (a, b) = (At(c + bar.Diameter / 2, slot.T, z), At(Math.Min(bar == cut ? length : axis.Far, axis.Far) - (bar == cut ? 0 : c + bar.Diameter / 2), slot.T, z));
                yield return new RebarPlacement($"F{f.Id}.{(bar == cut ? "AC" : "AS")}", RebarKind.Longitudinal, bar.Diameter, bar == cut ? [a - up * leg, a, b] : [a - up * leg, a, b, b - up * leg],
                    0, 0, BeamDetailing.MandrelDiameter(bar.Diameter)) { Layer = slot.Layer + 1 };
            }
        }

        foreach (var (bar, name, upper) in new[] { (Of(LeverPositions.TopShort) is null ? Of(LeverPositions.Top) : null, "AS", true), (Of(LeverPositions.Bottom), "AI", false) })
        {
            if (bar is not null)
                foreach (var placed in Layers($"F{f.Id}.{name}", bar, At, c + (upper ? 0 : Of(LeverPositions.Top)?.Diameter ?? 0), axis.Far - c, s.Width, c, stirrup, top, low, upper, upper, 12, aggregate, across, up))
                    yield return placed;
        }

        if (Of(LeverPositions.Skin) is { } skin)
        {
            var pitch = (top - low) / (skin.Count + 1);
            var t = s.Width / 2 - c - stirrup - skin.Diameter / 2;
            foreach (var face in new[] { -t, t })
                yield return new RebarPlacement($"F{f.Id}.AP", RebarKind.Longitudinal, skin.Diameter, [At(c, face, low + pitch), At(axis.Far - c, face, low + pitch)],
                    0, 0, BeamDetailing.MandrelDiameter(skin.Diameter), skin.Count, pitch, up);
        }

        var clear = axis.Near - axis.Footing;
        foreach (var (bar, name, from, run) in new[] { (edge, "AE1", c, axis.Footing - c), (span, "AE2", axis.Footing, clear) })
        {
            if (bar?.Spacing is not { } most || !(run > 0))
                continue;
            var phi = bar.Diameter;
            var spaces = (int)Math.Ceiling(run / most - 1e-9);
            var step = run / spaces;
            // Os do vão começam um passo depois do último da sapata.
            var (first, count) = name == "AE1" ? (from, spaces + 1) : (from + step, spaces);
            foreach (var hoop in HoopSet($"F{f.Id}.{name}", new(phi, most, bar.Count), At, first, count, step, s.Width, c, low, top, dir))
                yield return hoop;
        }
    }

    // Barras em camadas a partir da face, de x = from a x = to, com perna de 90° para dentro da viga (de tail·φ, ou o que couber) em from e, com farHook, em to.
    private static IEnumerable<RebarPlacement> Layers(string mark, FoundationBars bar, Func<double, double, double, Vector3> at, double from, double to, double width,
        double c, double stirrup, double top, double low, bool upper, bool farHook, double tail, double aggregate, Vector3 across, Vector3 up)
    {
        var phi = bar.Diameter;
        var perLayer = BeamDetailing.PerLayer(phi, width, c, stirrup, aggregate);
        var free = width - 2 * (c + stirrup) - phi;
        for (var (left, layer) = (bar.Count, 0); left > 0; left -= perLayer, layer++)
        {
            var n = Math.Min(left, perLayer);
            var z = upper ? top - stirrup - phi / 2 - layer * BeamDetailing.LayerPitch(phi, aggregate) : low + stirrup + phi / 2 + layer * BeamDetailing.LayerPitch(phi, aggregate);
            var leg = Math.Min(BeamDetailing.MandrelDiameter(phi) / 2 + phi / 2 + tail * phi, upper ? z - low - stirrup : top - stirrup - z) * (upper ? 1 : -1);
            var (a, b) = (at(from + phi / 2, n > 1 ? -free / 2 : 0, z), at(to - phi / 2, n > 1 ? -free / 2 : 0, z));
            yield return new RebarPlacement(mark, RebarKind.Longitudinal, phi, farHook ? [a - up * leg, a, b, b - up * leg] : [a - up * leg, a, b],
                0, 0, BeamDetailing.MandrelDiameter(phi), n, n > 1 ? free / (n - 1) : 0, across) { Layer = layer + 1 };
        }
    }

    // Malha de cima da sapata piramidal: cada barra segue a face de cima no plano dela, pela rampa até a mesa (ou até a altura da rampa transversal) e de volta,
    // com o cobrimento medido normal à rampa. below é o que fica entre ela e a face (a camada em a).
    private static IEnumerable<RebarPlacement> SlopedTop(string mark, Foundation f, Vector3 center, Vector3 dir, Vector3 across, Vector3 up, bool alongA, FoundationBars bar, double below)
    {
        var (phi, c, h0) = (bar.Diameter, f.Cover, f.EdgeHeight!.Value);
        var (cos, sin) = (Math.Cos(f.Rotation), Math.Sin(f.Rotation));
        // O pilar nos eixos da sapata; sem folga gravada, a padrão da ADR 0267.
        var (ca, cb, margin) = (-f.OffsetX * cos - f.OffsetY * sin, f.OffsetX * sin - f.OffsetY * cos, f.TopMargin ?? 0.025);
        var (halfA, halfB) = (f.Columns[0].Ap / 2 + margin, f.Columns[0].Bp / 2 + margin);
        var (length, at, table, width, atT, tableT) = alongA ? (f.A, ca, halfA, f.B, cb, halfB) : (f.B, cb, halfB, f.A, ca, halfA);
        var (left, right) = (Math.Max(length / 2 + at - table, 0), Math.Max(length / 2 - at - table, 0));
        double Rise(double run, double from) => run <= 1e-9 ? f.H : h0 + (f.H - h0) * Math.Clamp(from / run, 0, 1);
        double Steepest(double run) => run <= 1e-9 ? 1 : Math.Sqrt(1 + Math.Pow((f.H - h0) / run, 2));
        var end = length / 2 - c - phi / 2;
        var free = width - 2 * c - phi;
        for (var k = 0; k < bar.Count; k++)
        {
            var t = bar.Count > 1 ? -free / 2 + free * k / (bar.Count - 1) : 0;
            var (sideRun, sideFrom) = t < atT ? (width / 2 + atT - tableT, width / 2 + t) : (width / 2 - atT - tableT, width / 2 - t);
            var ceiling = Rise(Math.Max(sideRun, 0), sideFrom);
            var depth = (c + below + phi / 2) * new[] { Steepest(left), Steepest(right), Steepest(Math.Max(sideRun, 0)) }.Max();
            Vector3 P(double x, double z) => center + dir * x + across * t + up * (z - depth);
            // Onde a rampa da direção da barra encontra a altura dela.
            double Knee(double run) => run * (ceiling - h0) / (f.H - h0);
            var points = new List<Vector3> { P(-end, Math.Min(Rise(left, length / 2 - end), ceiling)) };
            if (-length / 2 + Knee(left) is var x1 && x1 > -end + phi)
                points.Add(P(x1, ceiling));
            if (length / 2 - Knee(right) is var x2 && x2 < end - phi && x2 > x1 + 1e-6)
                points.Add(P(x2, ceiling));
            points.Add(P(end, Math.Min(Rise(right, length / 2 - end), ceiling)));
            double Room(Vector3 p) => Math.Max(p.Z - center.Z - c, 0);
            yield return new RebarPlacement(mark, RebarKind.Longitudinal, phi,
                [.. HookPoints(points[0], dir, across, up * -1, phi, Room(points[0])).Reverse(), .. points, .. HookPoints(points[^1], dir * -1, across, up * -1, phi, Room(points[^1]))],
                0, 0, BeamDetailing.MandrelDiameter(phi), 1, 0, across);
        }
    }

    // Estribos fechados na largura toda, com os de dentro quando são mais de dois ramos.
    private static IEnumerable<RebarPlacement> HoopSet(string mark, AdoptedStirrups bar, Func<double, double, double, Vector3> at, double first, int count, double step,
        double width, double c, double low, double top, Vector3 dir)
    {
        var phi = bar.Diameter;
        var e = width / 2 - c - phi / 2;
        var hoops = new List<(double From, double To)> { (-e, e) };
        if (bar.Legs > 2)
            hoops.AddRange(BeamDetailing.InnerLegs(width, c, bar).Select(x => (x.From - width / 2, x.To - width / 2)));
        foreach (var (t0, t1) in hoops)
            yield return new RebarPlacement(mark, RebarKind.Stirrup, phi,
                [at(first, t0, low + phi / 2), at(first, t1, low + phi / 2), at(first, t1, top - phi / 2), at(first, t0, top - phi / 2)],
                135, Math.Max(5 * phi, 0.05), BeamDetailing.StirrupMandrel(phi), count, step, dir);
    }

    // Sapata associada nos eixos dos pilares: ponta (na cota da base), direção, comprimento, largura e a direção ("a" ou "b") deles.
    private static (Vector3 Start, Vector3 Direction, double Length, double Width, bool AlongA)? CombinedAxis(StructuralModel model, Foundation f, Vector3 center)
    {
        if (f.Kind != FoundationKind.CombinedFooting || f.Columns.Count < 2 || model.FindNode(f.Columns[0].Node) is not { } n1 || model.FindNode(f.Columns[1].Node) is not { } n2)
            return null;
        var (ua, ub, span) = (new Vector3(Math.Cos(f.Rotation), Math.Sin(f.Rotation), 0), new Vector3(-Math.Sin(f.Rotation), Math.Cos(f.Rotation), 0), new Vector3(n2.X - n1.X, n2.Y - n1.Y, 0));
        var alongA = Math.Abs(Vector3.Dot(span, ua)) >= Math.Abs(Vector3.Dot(span, ub));
        var (dir, length, width) = alongA ? (ua, f.A, f.B) : (ub, f.B, f.A);
        if (Vector3.Dot(span, dir) < 0)
            dir *= -1;
        return (center - dir * (length / 2), dir, length, width, alongA);
    }

    /// <summary>Barras de cima e estribos gravados da sapata associada (<see cref="CombinedPositions"/>), com a marca da posição gravada, como as malhas.
    /// <paramref name="mesh"/> vai da base ao topo da malha, sem o estribo: as pernas de cima param nele e descem por dentro das da malha.</summary>
    private static IEnumerable<RebarPlacement> CombinedRebars(StructuralModel model, Foundation f, Vector3 center, double stirrup, double mesh, double aggregate)
    {
        if (CombinedAxis(model, f, center) is not { } axis || f.Bars is not { } bars)
            yield break;
        var (c, dir, up) = (f.Cover, axis.Direction, new Vector3(0, 0, 1));
        var across = new Vector3(-dir.Y, dir.X, 0);
        var end = c + bars.Where(b => b.Position.Trim().Equals(axis.AlongA ? "a" : "b", StringComparison.OrdinalIgnoreCase)).Select(b => b.Diameter).DefaultIfEmpty(0).Max();
        Vector3 At(double x, double t, double z) => axis.Start + dir * x + across * t + up * z;
        foreach (var (bar, i) in bars.Select((x, i) => (x, i)))
        {
            var mark = $"F{f.Id}.{i + 1}";
            var position = bar.Position.Trim();
            if (position.Equals(CombinedPositions.Top, StringComparison.OrdinalIgnoreCase))
                foreach (var placed in Layers(mark, bar, At, end, axis.Length - end, axis.Width, c, stirrup, f.H - c, mesh, true, true, 8, aggregate, across, up))
                    yield return placed;
            else if (position.Equals(CombinedPositions.Stirrups, StringComparison.OrdinalIgnoreCase) && bar.Spacing is { } most)
            {
                var run = axis.Length - 2 * c - bar.Diameter;
                var spaces = Math.Max((int)Math.Ceiling(run / most - 1e-9), 1);
                foreach (var hoop in HoopSet(mark, new(bar.Diameter, most, bar.Count), At, c + bar.Diameter / 2, spaces + 1, run / spaces, axis.Width, c, c, f.H - c, dir))
                    yield return hoop;
            }
        }
    }
}

/// <summary>Elevação e seção da viga alavanca (<see cref="ConcreteMemberDesigner.DrawLever"/>), m; x a partir da divisa e z da base da sapata.</summary>
/// <param name="Top">Topo da viga.</param>
/// <param name="Column">Lado do pilar de divisa na direção da viga; <paramref name="Axis"/> é a distância da divisa ao eixo dele.</param>
public sealed record LeverDrawing(double Width, double Height, double FootingHeight, double Footing, double Near, double Far, double Top, double Column, double Axis,
    IReadOnlyList<(string Mark, IReadOnlyList<(double X, double Z)> Points)> Bars, IReadOnlyList<(string Mark, double X, double Bottom, double Top)> Stirrups,
    IReadOnlyList<(double From, double To, double Bottom, double Top)> Hoops, IReadOnlyList<(string Mark, double T, double Z, double Diameter)> Cut)
{
    /// <summary>Sapata associada (<see cref="ConcreteMemberDesigner.DrawCombined"/>): a peça é a própria sapata, e Near e Far, as faces do segundo pilar.</summary>
    public bool Combined { get; init; }

    /// <summary>Comprimento da peça na elevação.</summary>
    public double Length => Combined ? Footing : Far;
}
