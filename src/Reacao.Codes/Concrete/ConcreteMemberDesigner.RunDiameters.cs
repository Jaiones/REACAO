using System.Collections.Concurrent;
using Reacao.Codes.Concrete.Detailing;
using Reacao.Codes.Design;
using Reacao.Core.Model;

namespace Reacao.Codes.Concrete;

public sealed partial class ConcreteMemberDesigner
{
    private static readonly DetailTable<ConcurrentDictionary<DetailKey, Lazy<IReadOnlyDictionary<int, (double? Bottom, double? Top)>>>> CommonDiameters = new();

    /// <summary>
    /// Bitola de cada face do vão combinada com os vizinhos, como faz quem detalha à mão: vãos com a mesma bitola levam o mesmo par de barras, corrido.
    /// Nulo na face em que nada muda. Vale até <see cref="ConcreteCriteriaKeys.SameDiameter"/> de aço a mais por troca evitada.
    /// </summary>
    private static (double? Bottom, double? Top)? RunDiameters(StructuralModel model, int memberId, IDesignForces forces)
    {
        double extra;
        try { extra = ConcreteCriteria.For(model, model.GetMember(memberId)).SameDiameter; }
        catch (FormatException) { return null; }
        if (extra <= 0)
            return null;
        var run = RunMembers(model, model.GetMember(memberId), anyWidth: true);
        if (run.Count < 2)
            return null;
        return CommonDiameters.Of(forces, model).GetOrAdd(new(model, model.Reinforcements, run.Min()), _ => new(() => NewRunDiameters(model, run, forces, extra))).Value.GetValueOrDefault(memberId);
    }

    private static IReadOnlyDictionary<int, (double? Bottom, double? Top)> NewRunDiameters(StructuralModel model, List<int> run, IDesignForces forces, double extra)
    {
        var first = model.GetMember(run[0]);
        var dir = first.EndPoint - first.StartPoint;
        var spans = run.Select(model.GetMember).OrderBy(m => Vector3.Dot(m.StartPoint + m.EndPoint, dir)).Select(m =>
        {
            var saved = model.Reinforcements.FirstOrDefault(r => r.Member == m.Id);
            AdoptedBars? Bars(BarSet? set) => set is null ? null : new AdoptedBars(set.Count, set.Diameter);
            var (bottom, top) = (Bars(saved?.Bottom), Bars(saved?.Top));
            var stirrups = saved?.Stirrups is { } st ? new AdoptedStirrups(st.Diameter, st.Spacing, st.Legs) : null;
            return (Member: m, Bottom: bottom, Top: top, Stirrups: stirrups, Own: DetailSpan(model, m.Id, forces, bottom, top, stirrups, default));
        }).ToList();

        var chosen = run.ToDictionary(id => id, _ => ((double?)null, (double?)null));
        foreach (var low in new[] { true, false })
        {
            AdoptedBars? Face(ConcreteBeamDetail? d) => low ? d?.Bottom : d?.Top;
            var sizes = spans.Select(s => Face(s.Own)?.Diameter).OfType<double>().Distinct().Order().ToList();
            if (sizes.Count < 2)
                continue;

            // Aço de cada vão em cada bitola da corrida; infinito onde ela não serve: não cabe, reprova ou pede mais camadas.
            double[] Steel((Member Member, AdoptedBars? Bottom, AdoptedBars? Top, AdoptedStirrups? Stirrups, ConcreteBeamDetail? Own) s) => [.. sizes.Select(phi =>
            {
                if (s.Own is not { } own || Face(own) is not { } bars)
                    return 0; // vão sem armadura nesta face: não pesa na escolha
                if (Math.Abs(bars.Diameter - phi) < 1e-9)
                    return bars.Area * s.Member.Length;
                if ((low ? s.Bottom : s.Top) is not null || DetailSpan(model, s.Member.Id, forces, s.Bottom, s.Top, s.Stirrups, low ? (phi, null) : (null, phi)) is not { } other
                    || Math.Abs(Face(other)!.Diameter - phi) > 1e-9 || own.Result.Ok && !other.Result.Ok || Layers(other) > Layers(own))
                    return double.PositiveInfinity;
                return Face(other)!.Area * s.Member.Length;
            })];
            int Layers(ConcreteBeamDetail d) => Face(d) is { } k
                ? (int)Math.Ceiling((double)k.Count / Math.Max(2, BarChoice.PerLayer(d.Width - 2 * (d.Cover + d.Stirrups.Diameter), k.Diameter, d.Aggregate, low ? 0 : d.VibratorGap))) : 0;

            // Menor soma do aço com o preço de cada troca de bitola entre vizinhos: a fração do critério sobre o aço dos dois vãos.
            var steel = spans.Select(Steel).ToList();
            var own = spans.Select(s => Face(s.Own) is { } k ? k.Area * s.Member.Length : 0).ToList();
            var best = new double[spans.Count, sizes.Count];
            var from = new int[spans.Count, sizes.Count];
            for (var i = 0; i < spans.Count; i++)
                for (var j = 0; j < sizes.Count; j++)
                {
                    best[i, j] = steel[i][j];
                    if (i == 0)
                        continue;
                    double Before(int k) => best[i - 1, k] + (k == j || own[i] == 0 || own[i - 1] == 0 ? 0 : extra * (own[i] + own[i - 1]));
                    from[i, j] = Enumerable.Range(0, sizes.Count).MinBy(Before);
                    best[i, j] += Before(from[i, j]);
                }

            var at = Enumerable.Range(0, sizes.Count).MinBy(j => best[spans.Count - 1, j]);
            for (var i = spans.Count - 1; i >= 0; at = from[i, at], i--)
                if (Face(spans[i].Own) is { } k && Math.Abs(k.Diameter - sizes[at]) > 1e-9 && double.IsFinite(steel[i][at]))
                {
                    var (b, t) = chosen[spans[i].Member.Id];
                    chosen[spans[i].Member.Id] = low ? (sizes[at], t) : (b, sizes[at]);
                }
        }

        return chosen;
    }
}
