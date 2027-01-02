using Reacao.Core.Model;

namespace Reacao.Core.Preprocessing;

/// <summary>
/// Trecho de uma viga na borda da laje de vigota, de <paramref name="From"/> a <paramref name="To"/> (m, do início da viga), e a largura da
/// faixa de laje que passa para ela (<paramref name="Width"/>, m); negativa nas vigas em que as vigotas se apoiam, de onde a faixa sai.
/// </summary>
public sealed record JoistEdgeStrip(int Plate, int Member, double From, double To, double Width);

/// <summary>
/// Parte da carga da laje de vigota biapoiada que a capa leva às vigas paralelas às vigotas. A capa do cálculo quase não tem flexão
/// (ADR 00200), e as paralelas só recebiam o que fica junto delas. Carvalho e Figueiredo Filho (Cálculo e detalhamento de estruturas usuais
/// de concreto armado, 3. ed., cap. 2) dão às duas (42 − 17λ) % da carga, λ = largura/vão das vigotas até 2. A faixa entra nas paralelas
/// como carga em linha e sai das vigas de apoio, metade de cada uma: a soma das reações não muda, e a vigota segue dimensionada com a carga toda.
/// shortcut: só laje retangular e horizontal com vigas nas duas pontas das vigotas, e só as cargas por área e o peso da laje: a parede sobre a
/// laje e as regiões maciças ficam nas vigotas. Levar a outras formas se aparecer projeto com a pendência VIGA_PARALELA_VIGOTA.
/// </summary>
public static class JoistEdgeShare
{
    private const double OnEdge = 0.01;

    /// <summary>A largura da faixa que cabe a cada viga paralela, m, já contado o pouco que o cálculo leva até ela.</summary>
    public static double Width(double width, double span) => width * (0.42 - 0.17 * Math.Min(width / span, 2)) / 2;

    /// <summary>As faixas de cada laje em que a passagem é feita, no modelo como lançado.</summary>
    public static IReadOnlyList<JoistEdgeStrip> Of(StructuralModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        var all = new List<JoistEdgeStrip>();
        foreach (var p in model.Plates.Where(p => p.Kind == PlateKind.Slab && p.Outline.Count == 4
                     && p.System is { PinnedRibs: true, TwoWay: false, RibSpacing: > 0, RibWidth: > 0, TotalHeight: > 0, Topping: > 0 }))
        {
            var normal = PlaneGeometry.Normal(p.Outline);
            var sides = p.Outline.Select((a, i) => (A: a, B: p.Outline[(i + 1) % 4])).ToList();
            var ribs = (p.System!.Direction ?? (sides[0].B - sides[0].A)).Normalized();
            var along = sides.Select(s => Math.Abs(Vector3.Dot((s.B - s.A).Normalized(), ribs))).ToList();
            if (Math.Abs(normal.Z) < 0.999 || along.Any(c => c is > 0.001 and < 0.999) || along[0] > 0.5 == along[1] > 0.5)
                continue;
            var (parallel, ends) = (sides.Where((_, i) => along[i] > 0.5).ToList(), sides.Where((_, i) => along[i] < 0.5).ToList());
            var (span, across) = ((parallel[0].B - parallel[0].A).Length, (ends[0].B - ends[0].A).Length);
            var supports = ends.Select(e => On(model, e.A, e.B)).ToList();
            if (supports.Any(s => Math.Abs(s.Sum(x => x.Cover) - across) > OnEdge))
                continue;
            // O cálculo já leva à borda, em média, metade da faixa até a primeira vigota, que fica a meio entre-eixo (muda com a malha).
            var strip = Width(across, span) - p.System.RibSpacing!.Value / 4;
            var beside = parallel.SelectMany(e => On(model, e.A, e.B)).ToList();
            if (strip <= 0 || beside.Count == 0 || parallel.Any(e => On(model, e.A, e.B).Sum(x => x.Cover) > span + OnEdge))
                continue;
            all.AddRange(beside.Select(b => new JoistEdgeStrip(p.Id, b.Member, b.From, b.To, strip * b.Cover / (b.To - b.From))));
            var back = -strip * beside.Sum(b => b.Cover) / (2 * across);
            all.AddRange(supports.SelectMany(s => s).Select(b => new JoistEdgeStrip(p.Id, b.Member, b.From, b.To, back * b.Cover / (b.To - b.From))));
        }

        return all;
    }

