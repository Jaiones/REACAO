using Reacao.Core.Diagnostics;
using Reacao.Core.Model;
using Reacao.OpenSees;
using Reacao.Solver;
using Xunit;

namespace Reacao.OpenSees.Tests;

/// <summary>Comparador, leitor, catálogo e dados da verificação cruzada, com resultados montados à mão.</summary>
public class ComparerTests
{
    private static readonly EngineInfo OpenSees = new(EngineInfo.OpenSeesName, "3.8.0", "OpenSeesPy 3.8.0.0, Python 3.12.3");

    private static EngineResults Static(EngineInfo engine, double ux, double fz, double myJ, int extraNode = 0)
    {
        var displacements = new Dictionary<int, NodeDisplacement> { [1] = new(1, 0, 0, 0, 0, 0, 0), [2] = new(2, ux, 0, -0.5 * ux, 0, 0.001, 0) };
        if (extraNode != 0)
        {
            displacements[extraNode] = new NodeDisplacement(extraNode, 0, 0, 0, 0, 0, 0);
        }

        return new EngineResults(
            engine,
            new[]
            {
                new EngineStaticResult(
                    "PP",
                    displacements,
                    new Dictionary<int, SupportReaction> { [1] = new(1, -10, 0, fz, 0, 25, 0) },
                    new Dictionary<int, MemberEndForces> { [7] = new(7, 5, 0, -fz, 0, -25, 0, -5, 0, fz, 0, myJ, 0) }),
            },
            Array.Empty<EngineModalResult>(),
            Array.Empty<EngineBucklingResult>(),
            Array.Empty<Diagnostic>());
    }

    [Fact]
    public void Diferenca_absoluta_e_relativa_tolerancia_e_maiores_desvios()
    {
        var reference = Static(EngineInfo.Reacao, 0.020, 100, 40);
        var other = Static(OpenSees, 0.021, 100.00001, 40);
        var report = EngineComparer.Compare(reference, other, new ComparisonOptions { RelativeTolerance = 1e-6, LargestCount = 3 });

        Assert.Equal(EngineInfo.Reacao, report.Reference);
        Assert.Equal(OpenSees, report.Other);
        Assert.False(report.Agrees);
        var translation = report.Summaries.Single(s => s.Quantity == ComparedQuantity.Translation);
        Assert.Equal(6, translation.Count);
        Assert.Equal(0.021, translation.Scale, 12);
        Assert.Equal(0.001, translation.MaxAbsoluteDifference, 12);
        Assert.Equal(0.001 / 0.021, translation.MaxRelativeDifference, 12);
        Assert.Equal(2, translation.OutOfTolerance);
        Assert.Equal("nó 2, Ux", translation.Worst!.Location);
        Assert.Equal(0.001 / 0.021, translation.Worst.OwnRelativeDifference, 12);

        // A força de reação difere em 10⁻⁷ da escala: dentro da tolerância de 10⁻⁶.
        var reaction = report.Summaries.Single(s => s.Quantity == ComparedQuantity.ReactionForce);
        Assert.True(reaction.Agrees);
        Assert.InRange(reaction.MaxRelativeDifference, 0.9e-7, 1.1e-7);
        Assert.True(report.Summaries.Single(s => s.Quantity == ComparedQuantity.Rotation).Agrees);

        Assert.Equal(3, report.LargestDeviations.Count);
        Assert.Equal("nó 2, Ux", report.LargestDeviations[0].Location);
        Assert.True(report.LargestDeviations[0].RelativeDifference >= report.LargestDeviations[1].RelativeDifference);
        var warning = Assert.Single(report.Diagnostics, d => d.Code == BridgeDiagnostics.OutOfTolerance);
        Assert.Equal("Deslocamentos", warning["grandeza"]);
        Assert.Equal(2, warning["quantidade"]);

        // Com tolerância própria para os deslocamentos, tudo concorda.
        var loose = EngineComparer.Compare(reference, other, new ComparisonOptions { Tolerances = new Dictionary<ComparedQuantity, double> { [ComparedQuantity.Translation] = 0.1 } });
        Assert.True(loose.Agrees);
    }

