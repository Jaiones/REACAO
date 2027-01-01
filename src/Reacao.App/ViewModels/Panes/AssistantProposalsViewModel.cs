using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dock.Model.Mvvm.Controls;
using Reacao.App.Localization;
using Reacao.Editor.Assistant;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;

namespace Reacao.App.ViewModels.Panes;

/// <summary>Páginas de uma lista longa (issue #143): a tela desenha só a página atual.</summary>
public sealed partial class Pager<T>(IReadOnlyList<T> all, int size, Localizer l) : ObservableObject
{
    public IReadOnlyList<T> All { get; } = all;

    public bool HasPages => All.Count > size;

    private int LastPage => Math.Max(0, (All.Count - 1) / size);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Visible), nameof(Text))]
    [NotifyCanExecuteChangedFor(nameof(PreviousCommand), nameof(NextCommand))]
    private int _page;

    public IReadOnlyList<T> Visible => All.Skip(Page * size).Take(size).ToList();

    public string Text => l.Format("assistant.page", Page * size + 1, Math.Min(All.Count, (Page + 1) * size), All.Count);

    [RelayCommand(CanExecute = nameof(CanPrevious))]
    private void Previous() => Page--;

    private bool CanPrevious() => Page > 0;

    [RelayCommand(CanExecute = nameof(CanNext))]
    private void Next() => Page++;

    private bool CanNext() => Page < LastPage;
}

/// <summary>Uma operação da proposta: a diferença (alvo, antes, depois) e a caixa de aprovar.</summary>
public sealed partial class ProposalItem(int index, string label, IReadOnlyList<ProposalChange> changes, Localizer l) : ObservableObject
{
    /// <summary>Linhas de diferença por página (o pórtico gerado chega com milhares).</summary>
    public const int LinesPerPage = 100;

    public int Index { get; } = index;

    public string Label { get; } = label;

    public IReadOnlyList<ProposalChange> Changes { get; } = changes;

    public Pager<ProposalChange> Lines { get; } = new(changes, LinesPerPage, l);

    [ObservableProperty]
    private bool _isChecked = true;
}

/// <summary>Operações do mesmo tipo numa proposta (issue #143), com a caixa de aprovar o grupo.</summary>
public sealed partial class ProposalGroup : ObservableObject
{
    /// <summary>Acima disto o grupo começa fechado.</summary>
    public const int OpenLimit = 50;

    public const int ItemsPerPage = 100;

