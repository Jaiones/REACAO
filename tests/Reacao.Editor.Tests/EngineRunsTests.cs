using Reacao.Core.Diagnostics;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Reacao.OpenSees;
using Reacao.Solver;
using Xunit;

namespace Reacao.Editor.Tests;

// Modos OpenSees e Comparação pela tela (issue #46). Sem cálculo novo: os números vêm dos motores; aqui se confere o
// caminho até a tela. O dublê do OpenSees devolve os resultados do próprio Reação (ReacaoEngine) com o nome do outro
// motor, então o modo OpenSees tem de reproduzir o modo Reação. O último teste usa o OpenSeesPy de verdade e é pulado
// sem ele.

public class EngineRunsTests
{
    private static readonly EngineInfo FakeOpenSees = new(EngineInfo.OpenSeesName, "3.8.0", "dublê");

    private static ModelDocument Frame()
    {
        var m = SampleModels.Frame();
        var g = m.LoadCases[0];
        var q = new LoadCase("Q");
        q.Add(new MemberUniformLoad(m.GetMember(2), LoadDirection.GlobalZ, -5));
        m.AddLoadCase(q);
        m.AddCombination("ELU 1", (g, 1.4), (q, 1.5));
        m.AddCombination("ELU 2", (g, 1.0), (q, 1.5));
        return ModelBridge.FromModel(m);
    }

    /// <summary>Dublê: resolve no Reação e devolve como se fosse o OpenSees, com os deslocamentos multiplicados.</summary>
    private static OpenSeesRun Fake(double displacementFactor = 1.0) => (model, analyses, _) =>
    {
        var own = ReacaoEngine.Run(model, analyses);
        var statics = own.Statics.Select(s => s with
        {
            Displacements = s.Displacements.ToDictionary(kv => kv.Key, kv => kv.Value with
            {
                Ux = kv.Value.Ux * displacementFactor,
                Uz = kv.Value.Uz * displacementFactor,
            }),
        }).ToArray();
        var export = new ExportResult("# script", [], [], analyses);
        return Task.FromResult(new BridgeRun(export, null, own with { Engine = FakeOpenSees, Statics = statics }));
    };

