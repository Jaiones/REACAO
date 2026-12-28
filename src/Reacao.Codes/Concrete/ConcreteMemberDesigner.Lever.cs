using Reacao.Codes.Concrete.Detailing;
using Reacao.Codes.Concrete.Foundations;
using Reacao.Core.Model;

namespace Reacao.Codes.Concrete;

public sealed partial class ConcreteMemberDesigner
{
    /// <summary>Barra da viga alavanca em <see cref="FoundationRebars"/>: "F{id}.AS" de cima, ".AI" de baixo, ".AP" de pele, ".AE1" e ".AE2" os estribos.</summary>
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
        var (dir, across) = (axis.Direction, new Vector3(-axis.Direction.Y, axis.Direction.X, 0));
        double X(Vector3 p) => (p.X - axis.Start.X) * dir.X + (p.Y - axis.Start.Y) * dir.Y;
        double T(Vector3 p) => (p.X - axis.Start.X) * across.X + (p.Y - axis.Start.Y) * across.Y;
        var own = bars.Where(b => IsLeverMark(b.Mark)).ToList();
        var straight = own.Where(b => b.Kind == RebarKind.Longitudinal).ToList();
        var hoops = own.Where(b => b.Kind == RebarKind.Stirrup).ToList();
        IEnumerable<Vector3> Each(RebarPlacement b, Vector3 p) => Enumerable.Range(0, b.Count).Select(k => p + b.Direction * (k * b.Spacing));
        // O ponto da barra que corta a seção é o primeiro do trecho deitado.
        Vector3 Cut(RebarPlacement b) => b.Points.Count > 2 ? b.Points[1] : b.Points[0];
        return new LeverDrawing(f.LeverBeam!.Width, f.LeverBeam.Height, f.H, axis.Footing, axis.Near, axis.Far, Math.Max(f.H, f.LeverBeam.Height),
            FoundationDesigner.AlongLever(f).Column, axis.Footing / 2 - Math.Sqrt(f.OffsetX * f.OffsetX + f.OffsetY * f.OffsetY),
            [.. straight.SelectMany(b => (b.Direction.Z > 0.5 ? Each(b, new(0, 0, 0)) : [new(0, 0, 0)]).Select(d => (b.Mark, (IReadOnlyList<(double, double)>)[.. b.Points.Select(p => (X(p), p.Z + d.Z - baseZ))])))],
            [.. hoops.SelectMany(b => Each(b, b.Points[0]).Select(p => (b.Mark, X(p), p.Z - baseZ, b.Points[2].Z - baseZ))).Distinct()],
            [.. hoops.Where(b => b.Mark == hoops[0].Mark).Select(b => (T(b.Points[0]), T(b.Points[1]), b.Points[0].Z - baseZ, b.Points[2].Z - baseZ))],
            [.. straight.SelectMany(b => Each(b, Cut(b)).Select(p => (b.Mark, T(p), p.Z - baseZ, b.Diameter)))]);
    }

    /// <summary>Volume de concreto da fundação com a viga alavanca, m³.</summary>
    public static double FoundationVolume(StructuralModel model, Foundation f) => FoundationDesigner.Volume(f) + LeverExcess(model, f).Volume;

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
    /// Barras gravadas da viga alavanca (<see cref="LeverPositions"/>): as de cima da divisa ao pilar interno, com gancho nas duas pontas;
    /// as de baixo e as de pele no mesmo comprimento; estribos fechados com um passo na sapata e outro no vão. A viga fica com o fundo no da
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

        foreach (var (bar, name, upper) in new[] { (Of(LeverPositions.Top), "AS", true), (Of(LeverPositions.Bottom), "AI", false) })
        {
            if (bar is null)
                continue;
            var phi = bar.Diameter;
            var perLayer = BeamDetailing.PerLayer(phi, s.Width, c, stirrup, aggregate);
            var free = s.Width - 2 * (c + stirrup) - phi;
            var leg = Math.Min(BeamDetailing.MandrelDiameter(phi) / 2 + phi / 2 + 12 * phi, top - low - 2 * stirrup);
            for (var (left, layer) = (bar.Count, 0); left > 0; left -= perLayer, layer++)
            {
                var n = Math.Min(left, perLayer);
                var z = upper ? top - stirrup - phi / 2 - layer * BeamDetailing.LayerPitch(phi, aggregate) : low + stirrup + phi / 2 + layer * BeamDetailing.LayerPitch(phi, aggregate);
                var (a, b) = (At(c + phi / 2, n > 1 ? -free / 2 : 0, z), At(axis.Far - c - phi / 2, n > 1 ? -free / 2 : 0, z));
                yield return new RebarPlacement($"F{f.Id}.{name}", RebarKind.Longitudinal, phi, upper ? [a - up * leg, a, b, b - up * leg] : [a, b],
                    0, 0, BeamDetailing.MandrelDiameter(phi), n, n > 1 ? free / (n - 1) : 0, across) { Layer = layer + 1 };
            }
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
            var e = s.Width / 2 - c - phi / 2;
            var hoops = new List<(double From, double To)> { (-e, e) };
            if (bar.Count > 2)
                hoops.AddRange(BeamDetailing.InnerLegs(s.Width, c, new(phi, most, bar.Count)).Select(x => (x.From - s.Width / 2, x.To - s.Width / 2)));
            foreach (var (t0, t1) in hoops)
                yield return new RebarPlacement($"F{f.Id}.{name}", RebarKind.Stirrup, phi,
                    [At(first, t0, low + phi / 2), At(first, t1, low + phi / 2), At(first, t1, top - phi / 2), At(first, t0, top - phi / 2)],
                    135, Math.Max(5 * phi, 0.05), 3 * phi, count, step, dir);
        }
    }
}

/// <summary>Elevação e seção da viga alavanca (<see cref="ConcreteMemberDesigner.DrawLever"/>), m; x a partir da divisa e z da base da sapata.</summary>
/// <param name="Top">Topo da viga.</param>
/// <param name="Column">Lado do pilar de divisa na direção da viga; <paramref name="Axis"/> é a distância da divisa ao eixo dele.</param>
public sealed record LeverDrawing(double Width, double Height, double FootingHeight, double Footing, double Near, double Far, double Top, double Column, double Axis,
    IReadOnlyList<(string Mark, IReadOnlyList<(double X, double Z)> Points)> Bars, IReadOnlyList<(string Mark, double X, double Bottom, double Top)> Stirrups,
    IReadOnlyList<(double From, double To, double Bottom, double Top)> Hoops, IReadOnlyList<(string Mark, double T, double Z, double Diameter)> Cut);
