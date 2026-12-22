using Reacao.Core.Diagnostics;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.OpenSees;
using Reacao.Solver;

namespace Reacao.Editor.Results;

/// <summary>
/// Roda o modelo no OpenSees: a ponte de verdade (<see cref="OpenSeesBridge.RunAsync"/>) com a instalação localizada,
/// ou um dublê nos testes.
/// </summary>
public delegate Task<BridgeRun> OpenSeesRun(StructuralModel model, IReadOnlyList<EngineAnalysis> analyses, CancellationToken cancellationToken);

/// <summary>
/// Cálculo pelos modos OpenSees e Comparação (issue #46). Usa a mesma verificação do modo Reação
/// (<see cref="AnalysisRunner.Prepare"/>) e devolve um <see cref="ResultSet"/> comum: os resultados do OpenSees entram
/// pelo <see cref="AnalysisResult.FromEngine"/>, então deformada, reações, diagramas, sondas e extremos funcionam igual.
/// </summary>
public static class EngineRunner
{
    /// <summary>
    /// Análises pedidas aos motores: cada caso e cada combinação como análise estática linear. A combinação vai como um
    /// caso com as cargas somadas (<see cref="LoadCase.FromCombination"/>), que em análise linear dá o mesmo que a
    /// superposição do modo Reação.
    /// </summary>
    public static IReadOnlyList<EngineAnalysis> StaticAnalyses(StructuralModel model) =>
        model.LoadCases.Select(c => (EngineAnalysis)new StaticAnalysis(c))
            .Concat(model.Combinations.Select(c => new StaticAnalysis(LoadCase.FromCombination(c))))
            .ToList();

