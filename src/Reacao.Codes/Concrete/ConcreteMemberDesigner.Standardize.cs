using Reacao.Codes.Concrete.Detailing;
using Reacao.Codes.Design;
using Reacao.Core.Model;

namespace Reacao.Codes.Concrete;

/// <summary>Um grupo de peças iguais que recebem a mesma armadura: tipo ("Vigas", "Pilares", "Fundações") e números.</summary>
public sealed record ReinforcementGroup(string Kind, IReadOnlyList<int> Ids);

/// <summary>
/// Armaduras padronizadas por grupo: as entradas a gravar (formatos 24 e 26) e os grupos que as geraram. Gravadas, a
/// verificação, o quantitativo e a saída para o Revit passam a usar a armadura do grupo.
/// </summary>
public sealed record StandardReinforcement(IReadOnlyList<MemberReinforcement> Members, IReadOnlyList<Foundation> Foundations,
    IReadOnlyList<ReinforcementGroup> Groups);

public sealed partial class ConcreteMemberDesigner
{
    /// <summary>
    /// Padroniza as armaduras, que é o que torna o projeto executável: pilares do mesmo lance (mesmas cotas de pé e topo)
    /// e mesma seção; vigas de mesma seção e mesmo comprimento (ao centímetro); sapatas e blocos de mesmas dimensões e
    /// mesmo pilar. Peças iguais na geometria com armaduras muito diferentes (ver spread) ficam em grupos separados. Cada grupo fica com a maior armadura de seus membros (gravada ou automática): longitudinal e de cada
    /// face pela maior área, estribo pela maior Asw/s, barras da fundação pela maior área em cada posição. Peça sozinha no
    /// grupo fica como está. Não grava nada: o chamador decide aplicar.
    /// </summary>
    /// <param name="spread">Folga da área de aço dentro de um grupo: peças iguais na geometria só ficam juntas enquanto a
    /// armadura de cada uma não passa de (1 + spread) vez a menor do grupo, para a viga de borda não arrastar a interna.</param>
    public static StandardReinforcement Standardize(StructuralModel model, IDesignForces forces, CancellationToken cancellationToken = default,
        double spread = 0.25)
    {
        // Grupos pela geometria, divididos pela armadura de cada peça, da menor para a maior.
        IEnumerable<List<T>> Split<T>(IEnumerable<T> items, Func<T, double> area)
        {
            var current = new List<T>();
            var floor = 0.0;
            foreach (var x in items.OrderBy(area))
            {
                if (current.Count > 0 && area(x) > (1 + spread) * floor + 1e-12)
                {
                    yield return current;
                    current = [];
                }

                if (current.Count == 0)
                    floor = area(x);
                current.Add(x);
            }

            if (current.Count > 0)
                yield return current;
        }

        static double Area(BarSet? s) => s is null ? 0 : s.Count * Math.PI * s.Diameter * s.Diameter / 4;
        static double AswS(StirrupSet? s) => s is null ? 0 : s.Legs * Math.PI * s.Diameter * s.Diameter / 4 / s.Spacing;
        static BarSet? Most(IEnumerable<BarSet?> sets) => sets.Where(s => s is not null).MaxBy(Area);
        static StirrupSet? Densest(IEnumerable<StirrupSet?> sets) => sets.Where(s => s is not null).MaxBy(AswS);
        static long Cm(double v) => (long)Math.Round(v * 100);

        // Armadura de cada barra como ficaria gravada: a gravada ou a do detalhamento automático (em paralelo, como as verificações).
        var concrete = model.Members.Where(m => IsConcrete(m.Material)).OrderBy(m => m.Id).ToList();
        List<(Member Member, MemberReinforcement Bars)> adopted;
        try
        {
            adopted = [.. concrete.AsParallel().AsOrdered().WithCancellation(cancellationToken).Select(m =>
            {
                if (model.EffectiveDesign(m).Role == MemberRole.Column)
                    return DetailColumn(model, m.Id, forces, Saved(model, m.Id)?.Longitudinal is { } l ? new AdoptedBars(l.Count, l.Diameter) : null,
                        Saved(model, m.Id)?.Stirrups is { } st ? new AdoptedStirrups(st.Diameter, st.Spacing, st.Legs) : null) is { } c
                        ? (m, new MemberReinforcement(m.Id) { Longitudinal = new(c.Bars.Count, c.Bars.Diameter), Stirrups = new(c.Stirrups.Diameter, c.Stirrups.Spacing, c.Stirrups.Legs) })
                        : (m, (MemberReinforcement?)null);
                var saved = Saved(model, m.Id);
                return DetailBeam(model, m.Id, forces, saved?.Bottom is { } b ? new AdoptedBars(b.Count, b.Diameter) : null,
                        saved?.Top is { } t ? new AdoptedBars(t.Count, t.Diameter) : null,
                        saved?.Stirrups is { } s ? new AdoptedStirrups(s.Diameter, s.Spacing, s.Legs) : null) is { } d
                    ? (m, new MemberReinforcement(m.Id)
                    {
                        Bottom = new(d.Bottom.Count, d.Bottom.Diameter), Top = d.Top is { } top ? new(top.Count, top.Diameter) : null,
                        Stirrups = new(d.Stirrups.Diameter, d.Stirrups.Spacing, d.Stirrups.Legs),
                    })
                    : (m, null);
            }).Where(x => x.Item2 is not null).Select(x => (x.m, x.Item2!))];
        }
        catch (AggregateException e)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(e.InnerExceptions[0]);
            throw;
        }

