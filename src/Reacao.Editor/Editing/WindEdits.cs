using System.Collections.Immutable;
using Reacao.Core.Model;
using Reacao.Editor.Document;

namespace Reacao.Editor.Editing;

/// <summary>
/// Edições do vento (5.1d): os dados da NBR 6123 do projeto (formato 15, ADR 0059) e os casos gerados pelo
/// <c>WindCaseGenerator</c> (5.1c, no Reacao.Codes; quem chama gera e passa os casos aqui).
/// </summary>
public static class WindEdits
{
    /// <summary>Grupo alternativo dos casos de vento gerados.</summary>
    public const string WindGroup = "Vento (NBR 6123)";

    /// <summary>Troca os dados de vento do projeto (nulo = sem vento). Os casos já gerados ficam.</summary>
    public static EditCommand Set(WindSettings? wind) =>
        new("edit.setWind", d => Equals(d.Wind, wind) ? d : d with { Wind = wind });

    /// <summary>
    /// Guarda no documento o resultado do túnel virtual (formato 22): cada direção recebida entra no lugar da que tinha
    /// a mesma direção; as outras ficam.
    /// </summary>
    public static EditCommand SetTunnel(IReadOnlyList<WindTunnelDirection> directions) =>
        new("edit.windTunnel", d =>
        {
            var kept = d.WindTunnel.RemoveAll(t => directions.Any(n => n.Direction == t.Direction));
            return d with { WindTunnel = kept.AddRange(directions).Sort((a, b) => a.Direction.CompareTo(b.Direction)) };
        }, directions.Count);

    /// <summary>
    /// Grava os dados e põe os casos gerados no lugar dos de antes, num passo do desfazer. Caso gerado com a mesma
    /// direção e Cpi guarda a chave (as combinações que o usam continuam valendo); gerado antes que não sai agora é
    /// apagado com as referências; caso do usuário (sem origem) nunca muda.
    /// </summary>
    public static EditCommand ApplyGenerated(WindSettings wind, IReadOnlyList<LoadCase> generated) =>
        new("edit.generateWind", d =>
        {
            d = d with { Wind = wind };
            var used = new HashSet<int>();
            foreach (var lc in generated)
            {
                var origin = lc.WindOrigin ?? throw new ArgumentException("Caso gerado sem origem de vento.", nameof(generated));
                var i = d.LoadCases.FindIndex(c => c.WindOrigin == origin && !used.Contains(c.Key));
                if (i >= 0)
                {
                    var old = d.LoadCases[i];
                    used.Add(old.Key);
                    d = d with
                    {
                        LoadCases = d.LoadCases.SetItem(i, old with
                        {
                            Name = lc.Name, Nature = lc.Nature, Description = lc.Description, Loads = ModelBridge.LoadsOf(lc),
                        }),
                    };
                }
                else
                {
                    used.Add(d.NextLoadCaseKey);
                    d = d with
                    {
                        LoadCases = d.LoadCases.Add(new LoadCaseEntry(d.NextLoadCaseKey, lc.Name, lc.IncludeSelfWeight, lc.SelfWeightFactor,
                            ModelBridge.LoadsOf(lc)) { Nature = lc.Nature, Description = lc.Description, WindOrigin = origin }),
                        NextLoadCaseKey = d.NextLoadCaseKey + 1,
                    };
                }
            }

            foreach (var stale in d.LoadCases.Where(c => c.WindOrigin is not null && !used.Contains(c.Key)).Select(c => c.Key).ToList())
                d = PropertyEdits.DeleteLoadCase(stale).Apply(d);
            return AlternativeGroup(d);

            // Um vento de cada vez (direção e Cpi): sem o grupo alternativo, cada caso entrava como ação própria e a NBR 8681
            // passava de 2000 combinações já com oito casos.
            var keys = d.LoadCases.Where(c => c.WindOrigin is not null).Select(c => c.Key).ToImmutableArray();
            var groups = d.LoadGroups.RemoveAll(g => g.Name == WindGroup)
                .Select(g => g with { CaseKeys = g.CaseKeys.Where(k => !keys.Contains(k)).ToImmutableArray() }).Where(g => g.CaseKeys.Length > 0)
                .ToImmutableList();
            return d with { LoadGroups = keys.Length > 1 ? groups.Add(new LoadGroupEntry(WindGroup, LoadGroupRelation.Alternative, keys)) : groups };
        }, generated.Count);

    /// <summary>Nome do grupo que junta os casos de vento gerados.</summary>
    public const string GroupName = "Vento";

    /// <summary>
    /// Os casos de vento gerados se excluem (uma direção e um C_pi de cada vez): sem o grupo alternativo, a NBR 8681 os
    /// combina como ações independentes e passa de milhares de combinações. O grupo é refeito a cada geração; se o
    /// usuário já pôs algum caso de vento num grupo dele, fica como está.
    /// </summary>
    private static ModelDocument AlternativeGroup(ModelDocument d)
    {
        var groups = d.LoadGroups.Where(g => g.Name != GroupName).ToImmutableList();
        var wind = d.LoadCases.Where(c => c.WindOrigin is not null).Select(c => c.Key).ToImmutableArray();
        if (wind.Length > 1 && !groups.Any(g => g.CaseKeys.Any(wind.Contains)))
            groups = groups.Add(new LoadGroupEntry(GroupName, LoadGroupRelation.Alternative, wind));
        return d with { LoadGroups = groups };
    }
}
