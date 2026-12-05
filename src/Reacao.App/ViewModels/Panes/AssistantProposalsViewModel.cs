using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dock.Model.Mvvm.Controls;
using Reacao.App.Localization;
using Reacao.Editor.Assistant;

namespace Reacao.App.ViewModels.Panes;

/// <summary>Uma operação da proposta: a diferença (alvo, antes, depois) e a caixa de aprovar.</summary>
public sealed partial class ProposalItem(int index, string label, IReadOnlyList<ProposalChange> changes) : ObservableObject
{
    public int Index { get; } = index;

    public string Label { get; } = label;

    public IReadOnlyList<ProposalChange> Changes { get; } = changes;

    [ObservableProperty]
    private bool _isChecked = true;
}

/// <summary>Cartão de uma proposta pendente (ou que ficou desatualizada ao aprovar).</summary>
public sealed partial class ProposalCard : ObservableObject
{
    private readonly AssistantProposalsViewModel _owner;

    internal ProposalCard(AssistantProposalsViewModel owner, Proposal proposal, Localizer l)
    {
        _owner = owner;
        Proposal = proposal;
        Header = l.Format("assistant.from", proposal.Client);
        Items = proposal.Changes.Select((c, i) => new ProposalItem(i, l.Format("assistant.item", i + 1), c)).ToList();
    }

    public Proposal Proposal { get; }

    public string Header { get; }

    public string Justification => Proposal.Justification;

    public bool HasJustification => Justification.Length > 0;

    public IReadOnlyList<ProposalItem> Items { get; }

    /// <summary>O modelo mudou depois da proposta: nada foi aplicado e só resta dispensar.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPending))]
    private bool _isStale;

    public bool IsPending => !IsStale;

    [RelayCommand]
    private void Approve() => _owner.Approve(this);

    [RelayCommand]
    private void Reject() => _owner.Reject(this);

    [RelayCommand]
    private void Dismiss() => _owner.Cards.Remove(this);
}

/// <summary>
/// Painel "Propostas do assistente" (issue #89, ADR 0091): mostra a diferença de cada proposta pendente, com uma caixa
/// por operação, e aprova (no todo ou em parte) ou recusa. Toda a regra fica em <see cref="AssistantInbox"/>; aqui
/// só se escolhe o que aprovar e se mostra o resultado.
/// </summary>
public sealed partial class AssistantProposalsViewModel : Document
{
    private readonly AssistantInbox _inbox;
    private readonly Action<string> _report;

    /// <param name="report">Mensagem para a barra de status.</param>
    public AssistantProposalsViewModel(Localizer l, AssistantInbox inbox, Action<string> report)
    {
        L = l;
        _inbox = inbox;
        _report = report;
        Id = "AssistantProposals";
        CanClose = true;
        CanFloat = true;
        Title = l["assistant.title"];
        Cards.CollectionChanged += (_, _) => OnPropertyChanged(nameof(NothingPending));
    }

    public Localizer L { get; }

    public ObservableCollection<ProposalCard> Cards { get; } = [];

    public bool NothingPending => Cards.Count == 0;

    /// <summary>Acrescenta as pendentes que ainda não têm cartão, na ordem de chegada.</summary>
    public void Refresh()
    {
        foreach (var p in _inbox.Pending.Where(p => Cards.All(c => c.Proposal != p)))
            Cards.Add(new ProposalCard(this, p, L));
    }

    internal void Approve(ProposalCard card)
    {
        var items = card.Items.Where(i => i.IsChecked).Select(i => i.Index).ToList();
        if (items.Count == 0)
        {
            _report(L["assistant.noneChecked"]);
            return;
        }

        bool applied;
        try
        {
            applied = _inbox.Approve(card.Proposal.Id, items);
        }
        catch (InvalidOperationException)
        {
            _report(L["assistant.busy"]);
            return;
        }

        if (!applied)
        {
            card.IsStale = true;
            _report(L["assistant.stale"]);
            return;
        }

        Cards.Remove(card);
        _report(L.Format("assistant.applied", card.Proposal.Client, items.Count));
    }

    internal void Reject(ProposalCard card)
    {
        _inbox.Reject(card.Proposal.Id);
        Cards.Remove(card);
        _report(L.Format("assistant.rejected", card.Proposal.Client));
    }
}
