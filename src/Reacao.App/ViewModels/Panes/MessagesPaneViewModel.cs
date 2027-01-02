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
    /// <summary>Código das mensagens agrupadas nesta linha (nulo numa mensagem solta); clicar abre ou fecha o grupo.</summary>
    public string? GroupCode { get; init; }

    /// <summary>Mensagem de dentro de um grupo aberto, desenhada recuada.</summary>
    public bool IsChild { get; init; }

    public bool IsGroup => GroupCode is not null;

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
        _l.OnLanguageChange(this, () => Refresh());
    }

    public ObservableCollection<MessageRow> Rows { get; } = [];

    [ObservableProperty]
    private string _emptyText = "";

    public bool HasNoMessages => Rows.Count == 0;

    /// <summary>Clique numa mensagem com elementos.</summary>
    public event EventHandler<MessageRow>? EntitiesActivated;

    public void Show(IReadOnlyList<ResultMessage> messages)
    {
        _messages = messages;
        Refresh();
    }

    /// <summary>A partir de quantas mensagens do mesmo código e gravidade elas viram uma linha só.</summary>
    public const int GroupFrom = 4;

    private readonly HashSet<string> _open = [];

    [RelayCommand]
    private void Activate(MessageRow row)
    {
        if (row.GroupCode is { } code)
        {
            if (!_open.Remove(code))
                _open.Add(code);
            Refresh();
            return;
        }

        if (row.HasEntities)
            EntitiesActivated?.Invoke(this, row);
    }

    private string Text(ResultMessage m) => m.Code switch
    {
        "SEM_CASOS" => _l["messages.noCases"],
        _ => m.Text,
    };

    /// <summary>Texto comum do grupo: sem o prefixo do caso ("ELS-R 53: ") e sem a lista do fim (": 41, 43." ou "(64, 65)").</summary>
    internal static string Stem(string text)
    {
        var colon = text.IndexOf(": ", StringComparison.Ordinal);
        if (colon is > 0 and < 40 && text.IndexOf(": ", colon + 2, StringComparison.Ordinal) > 0)
            text = text[(colon + 2)..];
        var cut = text.IndexOfAny([':', '(']);
        return (cut > 0 ? text[..cut] : text).TrimEnd(' ', '.');
    }

    /// <summary>O texto sem o prefixo do caso ou combinação ("ELU-N 12: ").</summary>
    internal static string WithoutCase(string text)
    {
        var colon = text.IndexOf(": ", StringComparison.Ordinal);
        return colon is > 0 and < 40 && !text[..colon].Contains('.') ? text[(colon + 2)..] : text;
    }

    private string Elements(IReadOnlyList<EntityRef> entities) => string.Join(", ", entities.Take(6).Select(e => e.Kind switch
    {
        EntityKind.Node or EntityKind.Support => _l.Format("tables.element.node", e.Number),
        EntityKind.Member => _l.Format("tables.element.member", e.Number),
        EntityKind.Plate => _l.Format("scan.element.plate", e.Number),
        EntityKind.Panel => _l.Format("scan.element.panel", e.Number),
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
        // Observações (nunca erros nem avisos) repetidas por caso ou combinação (por exemplo as barras desligadas de cada ELS) viram uma linha com
        // a contagem; clicar abre o grupo.
        foreach (var g in _messages.GroupBy(m => (m.Severity, m.Code)).OrderBy(g => Rank(g.Key.Severity)))
        {
            var list = g.ToList();
            // Erro ou aviso igual em cada combinação (o mesmo nó em mecanismo nas 98 do galpão): uma linha só, aberta, com a contagem.
            if (g.Key.Severity is MessageSeverity.Error or MessageSeverity.Warning)
            {
                foreach (var same in list.GroupBy(m => (Case: WithoutCase(Text(m)), Who: string.Join(",", m.Entities))))
                {
                    var m = same.First();
                    Rows.Add(new MessageRow(m.Severity, same.Count() >= GroupFrom ? _l.Format("messages.repeated", same.Key.Case, same.Count()) : Text(m), Elements(m.Entities), m.Entities));
                }

                continue;
            }

            if (list.Count < GroupFrom || g.Key.Severity != MessageSeverity.Note || string.IsNullOrEmpty(g.Key.Code))
            {
                foreach (var m in list)
                    Rows.Add(new MessageRow(m.Severity, Text(m), Elements(m.Entities), m.Entities));
                continue;
            }

            var key = $"{g.Key.Severity}:{g.Key.Code}";
            var open = _open.Contains(key);
            var entities = list.SelectMany(m => m.Entities).Distinct().OrderBy(e => e.Kind).ThenBy(e => e.Number).ToList();
            Rows.Add(new MessageRow(g.Key.Severity, _l.Format(open ? "messages.group.open" : "messages.group", Stem(Text(list[0])), list.Count),
                Elements(entities), entities) { GroupCode = key });
            if (open)
            {
                foreach (var m in list)
                    Rows.Add(new MessageRow(m.Severity, Text(m), Elements(m.Entities), m.Entities) { IsChild = true });
            }
        }

        var errors = _messages.Count(m => m.Severity == MessageSeverity.Error);
        var warnings = _messages.Count(m => m.Severity == MessageSeverity.Warning);
        Title = Rows.Count == 0 ? _l["pane.messages"] : _l.Format("pane.messages.count", errors, warnings);
        EmptyText = _l["messages.empty"];
        OnPropertyChanged(nameof(HasNoMessages));
    }
}
