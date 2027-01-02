using Reacao.Editor.Catalog;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Nbr;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Results;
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
        // Com ponte o galpão sai na análise linear: na 2ª ordem as 12 mil combinações levavam ~12 min (ShedGenerator).
        Assert.False(doc.Analysis.PDelta.Enabled);
        Assert.True(ShedSweepTests.Shed(20, 6, 4, 8, 0.10, 0.5).Analysis.PDelta.Enabled);
        Assert.All(brackets, b => Assert.Equal(0.5, b.Length, 9));
        Assert.All(runways, r => Assert.Equal(6.0, r.Start.Z, 9));
        Assert.All(runways, r => Assert.Equal(0, r.ConnectionAtEnd.My));
        Assert.Equal(new[] { 0.5, 19.5 }, runways.Select(r => r.Start.X).Distinct().Order());
        Assert.Equal("500", doc.DesignCriteria.Single(c => c.Name == "Galpão · vigas de rolamento").Options!["deflection.horizontalRatio"]);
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
        // A troca pelo mais leve não afina a mesa do consolo além do que os parafusos do assento pedem (W 310 x 23,8, b_f = 101 mm,
        // deixava 20 encontros sem ligação: 6.3.11).
        var set = PropertyEdits.ReplaceGenerated(entries).Apply(few);
        var swap = Assert.Single(GroupOptimizer.Run(set, [new OptimizeGroup("consolos", [.. brackets.Select(b => b.Id)])], maxAnalyses: 3,
            cancellationToken: TestContext.Current.CancellationToken).Groups);
        Assert.True(swap.Ok, swap.Reason);
        output.WriteLine(swap.After);
        Assert.True(ProfileCatalogs.FindAll(swap.After).First(p => p.Designation == swap.After).Dimensions["bf"] >= 124);
        // Vertical de cada caso: (1 + 0,10)·2·(55 + 20) = 165 kN, só nas vigas de rolamento.
        var ids = runways.Select(r => r.Id).ToHashSet();
        Assert.All(cases, c =>
        {
            var loads = c.Loads.OfType<MemberPointLoad>().ToList();
            Assert.All(loads, l => Assert.Contains(l.Member.Id, ids));
            Assert.Equal(-165, loads.Where(l => l.Direction == LoadDirection.GlobalZ).Sum(l => l.Value), 6);
        });
    }

    /// <summary>
    /// O regime da ponte escolhe a flecha limite da viga de rolamento (ABNT NBR 8800:2024, Anexo B, Tabela B.1): L/750 nos
    /// regimes leve e moderado, L/1000 no pesado e L/1250 no severo; horizontal L/500, L/750 no severo. Antes o gerador
    /// gravava sempre L/750 e L/500, contra a segurança nos regimes pesado e severo.
    /// </summary>
    [Theory]
    [InlineData(GeneratorEdits.CraneDuty.Light, 750, "500")]
    [InlineData(GeneratorEdits.CraneDuty.Moderate, 750, "500")]
    [InlineData(GeneratorEdits.CraneDuty.Heavy, 1000, "500")]
    [InlineData(GeneratorEdits.CraneDuty.Severe, 1250, "750")]
    public void Regime_da_ponte_da_a_flecha_da_viga_de_rolamento(GeneratorEdits.CraneDuty duty, double vertical, string horizontal)
    {
        var (v, h) = GeneratorEdits.ShedCrane.Limits(duty);
        var doc = ShedSweepTests.Shed(20, 6, 4, 8, 0.10, 0.5, crane: Crane() with { DeflectionRatio = v, HorizontalRatio = h });
        var criterion = doc.DesignCriteria.Single(c => c.Name == "Galpão · vigas de rolamento");
        Assert.Equal(vertical, criterion.Design.Deflection!.Total!.Ratio!.Value, 9);
        Assert.Equal(horizontal, criterion.Options!["deflection.horizontalRatio"]);
    }

    /// <summary>O regime da ponte do <c>gerar_galpao</c> segue a mesma Tabela B.1 da NBR 8800:2024; regime desconhecido é recusado.</summary>
    [Fact]
    public void Assistente_passa_o_regime_da_ponte()
    {
        var beam = ShedSweepTests.S("W 360 x 44,6");
        var ponte = new Reacao.Editor.Assistant.PonteRolante(6, beam.Name, 2.5, 55, 20, 100, 15, Regime: "Severo");
        var crane = ponte.ToCrane(beam);
        Assert.Equal((1250.0, 750.0), (crane.DeflectionRatio, crane.HorizontalRatio));
        Assert.Equal(750, new Reacao.Editor.Assistant.PonteRolante(6, beam.Name, 2.5, 55, 20, 100, 15).ToCrane(beam).DeflectionRatio);
        Assert.Throws<Reacao.Editor.Assistant.ProposalException>(() => (ponte with { Regime = "extremo" }).ToCrane(beam));
    }

    [Fact]
    public void Longarina_do_oitao_na_altura_do_consolo_nasce_na_ponta_dele()
    {
        // Achado da frente de testes: com longarina do oitão na altura do consolo, as duas se sobrepunham e a análise
        // acusava nó sobre barra. Pé-direito 8 m com 4 trechos: longarinas a 2, 4 e 6 m; consolo a 6 m.
        var doc = ShedSweepTests.Shed(20, 6, 4, 8, 0.10, 0.5, crane: Crane() with { Step = 6.0 });
        var issues = Reacao.Core.Validation.ModelValidator.Validate(ModelBridge.ToModel(doc));
        Assert.DoesNotContain(issues, i => i.ToString().Contains("NO_SOBRE_BARRA", StringComparison.Ordinal));

        var lines = GeneratorEdits.ShedLines(new Vec3(0, 0, 0), 20, [6, 6], 8, 9, 3, girtSpaces: 4, gableEnds: true, craneHeight: 6, craneOffset: 0.5);
        var atBracket = lines.Where(l => l.Girt && Math.Abs(l.Start.Z - 6) < 1e-9 && Math.Abs(l.Start.Y - l.End.Y) < 1e-9).ToList();
        Assert.NotEmpty(atBracket);
        Assert.Equal(0.5, atBracket.Min(l => Math.Min(l.Start.X, l.End.X)), 9);
        Assert.Equal(19.5, atBracket.Max(l => Math.Max(l.Start.X, l.End.X)), 9);
    }

    [Fact]
    public void Sem_passo_a_ponte_fica_so_nas_posicoes_criticas()
    {
        // Pedido da frente de testes: o passo de 1 m dava 116 posições e, com vento, as combinações da NBR 8681 passavam do
        // limite. Sem passo: apoios a 0, 6, 12, 18 e 24 m, rodas a 0 e 2,5 m, curso 21,5 m. Roda 1 cm ao lado do apoio
        // (cortante e reação máximas): 0,01, 3,49, 6,01, 9,49, 12,01, 15,49, 18,01 e 21,49; momento máximo em cada vão (meio − 0,625 e meio − 1,875): 1,125, 2,375, 7,125, 8,375,
        // 13,125, 14,375, 19,125 e 20,375. São 16 posições, com dois lados do trole e dois sentidos: 64 casos.
        var doc = ShedSweepTests.Shed(20, 6, 4, 8, 0.10, 0.5, crane: Crane() with { Step = null });
        var group = Assert.Single(doc.LoadGroups, g => g.Name == "Ponte");
        Assert.Equal(64, group.CaseKeys.Length);
        Assert.Contains(doc.LoadCases, c => c.Name.StartsWith("Ponte x = 2,375 m", StringComparison.Ordinal) || c.Name.StartsWith("Ponte x = 2.375 m", StringComparison.Ordinal));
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

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Galpao_com_ponte_rolante_otimizado_atende(bool horizontalApart)
    {
        // Base engastada, a usual em galpão com ponte: com base rotulada o deslocamento do topo pela ponte governa os pilares.
        var doc = ShedSweepTests.Shed(20, 6, 4, 8, 0.10, 0.5, crane: Crane(), baseSupport: SupportType.Fixed);
        // Sem a flecha horizontal separada (modelo do usuário), a total soma a horizontal da força transversal: a troca
        // precisa escalá-la pelo I_z, senão a viga de rolamento estreita parece atender e a troca vai e volta (achado da IA).
        if (!horizontalApart)
            doc = doc with { DesignCriteria = [.. doc.DesignCriteria.Select(c => c with { Options = null })] };
        int Key(string name) => doc.LoadCases.First(c => c.Name == name).Key;
        var (g, q) = (Key("G"), Key("Q"));
        // ELU com a ponte como principal (γ = 1,5, NBR 8681) e a sobrecarga de cobertura secundária (ψ0 = 0,8); ELS rara.
        foreach (var p in doc.LoadGroups.Single(x => x.Name == "Ponte").CaseKeys)
        {
            var name = doc.LoadCases.First(c => c.Key == p).Name;
            doc = PropertyEdits.AddCombination($"ELU — 1,25 G + 1,5 {name} + 1,2 Q", [new(g, 1.25), new(p, 1.5), new(q, 1.2)]).Apply(doc);
            doc = PropertyEdits.AddCombination($"ELS — G + {name}", [new(g, 1.0), new(p, 1.0)]).Apply(doc);
        }

        var r = new ShedSweepTests(output).Optimized(doc, 20 * 24, 60);
        // Escalada só pelo I_y, a viga de rolamento ia a W 610 x 92,0; com a horizontal pelo I_z fica abaixo disso (W 530 x 82,0
        // com a deformação por cortante da alma na flecha, 26/12).
        var runway = r.Groups.Single(x => x.Name.Contains("rolamento", StringComparison.Ordinal));
        Assert.True(runway.Section!.Area * 7850 < 88, $"{runway.After}");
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
