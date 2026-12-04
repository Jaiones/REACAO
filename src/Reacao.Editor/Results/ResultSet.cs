using Reacao.Core.Diagnostics;
using Reacao.Core.Model;
using Reacao.Core.Validation;
using Reacao.Editor.Document;
using Reacao.OpenSees;
using Reacao.Solver;

namespace Reacao.Editor.Results;

/// <summary>De onde vem um estado de resultados.</summary>
public enum ResultKind
{
    Case,
    Combination,
    Envelope,
}

/// <summary>Um estado mostrado na tela: um caso, uma combinação ou a envoltória das combinações.</summary>
public sealed record ResultState(string Name, ResultKind Kind, IResultState? State, ResultEnvelope? Envelope = null)
{
    public bool IsEnvelope => Kind == ResultKind.Envelope;
}

public enum MessageSeverity
{
    Error,
    Warning,
    Note,

    /// <summary>Verificação que passou (lista da varredura do Verificar, ADR 0027).</summary>
    Ok,
}

/// <summary>Mensagem da verificação ou do cálculo, com os elementos a que se refere (para selecionar na tela).</summary>
public sealed record ResultMessage(MessageSeverity Severity, string Code, string Text, IReadOnlyList<EntityRef> Entities);

/// <summary>Andamento do cálculo: estados prontos, total e o nome do que está sendo resolvido.</summary>
public readonly record struct AnalysisProgress(int Done, int Total, string Current);

/// <summary>
/// Resultados de um cálculo (roteiro v0.2, item 7): os estados (casos, combinações e envoltória) e as mensagens.
/// Guarda a versão do documento calculado, para a tela saber quando ficaram desatualizados.
/// </summary>
public sealed class ResultSet
{
    public ResultSet(long version, StructuralModel? model, IReadOnlyList<ResultState> states, IReadOnlyList<ResultMessage> messages,
        EngineInfo? engine = null)
    {
        Version = version;
        Model = model;
        States = states;
        Messages = messages;
        Engine = engine ?? EngineInfo.Reacao;
    }

    /// <summary>Motor que gerou os números (nome e versão), para a tela dizer de onde vêm (ADR 0017, item 5).</summary>
    public EngineInfo Engine { get; }

    public static ResultSet Empty { get; } = new(-1, null, [], []);

    public long Version { get; }

    /// <summary>Modelo do núcleo usado no cálculo (os números dos elementos são os do documento).</summary>
    public StructuralModel? Model { get; }

    public IReadOnlyList<ResultState> States { get; }

    public IReadOnlyList<ResultMessage> Messages { get; }

    public bool HasErrors => Messages.Any(m => m.Severity == MessageSeverity.Error);

    public bool HasResults => States.Count > 0;
}

/// <summary>
/// Verificação e cálculo linear do documento: confere o modelo (ModelValidator), resolve cada caso
/// (LinearStaticAnalysis), as combinações por superposição (CombinationAnalysis) e monta a envoltória das combinações
/// (ResultEnvelope). Os erros do motor viram mensagens com os elementos envolvidos, em vez de exceções.
/// </summary>
public static class AnalysisRunner
{
    /// <summary>Só a verificação do modelo, sem calcular.</summary>
    public static IReadOnlyList<ResultMessage> Verify(ModelDocument document)
    {
        StructuralModel model;
        try
        {
            model = ModelBridge.ToModel(document);
        }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException)
        {
            return [new ResultMessage(MessageSeverity.Error, "DOCUMENTO", e.Message, [])];
        }

