using System.IO.Pipes;
using System.Text.Json;
using Reacao.Core.IO;
using Reacao.Editor.Document;
using Reacao.Editor.Session;

namespace Reacao.Editor.Assistant;

/// <summary>
/// Caixa de propostas do assistente no App (ADR 0091): recebe pelo canal, guarda as pendentes até a tela aprovar
/// ou recusar e mantém o registro da sessão (quem propôs o quê e o que foi feito, ADR 0092).
/// <see cref="Received"/> é disparado na thread do canal: a tela precisa passar para a sua thread.
/// </summary>
public sealed class AssistantInbox(DocumentSession session)
{
    private readonly object _lock = new();
    private readonly List<Proposal> _all = [];

    /// <summary>Uma proposta nova chegou e está pendente.</summary>
    public event EventHandler<Proposal>? Received;

    /// <summary>Todas as propostas da sessão, na ordem de chegada (registro da sessão).</summary>
    public IReadOnlyList<Proposal> Proposals
    {
        get { lock (_lock) return _all.ToList(); }
    }

    public IReadOnlyList<Proposal> Pending
    {
        get { lock (_lock) return _all.Where(p => p.Status == ProposalStatus.Pendente).ToList(); }
    }

    public Proposal? Find(string? id)
    {
        lock (_lock) return _all.FirstOrDefault(p => p.Id == id);
    }

    /// <summary>Valida contra o documento aberto e guarda como pendente. Inválida lança <see cref="ProposalException"/>.</summary>
    public Proposal Submit(string client, string justification, IReadOnlyList<ProposalOperation> operations,
        IReadOnlyList<IReadOnlyList<string>>? tags = null)
    {
        var proposal = Proposal.Create(session.Document, client, justification, operations, tags);
        lock (_lock) _all.Add(proposal);
        Received?.Invoke(this, proposal);
        return proposal;
    }

    /// <summary>Aprovação na tela: aplica os itens escolhidos como um passo do desfazer. Chame na thread da tela.</summary>
    public bool Approve(string id, IReadOnlyCollection<int> items)
    {
        lock (_lock) return (Find(id) ?? throw new ArgumentException("Proposta desconhecida.", nameof(id))).Apply(session.History, items);
    }

    public void Reject(string id)
    {
        lock (_lock) (Find(id) ?? throw new ArgumentException("Proposta desconhecida.", nameof(id))).Reject();
    }
}

/// <summary>Pedido ao App: <c>documento</c>, <c>propor</c>, <c>situacao</c> ou <c>janela</c> (qual modelo esta janela tem aberto).</summary>
public sealed record ChannelRequest(string Pedido, string? Cliente = null, string? Justificativa = null,
    IReadOnlyList<ProposalOperation>? Operacoes = null, string? Id = null, int? Barra = null, bool Resultados = false,
    IReadOnlyList<IReadOnlyList<string>>? Etiquetas = null);

/// <summary>Resposta do App. Só os campos do pedido feito vêm preenchidos.</summary>
public sealed record ChannelResponse(bool Ok, string? Erro = null, string? Json = null, long? Versao = null, string? Arquivo = null,
    string? Id = null, IReadOnlyList<IReadOnlyList<ProposalChange>>? Alteracoes = null, string? Situacao = null,
    IReadOnlyList<int>? Aplicadas = null);

/// <summary>
/// Canal local entre o App e o servidor MCP (ADR 0091): pipe com nome por usuário (no Linux e no macOS vira socket de
/// domínio), só o mesmo usuário conecta (<see cref="PipeOptions.CurrentUserOnly"/>), uma linha JSON por mensagem.
/// O canal não altera o modelo: propor só põe na caixa; aplicar é ato da tela.
/// </summary>
public static class AssistantChannel
{
    public static string DefaultPipeName => $"reacao-assistente-{Environment.UserName}";

    // O "tipo" da operação pode vir fora de ordem: clientes reordenam as chaves do JSON.
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { AllowOutOfOrderMetadataProperties = true };

