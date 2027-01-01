using System.Globalization;
using Reacao.OpenSees;
using Reacao.Editor.Results;
using Reacao.Editor.Catalog;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dock.Model.Controls;
using Reacao.App.Commands;
using Reacao.App.Docking;
using Reacao.App.Localization;
using Reacao.App.Services;
using Reacao.App.Settings;
using Reacao.App.Themes;
using Reacao.App.ViewModels.Panes;
using Reacao.Editor.Assistant;
using Reacao.Editor.Editing;
using Reacao.Editor.Session;

namespace Reacao.App.ViewModels;

// Assistente (issue #89, ADR 0091). Parte da MainWindowViewModel.cs: cada área num arquivo, para frentes em paralelo não mexerem no mesmo trecho.
public sealed partial class MainWindowViewModel
{
    // Assistente (issue #89, ADR 0091)

    /// <summary>Caixa de propostas do assistente: guarda as pendentes até a tela aprovar ou recusar.</summary>
    public AssistantInbox Assistant { get; }

    /// <summary>Painel de propostas (criado na primeira proposta ou quando pedido).</summary>
    public AssistantProposalsViewModel? Proposals { get; private set; }

    private AssistantChannelHost? _channel;

    public void OpenProposals()
    {
        Proposals ??= new AssistantProposalsViewModel(_l, Assistant, m => Message = m) { Current = () => Session.Document, Select = s => Interaction.Selection = s, AllApproved = p => { if (p.Client == IfcStructureProposal.Client) ChainNextStep(); else ShowGenerated(true); } };
        Proposals.Refresh();
        Dock.AddBeside(Proposals);
    }

    private void OnProposalReceived()
    {
        OpenProposals();
        Message = _l["assistant.received"];
    }

    /// <summary>Abre o canal com o servidor MCP. Se outro App já ocupa o canal, segue sem ele, com aviso na barra de status.</summary>
    public async Task StartAssistantChannelAsync(string? pipeName = null)
    {
        _channel = new AssistantChannelHost(Assistant, Session, pipeName);
        // shortcut: o host só preenche Error na thread do canal, logo após abrir; espera até 1 s. Trocar por um evento do host se ele ganhar um.
        for (var i = 0; i < 20 && _channel.Error is null; i++)
            await Task.Delay(50);
        if (_channel.Error is { } error)
        {
            // Um canal por usuário (ADR 0091): diz qual janela atende, para o usuário saber que modelo o assistente vê.
            var serving = await AssistantChannel.SendAsync(new ChannelRequest("janela"), pipeName);
            Message = serving is { Ok: true }
                ? _l.Format("assistant.channelServedBy", serving.Arquivo is { } file ? Path.GetFileName(file) : _l["assistant.unsavedModel"])
                : _l.Format("assistant.channelBusy", error);
        }
    }

    /// <summary>Erro do canal (outro App já o ocupa), ou nulo.</summary>
    public string? AssistantChannelError => _channel?.Error;

    public async Task StopAssistantChannelAsync()
    {
        if (_channel is not null)
            await _channel.DisposeAsync().ConfigureAwait(false); // o fim do programa espera por isto na thread da tela: voltar a ela trava
        _channel = null;
    }

    /// <summary>Nome do exemplo aberto (enquanto não for salvo com outro nome).</summary>
    public string? ExampleName { get; private set; }
}