        var issues = ModelValidator.Validate(model);
        return issues.Count == 0 ? [] : issues.Select(ToMessage).ToList();
    }

    /// <summary>
    /// Passo comum aos motores: monta o modelo do núcleo e confere. Devolve o modelo (nulo se o documento não converte)
    /// e as mensagens; com erro nas mensagens ou sem casos, não há o que calcular.
    /// </summary>
    public static (StructuralModel? Model, List<ResultMessage> Messages, bool CanRun) Prepare(ModelDocument document)
    {
        StructuralModel model;
        try
        {
            model = ModelBridge.ToModel(document);
        }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException)
        {
            return (null, [new ResultMessage(MessageSeverity.Error, "DOCUMENTO", e.Message, [])], false);
        }

        var messages = ModelValidator.Validate(model).Select(ToMessage).ToList();
        if (messages.Any(m => m.Severity == MessageSeverity.Error))
            return (model, messages, false);
        if (model.LoadCases.Count == 0)
        {
            messages.Add(new ResultMessage(MessageSeverity.Error, "SEM_CASOS", "", []));
            return (model, messages, false);
        }

        // Formato 7: panos de carga, disposição considerada no cálculo e placas-objeto viram entrada do solver no
        // modelo de análise do núcleo (ADR 0050); o modelo do usuário não muda (ADR 0031).
        if (Reacao.Core.Preprocessing.AnalysisModel.IsNeeded(model))
        {
            Reacao.Core.Preprocessing.AnalysisModel analysis;
            try
            {
                analysis = Reacao.Core.Preprocessing.AnalysisModel.Build(model);
            }
            catch (Exception e) when (e is InvalidOperationException or ArgumentException)
            {
                messages.Add(new ResultMessage(MessageSeverity.Error, "MODELO_DE_ANALISE", e.Message, []));
                return (model, messages, false);
            }

            messages.AddRange(analysis.Notes.Select(n => new ResultMessage(MessageSeverity.Note, "MODELO_DE_ANALISE", n, [])));
            // shortcut: barra dividida pela malha de uma placa-objeto mostra só o primeiro trecho; mapear os trechos (MemberPieces) quando a tela criar placas-objeto.
            if (analysis.MemberPieces.Count > 0)
                messages.Add(new ResultMessage(MessageSeverity.Warning, "BARRAS_DIVIDIDAS_NA_ANALISE",
                    $"{analysis.MemberPieces.Count} barra(s) foram divididas pela malha das placas só no cálculo: os resultados delas na tela são do primeiro trecho.",
                    analysis.MemberPieces.Keys.Select(EntityRef.Member).ToList()));
            return (analysis.Model, messages, true);
        }

        return (model, messages, true);
    }

    public static ResultSet Run(ModelDocument document, long version, CancellationToken cancel = default, IProgress<AnalysisProgress>? progress = null)
    {
        var (prepared, messages, canRun) = Prepare(document);
        if (!canRun)
            return new ResultSet(version, prepared, [], messages);
        var model = prepared!;

        var states = new List<ResultState>();
        var total = model.LoadCases.Count + model.Combinations.Count;
        var done = 0;
        foreach (var lc in model.LoadCases)
        {
            cancel.ThrowIfCancellationRequested();
            progress?.Report(new AnalysisProgress(done, total, lc.Name));
            try
            {
                var r = LinearStaticAnalysis.Run(model, lc);
                states.Add(new ResultState(lc.Name, ResultKind.Case, r));
                messages.AddRange(r.Diagnostics.Select(d => FromDiagnostic(MessageSeverity.Note, d, lc.Name)));
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                messages.Add(FromException(e, lc.Name));
            }

            done++;
        }

        // Combinações só quando todos os casos foram resolvidos (a superposição precisa de todos).
        var combined = new List<CombinedResult>();
        if (states.Count == model.LoadCases.Count)
        {
            foreach (var c in model.Combinations)
            {
                cancel.ThrowIfCancellationRequested();
                progress?.Report(new AnalysisProgress(done, total, c.Name));
                try
                {
                    var r = CombinationAnalysis.Run(model, c);
                    combined.Add(r);
                    states.Add(new ResultState(c.Name, ResultKind.Combination, r));
                    messages.AddRange(r.Diagnostics.Select(d => FromDiagnostic(MessageSeverity.Warning, d, c.Name)));
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    messages.Add(FromException(e, c.Name));
                }

                done++;
            }
        }

        if (combined.Count > 1)
            states.Add(new ResultState("", ResultKind.Envelope, null, new ResultEnvelope(combined)));
        progress?.Report(new AnalysisProgress(total, total, ""));
        return new ResultSet(version, model, states, messages);
    }

    private static ResultMessage ToMessage(ModelIssue i) => new(
        i.Severity == IssueSeverity.Error ? MessageSeverity.Error : MessageSeverity.Warning,
        i.Diagnostic.Code, i.Message, i.Diagnostic.Entities);

    internal static ResultMessage FromDiagnostic(MessageSeverity severity, Diagnostic d, string state) =>
        new(severity, d.Code, $"{state}: {d.Message}", d.Entities);

    internal static ResultMessage FromException(Exception e, string state)
    {
        var d = e.GetDiagnostic();
        return new ResultMessage(MessageSeverity.Error, d.Code, $"{state}: {d.Message}", d.Entities);
    }
}
