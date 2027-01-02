using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.DependencyInjection;
using Reacao.Mcp.Tools;

// Servidor MCP do Reação (ADR 0090). O transporte é stdio: o log vai para a saída de erro,
// porque a saída padrão é o canal do protocolo.
var builder = Host.CreateApplicationBuilder(args);
builder.Logging.ClearProviders();
builder.Logging.AddConsole(o => o.LogToStandardErrorThreshold = LogLevel.Trace);

builder.Services
    .AddMcpServer(o => o.ServerInstructions = Reacao.Mcp.ServerInstructions.Text)
    .WithStdioServerTransport()
    .WithRequestFilters(f => f.AddCallToolFilter(next => async (context, ct) =>
    {
        if (ProposalTools.CheckOperations(context.Params) is { } refused)
            return refused;
        // o pedido cancelado pelo cliente para o cálculo em curso (nada é gravado: as ferramentas de leitura não mudam o modelo)
        Reacao.Editor.Assistant.AssistantReports.Cancel.Value = ct;
        try
        {
            // reacao_propor avisa a janela na hora: não passa pela espera longa
            return context.Params?.Name == "reacao_propor"
                ? await next(context, ct)
                : await Reacao.Mcp.SlowCalls.Run(Reacao.Mcp.SlowCalls.Key(context.Params), c => next(context, c), ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return ProposalTools.Cancelled();
        }
    }))
    .WithTools<ReadTools>(ProposalTools.JsonOptions)
    .WithTools<ProposalTools>(ProposalTools.JsonOptions)
    .WithTools<UnderlayTools>(ProposalTools.JsonOptions)
    .WithTools<DesignTools>(ProposalTools.JsonOptions)
    .WithTools<QuantityTools>(ProposalTools.JsonOptions)
    .WithTools<StabilityTools>(ProposalTools.JsonOptions)
    .WithTools<ModalTools>(ProposalTools.JsonOptions)
    .WithTools<CsvTools>(ProposalTools.JsonOptions)
    .WithTools<ConnectionTools>(ProposalTools.JsonOptions)
    .WithTools<ConcreteTools>(ProposalTools.JsonOptions)
    .WithTools<FoundationTools>(ProposalTools.JsonOptions)
    .WithTools<ExportTools>(ProposalTools.JsonOptions)
    .WithTools<LoadTools>(ProposalTools.JsonOptions);

await builder.Build().RunAsync();
