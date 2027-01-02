using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dock.Model.Mvvm.Controls;
using Reacao.App.Localization;
using Reacao.Codes;
using Reacao.Codes.Design;
using Reacao.Codes.Memorial;
using Reacao.Core.Model;
using Reacao.Editor.Results;

using Reacao.App.ViewModels;

namespace Reacao.App.ViewModels.Panes;

/// <summary>Um grupo do resumo: quantos elementos atendem, atendem com pendência, não atendem e não foram verificados.</summary>
public sealed record SummaryGroupRow(string Group, int Ok, int Pending, int Fails, int NotChecked);

/// <summary>Um elemento que pede atenção (não atende, com pendência ou não verificado), com a barra ou o nó do modelo.</summary>
public sealed record SummaryItemRow(string Status, string Name, string Governing, string Group, int? Member, int? Node)
{
    /// <summary>Por que não atende de todo (pendência ou "não verificada") e o que fazer; vazio quando só reprova.</summary>
    public string Why { get; init; } = "";
}

/// <summary>
/// Resumo do projeto numa tela só, com as mesmas contas do memorial (<see cref="Reacao.Editor.Reports.ProjectMemorial"/>):
/// por grupo o que passa e o que não passa, a lista do que pede atenção (clicar leva ao elemento no 3D), as pendências do
/// projeto e as taxas de aço e de concreto.
/// </summary>
public sealed partial class ProjectSummaryViewModel : Document
{
    private readonly Localizer _l;

    public ProjectSummaryViewModel(Localizer l)
    {
        _l = l;
        Id = "ProjectSummary";
        CanClose = true;
        CanFloat = true;
        Title = l["summary.title"];
        l.OnLanguageChange(this, () => Title = _l["summary.title"]);
    }

    public ObservableCollection<SummaryGroupRow> Groups { get; } = [];

    public ObservableCollection<SummaryItemRow> Items { get; } = [];

    public ObservableCollection<string> Pendencies { get; } = [];

    /// <summary>Pendências iguais juntas (por motivo) da última atualização, contra a segurança primeiro.</summary>
    public IReadOnlyList<PendingGroups.Group> PendingGroupsFound { get; private set; } = [];

    public ObservableCollection<string> Rates { get; } = [];

    [ObservableProperty]
    private SummaryItemRow? _selected;

    [ObservableProperty]
    private string _message = "";

    /// <summary>A conclusão do memorial, a mesma frase (conta as tabelas em vermelho dos capítulos, que a lista não mostra).</summary>
    [ObservableProperty]
    private string _conclusion = "";

    [ObservableProperty]
    private bool _isBusy;

    /// <summary>Resultados do último cálculo e o modelo do documento.</summary>
    public Func<(ResultSet Set, StructuralModel Document)>? Source { get; init; }

    /// <summary>Monta o memorial (padrão: <see cref="Reacao.Editor.Reports.ProjectMemorial.Build"/>); a janela passa a montagem guardada.</summary>
    public MemorialBuild? Builder { get; init; }

    /// <summary>Quem mostra o andamento e o Cancelar (a janela principal); sem janela, roda direto.</summary>
    public ILongWork Work { get; init; } = DirectWork.Instance;

    /// <summary>Leva o 3D até a barra.</summary>
    public Action<int>? SelectMember { get; init; }

    /// <summary>Leva o 3D até o nó (ligação, fundação).</summary>
    public Action<int>? SelectNode { get; init; }

    /// <summary>Abre a folha da barra (duplo clique numa linha com barra).</summary>
    public Action<int>? OpenMember { get; init; }

    /// <summary>Duplo clique na linha: a folha da barra, se a linha for de uma barra.</summary>
    public void OpenSelected()
    {
        if (Selected?.Member is { } m)
            OpenMember?.Invoke(m);
    }

    partial void OnSelectedChanged(SummaryItemRow? value)
    {
        if (value?.Member is { } m)
            SelectMember?.Invoke(m);
        else if (value?.Node is { } n)
            SelectNode?.Invoke(n);
    }

    private int _run;

