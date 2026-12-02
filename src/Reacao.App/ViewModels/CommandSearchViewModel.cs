using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using Reacao.App.Commands;
using Reacao.App.Localization;

namespace Reacao.App.ViewModels;

/// <summary>Resultado da busca de comandos.</summary>
public sealed class CommandSearchItem(RibbonButtonViewModel button, string where)
{
    public RibbonButtonViewModel Button { get; } = button;

    public string Label => Button.Label;

    /// <summary>Aba e grupo, ou o estado do comando quando ele ainda não está pronto.</summary>
    public string Where { get; } = where;

    public bool IsEnabled => Button.IsEnabled;
}

/// <summary>
/// Busca de comandos pelo nome, no idioma atual, sem diferenciar acentos e maiúsculas (Ctrl+K).
/// </summary>
public sealed partial class CommandSearchViewModel(CommandRegistry registry, Localizer l) : ObservableObject
{
    private const int MaxResults = 8;

    public ObservableCollection<CommandSearchItem> Results { get; } = [];

    [ObservableProperty]
    private string _query = "";

    [ObservableProperty]
    private CommandSearchItem? _selected;

    [ObservableProperty]
    private bool _isOpen;

    partial void OnQueryChanged(string value)
    {
        Results.Clear();
        var q = Fold(value.Trim());
        if (q.Length == 0)
        {
            IsOpen = false;
            return;
        }

        var matches = registry.All
            .Select(c => (c, label: l[c.LabelKey]))
            .Where(x => Fold(x.label).Contains(q, StringComparison.Ordinal) || x.c.Id.Contains(q, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(x => x.c.IsEnabled)
            .ThenBy(x => Fold(x.label).IndexOf(q, StringComparison.Ordinal) is var i && i < 0 ? int.MaxValue : i)
            .Take(MaxResults);

        foreach (var (c, _) in matches)
        {
            var where = c.Status switch
            {
                CommandStatus.Ready => $"{l["tab." + c.Tab.ToString().ToLowerInvariant()]} › {l[c.Group]}",
                CommandStatus.InDevelopment => l.Format("status.inDevelopment.short", c.AvailableIn),
                _ => l.Format("status.planned.short", c.AvailableIn),
            };
            Results.Add(new CommandSearchItem(new RibbonButtonViewModel(c, registry, l), where));
        }

        Selected = Results.FirstOrDefault(r => r.IsEnabled) ?? Results.FirstOrDefault();
        IsOpen = Results.Count > 0;
    }

    /// <summary>Executa o comando escolhido (Enter). Devolve falso se ele não estiver pronto.</summary>
    public bool RunSelected()
    {
        if (Selected is null || !Selected.IsEnabled)
            return false;
        var ok = registry.Run(Selected.Button.Id);
        Clear();
        return ok;
    }

    public void Clear()
    {
        Query = "";
        IsOpen = false;
    }

    /// <summary>Tira acentos e passa para minúsculas, para a busca achar "analise" em "Análise".</summary>
    internal static string Fold(string s)
    {
        var d = s.Normalize(NormalizationForm.FormD);
        var b = new StringBuilder(d.Length);
        foreach (var ch in d)
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark)
                b.Append(char.ToLowerInvariant(ch));
        return b.ToString();
    }
}