    [Fact]
    public void So_compara_o_que_os_dois_resolveram()
    {
        var reference = Static(EngineInfo.Reacao, 0.02, 100, 40, extraNode: 9);
        var other = Static(OpenSees, 0.02, 100, 40);
        var report = EngineComparer.Compare(reference, other);
        Assert.True(report.Agrees);
        var missing = Assert.Single(report.Diagnostics, d => d.Code == BridgeDiagnostics.NotCompared);
        Assert.Contains("nós só num dos motores: 9", (string)missing["motivo"]!);

        var empty = EngineComparer.Compare(reference, EngineResults.Failed(OpenSees, BridgeDiagnostics.Create(BridgeDiagnostics.Timeout, ("segundos", 5.0))));
        Assert.True(empty.IsEmpty);
        Assert.False(empty.Agrees);
        Assert.Contains(empty.Diagnostics, d => d.Code == BridgeDiagnostics.Timeout);
        Assert.Contains(empty.Diagnostics, d => d.Code == BridgeDiagnostics.NotCompared && (string)d["motivo"]! == "só o motor Reação resolveu esta análise");
    }

    [Fact]
    public void Modos_comparados_pelo_MAC_sem_depender_de_sinal_nem_de_normalizacao()
    {
        static Dictionary<int, NodeDisplacement> Shape(double scale, double b) => new()
        {
            [1] = new(1, scale * 1.0, 0, 0, 0, 0, 0),
            [2] = new(2, scale * b, 0, scale * 0.1, 0, 0, 0),
        };

        EngineResults Modal(EngineInfo engine, double scale, double b, double t3) => new(
            engine,
            Array.Empty<EngineStaticResult>(),
            new[]
            {
                new EngineModalResult("Modal", new[]
                {
                    new EngineMode(1, 1.25, Shape(scale, b)),
                    new EngineMode(2, 0.40, Shape(scale, -0.5)),
                    new EngineMode(3, t3, Shape(scale, 3)),
                    new EngineMode(4, 0.1000000001, Shape(scale, 7)),
                }),
            },
            Array.Empty<EngineBucklingResult>(),
            Array.Empty<Diagnostic>());

        var report = EngineComparer.Compare(Modal(EngineInfo.Reacao, 1.0, 2.0, 0.1), Modal(OpenSees, -37.5, 2.0, 0.1), new ComparisonOptions { RelativeTolerance = 1e-9 });
        Assert.True(report.Agrees);
        Assert.Equal(4, report.Summaries.Single(s => s.Quantity == ComparedQuantity.Period).Count);

        // Os modos 3 e 4 têm períodos repetidos: as formas não são comparadas uma a uma, com aviso.
        Assert.Equal(2, report.Summaries.Single(s => s.Quantity == ComparedQuantity.ModeShape).Count);
        var repeated = Assert.Single(report.Diagnostics, d => d.Code == BridgeDiagnostics.RepeatedModes);
        Assert.Equal(new[] { 3, 4 }, (int[])repeated["modos"]!);

        var different = EngineComparer.Compare(Modal(EngineInfo.Reacao, 1.0, 2.0, 0.1), Modal(OpenSees, 1.0, 2.2, 0.1), new ComparisonOptions { RelativeTolerance = 1e-9 });
        Assert.False(different.Agrees);
        Assert.Equal("modo 1 (1 − MAC)", different.Summaries.Single(s => s.Quantity == ComparedQuantity.ModeShape).Worst!.Location);
        Assert.Equal(1.0, EngineComparer.Mac(Shape(1, 2), Shape(-4, 2))!.Value, 14);
        Assert.Null(EngineComparer.Mac(Shape(0, 2), Shape(1, 2)));
    }

