using System.Collections.Immutable;
using Reacao.Codes.Nbr;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;

namespace Reacao.Editor.Assistant;

/// <summary>
/// Carga concentrada de cobertura (NBR 6120:2019, 6.4: 1 kN em cada elemento isolado, como ripa, terça ou banzo, atuando sozinha,
/// sem a distribuída): força para baixo no meio de cada barra escolhida, num caso variável que forma um grupo de casos
/// alternativos com o da sobrecarga distribuída, para os dois nunca entrarem juntos nas combinações. Todas as barras recebem a
/// força no mesmo caso, a favor da segurança para as vigas e treliças que recebem várias terças.
/// </summary>
/// <param name="Barras">Terças, ripas ou banzos que recebem a força.</param>
/// <param name="CasoDistribuida">Caso da sobrecarga distribuída da cobertura, que não atua junto; nulo, sem grupo.</param>
/// <param name="Caso">Caso de carga; criado como variável, se faltar.</param>
public sealed record RoofPointLoadOp(IReadOnlyList<int> Barras, string? CasoDistribuida = null, string Caso = "Concentrada na cobertura") : ProposalOperation
{
    public override IReadOnlyList<ProposalChange> Describe(ModelDocument d)
    {
        var (force, distributed) = Check(d);
        List<ProposalChange> changes = [.. Barras.Distinct().Order().Select(id => new ProposalChange($"caso {Name()}, barra {id}", "—",
            $"{F(force)} kN para baixo no meio ({F(d.Members[id].Length / 2)} m do nó inicial), NBR 6120:2019, 6.4"))];
        changes.Add(distributed is { } c
            ? new ProposalChange("grupo", "—", $"{Name()} e {c.Name} alternativos: só um atua de cada vez")
            : new ProposalChange("aviso", "—", "sem o caso da sobrecarga distribuída, a força concentrada pode entrar junto com ela nas combinações; informe casoDistribuida"));
        return changes;
    }

    internal override EditCommand ToEdit(ModelDocument d)
    {
        var (force, distributed) = Check(d);
        var name = Name();
        var ids = Barras.Distinct().Order().ToList();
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
            var loads = ids.Select(id => doc.Members[id]).Select(m => (object)new MemberPointLoad(m, LoadDirection.GlobalZ, -force, m.Length / 2));
            doc = doc with { LoadCases = doc.LoadCases.SetItem(i, c with { Loads = c.Loads.AddRange(loads) }) };
            if (distributed is { } dc && !doc.LoadGroups.Any(g => g.CaseKeys.Contains(c.Key) || g.CaseKeys.Contains(dc.Key)))
                doc = doc with { LoadGroups = doc.LoadGroups.Add(new LoadGroupEntry($"Cobertura: {dc.Name} ou {name}", LoadGroupRelation.Alternative, [dc.Key, c.Key])) };
            return doc;
        }, ids.Count);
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