    /// <summary>Modo OpenSees: verifica, roda pela ponte e monta os resultados. Recurso sem equivalente bloqueia, com a lista.</summary>
    public static async Task<ResultSet> RunOpenSeesAsync(ModelDocument document, long version, OpenSeesRun run, string language = "pt",
        CancellationToken cancellationToken = default)
    {
        var (model, messages, canRun) = AnalysisRunner.Prepare(document);
        if (!canRun)
            return new ResultSet(version, model, [], messages);
        var bridge = await run(model!, StaticAnalyses(model!), cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        return FromEngine(version, model!, bridge, messages, language);
    }

    /// <summary>Resultados de uma execução da ponte no formato da tela.</summary>
    public static ResultSet FromEngine(long version, StructuralModel model, BridgeRun bridge, List<ResultMessage> messages, string language = "pt")
    {
        var engine = bridge.Results.Engine;
        if (!bridge.Export.Supported)
        {
            messages.AddRange(bridge.Export.Blocking.Select(d => ToMessage(d, language)));
            return new ResultSet(version, model, [], messages, engine);
        }

        messages.AddRange(bridge.Results.Diagnostics.Select(d => ToMessage(d, language)));
        var byName = bridge.Results.Statics.ToDictionary(s => s.Analysis, StringComparer.Ordinal);
        var states = new List<ResultState>();
        foreach (var lc in model.LoadCases)
            Add(lc, lc.Name, ResultKind.Case);

        var combined = new List<(string Name, IResultState State)>();
        foreach (var c in model.Combinations)
        {
            if (Add(LoadCase.FromCombination(c), c.Name, ResultKind.Combination) is { } r)
                combined.Add((c.Name, r));
        }

        if (combined.Count > 1)
            states.Add(new ResultState("", ResultKind.Envelope, null, new ResultEnvelope(combined)));
        return new ResultSet(version, model, states, messages, engine);

        AnalysisResult? Add(LoadCase loadCase, string name, ResultKind kind)
        {
            // Caso que o OpenSees não concluiu: o motivo já está nos diagnósticos dele.
            if (!byName.TryGetValue(name, out var s))
                return null;
            try
            {
                var r = AnalysisResult.FromEngine(model, loadCase, s.Displacements, s.Reactions, s.EndForces);
                states.Add(new ResultState(name, kind, r));
                return r;
            }
            catch (Exception e) when (e is ArgumentException or NotSupportedException or InvalidOperationException)
            {
                messages.Add(new ResultMessage(MessageSeverity.Error, BridgeDiagnostics.ResultInvalid, $"{name}: {e.Message}", []));
                return null;
            }
        }
    }

    /// <summary>
    /// Modo Comparação: os resultados do Reação para as vistas (com casos, combinações e envoltória, como no modo
    /// Reação), o mesmo pedido nos dois motores e a comparação, com o Reação como referência.
    /// </summary>
    public static async Task<EngineComparison> CompareAsync(ModelDocument document, long version, OpenSeesRun run, string language = "pt",
        ComparisonOptions? options = null, CancellationToken cancellationToken = default)
    {
        var reacao = AnalysisRunner.Run(document, version, cancellationToken);
        var (model, _, canRun) = AnalysisRunner.Prepare(document);
        if (!canRun || !reacao.HasResults)
            return new EngineComparison(reacao, null, null, [], language);
        var analyses = StaticAnalyses(model!);
        var own = ReacaoEngine.Run(model!, analyses);
        var bridge = await run(model!, analyses, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        var comparison = new EngineComparison(reacao, own, bridge, FormulationCatalog.Applicable(model!, analyses), language)
        {
            Model = model, Analyses = analyses,
        };
        comparison.Recompare(options ?? new ComparisonOptions());
        return comparison;
    }

    /// <summary>Gravidade da mensagem pelo código da ponte: o que impede o resultado é erro; avisos de conferência, aviso.</summary>
    public static MessageSeverity SeverityOf(string code) => code switch
    {
        BridgeDiagnostics.ModeBlocked or BridgeDiagnostics.NoEquivalent or BridgeDiagnostics.PythonNotFound or BridgeDiagnostics.NotInstalled
            or BridgeDiagnostics.ImportFailed or BridgeDiagnostics.ExecutableNotFound
            or BridgeDiagnostics.Timeout or BridgeDiagnostics.Canceled or BridgeDiagnostics.ProcessFailed or BridgeDiagnostics.ResultMissing
            or BridgeDiagnostics.ResultInvalid or BridgeDiagnostics.AnalysisFailed or BridgeDiagnostics.InstallFailed
            or BridgeDiagnostics.TermsNotAccepted => MessageSeverity.Error,
        BridgeDiagnostics.ProcessMessages or BridgeDiagnostics.VersionChanged or BridgeDiagnostics.OldVersion or BridgeDiagnostics.OutOfTolerance
            or BridgeDiagnostics.NotCompared or BridgeDiagnostics.RepeatedModes or BridgeDiagnostics.RotationsLocked
            or BridgeDiagnostics.PlaneAsSpace or BridgeDiagnostics.InclinedSupportPenalty or BridgeDiagnostics.EndLinkPenalty or BridgeDiagnostics.ReducedPrecision
            or BridgeDiagnostics.NewerVersion or BridgeDiagnostics.PyPiUnavailable => MessageSeverity.Warning,
        _ => MessageSeverity.Note,
    };

    /// <summary>Mensagem da tela para um diagnóstico da ponte ou do motor, no idioma pedido.</summary>
    public static ResultMessage ToMessage(Diagnostic d, string language = "pt") =>
        new(SeverityOf(d.Code), d.Code, BridgeDiagnostics.Text(d, language), d.Entities);
}

/// <summary>
/// Uma comparação feita: os resultados do Reação para as vistas, os dois motores no mesmo pedido e o relatório. A
/// tolerância pode mudar sem rodar de novo (<see cref="Recompare"/>).
/// </summary>
public sealed class EngineComparison(
    ResultSet reacao,
    EngineResults? reacaoResults,
    BridgeRun? openSees,
    IReadOnlyList<FormulationDifference> explanations,
    string language)
{
    /// <summary>Resultados do Reação, mostrados nas vistas (o Reação é a referência).</summary>
    public ResultSet Reacao { get; } = reacao;

    public EngineResults? ReacaoResults { get; } = reacaoResults;

    public BridgeRun? OpenSees { get; } = openSees;

    public IReadOnlyList<FormulationDifference> Explanations { get; } = explanations;

    /// <summary>Modelo e análises comparados: com eles o comparador inclui os diagramas ao longo das barras.</summary>
    public StructuralModel? Model { get; init; }

    public IReadOnlyList<EngineAnalysis>? Analyses { get; init; }

    /// <summary>Relatório com as opções em uso; nulo quando a comparação não chegou a rodar.</summary>
    public ComparisonReport? Report { get; private set; }

    /// <summary>O OpenSees foi bloqueado por recurso sem equivalente.</summary>
    public bool Blocked => OpenSees is { Export.Supported: false };

    /// <summary>
    /// Mensagens da comparação para o painel: as da verificação e do Reação, o bloqueio ou os diagnósticos do OpenSees e
    /// os da comparação.
    /// </summary>
    public IReadOnlyList<ResultMessage> Messages
    {
        get
        {
            var list = new List<ResultMessage>(Reacao.Messages);
            // O relatório já junta os diagnósticos dos dois motores; os do Reação já vieram do cálculo das vistas.
            IEnumerable<Diagnostic> other = Report?.Diagnostics.Where(d => !(ReacaoResults?.Diagnostics.Contains(d) ?? false))
                                            ?? (OpenSees is { } b ? b.Export.Supported ? b.Results.Diagnostics : b.Export.Blocking : []);
            list.AddRange(other.Select(d => EngineRunner.ToMessage(d, language)));
            return list;
        }
    }

    /// <summary>Compara de novo com outras tolerâncias, sem rodar os motores.</summary>
    public ComparisonReport? Recompare(ComparisonOptions options)
    {
        if (ReacaoResults is null || OpenSees is null)
            return null;
        Report = EngineComparer.Compare(ReacaoResults, OpenSees.Results, options, Explanations, Model, Analyses);
        return Report;
    }
}