    internal ProposalGroup(string label, IReadOnlyList<ProposalItem> items, Localizer l)
    {
        Label = l.Format("assistant.group", label, items.Count);
        Items = new Pager<ProposalItem>(items, ItemsPerPage, l);
        _isExpanded = items.Count <= OpenLimit;
        foreach (var i in items)
            i.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(ProposalItem.IsChecked))
                    OnPropertyChanged(nameof(IsChecked));
            };
    }

    public string Label { get; }

    public Pager<ProposalItem> Items { get; }

    [ObservableProperty]
    private bool _isExpanded;

    internal void Refresh() => OnPropertyChanged(nameof(IsChecked));

    /// <summary>Todos marcados, nenhum, ou em parte (nulo). Marcar o grupo marca ou desmarca todos.</summary>
    public bool? IsChecked
    {
        get
        {
            var n = Items.All.Count(i => i.IsChecked);
            return n == Items.All.Count ? true : n == 0 ? false : null;
        }
        set
        {
            foreach (var i in Items.All)
                i.IsChecked = value ?? false;
        }
    }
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
        // O número e o que a operação deixa (o "depois" da primeira mudança), em vez de só "Item 1" (percurso de novato, 26/12).
        Items = proposal.Changes.Select((c, i) => new ProposalItem(i, ItemLabel(l, i, c), c, l)).ToList();
        // Com rótulos (pavimento e tipo), os grupos são por rótulo e cada rótulo vira uma caixa que marca tudo o que o tem.
        var tags = proposal.Tags;
        Groups = tags.Count > 0
            ? Items.GroupBy(i => string.Join(" · ", tags[i.Index])).Select(g => new ProposalGroup(g.Key, g.ToList(), l)).ToList()
            : Items.GroupBy(i => proposal.Operations[i.Index].GetType().Name).Select(g => new ProposalGroup(OperationName(l, g.Key), g.ToList(), l)).ToList();
        Facets = tags.SelectMany(t => t).Distinct()
            .Select(t => new ProposalGroup(t, Items.Where(i => tags[i.Index].Contains(t)).ToList(), l)).ToList();
        foreach (var f in Facets)
            foreach (var i in f.Items.All)
                i.PropertyChanged += (_, e) =>
                {
                    if (e.PropertyName == nameof(ProposalItem.IsChecked))
                        foreach (var other in Facets)
                            other.Refresh();
                };
    }

    /// <summary>Uma caixa por rótulo (cada pavimento, cada tipo): marcar aprova tudo o que tem o rótulo.</summary>
    public IReadOnlyList<ProposalGroup> Facets { get; }

    public bool HasFacets => Facets.Count > 0;

    private static string ItemLabel(Localizer l, int i, IReadOnlyList<ProposalChange> changes)
    {
        var head = l.Format("assistant.item", i + 1);
        // Alvo e depois ("barra 12: removida"): o "depois" sozinho não diz o que sai numa remoção (RemoveOp da frente IFC).
        var what = changes.FirstOrDefault() is { } c ? string.Join(": ", new[] { c.Alvo.Trim(), c.Depois.Trim() }.Where(t => t.Length > 0)) : "";
        return what.Length == 0 ? head : $"{head} · {(what.Length > 80 ? what[..79] + "…" : what)}";
    }

    private static string OperationName(Localizer l, string type)
    {
        var name = l["assistant.op." + type];
        return name.StartsWith('[') ? type : name;
    }

    public Proposal Proposal { get; }

    public string Header { get; }

    public string Justification => Proposal.Justification;

    public bool HasJustification => Justification.Length > 0;

    public IReadOnlyList<ProposalItem> Items { get; }

    /// <summary>Os itens agrupados pelo tipo de operação, na ordem em que cada tipo aparece.</summary>
    public IReadOnlyList<ProposalGroup> Groups { get; }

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

    /// <summary>Seleciona na vista o que a proposta toca e ainda existe no modelo (issue #89).</summary>
    [RelayCommand]
    private void ShowInView()
    {
        if (_owner.Current is not { } current || _owner.Select is not { } select)
            return;
        var touched = ProposalSelection.Touched(Proposal.Base, Proposal.Preview, current());
        if (!touched.IsEmpty)
            select(touched);
        _owner.Report(touched.IsEmpty ? _owner.L["assistant.showInView.none"] : _owner.L.Format("assistant.showInView.done", touched.Count));
    }

    /// <summary>Antes e depois pelo solver (todas as operações da proposta), estado a estado; a envoltória primeiro.</summary>
    public ObservableCollection<ComparisonRow> Comparison { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CompareCommand))]
    private bool _isComparing;

    [ObservableProperty]
    private string _comparisonNote = "";

    private bool CanCompare => !IsComparing;

    /// <summary>Calcula o modelo de quando a proposta chegou e o proposto, fora da tela, e mostra os maiores valores.</summary>
    [RelayCommand(CanExecute = nameof(CanCompare))]
    public async Task CompareAsync()
    {
        IsComparing = true;
        ComparisonNote = _owner.L["assistant.compare.running"];
        Comparison.Clear();
        try
        {
            var (_, states) = await Task.Run(() => AssistantReports.Compare(Proposal.Base, Proposal.Preview));
            var ordered = states.OrderBy(s => s.Nome == "Envoltória" ? 0 : 1).ToList();
            foreach (var s in ordered.Take(MaxRows))
                Comparison.Add(new ComparisonRow(s.Nome, s.Atual is { } a ? Text(a) : _owner.L["assistant.compare.new"], Text(s.Proposto)));
            ComparisonNote = ordered.Count > MaxRows ? _owner.L.Format("assistant.compare.more", ordered.Count - MaxRows) : _owner.L["assistant.compare.note"];
        }
        catch (Exception e) when (e is ProposalException or InvalidOperationException)
        {
            ComparisonNote = e.Message;
        }
        finally
        {
            IsComparing = false;
        }
    }

    private const int MaxRows = 12;

    private string Text(Peaks p) =>
        _owner.L.Format("assistant.compare.peaks", p.Deslocamento * 1000, p.Normal, p.Cortante, p.Momento, p.Reacao);
}

/// <summary>Uma linha do antes e depois: o estado e os maiores valores em cada modelo.</summary>
public sealed record ComparisonRow(string State, string Before, string After);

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

    /// <summary>Chamado quando a última proposta pendente foi aprovada: a tela mostra o modelo, em vez do quadro vazio.</summary>
    public Action<Proposal>? AllApproved { get; init; }

    /// <summary>Documento aberto agora, para o "Mostrar na vista".</summary>
    public Func<ModelDocument>? Current { get; init; }

    /// <summary>Troca a seleção da vista.</summary>
    public Action<SelectionSet>? Select { get; init; }

    internal void Report(string message) => _report(message);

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
        if (Cards.Count == 0)
            AllApproved?.Invoke(card.Proposal);
    }

    /// <summary>Recusa em silêncio as pendentes de <paramref name="client"/> (uma proposta nova substitui a anterior).</summary>
    public void Withdraw(string client)
    {
        foreach (var p in _inbox.Pending.Where(p => p.Client == client).ToList())
        {
            _inbox.Reject(p.Id);
            if (Cards.FirstOrDefault(c => c.Proposal == p) is { } card)
                Cards.Remove(card);
        }
    }

    internal void Reject(ProposalCard card)
    {
        _inbox.Reject(card.Proposal.Id);
        Cards.Remove(card);
        _report(L.Format("assistant.rejected", card.Proposal.Client));
    }
}
