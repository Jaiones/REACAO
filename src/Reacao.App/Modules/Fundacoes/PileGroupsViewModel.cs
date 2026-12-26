using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Reacao.App.Localization;
using Reacao.App.ViewModels;
using Reacao.Codes;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Results;

namespace Reacao.App.Modules.Fundacoes;

/// <summary>Uma estaca na tabela: reações, recalque e aproveitamentos já em texto.</summary>
public sealed record PileRowText(int Node, string X, string Y, string Max, string Min, string Design, string Settlement, string Utilization, string Punching, bool Ok);

/// <summary>
/// Aba das estacas em grupo da janela de Fundações (formato 44, ADR 0268): cria e muda o grupo com as molas dos nós
/// (<see cref="PileGroupEdits"/>) e mostra, do último cálculo, reação, recalque, carga admissível e punção de cada estaca
/// (<see cref="SlabChecks.PileGroups"/>).
/// </summary>
public sealed partial class PileGroupsViewModel(Localizer l, Func<ResultSet> results, Action<EditCommand>? run) : ObservableObject
{
    private ModelDocument _document = ModelDocument.Empty();
    private IReadOnlyCollection<int> _picked = [];
    private bool _refreshing;

    public ObservableCollection<Choice<PileGroup>> Groups { get; } = [];

    public ObservableCollection<PileRowText> Rows { get; } = [];

    public ObservableCollection<FootingCheckRow> Checks { get; } = [];

    public ObservableCollection<string> Notes { get; } = [];

    [ObservableProperty] private Choice<PileGroup>? _group;
    [ObservableProperty] private string _nodes = "";
    [ObservableProperty] private string _diameter = "";
    [ObservableProperty] private string _radius = "";
    [ObservableProperty] private string _interaction = "";
    [ObservableProperty] private string _vertical = "";
    [ObservableProperty] private string _horizontal = "";
    [ObservableProperty] private string _capacity = "";
    [ObservableProperty] private string _error = "";
    [ObservableProperty] private string _summary = "";
    [ObservableProperty] private FootingCheckRow? _selectedCheck;

    /// <summary>Relê os grupos do documento; os campos só mudam se o grupo escolhido mudou de fato.</summary>
    public void Refresh(ModelDocument d, SelectionSet selection)
    {
        _document = d;
        _picked = [.. selection.Nodes.Union(selection.Supports)];
        if (d.PileGroups.SequenceEqual(Groups.Select(g => g.Value)))
            return;
        var id = Group?.Value.Id;
        _refreshing = true;
        Groups.Clear();
        foreach (var g in d.PileGroups)
            Groups.Add(new(l.Format("piles.item", g.Id, g.Nodes.Count), g));
        Group = Groups.FirstOrDefault(g => g.Value.Id == id) ?? (id is null ? Groups.FirstOrDefault() : null);
        _refreshing = false;
        Show(Group?.Value);
    }

    partial void OnGroupChanged(Choice<PileGroup>? value)
    {
        if (!_refreshing)
            Show(value?.Value);
    }

    private void Show(PileGroup? g)
    {
        Clear();
        if (g is null)
            return;
        Nodes = string.Join(", ", g.Nodes);
        Diameter = Num(g.Diameter);
        Radius = Num(g.InfluenceRadius);
        Interaction = Num(g.Interaction);
        Capacity = g.Capacity is { } c ? Num(c) : "";
        var springs = _document.Supports.GetValueOrDefault(g.Nodes[0])?.Springs;
        Vertical = springs is null ? "" : Num(springs[2]);
        Horizontal = springs is null ? "" : Num(springs[0]);
    }

    private void Clear()
    {
        Error = Summary = "";
        Rows.Clear();
        Checks.Clear();
        Notes.Clear();
        SelectedCheck = null;
    }

    /// <summary>Campos livres para um grupo novo; os valores do solo e da estaca ficam, para repetir.</summary>
    [RelayCommand]
    private void New()
    {
        Group = null;
        Nodes = "";
        Clear();
    }

    [RelayCommand]
    private void FromSelection()
    {
        Error = _picked.Count == 0 ? l["piles.error.selection"] : "";
        if (_picked.Count > 0)
            Nodes = string.Join(", ", _picked);
    }

    [RelayCommand]
    private void Save()
    {
        Error = "";
        if (run is null)
            return;
        var parts = Nodes.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries);
        var ids = parts.Select(t => int.TryParse(t, NumberStyles.None, CultureInfo.InvariantCulture, out var v) ? v : -1).ToList();
        double? Read(string s) => FoundationsViewModel.ParseNumber(s);
        var free = Capacity.Trim().Length == 0;
        if (ids.Contains(-1) || Read(Diameter) is not { } d || Read(Radius) is not { } r || Read(Interaction) is not { } xi
            || Read(Vertical) is not { } kv || (Horizontal.Trim().Length == 0 ? 0 : Read(Horizontal)) is not { } kh || (!free && Read(Capacity) is null))
        {
            Error = l["piles.error.number"];
            return;
        }

        var id = Group?.Value.Id ?? PileGroupEdits.NextId(_document);
        try
        {
            run(PileGroupEdits.Set(new PileGroup(id, ids, d, r, xi) { Capacity = free ? null : Read(Capacity) }, kv, kh));
            Group = Groups.FirstOrDefault(g => g.Value.Id == id);
        }
        catch (ArgumentException e)
        {
            Error = e.Message;
        }
    }

    [RelayCommand]
    private void Delete()
    {
        if (run is null || Group is not { } g)
            return;
        run(PileGroupEdits.Remove([g.Value.Id]));
        New();
    }

    /// <summary>Reações, recalque e verificações do grupo escolhido, pelo último cálculo.</summary>
    [RelayCommand]
    private void Check()
    {
        Clear();
        var set = results();
        if (Group is not { } chosen)
        {
            Error = l["piles.error.save"];
            return;
        }

        if (set.Model is null)
        {
            Error = l["foundations.error.noResults"];
            return;
        }

        var check = SlabChecks.PileGroups(ModelBridge.ToModel(_document), set).First(c => c.Group.Id == chosen.Value.Id);
        foreach (var p in check.Piles)
        {
            Rows.Add(new PileRowText(p.Node, Num(p.X), Num(p.Y), Text(p.Max, "0.0"), Text(p.Min, "0.0"), Text(p.Design, "0.0"), Text(p.Settlement * 1000, "0.00"),
                Text(p.Utilization, "0.00"), Text(p.Punching, "0.00"), !(p.Utilization > 1 || p.Punching > 1)));
        }

        foreach (var c in check.Result.Checks)
            Checks.Add(new FootingCheckRow(c.Title, c.Combination, Text(c.Utilization, "0.00"), c.Ok,
                string.Join("\n", c.Trail.Symbols.Select(x => $"{x.Name} = {x.Value.ToString("G5", l.Culture)} {x.Unit}: {x.Meaning}").Prepend(c.Trail.ToText()))));
        foreach (var n in check.Result.Notes)
            Notes.Add(n.Message);
        SelectedCheck = Checks.FirstOrDefault(c => !c.Ok) ?? Checks.FirstOrDefault();
        var fails = check.Result.Checks.Count(c => !c.Ok) + check.Result.Notes.Count(n => n.Kind == CriteriaIssueKind.Error);
        Summary = fails == 0 ? l["foundations.ok"] : l.Format("foundations.fail", fails);
    }

    private string Num(double v) => v.ToString("0.###", l.Culture);

    private string Text(double? v, string format) => v is not { } x ? "—" : double.IsFinite(x) ? x.ToString(format, l.Culture) : "∞";
}
