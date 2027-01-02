using System.Globalization;
using Reacao.Codes.Design;
using Reacao.Core.Model;

namespace Reacao.Codes.Concrete;

public sealed partial class ConcreteMemberDesigner
{
    /// <summary>
    /// Nota do pilar cujas barras não ancoram no pé ou no topo, com a saída já calculada, na ordem usual: outras barras (as automáticas no
    /// lugar das gravadas), a menor altura, de 5 em 5 cm, da fundação ou das vigas em que elas ancoram, a da viga alavanca que alivia o momento
    /// e, sem nenhuma dessas, a menor seção. Nulo quando tudo ancora ou nenhuma delas basta sozinha (a seção que não passa por outro motivo
    /// fica com a nota PILAR_SECAO_MINIMA).
    /// shortcut: cada saída é testada sozinha, com os esforços do cálculo feito (os da viga alavanca são refeitos); combinar sapata e alavanca fica com quem projeta.
    /// </summary>
    private static CriteriaIssue? AnchorageWay(StructuralModel model, Member m, MemberCheckResult r, IDesignForces forces)
    {
        static bool Anchors(string id) => id.StartsWith("ANCORAGEM_", StringComparison.Ordinal);
        var failing = r.Checks.Where(c => c.Utilization > 1 && Anchors(c.Id)).Select(c => c.Id).ToHashSet();
        if (failing.Count == 0 || m.Section.Bounds is null)
            return null;
        var combinations = forces.Combinations.Where(c => c.Ultimate).Select(c => c.Name).ToList();
        bool Passes(StructuralModel trial, IDesignForces with) =>
            CheckMember(trial, trial.GetMember(m.Id), with, combinations).Checks.All(c => c.Utilization <= 1 || c.Id.StartsWith("DESLOCAMENTO_", StringComparison.Ordinal))
            // No pilar em L, T ou U a ancoragem já está entre as verificações da peça.
            && (CoreOf(m) is not null || ColumnFrame(trial, m.Id, with)?.Detail is { } d && d.Checks.All(c => c.Ok));
        static string Cm(double v) => (100 * v).ToString("0.#", CultureInfo.GetCultureInfo("pt-BR"));
        // De 5 em 5 cm acima da altura de hoje, até o dobro dela (1,50 m no mínimo), a primeira em que passa.
        static double? Least(double today, double top, Func<double, bool> passes)
        {
            var (from, to) = ((int)Math.Floor(today / 0.05 + 1e-6) + 1, (int)Math.Round(top / 0.05));
            var end = to;
            while (from <= to)
            {
                var middle = (from + to) / 2;
                if (passes(0.05 * middle))
                    to = middle - 1;
                else
                    from = middle + 1;
            }

            return from <= end ? 0.05 * from : null;
        }

        var foot = m.Start.Z <= m.End.Z ? m.Start : m.End;
        var head = foot == m.Start ? m.End : m.Start;
        var footing = model.Foundations.FirstOrDefault(f => f.Columns.Any(c => c.Node == foot.Id));
        var ends = string.Join(" nem ", new[] { ("ANCORAGEM_FUNDACAO", $"na fundação {footing?.Id}"), ("ANCORAGEM_PILAR_NA_VIGA", "na viga em que ele nasce"), ("ANCORAGEM_TOPO_PILAR", "no topo") }
            .Where(x => failing.Contains(x.Item1)).Select(x => x.Item2));
        CriteriaIssue Note(string text) => new(CriteriaIssueKind.Note, "PILAR_ANCORAGEM", $"As barras deste pilar não ancoram {ends}. {text}");

        var others = r.Checks.Any(c => c.Utilization > 1 && !Anchors(c.Id) && BySection(c.Id));
        if (CoreOf(m) is null && model.Reinforcements.Any(x => x.Member == m.Id && x.Longitudinal is not null))
        {
            var automatic = model.WithMember(m);
            if (Passes(automatic, forces) && ColumnFrame(automatic, m.Id, forces)?.Detail.Bars is { } bars)
                return Note($"Com a armadura automática, {bars.Count} φ {(bars.Diameter * 1000).ToString("0.#", CultureInfo.GetCultureInfo("pt-BR"))}, ancoram: apague as barras gravadas.");
            (model, others) = (automatic, others || ColumnFrame(automatic, m.Id, forces)?.Detail.Checks.Any(c => !c.Ok && BySection(c.Id)) == true);
        }

        var ways = new List<string>();
        if (!others)
        {
            // As vigas que descem até o fundo da mais funda crescem juntas, para baixo.
            List<Member> Deepest(IEnumerable<Member> beams, Node node)
            {
                double Bottom(Member o) => (o.Start == node ? o.StartPoint + AxisOffsets(o).Start : o.EndPoint + AxisOffsets(o).End).Z + o.Section.Bounds!.ZMin;
                var list = beams.ToList();
                return list.Count == 0 ? [] : [.. list.Where(o => Bottom(o) <= list.Min(Bottom) + 0.01)];
            }

            static double Height(Member o) => o.Section.Bounds!.ZMax - o.Section.Bounds.ZMin;
            var bearing = failing.Contains("ANCORAGEM_PILAR_NA_VIGA") ? Deepest(CarryingBeams(model, m), foot) : [];
            var upper = failing.Contains("ANCORAGEM_TOPO_PILAR") ? Deepest(model.Members.Where(o => (o.Start == head || o.End == head) && IsConcrete(o.Material) && model.EffectiveDesign(o).Role == MemberRole.Beam && o.Section.Bounds is not null), head) : [];
            var grown = failing.Contains("ANCORAGEM_FUNDACAO") ? footing : null;
            StructuralModel With(double? foundation, double? below, double? above)
            {
                var trial = foundation is { } f ? model.WithFoundations([.. model.Foundations.Select(x => x.Id == grown!.Id ? x with { H = f } : x)]) : model;
                foreach (var (beams, height) in new[] { (bearing, below), (upper, above) })
                    if (height is { } to)
                        foreach (var o in beams)
                            trial = trial.WithMember(o.WithSection(o.Section with { Bounds = o.Section.Bounds! with { ZMin = o.Section.Bounds.ZMin - Math.Max(0, to - Height(o)) } }));
                // A fundação e as vigas do pé não mudam o lance de cima, que no modelo novo seria detalhado de novo a cada altura, com os que vêm acima.
                if (above is null && Above(model, m) is { } up)
                    ColumnFrames.Of(forces, trial).TryAdd(new(trial, trial.Reinforcements, up.Id), new(() => ColumnFrame(model, up.Id, forces)));
                return trial;
            }

            // Cada ponta que falta, com as outras já folgadas; depois as alturas achadas são conferidas juntas.
            double Top(double today) => Math.Max(1.50, 2 * today);
            double? Of(bool used, double today, Func<double, StructuralModel> at) => !used ? 0 : Least(today, Top(today), v => Passes(at(v), forces));
            var (hf, hb, hu) = (grown?.H ?? 0, bearing.Select(Height).DefaultIfEmpty(0).Max(), upper.Select(Height).DefaultIfEmpty(0).Max());
            double? Loose(bool used, double today) => used ? Top(today) : null;
            var (x, y, z) = (grown is not null, bearing.Count > 0, upper.Count > 0);
            if (Of(x, hf, v => With(v, Loose(y, hb), Loose(z, hu))) is { } f1
                && Of(y, hb, v => With(x ? f1 : null, v, Loose(z, hu))) is { } b1
                && Of(z, hu, v => With(x ? f1 : null, y ? b1 : null, v)) is { } u1)
            {
                static string Beams(List<Member> list, double to) => list.Count == 1 ? $"viga {list[0].Id} com {Cm(to)} cm de altura (hoje {Cm(Height(list[0]))})"
                    : $"vigas {string.Join(", ", list.Select(o => o.Id).Order())} com {Cm(to)} cm de altura (hoje {Cm(list.Min(Height))})";
                var parts = new[] { x ? $"fundação {grown!.Id} com {Cm(f1)} cm de altura (hoje {Cm(hf)})" : null, y ? Beams(bearing, b1) : null, z ? Beams(upper, u1) + (y ? " em cima" : "") : null }.OfType<string>().ToList();
                if (parts.Count > 0)
                    ways.Add(string.Join(" e ", parts));
            }
        }

        if (footing?.LeverBeam is { } lever && footing.Columns[0].Node == foot.Id
            && Least(lever.Height, Math.Max(1.0, 2 * lever.Height), v => forces.WithLeverHeight(footing.Id, v) is { } eased && Passes(model, eased)) is { } taller)
            ways.Add($"viga alavanca da fundação {footing.Id} com {Cm(taller)} cm de altura (hoje {Cm(lever.Height)}), que alivia o momento no pé");
        if (ways.Count == 0 && !others && LargerSection(model, m, r, forces) is { } section)
            ways.Add($"seção de {section}");
        if (ways.Count == 0)
            return null;
        var hook = failing.Contains("ANCORAGEM_TOPO_PILAR") && failing.Count == 1 ? "já contando o gancho" : "e o gancho do pé não conta, porque a barra comprimida ancora reta (9.4.2.1)";
        return Note((others ? "" : $"Nenhuma bitola ou quantidade de barras resolve nesta seção, {hook}. ")
            + $"Resolve: {string.Join("; ou ", ways)}. Mude {(ways.Count > 1 ? "uma delas" : "a peça")} e calcule de novo para confirmar.");
    }
}
