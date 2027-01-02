using System.Collections.Immutable;
using Reacao.Codes.Nbr;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;

namespace Reacao.Editor.Assistant;

/// <summary>
/// Carga concentrada de cobertura (NBR 6120:2019, 6.4: 1 kN em cada elemento isolado, como ripa, terça ou banzo, atuando sozinha,
/// sem a distribuída): força para baixo no meio de cada peça (a terça inteira de pórtico a pórtico, não cada trecho dela), num
/// caso variável que forma um grupo de casos alternativos com o da sobrecarga distribuída, para os dois nunca entrarem juntos
/// nas combinações. Para valer só para a terça, cada peça leva também 0,5 kN para cima em cada ponta (as reações da peça
/// biapoiada): a força não desce somada para os pórticos. No galpão da v1.0, pôr 1 kN em todas as terças sem isso subia os
/// banzos das treliças até 55 %, e a norma pede a força num elemento de cada vez.
/// </summary>
/// <param name="Barras">Terças, ripas ou banzos que recebem a força.</param>
/// <param name="CasoDistribuida">Caso da sobrecarga distribuída da cobertura, que não atua junto; nulo, sem grupo.</param>
/// <param name="Caso">Caso de carga; criado como variável, se faltar.</param>
public sealed record RoofPointLoadOp(IReadOnlyList<int> Barras, string? CasoDistribuida = null, string Caso = "Concentrada na cobertura") : ProposalOperation
{
    public override IReadOnlyList<ProposalChange> Describe(ModelDocument d)
    {
        var (force, distributed) = Check(d);
        List<ProposalChange> changes = [.. Pieces(d).Select(p => new ProposalChange($"caso {Name()}, {p.Name}", "—",
            $"{F(force)} kN para baixo no meio ({F(p.Length / 2)} m da ponta), com {F(force / 2)} kN para cima em cada ponta (nós {p.Ends.Item1} e {p.Ends.Item2}): só a terça, NBR 6120:2019, 6.4"))];
        changes.Add(distributed is { } c
            ? new ProposalChange("grupo", "—", $"{Name()} e {c.Name} alternativos: só um atua de cada vez")
            : new ProposalChange("aviso", "—", "sem o caso da sobrecarga distribuída, a força concentrada pode entrar junto com ela nas combinações; informe casoDistribuida"));
        return changes;
    }