    [Fact]
    public void Fatores_de_flambagem_sao_comparados_quando_os_dois_motores_os_trazem()
    {
        EngineResults Buckling(EngineInfo engine, params double[] factors) => new(
            engine, Array.Empty<EngineStaticResult>(), Array.Empty<EngineModalResult>(), new[] { new EngineBucklingResult("G (flambagem)", factors) }, Array.Empty<Diagnostic>());
        var report = EngineComparer.Compare(Buckling(EngineInfo.Reacao, 4.0, 9.0), Buckling(OpenSees, 4.2, 9.0), new ComparisonOptions { RelativeTolerance = 1e-3 });
        var summary = Assert.Single(report.Summaries);
        Assert.Equal(ComparedQuantity.BucklingFactor, summary.Quantity);
        Assert.Equal(1, summary.OutOfTolerance);
        Assert.Equal(0.2 / 9.0, summary.MaxRelativeDifference, 12);
    }

    [Fact]
    public void Leitor_monta_os_resultados_nas_convencoes_do_Reacao()
    {
        var model = StructuralModel.Plane();
        var load = new LoadCase("PP");
        var analyses = new EngineAnalysis[] { new StaticAnalysis(load), new ModalRequest(2), new StaticAnalysis(load, SecondOrder: true) };
        const string json = """
            {"formato": 2, "motor": {"opensees": "3.8.0", "openseespy": "3.8.0.0", "python": "3.12.3"}, "analises": [
              {"indice": 0, "nome": "PP", "tipo": "estatica", "ok": true,
               "nos": {"2": [0.01, 0, -0.02, 0, 0.003, 0]},
               "reacoes": {"1": [-10, 0, 100, 0, 25, 0]},
               "barras": {"7": [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12]}, "avisos": []},
              {"indice": 1, "nome": "Modal", "tipo": "modal", "ok": true, "autovalores": [39.47841760435743, 157.91367041742973],
               "modos": [{"2": [1, 0, 0, 0, 0, 0]}, {"2": [0, 0, 1, 0, 0, 0]}], "avisos": ["solver_completo"]},
              {"indice": 2, "ok": false, "erro": "RuntimeError: analyze devolveu -3"}]}
            """;
        var results = OpenSeesResultReader.Read(json, analyses);
        Assert.Equal(new EngineInfo(EngineInfo.OpenSeesName, "3.8.0", "OpenSeesPy 3.8.0.0, Python 3.12.3"), results.Engine);
        var s = Assert.Single(results.Statics);
        Assert.Equal("PP", s.Analysis);
        Assert.Equal(new NodeDisplacement(2, 0.01, 0, -0.02, 0, 0.003, 0), s.Displacements[2]);
        Assert.Equal(new SupportReaction(1, -10, 0, 100, 0, 25, 0), s.Reactions[1]);
        Assert.Equal(new MemberEndForces(7, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12), s.EndForces[7]);
        var modes = Assert.Single(results.Modals).Modes;
        Assert.Equal(1.0, modes[0].Period, 12);
        Assert.Equal(0.5, modes[1].Period, 12);
        Assert.Equal(1.0, modes[1].Shape[2].Uz);
        Assert.Contains(results.Diagnostics, d => d.Code == BridgeDiagnostics.FullEigenSolver);
        var failed = Assert.Single(results.Diagnostics, d => d.Code == BridgeDiagnostics.AnalysisFailed);
        Assert.Equal("PP (P-Delta)", failed["analise"]);
        Assert.Contains("-3", (string)failed["detalhe"]!);
        _ = model;
    }

    [Theory]
    [InlineData("isto não é JSON")]
    [InlineData("{\"formato\": 99}")]
    [InlineData("{\"formato\": 2, \"motor\": {}, \"analises\": [{\"indice\": 5, \"ok\": true}]}")]
    [InlineData("{\"formato\": 2, \"motor\": {}, \"analises\": [{\"indice\": 0, \"ok\": true, \"nos\": {\"1\": [1, 2]}, \"reacoes\": {}, \"barras\": {}}]}")]
    public void Leitor_recusa_arquivo_invalido_com_diagnostico(string json)
    {
        var results = OpenSeesResultReader.Read(json, new EngineAnalysis[] { new StaticAnalysis(new LoadCase("PP")) });
        Assert.True(results.IsEmpty);
        Assert.Equal(BridgeDiagnostics.ResultInvalid, Assert.Single(results.Diagnostics).Code);
    }