    // Trechos de viga sobre o lado, pela linha dos nós, onde a malha da laje prende; Cover é o comprimento no lado, com o trecho rígido da ponta.
    private static List<(int Member, double From, double To, double Cover)> On(StructuralModel model, Vector3 a, Vector3 b)
    {
        var (dir, length, list) = ((b - a).Normalized(), (b - a).Length, new List<(int, double, double, double)>());
        foreach (var m in model.Members.Where(m => m.Behavior == MemberBehavior.Frame && m.Design?.Role is not (MemberRole.Brace or MemberRole.Column)))
        {
            var (s, e) = (new Vector3(m.Start.X, m.Start.Y, m.Start.Z), new Vector3(m.End.X, m.End.Y, m.End.Z));
            double Off(Vector3 p) => (p - a - dir * Vector3.Dot(p - a, dir)).Length;
            if (Off(s) > OnEdge || Off(e) > OnEdge)
                continue;
            var (ts, te) = (Vector3.Dot(s - a, dir), Vector3.Dot(e - a, dir));
            var (low, high) = (Math.Max(Math.Min(ts, te), 0), Math.Min(Math.Max(ts, te), length));
            if (high - low < OnEdge)
                continue;
            // Do nó ao início da barra deformável há o trecho rígido da ponta.
            var shift = Vector3.Dot(m.OffsetAtStart, dir) * Math.Sign(te - ts);
            double At(double t) => Math.Clamp(Math.Abs(t - ts) - shift, 0, m.Length);
            var (x, y) = (At(low), At(high));
            if (Math.Abs(y - x) > OnEdge)
                list.Add((m.Id, Math.Min(x, y), Math.Max(x, y), high - low));
        }

        return list;
    }

    /// <summary>Põe as faixas nos casos de carga do modelo de análise, com as cargas por área da laje e o peso próprio dela.</summary>
    internal static void Apply(StructuralModel model, List<string> notes)
    {
        foreach (var g in Of(model).GroupBy(s => s.Plate))
        {
            var (plate, strips) = (model.Plates.First(p => p.Id == g.Key), g.ToList());
            var (sys, up) = (plate.System!, Math.Sign(PlaneGeometry.Normal(plate.Outline).Z));
            var own = plate.Material.UnitWeight * (sys.Topping!.Value + sys.RibWidth!.Value * (sys.TotalHeight!.Value - sys.Topping.Value) / sys.RibSpacing!.Value);
            foreach (var c in model.LoadCases)
            {
                // Vertical para cima, kN/m², como na carga global Z.
                var q = c.PlatePressures.Where(l => l.Plate == plate.Id && l.Gradient is null).Sum(l => l.Direction switch
                {
                    ShellLoadDirection.GlobalZ => l.Value,
                    ShellLoadDirection.LocalZ => up * l.Value,
                    _ => 0,
                }) - (c.IncludeSelfWeight ? c.SelfWeightFactor * own : 0);
                if (Math.Abs(q) < 1e-9)
                    continue;
                foreach (var s in strips)
                    c.Add(new MemberDistributedLoad(model.GetMember(s.Member), LoadDirection.GlobalZ, q * s.Width, q * s.Width, s.From, s.To));
            }

            notes.Add(string.Create(System.Globalization.CultureInfo.GetCultureInfo("pt-BR"),
                $"Laje {plate.Id}: a carga de uma faixa de {strips.Max(s => s.Width):0.00} m passa das vigas em que as vigotas se apoiam para cada viga paralela a elas, pela capa."));
        }
    }
}
