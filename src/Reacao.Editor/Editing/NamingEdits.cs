using System.Collections.Immutable;
using Reacao.Core.Model;
using Reacao.Editor.Document;

namespace Reacao.Editor.Editing;

/// <summary>Resultado da numeração: pilares, vigas e lajes nomeados; das vigas, quantas têm um trecho só.</summary>
public sealed record NumberingReport(int Columns, int Beams, int Slabs, int SingleBeams);

/// <summary>
/// Numeração das peças de concreto por pavimento, como no Eberick e no arquivo do Paiva da frente Concreto (26/12):
/// pilar P1, P2… (grupo com os lances de todos os pavimentos, de cima para baixo e da esquerda para a direita na planta),
/// viga V101, V102… (peça com os trechos alinhados; primeiro as horizontais, de cima para baixo e da esquerda para a direita,
/// depois as verticais, da esquerda para a direita; a de um trecho só vira grupo de uma barra) e laje L101, L102… pela borda de cima e depois pela esquerda.
/// </summary>
public static class NamingEdits
{
    private const double Tol = 1e-3;

    public static EditCommand Number(Action<NumberingReport>? report = null) => new("edit.numberPieces", d =>
    {
        var concrete = d.Members.Values.Where(m => m.Material.Kind is MaterialKind.CastInPlaceConcrete or MaterialKind.PrecastConcrete).ToList();
        Node N(Node n) => d.Nodes.GetValueOrDefault(n.Id) ?? n;
        bool Vertical(Member m) => Math.Abs(N(m.Start).X - N(m.End).X) < Tol && Math.Abs(N(m.Start).Y - N(m.End).Y) < Tol;
        bool Flat(Member m) => Math.Abs(N(m.Start).Z - N(m.End).Z) < Tol;
        var touched = concrete.Select(m => m.Id).ToHashSet();
        var pieces = d.Pieces.Where(p => !p.Members.Any(touched.Contains)).ToList();
        var groups = d.MemberGroups.Where(g => !g.Members.Any(touched.Contains)).ToList();
        var (columns, beams, single) = (0, 0, 0);

        // Pilares: os lances na mesma posição em planta, se forem iguais (o grupo passa a mudança de um para os outros).
        var stacks = concrete.Where(Vertical).GroupBy(m => (Math.Round(N(m.Start).X / Tol), Math.Round(N(m.Start).Y / Tol)))
            .OrderByDescending(s => s.Key.Item2).ThenBy(s => s.Key.Item1).ToList();
        foreach (var stack in stacks)
        {
            var name = "P" + (++columns);
            var lances = stack.OrderBy(m => Math.Min(N(m.Start).Z, N(m.End).Z)).ToList();
            if ((lances.Count == 1 || lances.All(m => MemberGroupEdits.Same(m, lances[0]))) && Free(name))
                groups.Add(new MemberGroup(name, [.. lances.Select(m => m.Id)]));
        }

        // Vigas e lajes por pavimento.
        var stories = DrawEdits.Stories(d);
        var model = ModelBridge.ToModel(d);
        var plates = d.Plates;
        for (var k = 0; k < stories.Count; k++)
        {
            var z = stories[k].Elevation;
            var floor = concrete.Where(m => Flat(m) && !Vertical(m) && Math.Abs(N(m.Start).Z - z) < Tol).ToList();
            var ids = floor.Select(m => m.Id).ToHashSet();
            var lines = new List<List<Member>>();
            var seen = new HashSet<int>();
            foreach (var m in floor.Where(m => !seen.Contains(m.Id)))
            {
                var line = DrawEdits.Aligned(d, m.Id).Where(ids.Contains).Select(id => d.Members[id]).ToList();
                seen.UnionWith(line.Select(x => x.Id));
                lines.Add(line);
            }

            bool AlongX(List<Member> l) => Math.Abs(N(l[0].End).X - N(l[0].Start).X) >= Math.Abs(N(l[0].End).Y - N(l[0].Start).Y);
            double MinX(List<Member> l) => l.Min(m => Math.Min(N(m.Start).X, N(m.End).X));
            double MaxY(List<Member> l) => l.Max(m => Math.Max(N(m.Start).Y, N(m.End).Y));
            var ordered = lines.Where(AlongX).OrderByDescending(MaxY).ThenBy(MinX)
                .Concat(lines.Where(l => !AlongX(l)).OrderBy(MinX).ThenByDescending(MaxY)).ToList();
            for (var i = 0; i < ordered.Count; i++)
            {
                var name = $"V{k + 1}{i + 1:00}";
                beams++;
                var (chain, _, _) = MemberPieces.Chain(model, ordered[i].Select(m => m.Id).ToList());
                if (ordered[i].Count >= 2 && chain is not null && Free(name))
                    pieces.Add(new MemberPiece(name, chain));
                else if (ordered[i].Count == 1 && Free(name) && !groups.Any(g => g.Members.Contains(ordered[i][0].Id)))
                {
                    groups.Add(new MemberGroup(name, [ordered[i][0].Id])); // viga de um trecho: grupo de uma barra, como a Concreto gravou
                    single++;
                }
            }

            var slabs = plates.Values.Where(p => p.Outline.All(v => Math.Abs(v.Z - z) < Tol))
                .OrderByDescending(p => Math.Round(p.Outline.Max(v => v.Y) / Tol)).ThenBy(p => Math.Round(p.Outline.Min(v => v.X) / Tol)).ToList();
            for (var i = 0; i < slabs.Count; i++)
                plates = plates.SetItem(slabs[i].Id, slabs[i] with { Name = $"L{k + 1}{i + 1:00}" });
        }

        report?.Invoke(new NumberingReport(groups.Count(g => g.Name.StartsWith('P')), beams, plates.Values.Count(p => p.Name is { Length: > 0 }), single));
        return d with { Pieces = [.. pieces], MemberGroups = [.. groups], Plates = plates };

        bool Free(string name) => pieces.All(p => !string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase))
            && groups.All(g => !string.Equals(g.Name, name, StringComparison.OrdinalIgnoreCase));
    });

    /// <summary>
    /// Nome das lajes <paramref name="ids"/> (as novas): L{pavimento}{nn}, o próximo livre do pavimento, como o
    /// <see cref="Number"/> dá. Antes a laje nascia sem nome e a cópia de pavimento repetia o da origem (02/01/2027). Laje fora
    /// de pavimento (inclinada ou fora das cotas) fica como veio.
    /// </summary>
    public static ModelDocument NameNewSlabs(ModelDocument after, IEnumerable<int> ids)
    {
        var fresh = ids.Distinct().Where(after.Plates.ContainsKey).Select(id => after.Plates[id]).Where(p => p.Kind == PlateKind.Slab).OrderBy(p => p.Id).ToList();
        if (fresh.Count == 0)
            return after;
        var stories = DrawEdits.Stories(after);
        var plates = after.Plates;
        foreach (var p in fresh)
        {
            var z = p.Outline[0].Z;
            var k = p.Outline.All(v => Math.Abs(v.Z - z) < Tol) ? stories.ToList().FindIndex(s => Math.Abs(s.Elevation - z) < Tol) : -1;
            if (k < 0)
                continue;
            var prefix = $"L{k + 1}";
            var used = plates.Values.Where(o => o.Id != p.Id && o.Name is { } n && n.StartsWith(prefix, StringComparison.Ordinal)
                                                && n.Length == prefix.Length + 2 && int.TryParse(n.AsSpan(prefix.Length), out _))
                .Select(o => int.Parse(o.Name!.AsSpan(prefix.Length))).DefaultIfEmpty(0).Max();
            plates = plates.SetItem(p.Id, p with { Name = $"{prefix}{used + 1:00}" });
        }

        return after with { Plates = plates };
    }

    /// <summary>Troca o nome da peça ou do grupo (pilar, viga); recusa nome vazio ou já usado.</summary>
    public static EditCommand Rename(string from, string to) => new("edit.renamePiece", d =>
    {
        to = to.Trim();
        if (to.Length == 0 || d.Pieces.Any(p => string.Equals(p.Name, to, StringComparison.OrdinalIgnoreCase))
            || d.MemberGroups.Any(g => string.Equals(g.Name, to, StringComparison.OrdinalIgnoreCase)))
            return d;
        return d with
        {
            Pieces = [.. d.Pieces.Select(p => p.Name == from ? p with { Name = to } : p)],
            MemberGroups = [.. d.MemberGroups.Select(g => g.Name == from ? g with { Name = to } : g)],
        };
    }, from, to);
}
