using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dock.Model.Mvvm.Controls;
using Reacao.App.Localization;
using Reacao.Core.Diagnostics;
using Reacao.Editor.Results;

namespace Reacao.App.ViewModels.Panes;

/// <summary>Linha de mensagem: gravidade, texto e os elementos citados.</summary>
public sealed record MessageRow(MessageSeverity Severity, string Text, string Elements, IReadOnlyList<EntityRef> Entities)
{
    public bool IsError => Severity == MessageSeverity.Error;

    public bool IsWarning => Severity == MessageSeverity.Warning;

    public bool IsNote => Severity == MessageSeverity.Note;

    public bool IsOk => Severity == MessageSeverity.Ok;

    public bool HasEntities => Entities.Count > 0;
}

/// <summary>
/// Painel Mensagens, embaixo das vistas: erros e avisos da verificação e do cálculo. Clicar numa mensagem seleciona
/// os elementos que ela cita (verificação apontando o elemento, roteiro v0.2, item 7).
/// </summary>
public sealed partial class MessagesPaneViewModel : Tool
{
    private readonly Localizer _l;
    private IReadOnlyList<ResultMessage> _messages = [];

    public MessagesPaneViewModel(Localizer l)
    {
        _l = l;
        Id = "Messages";
        CanClose = false;
        Refresh();
        _l.LanguageChanged += (_, _) => Refresh();
    }

    public ObservableCollection<MessageRow> Rows { get; } = [];

    [ObservableProperty]
    private string _emptyText = "";

    public bool HasNoMessages => Rows.Count == 0;

    /// <summary>Clique numa mensagem com elementos.</summary>
    public event EventHandler<IReadOnlyList<EntityRef>>? EntitiesActivated;

    public void Show(IReadOnlyList<ResultMessage> messages)
    {
        _messages = messages;
        Refresh();
    }

    [RelayCommand]
    private void Activate(MessageRow row)
    {
        if (row.HasEntities)
            EntitiesActivated?.Invoke(this, row.Entities);
    }

    private string Text(ResultMessage m) => m.Code switch
    {
        "SEM_CASOS" => _l["messages.noCases"],
        _ => m.Text,
    };

    private string Elements(IReadOnlyList<EntityRef> entities) => string.Join(", ", entities.Take(6).Select(e => e.Kind switch
    {
        EntityKind.Node or EntityKind.Support => _l.Format("tables.element.node", e.Number),
        EntityKind.Member => _l.Format("tables.element.member", e.Number),
        _ => $"{e.Kind} {e.Number}",
    })) + (entities.Count > 6 ? "…" : "");

    private void Refresh()
    {
        Rows.Clear();
        // Erros, avisos, o que passou (✓, na ordem das verificações) e as observações.
        static int Rank(MessageSeverity s) => s switch
        {
            MessageSeverity.Error => 0,
            MessageSeverity.Warning => 1,
            MessageSeverity.Ok => 2,
            _ => 3,
        };
        foreach (var m in _messages.OrderBy(m => Rank(m.Severity)))
            Rows.Add(new MessageRow(m.Severity, Text(m), Elements(m.Entities), m.Entities));
        var errors = _messages.Count(m => m.Severity == MessageSeverity.Error);
        var warnings = _messages.Count(m => m.Severity == MessageSeverity.Warning);
        Title = Rows.Count == 0 ? _l["pane.messages"] : _l.Format("pane.messages.count", errors, warnings);
        EmptyText = _l["messages.empty"];
        OnPropertyChanged(nameof(HasNoMessages));
    }
}