    /// <summary>Atende um pedido. Exposto para os testes; o host chama para cada linha.</summary>
    public static ChannelResponse Handle(ChannelRequest? request, AssistantInbox inbox, DocumentSession session)
    {
        try
        {
            switch (request?.Pedido)
            {
                case "documento":
                    return new ChannelResponse(true, Json: ModelFile.ToJson(ModelBridge.ToModel(session.Document)),
                        Versao: session.History.Version, Arquivo: session.FilePath);
                case "propor":
                    var p = inbox.Submit(request.Cliente ?? "", request.Justificativa ?? "", request.Operacoes ?? [], request.Etiquetas);
                    return new ChannelResponse(true, Id: p.Id, Alteracoes: p.Changes, Situacao: p.Status.ToString());
                case "janela":
                    // Leve: quem atende o canal, para a outra janela dizer ao usuário qual modelo o assistente vê.
                    return new ChannelResponse(true, Versao: session.History.Version, Arquivo: session.FilePath);
                case "situacao":
                    var found = inbox.Find(request.Id);
                    return found is null
                        ? new ChannelResponse(false, "Proposta desconhecida.")
                        : new ChannelResponse(true, Id: found.Id, Situacao: found.Status.ToString(), Aplicadas: found.Applied);
                case "verificacoes" or "quantitativos" or "estabilidade" or "modal" or "csv" or "ligacoes" or "fundacoes" or "concreto":
                    // Os mesmos relatórios das ferramentas MCP, sobre o modelo aberto (com as alterações não salvas).
                    var (doc, source) = (session.Document, $"modelo aberto no aplicativo ({session.FilePath ?? "não salvo"}, versão {session.History.Version})");
                    object report = request.Pedido switch
                    {
                        "verificacoes" => AssistantReports.Checks(doc, source, request.Barra),
                        "quantitativos" => AssistantReports.Quantities(doc, source),
                        "estabilidade" => AssistantReports.Stability(doc, source),
                        "csv" => AssistantReports.Csv(doc, source, request.Resultados),
                        "ligacoes" => AssistantReports.Connections(doc, source),
                        "fundacoes" => AssistantReports.Foundations(doc, source),
                        "concreto" => AssistantReports.Concrete(doc, source),
                        _ => AssistantReports.Modal(doc, source),
                    };
                    return new ChannelResponse(true, Json: JsonSerializer.Serialize(report, report.GetType(), Json));
                default:
                    return new ChannelResponse(false, "Pedido desconhecido.");
            }
        }
        catch (ProposalException e)
        {
            return new ChannelResponse(false, e.Message);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // Uma falha num pedido não pode derrubar o canal: o laço do host pararia e o assistente perderia o App até reabrir.
            return new ChannelResponse(false, $"O aplicativo não conseguiu atender o pedido ({e.GetType().Name}): {e.Message}");
        }
    }

