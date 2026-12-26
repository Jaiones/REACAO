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
    .WithRequestFilters(f => f.AddCallToolFilter(next => async (context, ct) => ProposalTools.CheckOperations(context.Params) ?? await next(context, ct)))
    .WithTools<ReadTools>()
    .WithTools<ProposalTools>(ProposalTools.JsonOptions)
    .WithTools<UnderlayTools>()
    .WithTools<DesignTools>()
    .WithTools<QuantityTools>()
    .WithTools<StabilityTools>()
    .WithTools<ModalTools>()
    .WithTools<CsvTools>()
    .WithTools<ConnectionTools>()
    .WithTools<ConcreteTools>()
    .WithTools<FoundationTools>()
    .WithTools<ExportTools>();

await builder.Build().RunAsync();