    [RelayCommand]
    public async Task RefreshAsync()
    {
        var run = ++_run; // só a última atualização preenche a tela
        if (Source?.Invoke() is not { Set.Model: not null } source)
        {
            Groups.Clear();
            Items.Clear();
            Pendencies.Clear();
            Rates.Clear();
            Conclusion = "";
            Message = _l["memorial.noResults"];
            return;
        }

        IsBusy = true;
        Message = _l["memorial.running"];
        ApostilaDocument doc;
        try
        {
            var (set, model) = source;
            var build = Builder ?? Reacao.Editor.Reports.ProjectMemorial.BuildWithProgress;
            doc = await Work.RunAsync(_l["progress.stage.memorial"], (progress, token) => build(model, set, ApostilaLevel.Summary, null, progress, token));
        }
        catch (OperationCanceledException)
        {
            Message = _l["checks.cancelled"];
            return;
        }
        finally
        {
            IsBusy = false;
        }

        if (run != _run)
            return;
        Groups.Clear();
        Items.Clear();
        Pendencies.Clear();
        Rates.Clear();
        var c = _l.Culture;
        foreach (var g in doc.Elements.GroupBy(e => e.Group))
        {
            Groups.Add(new SummaryGroupRow(g.Key, g.Count(e => e.Status == CheckStatus.Ok && !e.Pending), g.Count(e => e.Pending),
                g.Count(e => e.Status == CheckStatus.Fails), g.Count(e => e.Status == CheckStatus.NotChecked)));
        }

        // Primeiro o que não atende (do maior aproveitamento), depois as pendências e os não verificados.
        foreach (var e in doc.Elements.Where(e => e.Status != CheckStatus.Ok || e.Pending)
                     .OrderBy(e => e.Status == CheckStatus.Fails ? 0 : e.Pending ? 1 : 2).ThenByDescending(e => e.Governing?.Utilization ?? 0))
        {
            var status = e.Status == CheckStatus.Fails ? _l["summary.fails"] : e.Pending ? _l["summary.pending"] : _l["summary.notChecked"];
            var governing = e.Governing is { } gov ? $"{gov.Utilization.ToString("P0", c)} — {gov.Title}"
                : e.Notes.FirstOrDefault()?.Message ?? "";
            // A pendência e a recusa vêm com o motivo e o que fazer (PendingReasons): antes a linha dizia só "98 % — Abertura de
            // fissuras" numa viga com a sobrecarga sem alternância, e o motivo ficava no memorial.
            var why = e.Status == CheckStatus.Fails ? null
                : e.Pending ? e.Notes.FirstOrDefault(PendingChecks.IsPending)
                : e.Notes.FirstOrDefault(n => n.Kind == CriteriaIssueKind.Error) ?? e.Notes.FirstOrDefault();
            Items.Add(new SummaryItemRow(status, e.Name, governing, e.Group, e.Member, e.Node)
            {
                Why = why is null ? "" : why.Message + (PendingReasons.IsKnown(why.Id) ? " " + PendingReasons.Of(why.Id).Action : ""),
            });
        }

        // Linhas em vermelho ou laranja dos capítulos (lajes, punção, fundações, estabilidade…): sem isso a laje com pendência
        // só aparecia na tabela do memorial (as 16 nervuradas do prédio de Paiva). As barras já entram acima, pelos elementos.
        foreach (var ch in doc.Chapters.Where(ch => ch.Title is not ("Resumo dos resultados" or "Armadura das vigas e dos pilares")))
            foreach (var t in ch.Tables)
                foreach (var i in t.Failing.Order().Concat(t.Pending.Except(t.Failing).Order()).Where(i => i < t.Rows.Count))
                {
                    var row = t.Rows[i];
                    var table = t.Title.Split(" (")[0];
                    Items.Add(new SummaryItemRow(t.Failing.Contains(i) ? _l["summary.fails"] : _l["summary.pending"], row[0],
                        table, ch.Title, null, null) { Why = row[^1] });
                }

        foreach (var line in doc.Outside)
            Pendencies.Add(line);
        PendingGroupsFound = PendingGroups.Of(doc.Elements);
        foreach (var t in doc.Chapters.Where(ch => ch.Title == "Quantitativos e taxas").SelectMany(ch => ch.Tables))
            foreach (var r in t.Rows)
                Rates.Add(r[3] == "—" ? $"{r[0]}: {r[1]} ({r[2]})" : $"{r[0]}: {r[3]} ({r[1]} / {r[2]})");

        Conclusion = doc.Opening.SelectMany(ch => ch.Paragraphs).LastOrDefault(p => p.StartsWith("Conclusão:", StringComparison.Ordinal)) ?? "";
        var all = doc.Elements.Count;
        var fails = doc.Elements.Count(e => e.Status == CheckStatus.Fails);
        var open = doc.Elements.Count(e => e.Status == CheckStatus.NotChecked || e.Pending);
        var rows = Items.Count - fails - open;
        Message = _l.Format("summary.message", all, fails, open, Pendencies.Count) + (rows > 0 ? " " + _l.Format("summary.message.rows", rows) : "");
    }
}
