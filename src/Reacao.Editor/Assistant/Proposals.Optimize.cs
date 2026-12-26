using System.Runtime.CompilerServices;
using Reacao.Editor.Catalog;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;

namespace Reacao.Editor.Assistant;

/// <summary>
/// Dimensionar o aço pela troca pelo mais leve (<see cref="GroupOptimizer"/>, o mesmo botão "Mais leve por grupo" da
/// aba Resultados): cada grupo recebe o perfil mais leve da família do catálogo que atende, com o cálculo refeito até
/// os grupos pararem de mudar. Quem escolhe o perfil é o verificador da norma; a IA só pede. Grupos pelo tipo da barra
/// e família do perfil, ou os grupos do usuário.
/// </summary>
/// <param name="Grupos">"tipo" (padrão) ou "usuario".</param>
public sealed record OptimizeOp(string Grupos = "tipo") : ProposalOperation
{
    // A troca recalcula o modelo várias vezes: Describe, a conferência na aprovação e ToEdit reaproveitam o mesmo resultado.
    private static readonly ConditionalWeakTable<ModelDocument, Dictionary<string, OptimizeResult>> Cache = new();

    public override IReadOnlyList<ProposalChange> Describe(ModelDocument d)
    {
        var r = Run(d);
        var changes = r.Groups.Select(g => new ProposalChange($"grupo {g.Name} ({g.Members.Count} barras)",
            $"{g.Before}, {F(g.MassBefore)} kg",
            g.Ok ? $"{g.After}, {F(g.MassAfter)} kg, aproveitamento {F(g.Utilization)}" : $"nenhum perfil da família atende: fica {g.Before}")).ToList();
        changes.Add(new ProposalChange("massa de aço dos grupos", $"{F(r.MassBefore)} kg", $"{F(r.MassAfter)} kg"));
        if (!r.Converged)
            changes.Add(new ProposalChange("observação", "—", $"Os grupos ainda mudavam depois de {r.Analyses} cálculos: calcule e verifique de novo depois de aplicar."));
        changes.AddRange(r.Skipped.Select(x => new ProposalChange("fora da troca", "—", x)));
        changes.AddRange(r.JointGroups.Select(g => new ProposalChange($"grupo {g}", "—", "perfil limitado pelos nós soldados de tubo, não só pelas barras")));
        // As ligações que atendiam e deixam de atender com os perfis novos (a troca não refaz ligação nem nó de tubo).
        if (r.ConnectionsLost.Count > 0)
            changes.Add(new ProposalChange("ligações que deixam de atender", "atendem",
                $"ligações {string.Join(", ", r.ConnectionsLost)} não atendem com os perfis novos: confira em reacao_ligacoes e ajuste-as ou recuse a troca"));
        return changes;
    }

    internal override EditCommand ToEdit(ModelDocument d) => Run(d).Edit;

    private OptimizeResult Run(ModelDocument d)
    {
        var key = (Grupos ?? "tipo").Trim().ToLowerInvariant();
        var byDoc = Cache.GetOrCreateValue(d);
        lock (byDoc)
        {
            if (byDoc.TryGetValue(key, out var cached))
                return cached;
            var groups = key switch
            {
                "tipo" => GroupOptimizer.ByRole(d),
                "usuario" => GroupOptimizer.ByUserGroups(d),
                _ => throw new ProposalException($"Grupos \"{Grupos}\": use tipo ou usuario."),
            };
            if (groups.Count == 0)
                throw new ProposalException(key == "tipo" ? "Nenhuma barra com perfil de catálogo para trocar." : "O modelo não tem grupos de barras.");
            if (GroupOptimizer.Analyze(d) is not { } forces || !forces.Combinations.Any(c => c.Ultimate))
                throw new ProposalException("O modelo não calcula ou não tem combinação última: gere as combinações e confira as mensagens antes de dimensionar.");
            // H/300 no topo dos pilares, o padrão da janela da troca: a verificação cobra esse limite.
            var secondOrder = d.Analysis.PDelta.Enabled;
            return byDoc[key] = GroupOptimizer.Run(d, groups, maxAnalyses: secondOrder ? 12 : 6, driftRatio: 300, secondOrder: secondOrder);
        }
    }
}