    [Fact]
    public void Leitor_avisa_quando_a_versao_que_rodou_nao_e_a_localizada()
    {
        var located = new OpenSeesInstallation("python3", Array.Empty<string>(), "3.12.3", "3.7.1.2", "3.7.1");
        var results = OpenSeesResultReader.Read("{\"formato\": 2, \"motor\": {\"opensees\": \"3.8.0\"}, \"analises\": []}", Array.Empty<EngineAnalysis>(), located);
        Assert.Equal("3.8.0", results.Engine.Version);
        Assert.Equal(BridgeDiagnostics.VersionChanged, Assert.Single(results.Diagnostics).Code);
    }

    [Theory]
    [InlineData("3.4.0", true)]
    [InlineData("3.8.0", false)]
    [InlineData("3.10.0", false)]
    [InlineData("desconhecida", false)]
    public void Leitor_avisa_versao_anterior_a_validada(string version, bool warns)
    {
        var results = OpenSeesResultReader.Read("{\"formato\": 2, \"motor\": {\"opensees\": \"" + version + "\"}, \"analises\": []}", Array.Empty<EngineAnalysis>());
        Assert.Equal(warns, results.Diagnostics.Any(d => d.Code == BridgeDiagnostics.OldVersion));
    }

    [Fact]
    public void Verificacao_cruzada_leva_versoes_tolerancia_quadro_explicacoes_e_bibliografia()
    {
        var reference = Static(EngineInfo.Reacao, 0.020, 100, 40);
        var other = Static(OpenSees, 0.021, 100, 40);
        var report = EngineComparer.Compare(reference, other, new ComparisonOptions { RelativeTolerance = 1e-6 }, new[] { FormulationCatalog.SecondOrder, FormulationCatalog.Mass });
        var section = CrossCheck.From(report);
        Assert.Equal("verificacao-cruzada", section.Id);
        Assert.Equal(EngineInfo.ReacaoName, section.ReferenceEngine.Name);
        Assert.False(string.IsNullOrWhiteSpace(section.ReferenceEngine.Version));
        Assert.Equal("3.8.0", section.OtherEngine.Version);
        Assert.True(section.Compared);
        Assert.False(section.Agrees);
        Assert.Equal(1e-6, section.DefaultTolerance);
        Assert.Equal(report.Summaries.Count, section.Rows.Count);
        var row = section.Rows.Single(r => r.Quantity == ComparedQuantity.Translation);
        Assert.Equal("opensees.comparacao.translation", row.StepId);
        Assert.Equal("Deslocamentos", row.QuantityName);
        Assert.Equal("nó 2, Ux", row.WorstLocation);
        Assert.Equal(0.020, row.WorstReference);
        Assert.Equal(0.021, row.WorstOther);
        Assert.False(row.Agrees);
        Assert.Equal(2, section.Explanations.Count);
        Assert.Equal("opensees.diferenca.segunda-ordem", section.Explanations[0].StepId);
        Assert.Equal(section.Bibliography.Select(b => b.Id).Distinct().Count(), section.Bibliography.Count);
        Assert.Contains(section.Bibliography, b => b.Id == "cook-1989-13.3");
        Assert.Contains(section.Bibliography, b => b.Id == "cook-1989-14.2");
    }

