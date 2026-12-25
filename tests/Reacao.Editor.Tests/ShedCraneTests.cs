using Reacao.Editor.Catalog;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Nbr;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Ponte rolante no gerador de galpão: consolos nos pilares, viga de rolamento biapoiada por módulo e as posições da
/// ponte (ABNT NBR 6120:2019, Anexo C) num grupo alternativo. Galpão de 20 m × 24 m (4 módulos de 6 m), pé-direito de
/// 8 m, viga de rolamento a 6 m. Ponte de 100 kN com controle pendente: duas rodas por lado a 2,5 m, 55 kN (trole) e
/// 20 kN, valores de teste; impacto (C.1), transversal (C.2, Tabela C.1) e longitudinal (C.2) pela norma.
/// </summary>
public sealed class ShedCraneTests(ITestOutputHelper output)
{
    private static GeneratorEdits.ShedCrane Crane()
    {
        var annexes = Nbr6120.Edition2019.Rules.Annexes;
        var wheels = new CraneWheels([0.0, 2.5], 55, 20, annexes.CraneVerticalImpact(CraneOperation.PendantOrRemote),
            annexes.CraneTransverseForce(CraneOperation.PendantOrRemote, 100, 15).Force, annexes.CraneLongitudinalForce(2 * 55));
        return new GeneratorEdits.ShedCrane(6.0, ShedSweepTests.S("W 360 x 44,6"), wheels, Offset: 0.5, Step: 6.0);
    }

    [Fact]
    public void Gerador_cria_consolos_vigas_de_rolamento_e_posicoes_da_ponte()
    {
        var doc = ShedSweepTests.Shed(20, 6, 4, 8, 0.10, 0.5, crane: Crane());
        var runways = doc.Members.Values.Where(m => m.Criterion?.Name == "Galpão · vigas de rolamento").ToList();
        var brackets = doc.Members.Values.Where(m => m.Criterion?.Name == "Galpão · consolos").ToList();
        // 5 pórticos × 2 pilares; 4 módulos × 2 caminhos.
        Assert.Equal(10, brackets.Count);
        Assert.Equal(8, runways.Count);
        Assert.All(brackets, b => Assert.Equal(0.5, b.Length, 9));
        Assert.All(runways, r => Assert.Equal(6.0, r.Start.Z, 9));
        Assert.All(runways, r => Assert.Equal(0, r.ConnectionAtEnd.My));
        Assert.Equal(new[] { 0.5, 19.5 }, runways.Select(r => r.Start.X).Distinct().Order());
        Assert.Equal("400", doc.DesignCriteria.Single(c => c.Name == "Galpão · vigas de rolamento").Options!["deflection.horizontalRatio"]);
        // O pilar se divide no consolo e vira uma peça.
        Assert.Contains(doc.Members.Values, m => m.Design?.Role == MemberRole.Column && m.Start.X == 0 && Math.Abs(m.End.Z - 6.0) < 1e-9);

        // Curso 24 − 2,5 = 21,5 m a cada 6 m: 0, 6, 12, 18 e 21,5; dois lados do trole e dois sentidos: 20 casos.
        var group = Assert.Single(doc.LoadGroups, g => g.Name == "Ponte");
        Assert.Equal(LoadGroupRelation.Alternative, group.Relation);
        Assert.Equal(20, group.CaseKeys.Length);
        var cases = doc.LoadCases.Where(c => group.CaseKeys.Contains(c.Key)).ToList();
        Assert.All(cases, c => Assert.Equal(LoadNature.Variable, c.Nature));
        // NBR 8681:2025, Tabela 6, viga de rolamento: ψ0 = 1,0 (sem classe, a ponte secundária entrava com 0,8).
        // Sai do gerador para as combinações sem mudar o nível dos critérios: 1,5·1,0 na ponte secundária.
        Assert.All(cases, c => Assert.Equal(Nbr8681.CraneRunwayPsi, c.PsiClass));
        var few = doc with
        {
            LoadCases = doc.LoadCases.RemoveAll(c => group.CaseKeys.Contains(c.Key) && c.Key != cases[0].Key),
            LoadGroups = [],
        };
        var (entries, notes, failed) = CombinationEdits.Nbr8681(few);
        Assert.False(failed, string.Join(" · ", notes));
        var crane = entries.Where(e => e.Kind == CombinationKind.UltimateNormal).SelectMany(e => e.Terms).Where(t => t.CaseKey == cases[0].Key).ToList();
        Assert.NotEmpty(crane);
        Assert.All(crane, t => Assert.Equal(1.5, t.Factor, 9));
        // Vertical de cada caso: (1 + 0,10)·2·(55 + 20) = 165 kN, só nas vigas de rolamento.
        var ids = runways.Select(r => r.Id).ToHashSet();
        Assert.All(cases, c =>
        {
            var loads = c.Loads.OfType<MemberPointLoad>().ToList();
            Assert.All(loads, l => Assert.Contains(l.Member.Id, ids));
            Assert.Equal(-165, loads.Where(l => l.Direction == LoadDirection.GlobalZ).Sum(l => l.Value), 6);
        });
    }