    internal override EditCommand ToEdit(ModelDocument d)
    {
        var (force, distributed) = Check(d);
        var name = Name();
        var pieces = Pieces(d);
        return new EditCommand("edit.roofPointLoad", doc =>
        {
            var i = doc.LoadCases.FindIndex(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));
            if (i < 0)
            {
                i = doc.LoadCases.Count;
                doc = doc with
                {
                    LoadCases = doc.LoadCases.Add(new LoadCaseEntry(doc.NextLoadCaseKey, name, false, 1.0, ImmutableList<object>.Empty) { Nature = LoadNature.Variable }),
                    NextLoadCaseKey = doc.NextLoadCaseKey + 1,
                };
            }

            var c = doc.LoadCases[i];
            var loads = pieces.SelectMany(p => new object[]
            {
                new MemberPointLoad(doc.Members[p.Member], LoadDirection.GlobalZ, -force, p.Position),
                new NodalLoad(doc.Nodes[p.Ends.Item1], Fz: force / 2),
                new NodalLoad(doc.Nodes[p.Ends.Item2], Fz: force / 2),
            });
            doc = doc with { LoadCases = doc.LoadCases.SetItem(i, c with { Loads = c.Loads.AddRange(loads) }) };
            if (distributed is { } dc && !doc.LoadGroups.Any(g => g.CaseKeys.Contains(c.Key) || g.CaseKeys.Contains(dc.Key)))
                doc = doc with { LoadGroups = doc.LoadGroups.Add(new LoadGroupEntry($"Cobertura: {dc.Name} ou {name}", LoadGroupRelation.Alternative, [dc.Key, c.Key])) };
            return doc;
        }, pieces.Count);
    }

    /// <summary>
    /// Peças das barras escolhidas: a peça do modelo que contém a barra (a terça inteira) ou, fora de peça, a barra sozinha. Para
    /// cada uma, as pontas, o comprimento e a barra e a posição do meio.
    /// </summary>
    private List<(string Name, (int, int) Ends, double Length, int Member, double Position)> Pieces(ModelDocument d)
    {
        var done = new HashSet<int>();
        var list = new List<(string, (int, int), double, int, double)>();
        foreach (var id in Barras.Distinct().Order())
        {
            if (!done.Add(id))
                continue;
            var piece = d.Pieces.FirstOrDefault(p => p.Members.Contains(id));
            var ids = piece?.Members.Where(d.Members.ContainsKey).ToList() ?? [id];
            done.UnionWith(ids);
            var members = ids.Select(x => d.Members[x]).ToList();
            var ends = members.SelectMany(m => new[] { m.Start.Id, m.End.Id }).GroupBy(n => n).Where(g => g.Count() == 1).Select(g => g.Key).ToList();
            if (ends.Count != 2)
                throw new ProposalException($"A peça {piece?.Name ?? id.ToString()} não é uma linha contínua de barras: escolha as barras de uma terça de cada vez.");
            // Percorre a peça a partir de uma ponta até achar a barra do meio.
            var length = members.Sum(m => m.Length);
            var (node, walked) = (ends[0], 0.0);
            var left = new List<Reacao.Core.Model.Member>(members);
            while (left.Count > 0)
            {
                var m = left.First(x => x.Start.Id == node || x.End.Id == node);
                left.Remove(m);
                var forward = m.Start.Id == node;
                if (walked + m.Length >= length / 2 - 1e-9)
                {
                    var along = length / 2 - walked;
                    list.Add((piece?.Name ?? $"barra {id}", (ends[0], ends[1]), length, m.Id, forward ? along : m.Length - along));
                    break;
                }

                walked += m.Length;
                node = forward ? m.End.Id : m.Start.Id;
            }
        }

        return list;
    }

    private string Name() => string.IsNullOrWhiteSpace(Caso) ? "Concentrada na cobertura" : Caso.Trim();

    private (double Force, LoadCaseEntry? Distributed) Check(ModelDocument d)
    {
        if (Barras is not { Count: > 0 })
            throw new ProposalException("Informe as terças, ripas ou banzos que recebem a força concentrada.");
        if (Barras.Where(id => !d.Members.ContainsKey(id)).ToList() is { Count: > 0 } missing)
            throw new ProposalException($"Barras que não existem: {string.Join(", ", missing)}.");
        LoadCaseEntry? distributed = null;
        if (CasoDistribuida is { Length: > 0 } name)
        {
            distributed = d.LoadCases.FirstOrDefault(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase))
                ?? throw new ProposalException($"Não existe o caso \"{name}\".");
            if (string.Equals(distributed.Name, Name(), StringComparison.OrdinalIgnoreCase))
                throw new ProposalException("O caso da força concentrada precisa ser outro que o da distribuída.");
            if (distributed.Nature != LoadNature.Variable)
                throw new ProposalException($"O caso {distributed.Name} não é variável.");
            var own = d.LoadCases.FirstOrDefault(c => string.Equals(c.Name, Name(), StringComparison.OrdinalIgnoreCase));
            if (d.LoadGroups.Any(g => g.CaseKeys.Contains(distributed.Key) || (own is not null && g.CaseKeys.Contains(own.Key))))
                throw new ProposalException($"O caso {distributed.Name} ou o {Name()} já está num grupo de cargas: junte os dois num grupo alternativo pela tela.");
        }

        return (Nbr6120.Edition2019.Rules.RoofLiveLoad(5).Concentrated, distributed);
    }
}
