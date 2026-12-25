using System.Collections.Immutable;
using Reacao.Core.Model;
using Reacao.Editor.Catalog;
using Reacao.Editor.Document;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Deslocamento do topo dos pilares na troca pelo mais leve: a Tabela B.1 da ABNT NBR 8800:2024 não fixa a combinação; a
/// B.2.4 deixa a escolha ao responsável e pede a rara só quando o deslocamento pode danificar peças frágeis (alvenaria).
/// Galpão com fechamento em telha é estado-limite reversível (B.2.3): vale a combinação frequente (4.8.7.3).
/// </summary>
public sealed class GroupOptimizerDriftTests
{
    [Fact]
    public void Deslocamento_do_topo_sai_da_combinacao_frequente_e_a_rara_vale_com_a_chave_dos_pilares()
    {
        // Galpão simétrico de 15 m: o peso próprio não desloca o topo, só o vento. Com ψ1 = 0,3 na frequente e 1,0 na rara
        // (valores do teste), em 1ª ordem o deslocamento da rara é 1/0,3 do da frequente.
        var doc = ShedSweepTests.Shed(15, 6, 4, 6, 0.10, 0.50);
        int Key(string name) => doc.LoadCases.First(c => c.Name == name).Key;
        var (g, v) = (Key("G"), Key("V0"));
        CombinationEntry C(string name, CombinationKind kind, double wind) =>
            new(name, ImmutableArray.Create(new CombinationTerm(g, 1.0), new CombinationTerm(v, wind))) { Kind = kind };
        doc = doc with
        {
            Combinations =
            [
                C("ELU 1", CombinationKind.UltimateNormal, 1.4) with { Terms = [new CombinationTerm(g, 1.25), new CombinationTerm(v, 1.4)] },
                C("ELS frequente", CombinationKind.ServiceFrequent, 0.3),
                C("ELS rara", CombinationKind.ServiceRare, 1.0),
            ],
        };
        var groups = GroupOptimizer.ByRole(doc);
        var ct = TestContext.Current.CancellationToken;
        var frequent = GroupOptimizer.Run(doc, groups, maxAnalyses: 1, driftRatio: 300, cancellationToken: ct).Drift!.Value;
        // Com a chave da Normas nos pilares (alvenaria), todas as de serviço, como na verificação (ColumnDrift).
        const string name = "Pilares com alvenaria";
        var masonry = doc with
        {
            DesignCriteria = doc.DesignCriteria.Add(new DesignCriterion(name, doc.Members.Values.First().Material.Kind, new MemberDesign { Role = MemberRole.Column })
            {
                Options = new Dictionary<string, string> { [Reacao.Codes.Design.DeflectionKeys.ColumnTopRare] = "true" },
            }),
        };
        masonry = masonry with
        {
            Members = masonry.Members.SetItems(masonry.Members.Values.Where(m => m.Design?.Role == MemberRole.Column)
                .Select(m => KeyValuePair.Create(m.Id, m.With(criterion: (new CriterionLink(name), m.Design))))),
        };
        var rare = GroupOptimizer.Run(masonry, GroupOptimizer.ByRole(masonry), maxAnalyses: 1, driftRatio: 300, cancellationToken: ct).Drift!.Value;
        Assert.InRange(rare / frequent, 1 / 0.3 * 0.97, 1 / 0.3 * 1.03);
    }
}