        var members = new List<MemberReinforcement>();
        var groups = new List<ReinforcementGroup>();
        var keep = model.Reinforcements.Where(r => adopted.All(a => a.Member.Id != r.Member)).ToList();
        foreach (var g in adopted.GroupBy(a =>
        {
            var m = a.Member;
            var (lo, hi) = (Math.Min(m.StartPoint.Z, m.EndPoint.Z), Math.Max(m.StartPoint.Z, m.EndPoint.Z));
            var column = model.EffectiveDesign(m).Role == MemberRole.Column;
            // Pilar: lance pelas cotas; viga: comprimento. Seção pelo nome e pelas cotas do contorno.
            return (column, m.Section.Name, Cm(m.Section.Bounds?.YMax - m.Section.Bounds?.YMin ?? 0), Cm(m.Section.Bounds?.ZMax - m.Section.Bounds?.ZMin ?? 0),
                column ? Cm(lo) : Cm(m.Length), column ? Cm(hi) : 0, m.Material.Name);
        }).SelectMany(g => Split(g, a => Area(a.Bars.Longitudinal) + Area(a.Bars.Bottom) + Area(a.Bars.Top)).Select(l => (g.Key, List: l))))
        {
            var list = g.List.OrderBy(a => a.Member.Id).ToList();
            if (list.Count > 1)
                groups.Add(new(g.Key.column ? "Pilares" : "Vigas", [.. list.Select(a => a.Member.Id)]));
            var bars = list.Select(a => a.Bars).ToList();
            var common = new MemberReinforcement(0)
            {
                Longitudinal = Most(bars.Select(b => b.Longitudinal)), Bottom = Most(bars.Select(b => b.Bottom)),
                Top = Most(bars.Select(b => b.Top)), Stirrups = Densest(bars.Select(b => b.Stirrups)),
            };
            if (list.Count > 1)
                members.AddRange(list.Select(a => common with { Member = a.Member.Id }));
            else if (Saved(model, list[0].Member.Id) is { } alone)
                members.Add(alone);
        }

        // Fundações iguais: tipo, dimensões, pilar e estacas; barras pela maior área em cada posição.
        var foundations = new List<Foundation>();
        foreach (var g in model.Foundations.GroupBy(f => (f.Kind, Cm(f.A), Cm(f.B), Cm(f.H), Cm(f.Cover), f.Fck,
                     string.Join(";", f.Columns.Select(c => $"{Cm(c.Ap)}x{Cm(c.Bp)}")), string.Join(";", (f.Piles ?? []).Select(p => $"{Cm(p.X)},{Cm(p.Y)}")) + f.Socket))
                     .SelectMany(g => Split(g, f => (f.Bars ?? []).Sum(b => b.Count * b.Diameter * b.Diameter))))
        {
            var list = g.OrderBy(f => f.Id).ToList();
            if (list.Count < 2 || list.All(f => f.Bars is null))
            {
                foundations.AddRange(list);
                continue;
            }

            groups.Add(new("Fundações", [.. list.Select(f => f.Id)]));
            var bars = list.SelectMany(f => f.Bars ?? []).GroupBy(b => b.Position)
                .Select(p => p.MaxBy(b => b.Count * b.Diameter * b.Diameter)!).ToList();
            foundations.AddRange(list.Select(f => f with { Bars = bars }));
        }

        return new([.. keep, .. members.OrderBy(r => r.Member)], [.. foundations.OrderBy(f => f.Id)], groups);
    }

    private static MemberReinforcement? Saved(StructuralModel model, int id) => model.Reinforcements.FirstOrDefault(r => r.Member == id);
}
