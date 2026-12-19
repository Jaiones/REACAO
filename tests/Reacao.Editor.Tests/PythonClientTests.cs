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

    /// <summary>
    /// Relatórios pelo canal: o exemplo <c>exemplo_relatorios.py</c> lê quantitativos e modal de um pilar de aço de 3 m
    /// (0,01 m², 78,5 kN/m³): uma barra de 3 m e 0,01·3·78,5 = 2,355 kN, conta fechada do catálogo.
    /// </summary>
    [Fact]
    public async Task Exemplo_de_relatorios_le_quantitativos_e_modal_sem_mudar_o_modelo()
    {
        var python = Python();
        Assert.False(python is null && Environment.GetEnvironmentVariable("REACAO_EXIGIR_PYTHON") == "1", "Python exigido e não encontrado.");
        Assert.SkipWhen(python is null, "python3 não está instalado");

        var model = new Reacao.Core.Model.StructuralModel();
        model.AddNode(1, 0, 0, 0);
        model.AddNode(2, 0, 0, 3);
        model.AddMember(new Reacao.Core.Model.Member(1, model.GetNode(1), model.GetNode(2),
            new Reacao.Core.Model.Section("pilar", 0.01, 2e-4, 1e-4, 1e-6),
            new Reacao.Core.Model.Material("aço", 2e8, UnitWeight: 78.5, ShearModulus: 7.7e7, MassDensity: 7.85)));
        model.AddSupport(new Reacao.Core.Model.Support(model.GetNode(1), [true, true, true, true, true, true]));
        var session = new DocumentSession();
        session.OpenJson(Reacao.Core.IO.ModelFile.ToJson(model));
        var version = session.History.Version;
        var inbox = new AssistantInbox(session);
        var pipe = "reacao-teste-" + Guid.NewGuid().ToString("N")[..8];
        await using var host = new AssistantChannelHost(inbox, session, pipe);
        Assert.NotNull(await AssistantChannel.SendAsync(new ChannelRequest("documento"), pipe, 15000, TestContext.Current.CancellationToken));

        var start = new ProcessStartInfo(python!, "exemplo_relatorios.py")
        {
            WorkingDirectory = Scripts(),
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        start.Environment["REACAO_CANAL"] = pipe;
        start.Environment["PYTHONIOENCODING"] = "utf-8";
        using var run = Process.Start(start)!;
        var output = await run.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
        var error = await run.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
        await run.WaitForExitAsync(TestContext.Current.CancellationToken);

        Assert.True(run.ExitCode == 0, output + error);
        Assert.Contains("Barras: 1, comprimento 3.000 m, peso 2.355 kN", output);
        Assert.Contains("Modo 1: T = ", output);
        Assert.Contains("CSV do modelo: ", output);
        Assert.Empty(inbox.Pending);
        Assert.Equal(version, session.History.Version);
    }

    [Fact]
    public void Canal_recusa_barra_que_nao_existe_e_pedido_desconhecido()
    {
        var session = new DocumentSession();
        var inbox = new AssistantInbox(session);

        Assert.False(AssistantChannel.Handle(new ChannelRequest("verificacoes", Barra: 7), inbox, session).Ok);
        Assert.False(AssistantChannel.Handle(new ChannelRequest("relatorio"), inbox, session).Ok);
        Assert.True(AssistantChannel.Handle(new ChannelRequest("quantitativos"), inbox, session).Ok);
    }
}
