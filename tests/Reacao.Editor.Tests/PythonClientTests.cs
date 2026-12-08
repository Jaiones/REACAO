using System.Diagnostics;
using System.Runtime.CompilerServices;
using Reacao.Editor.Assistant;
using Reacao.Editor.Session;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Cliente Python (ADR 0094): roda o exemplo <c>scripts/python/exemplo_portico.py</c> contra um App de teste no mesmo
/// processo. A proposta precisa chegar pendente e, aprovada, dar a contagem da conta fechada. Sem python3, é pulado.
/// </summary>
public sealed class PythonClientTests
{
    private static string Scripts([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "scripts", "python"));

    private static string? Python() =>
        new[] { "python3", "python" }.FirstOrDefault(p =>
        {
            try
            {
                using var probe = Process.Start(new ProcessStartInfo(p, "--version") { RedirectStandardOutput = true, RedirectStandardError = true });
                probe!.WaitForExit(5000);
                return probe.ExitCode == 0;
            }
            catch (System.ComponentModel.Win32Exception)
            {
                return false;
            }
        });

    [Fact]
    public async Task Exemplo_em_python_chega_como_proposta_e_so_entra_aprovado()
    {
        var python = Python();
        // Na integração contínua do Windows o Python é obrigatório: lá, faltar Python é falha, não teste pulado.
        Assert.False(python is null && Environment.GetEnvironmentVariable("REACAO_EXIGIR_PYTHON") == "1", "Python exigido e não encontrado.");
        Assert.SkipWhen(python is null, "python3 não está instalado");

        var session = new DocumentSession();
        var inbox = new AssistantInbox(session);
        var pipe = "reacao-teste-" + Guid.NewGuid().ToString("N")[..8];
        await using var host = new AssistantChannelHost(inbox, session, pipe);
        // O Python conecta na hora: espera o canal subir antes de rodar o script.
        Assert.NotNull(await AssistantChannel.SendAsync(new ChannelRequest("documento"), pipe, 15000, TestContext.Current.CancellationToken));

        var start = new ProcessStartInfo(python!, "exemplo_portico.py")
        {
            WorkingDirectory = Scripts(),
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        start.Environment["REACAO_CANAL"] = pipe;
        using var run = Process.Start(start)!;
        var output = await run.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
        var error = await run.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
        await run.WaitForExitAsync(TestContext.Current.CancellationToken);

        Assert.True(run.ExitCode == 0, output + error);
        var proposal = Assert.Single(inbox.Pending);
        Assert.StartsWith("script Python", proposal.Client);
        Assert.Empty(session.Document.Members); // chegou, mas nada entrou

        Assert.True(inbox.Approve(proposal.Id, [0, 1, 2, 3]));
        // Pórtico de 3 vãos e 2 pavimentos: 4·2 pilares + 3·2 vigas; mais o pilar e a viga avulsos.
        Assert.Equal(4 * 2 + 3 * 2 + 2, session.Document.Members.Count);
        Assert.Equal(4 + 1, session.Document.Supports.Count);
        Assert.True(session.History.UndoCommand!.Actor.IsAssistant);
    }
}