    [Fact]
    public async Task OpenSees_mode_gives_the_same_states_and_results_as_the_reacao_mode()
    {
        var doc = Frame();
        var reacao = AnalysisRunner.Run(doc, 1, TestContext.Current.CancellationToken);
        var opensees = await EngineRunner.RunOpenSeesAsync(doc, 1, Fake(), cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(EngineInfo.OpenSeesName, opensees.Engine.Name);
        Assert.Equal(EngineInfo.ReacaoName, reacao.Engine.Name);
        Assert.Equal(reacao.States.Select(s => (s.Name, s.Kind)), opensees.States.Select(s => (s.Name, s.Kind)));
        Assert.Contains(opensees.States, s => s.IsEnvelope);

        foreach (var name in new[] { "G", "ELU 1" })
        {
            var a = reacao.States.Single(s => s.Name == name).State!;
            var b = opensees.States.Single(s => s.Name == name).State!;
            Assert.Equal(a.Displacement(3).Uz, b.Displacement(3).Uz, 12);
            Assert.Equal(a.Reaction(1).Fz, b.Reaction(1).Fz, 9);
            // Diagrama dentro da barra: sai das cargas e dos esforços de extremidade (AnalysisResult.FromEngine).
            Assert.Equal(a.InternalForcesAt(2, 2.5).Mz, b.InternalForcesAt(2, 2.5).Mz, 9);
            Assert.Equal(a.InternalForcesAt(2, 2.5).My, b.InternalForcesAt(2, 2.5).My, 9);
        }
    }

    [Fact]
    public async Task Blocked_model_shows_what_has_no_equivalent_and_points_to_the_elements()
    {
        var blocking = BridgeDiagnostics.Create(BridgeDiagnostics.NoEquivalent, ("recurso", "barra de seção variável"),
            ("motivo", "o OpenSees não tem elemento equivalente"), EntityRef.Member(2));
        OpenSeesRun run = (_, analyses, _) => Task.FromResult(new BridgeRun(
            new ExportResult(null, [BridgeDiagnostics.Create(BridgeDiagnostics.ModeBlocked, ("quantidade", 1)), blocking], [], analyses),
            null, EngineResults.Failed(FakeOpenSees)));

        var set = await EngineRunner.RunOpenSeesAsync(Frame(), 1, run, cancellationToken: TestContext.Current.CancellationToken);
        Assert.False(set.HasResults);
        Assert.True(set.HasErrors);
        var m = set.Messages.Single(x => x.Code == BridgeDiagnostics.NoEquivalent);
        Assert.Equal(MessageSeverity.Error, m.Severity);
        Assert.Equal([EntityRef.Member(2)], m.Entities);
        Assert.Contains("barra de seção variável", m.Text);
        // Em inglês, pela tabela da ponte.
        Assert.StartsWith("No OpenSees equivalent", EngineRunner.ToMessage(blocking, "en").Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Invalid_model_does_not_call_the_other_engine()
    {
        var empty = ModelDocument.Empty();
        var called = false;
        OpenSeesRun run = (_, _, _) =>
        {
            called = true;
            throw new InvalidOperationException();
        };
        var set = await EngineRunner.RunOpenSeesAsync(empty, 1, run, cancellationToken: TestContext.Current.CancellationToken);
        Assert.False(called);
        Assert.True(set.HasErrors);
    }

    [Fact]
    public async Task Comparison_reports_agreement_and_tolerance_can_change_without_running_again()
    {
        var same = await EngineRunner.CompareAsync(Frame(), 1, Fake(), cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(same.Report!.Agrees);
        Assert.True(same.Reacao.HasResults);
        Assert.Equal(EngineInfo.ReacaoName, same.Report.Reference.Name);
        Assert.Equal(EngineInfo.OpenSeesName, same.Report.Other.Name);
        // Com o modelo e as análises passados ao comparador (6.7), os diagramas ao longo das barras entram no quadro.
        Assert.Contains(same.Report.Summaries, s => s.Quantity == ComparedQuantity.DiagramMoment && s.Count > 0 && s.Agrees);
        Assert.Contains(same.Report.Summaries, s => s.Quantity == ComparedQuantity.DiagramForce && s.Count > 0);

        // 1 % nos deslocamentos: fora da tolerância padrão (10⁻⁶ da escala), dentro de 2 %.
        var off = await EngineRunner.CompareAsync(Frame(), 1, Fake(1.01), cancellationToken: TestContext.Current.CancellationToken);
        Assert.False(off.Report!.Agrees);
        var translation = off.Report.Summaries.Where(s => s.Quantity == ComparedQuantity.Translation).ToList();
        Assert.All(translation, s => Assert.True(s.OutOfTolerance > 0));
        Assert.Contains(off.Messages, m => m.Code == BridgeDiagnostics.OutOfTolerance && m.Severity == MessageSeverity.Warning);
        Assert.NotNull(off.Report.LargestDeviations[0].Entity);

        var relaxed = off.Recompare(new ComparisonOptions { Tolerances = new Dictionary<ComparedQuantity, double> { [ComparedQuantity.Translation] = 0.02 } });
        Assert.True(relaxed!.Summaries.Where(s => s.Quantity == ComparedQuantity.Translation).All(s => s.Agrees));
        Assert.Same(relaxed, off.Report);
    }

    [Fact]
    public async Task Comparison_of_a_blocked_model_keeps_the_reacao_results()
    {
        OpenSeesRun run = (_, analyses, _) => Task.FromResult(new BridgeRun(
            new ExportResult(null, [BridgeDiagnostics.Create(BridgeDiagnostics.ModeBlocked, ("quantidade", 1))], [], analyses),
            null, EngineResults.Failed(FakeOpenSees, BridgeDiagnostics.Create(BridgeDiagnostics.ModeBlocked, ("quantidade", 1)))));
        var c = await EngineRunner.CompareAsync(Frame(), 1, run, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(c.Blocked);
        Assert.True(c.Reacao.HasResults);
        Assert.True(c.Report!.IsEmpty);
        Assert.Contains(c.Messages, m => m.Code == BridgeDiagnostics.ModeBlocked);
    }

    [Fact]
    [Trait("Category", "OpenSees")]
    public async Task Real_opensees_reproduces_the_frame()
    {
        var token = TestContext.Current.CancellationToken;
        var located = await OpenSeesLocator.LocateAsync(cancellationToken: token);
        var required = Environment.GetEnvironmentVariable("REACAO_OPENSEES_OBRIGATORIO") is "1" or "true";
        Assert.SkipWhen(!located.IsUsable && !required, "OpenSeesPy não instalado nesta máquina.");
        var installation = located.Installation!;
        OpenSeesRun run = (model, analyses, ct) => OpenSeesBridge.RunAsync(model, analyses, installation, cancellationToken: ct);

        var c = await EngineRunner.CompareAsync(Frame(), 1, run, cancellationToken: token);
        Assert.False(c.Blocked);
        Assert.True(c.Report!.Agrees, string.Join(" | ", c.Report.Diagnostics.Select(d => d.Message)));
        var set = await EngineRunner.RunOpenSeesAsync(Frame(), 1, run, cancellationToken: token);
        Assert.Equal(EngineInfo.OpenSeesName, set.Engine.Name);
        Assert.Equal(c.Reacao.States.Count, set.States.Count);
    }
}