    [Fact]
    public void Combinacoes_acima_do_limite_dizem_o_motivo_antes_dos_avisos()
    {
        // Doze sobrecargas independentes, cada uma com o aviso de classe de ψ: o motivo da falha não pode ficar atrás deles.
        var doc = ShedSweepTests.Shed(20, 6, 4, 8, 0.10, 0.5);
        for (var i = 0; i < 12; i++)
            doc = doc with
            {
                LoadCases = doc.LoadCases.Add(new LoadCaseEntry(doc.NextLoadCaseKey, $"Q{i}", false, 1.0, []) { Nature = LoadNature.Variable }),
                NextLoadCaseKey = doc.NextLoadCaseKey + 1,
            };
        var (entries, notes, failed) = CombinationEdits.Nbr8681(doc);
        Assert.True(failed);
        Assert.Empty(entries);
        Assert.Contains("combinações", notes[0]);
        Assert.Contains("limite", notes[0]);
    }

    [Fact]
    public void Galpao_com_ponte_rolante_otimizado_atende()
    {
        // Base engastada, a usual em galpão com ponte: com base rotulada o deslocamento do topo pela ponte governa os pilares.
        var doc = ShedSweepTests.Shed(20, 6, 4, 8, 0.10, 0.5, crane: Crane(), baseSupport: SupportType.Fixed);
        int Key(string name) => doc.LoadCases.First(c => c.Name == name).Key;
        var (g, q) = (Key("G"), Key("Q"));
        // ELU com a ponte como principal (γ = 1,5, NBR 8681) e a sobrecarga de cobertura secundária (ψ0 = 0,8); ELS rara.
        foreach (var p in doc.LoadGroups.Single(x => x.Name == "Ponte").CaseKeys)
        {
            var name = doc.LoadCases.First(c => c.Key == p).Name;
            doc = PropertyEdits.AddCombination($"ELU — 1,25 G + 1,5 {name} + 1,2 Q", [new(g, 1.25), new(p, 1.5), new(q, 1.2)]).Apply(doc);
            doc = PropertyEdits.AddCombination($"ELS — G + {name}", [new(g, 1.0), new(p, 1.0)]).Apply(doc);
        }

        new ShedSweepTests(output).Optimized(doc, 20 * 24, 60);
    }

    [Fact]
    public void Viga_de_rolamento_com_U_de_capa_entra_na_troca_e_mantem_o_U()
    {
        // U de capa soldado na mesa superior (CompositeArrangement.CapChannel, verificado pela Normas no #971): a troca muda o
        // W e mantém o U, que leva a força transversal da ponte e trava a mesa comprimida.
        var u = ProfileCatalogs.FindAll("U 254 x 22,8").First();
        var w = ProfileCatalogs.FindAll("W 360 x 44,6").First();
        var capped = CompositeReferences.ToSection(new CompositeSection(w, CompositeArrangement.CapChannel, Reacao.Catalogs.Profiles.CompositeConnection.Welded, new CompositeData(), u));
        var doc = ShedSweepTests.Shed(20, 6, 4, 8, 0.10, 0.5, crane: Crane() with { Beam = capped }, baseSupport: SupportType.Fixed);
        int Key(string name) => doc.LoadCases.First(c => c.Name == name).Key;
        var (g, q) = (Key("G"), Key("Q"));
        foreach (var p in doc.LoadGroups.Single(x => x.Name == "Ponte").CaseKeys)
        {
            var name = doc.LoadCases.First(c => c.Key == p).Name;
            doc = PropertyEdits.AddCombination($"ELU — 1,25 G + 1,5 {name} + 1,2 Q", [new(g, 1.25), new(p, 1.5), new(q, 1.2)]).Apply(doc);
            doc = PropertyEdits.AddCombination($"ELS — G + {name}", [new(g, 1.0), new(p, 1.0)]).Apply(doc);
        }

        var runways = doc.Members.Values.Where(m => m.Criterion?.Name == "Galpão · vigas de rolamento").Select(m => m.Id).ToList();
        Assert.NotEmpty(runways);
        var r = GroupOptimizer.Run(doc, GroupOptimizer.ByRole(doc), maxAnalyses: 8, driftRatio: 300, cancellationToken: TestContext.Current.CancellationToken);
        Assert.DoesNotContain(r.Skipped, n => n.Contains("rolamento"));
        var group = r.Groups.Single(x => x.Members.SequenceEqual(runways));
        output.WriteLine($"{group.Name}: {group.Before} -> {group.After}, {group.Utilization:P0}");
        Assert.True(group.Ok);
        Assert.Equal("CapChannel", group.Section!.Profile!.Arrangement);
        Assert.Equal("U 254 x 22,8", group.Section.Profile.Second);
        new ShedSweepTests(output).Optimized(doc, 20 * 24, 60);
    }
}
