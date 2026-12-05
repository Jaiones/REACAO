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

    /// <summary>
    /// Barras do documento divididas só no cálculo (malha das lajes, ADR 0036): número → trechos do modelo de análise,
    /// com o intervalo em metros ao longo da barra do documento. Vazio quando nenhuma barra foi dividida.
    /// </summary>
    public IReadOnlyDictionary<int, IReadOnlyList<PieceSpan>> Pieces { get; init; } = new Dictionary<int, IReadOnlyList<PieceSpan>>();

    /// <summary>Barra do modelo de análise e posição nela (m) para a posição <paramref name="x"/> (m) da barra do documento.</summary>
    public (int Member, double X) Locate(int memberId, double x)
    {
        if (!Pieces.TryGetValue(memberId, out var spans))
            return (memberId, x);
        var span = spans.FirstOrDefault(p => x <= p.To + 1e-9) ?? spans[^1];
        return (span.Member, Math.Clamp(x - span.From, 0, span.To - span.From));
    }

    /// <summary>Mudanças de carregamento (m) na barra do documento, juntando as dos trechos e as divisas entre eles.</summary>
    public IEnumerable<double> LoadBreakpoints(int memberId)
    {
        IEnumerable<double> Of(int id) => Envelope?.LoadBreakpoints(id) ?? State?.LoadBreakpoints(id) ?? [];
        return Pieces.TryGetValue(memberId, out var spans)
            ? spans.SelectMany(p => Of(p.Member).Select(b => p.From + b).Append(p.From)).Skip(1)
            : Of(memberId);
    }
}

/// <summary>Trecho do modelo de análise de uma barra do documento: o número no cálculo e o intervalo (m) na barra.</summary>
public sealed record PieceSpan(int Member, double From, double To);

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
        var pieces = model is null ? null : AnalysisRunner.PiecesOf(model);
        States = pieces is null ? states : states.Select(x => x with { Pieces = pieces }).ToList();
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
    // O modelo de análise não sabe de onde vieram os trechos; o Prepare anota aqui e o ResultSet lê ao montar os estados.
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<StructuralModel, IReadOnlyDictionary<int, IReadOnlyList<PieceSpan>>> Pieces = new();

    /// <summary>Trechos das barras divididas só no cálculo, para o modelo que o <see cref="Prepare"/> devolveu (nulo se nenhum).</summary>
    public static IReadOnlyDictionary<int, IReadOnlyList<PieceSpan>>? PiecesOf(StructuralModel model) =>
        Pieces.TryGetValue(model, out var p) ? p : null;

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
            if (analysis.MemberPieces.Count > 0)
            {
                // Os resultados das barras divididas são lidos pelos trechos (ResultState.Locate): a tela continua
                // mostrando a barra inteira do documento.
                var lengths = model.Members.ToDictionary(m => m.Id, m => m.Length);
                Pieces.AddOrUpdate(analysis.Model, analysis.MemberPieces.ToDictionary(kv => kv.Key, kv => (IReadOnlyList<PieceSpan>)kv.Value
                    .Select(p => new PieceSpan(p.MemberId, p.Start * lengths[kv.Key], p.End * lengths[kv.Key])).ToList()));
            }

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
        var nonlinear = new HashSet<LoadCase>(ReferenceEqualityComparer.Instance);
        // Com barra de um só sentido (ou base que descola) o que vale é a combinação, resolvida como caso único: um caso
        // sozinho pode deixar as diagonais todas frouxas e virar mecanismo (o peso sem a protensão dos tirantes, por exemplo).
        var oneWay = model.Members.Any(m => m.AxialLimit != AxialLimit.None || m.Foundation is { Contact: not FoundationContact.Both });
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
                if (r.Diagnostics.Any(d => d.Code == "ANALISE_NAO_LINEAR"))
                    nonlinear.Add(lc);
                messages.AddRange(r.Diagnostics.Select(d => FromDiagnostic(MessageSeverity.Note, d, lc.Name)));
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                var m = FromException(e, lc.Name);
                messages.Add(oneWay && model.Combinations.Count > 0
                    ? m with { Severity = MessageSeverity.Note, Code = "CASO_ISOLADO_SEM_SOLUCAO", Text = m.Text + " " + OneWayCaseNote }
                    : m);
            }

            done++;
        }

        // Combinações só quando todos os casos foram resolvidos (a superposição precisa de todos); com barra de um só
        // sentido cada combinação é resolvida sozinha.
        var combined = new List<(string Name, IResultState State)>();
        if (states.Count == model.LoadCases.Count || oneWay)
        {
            foreach (var c in model.Combinations)
            {
                cancel.ThrowIfCancellationRequested();
                progress?.Report(new AnalysisProgress(done, total, c.Name));
                try
                {
                    // Barra só de tração (ou base que descola) não se soma: a combinação vira um caso único com as ações
                    // majoradas, como no CYPE 3D com tirantes (lote C de 05/12, ADR 0037).
                    if (oneWay || c.Terms.Any(t => nonlinear.Contains(t.Case)))
                    {
                        var r = CombinationAnalysis.RunAsSingleCase(model, c);
                        combined.Add((c.Name, r));
                        states.Add(new ResultState(c.Name, ResultKind.Combination, r));
                        messages.AddRange(r.Diagnostics.Where(d => d.Code != "ANALISE_NAO_LINEAR")
                            .Select(d => FromDiagnostic(MessageSeverity.Note, d, c.Name)));
                    }
                    else
                    {
                        var r = CombinationAnalysis.Run(model, c);
                        combined.Add((c.Name, r));
                        states.Add(new ResultState(c.Name, ResultKind.Combination, r));
                        messages.AddRange(r.Diagnostics.Select(d => FromDiagnostic(MessageSeverity.Warning, d, c.Name)));
                    }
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

    private const string OneWayCaseNote =
        "Com barras só de tração o caso sozinho pode não ter solução (diagonais frouxas); valem os resultados das combinações.";

    internal static ResultMessage FromException(Exception e, string state)
    {
        var d = e.GetDiagnostic();
        return new ResultMessage(MessageSeverity.Error, d.Code, $"{state}: {d.Message}", d.Entities);
    }
}