    /// <summary>
    /// Modo de torção pura: as translações são ruído de arredondamento (10⁻¹⁷) diferente em cada motor; o MAC usa as
    /// rotações e dá 1 para formas iguais. Com translações de verdade, continuam valendo as translações.
    /// </summary>
    [Fact]
    public void MAC_de_modo_de_torcao_usa_as_rotacoes()
    {
        var a = new Dictionary<int, NodeDisplacement>
        {
            [1] = new(1, 1e-17, -2e-17, 3e-18, 0.5, 0, 0),
            [2] = new(2, -4e-17, 1e-17, 0, 1.0, 1e-16, 0),
        };
        var b = new Dictionary<int, NodeDisplacement>
        {
            [1] = new(1, -3e-17, 5e-18, 1e-17, -1.0, 0, 0),
            [2] = new(2, 2e-17, 2e-17, -1e-17, -2.0, 0, 0),
        };
        Assert.Equal(1.0, EngineComparer.Mac(a, b)!.Value, 12);

        var bending = new Dictionary<int, NodeDisplacement> { [1] = new(1, 0, 0, 0.3, 0, 0.1, 0), [2] = new(2, 0, 0, 1.0, 0, 0.2, 0) };
        var other = new Dictionary<int, NodeDisplacement> { [1] = new(1, 0, 0, 1.0, 0, 0.1, 0), [2] = new(2, 0, 0, 0.3, 0, 0.2, 0) };
        Assert.True(EngineComparer.Mac(bending, other) < 0.9);
    }

    /// <summary>
    /// Diagramas ao longo da barra na comparação (roteiro 6.7). Viga biengastada de vão L com carga uniforme q:
    /// M(x) = q·(6·L·x − 6·x² − L²)/12, que dá qL²/24 no meio e −qL²/12 nas pontas (solução fechada, equilíbrio e
    /// compatibilidade da viga biengastada). Com os mesmos esforços nas pontas, os diagramas coincidem; um momento de
    /// ponta diferente aparece em toda a barra.
    /// </summary>
    [Fact]
    public void Diagramas_ao_longo_da_barra_entram_na_comparacao()
    {
        const double L = 6, q = -10;
        var model = new StructuralModel();
        var n1 = model.AddNode(1, 0, 0, 0);
        var n2 = model.AddNode(2, L, 0, 0);
        var beam = model.AddMember(new Member(1, n1, n2, PendingFeaturesBridgeTests.Profile, PendingFeaturesBridgeTests.Steel));
        model.AddSupport(Support.Fixed(n1));
        model.AddSupport(Support.Fixed(n2));
        var load = new LoadCase("q").Add(new MemberDistributedLoad(beam, LoadDirection.GlobalZ, q, q));
        model.AddLoadCase(load);
        var analyses = new EngineAnalysis[] { new StaticAnalysis(load) };
        var reference = ReacaoEngine.Run(model, analyses);

        var same = EngineComparer.Compare(reference, reference with { Engine = OpenSees }, new ComparisonOptions { RelativeTolerance = 1e-9 }, null, model, analyses);
        var moments = same.Summaries.Single(s => s.Quantity == ComparedQuantity.DiagramMoment);
        Assert.True(moments.Agrees);
        Assert.Equal(11 * 3, moments.Count);
        Assert.Equal(Math.Abs(q) * L * L / 12, moments.Scale, 9);
        var middle = same.Items.Single(i => i.Quantity == ComparedQuantity.DiagramMoment && i.Component == "My em x = 3 m");
        Assert.Equal(Math.Abs(q) * L * L / 24, Math.Abs(middle.Reference), 9);
        Assert.Equal("barra 1, My em x = 3 m", middle.Location);

        // Sem o modelo, só as pontas: nada de diagrama.
        Assert.DoesNotContain(EngineComparer.Compare(reference, reference).Summaries, s => s.Quantity == ComparedQuantity.DiagramMoment);

        var s0 = reference.Statics[0];
        var f = s0.EndForces[1];
        var shifted = s0 with { EndForces = new Dictionary<int, MemberEndForces> { [1] = f with { MyI = f.MyI * 1.01 } } };
        var other = reference with { Engine = OpenSees, Statics = new[] { shifted } };
        var differs = EngineComparer.Compare(reference, other, new ComparisonOptions { RelativeTolerance = 1e-6 }, null, model, analyses);
        var diagram = differs.Summaries.Single(s => s.Quantity == ComparedQuantity.DiagramMoment);
        Assert.False(diagram.Agrees);
        Assert.Contains(differs.Diagnostics, d => d.Code == BridgeDiagnostics.OutOfTolerance);
    }
}