    /// <summary>Lado do servidor MCP: manda um pedido e espera a resposta. Nulo se o App não está aberto.</summary>
    public static async Task<ChannelResponse?> SendAsync(ChannelRequest request, string? pipeName = null, int timeoutMs = 1500,
        CancellationToken cancellationToken = default)
    {
        // Uma conexão que chega enquanto o App fecha a anterior pode cair antes de o pedido ser lido (socket no Linux):
        // o App não viu o pedido, então tentar de novo uma vez não duplica nada.
        try
        {
            return await SendOnceAsync(request, pipeName, timeoutMs, cancellationToken).ConfigureAwait(false);
        }
        catch (IOException)
        {
            return await SendOnceAsync(request, pipeName, timeoutMs, cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task<ChannelResponse?> SendOnceAsync(ChannelRequest request, string? pipeName, int timeoutMs,
        CancellationToken cancellationToken)
    {
        await using var pipe = new NamedPipeClientStream(".", pipeName ?? DefaultPipeName, PipeDirection.InOut,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        try
        {
            await pipe.ConnectAsync(timeoutMs, cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            return null;
        }

        using var reader = new StreamReader(pipe);
        await using var writer = new StreamWriter(pipe) { AutoFlush = true };
        await writer.WriteLineAsync(JsonSerializer.Serialize(request, Json).AsMemory(), cancellationToken).ConfigureAwait(false);
        var line = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);
        return line is null ? null : JsonSerializer.Deserialize<ChannelResponse>(line, Json);
    }
}

/// <summary>
/// Lado do App: escuta o canal em segundo plano até ser descartado. Um cliente por vez.
/// Se outro App já ocupa o canal, este não escuta (<see cref="Error"/> diz por quê) e o App segue normal.
/// </summary>
public sealed class AssistantChannelHost : IAsyncDisposable
{
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _loop;

    public AssistantChannelHost(AssistantInbox inbox, DocumentSession session, string? pipeName = null)
    {
        var name = pipeName ?? AssistantChannel.DefaultPipeName;
        // Canal criado já aqui: com a máquina ocupada a tarefa demora a começar, e o cliente desistia antes de achá-lo.
        var ready = Open(name);
        _loop = ready is null ? Task.CompletedTask : Task.Run(() => RunAsync(ready, name, inbox, session, _cts.Token));
    }

    /// <summary>Motivo de o canal não estar escutando, ou nulo.</summary>
    public string? Error { get; private set; }

    private NamedPipeServerStream? Open(string name, bool first = true)
    {
        try
        {
            // Várias conexões ao mesmo tempo: um pedido que demora (o modelo grande, uma proposta pesada) não pode fazer o
            // seguinte achar o canal ocupado e dizer que o aplicativo não está aberto. A primeira instância é exclusiva
            // no Windows (outra janela fica sem canal, ADR 0091); no Linux e no macOS quem garante é a janela única.
            var exclusive = first ? PipeOptions.FirstPipeInstance : PipeOptions.None;
            return new NamedPipeServerStream(name, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances,
                PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly | exclusive);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            if (first)
                Error = e.Message;
            return null;
        }
    }

    private async Task RunAsync(NamedPipeServerStream? pipe, string name, AssistantInbox inbox, DocumentSession session, CancellationToken ct)
    {
        var serving = new List<Task>();
        try
        {
            for (; pipe is not null; pipe = ct.IsCancellationRequested ? null : Open(name, first: false))
            {
                try
                {
                    await pipe.WaitForConnectionAsync(ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    await pipe.DisposeAsync().ConfigureAwait(false);
                    return;
                }
                catch (IOException)
                {
                    await pipe.DisposeAsync().ConfigureAwait(false);
                    continue;
                }

                serving.RemoveAll(t => t.IsCompleted);
                serving.Add(ServeAsync(pipe, inbox, session, ct));
            }
        }
        finally
        {
            try
            {
                await Task.WhenAll(serving).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
        }
    }

    private static async Task ServeAsync(NamedPipeServerStream pipe, AssistantInbox inbox, DocumentSession session, CancellationToken ct)
    {
        await Task.Yield(); // o laço já volta a escutar enquanto este pedido é atendido
        await using (pipe)
        {
            try
            {
                using var reader = new StreamReader(pipe);
                await using var writer = new StreamWriter(pipe) { AutoFlush = true };
                while (await reader.ReadLineAsync(ct).ConfigureAwait(false) is { } line)
                {
                    ChannelResponse response;
                    try
                    {
                        response = AssistantChannel.Handle(JsonSerializer.Deserialize<ChannelRequest>(line, AssistantChannel.Json), inbox, session);
                    }
                    catch (Exception e) when (e is JsonException or NotSupportedException)
                    {
                        response = new ChannelResponse(false, "Mensagem inválida.");
                    }

                    await writer.WriteLineAsync(JsonSerializer.Serialize(response, AssistantChannel.Json).AsMemory(), ct).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (IOException)
            {
                // Cliente saiu no meio.
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _cts.CancelAsync().ConfigureAwait(false);
        try
        {
            await _loop.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }

        _cts.Dispose();
    }
}
