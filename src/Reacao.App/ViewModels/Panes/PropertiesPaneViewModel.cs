using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Dock.Model.Mvvm.Controls;
using Reacao.App.Localization;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;

namespace Reacao.App.ViewModels.Panes;

/// <summary>Linha "nome: valor" do painel Propriedades.</summary>
public sealed record PropertyRow(string Name, string Value);

/// <summary>
/// Painel Propriedades: filtro de seleção e resumo do que está selecionado (roteiro v0.2, item 4).
/// A edição das propriedades, uma a uma ou em lote, entra no item 6.
/// </summary>
public sealed partial class PropertiesPaneViewModel : Tool
{
    private readonly Localizer _l;
    private SelectionSet _selection = SelectionSet.Empty;
    private ModelDocument _document = ModelDocument.Empty();

    public PropertiesPaneViewModel(Localizer l, InteractionState? interaction = null)
    {
        _l = l;
        Interaction = interaction ?? new InteractionState();
        Interaction.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(InteractionState.Tool))
                RefreshTool();
        };
        Id = "Properties";
        CanClose = false;
        Refresh();
        _l.LanguageChanged += (_, _) => Refresh();
    }

    /// <summary>Filtro de seleção (ligado às caixas do painel).</summary>
    public InteractionState Interaction { get; }

    public ObservableCollection<PropertyRow> Rows { get; } = [];

    /// <summary>Executor das ferramentas (opções da ferramenta ativa).</summary>
    [ObservableProperty]
    private ToolRunner? _tools;

    [ObservableProperty]
    private string _toolTitle = "";

    public bool ShowTool => Interaction.Tool != ToolMode.Select;

    public bool ShowSelectionPanel => !ShowTool;

    public bool IsMemberTool => Interaction.Tool == ToolMode.Member;

    public bool IsSupportTool => Interaction.Tool == ToolMode.Support;

    public bool IsNodalLoadTool => Interaction.Tool == ToolMode.NodalLoad;

    public bool IsMemberLoadTool => Interaction.Tool == ToolMode.MemberLoad;

    public bool IsArrayTool => Interaction.Tool == ToolMode.Array;

    private void RefreshTool()
    {
        ToolTitle = ShowTool ? _l[ToolTitleKey(Interaction.Tool)] : "";
        foreach (var n in new[] { nameof(ShowTool), nameof(ShowSelectionPanel), nameof(IsMemberTool), nameof(IsSupportTool),
                     nameof(IsNodalLoadTool), nameof(IsMemberLoadTool), nameof(IsArrayTool) })
            OnPropertyChanged(n);
    }

    private static string ToolTitleKey(ToolMode t) => t switch
    {
        ToolMode.Node => "cmd.model.node",
        ToolMode.Member => "cmd.model.member",
        ToolMode.Support => "cmd.model.support",
        ToolMode.NodalLoad => "cmd.loads.nodal",
        ToolMode.MemberLoad => "cmd.loads.member",
        _ => "cmd.edit." + t.ToString().ToLowerInvariant(),
    };

    [ObservableProperty]
    private bool _hasSelection;

    [ObservableProperty]
    private string _selectionTitle = "";

    [ObservableProperty]
    private string _emptyTitle = "";

    [ObservableProperty]
    private string _emptyHint = "";

    [ObservableProperty]
    private string _filterTitle = "";

    [ObservableProperty]
    private string _filterNodesLabel = "";

    [ObservableProperty]
    private string _filterMembersLabel = "";

    [ObservableProperty]
    private string _comingSoon = "";

    /// <summary>Mostra o resumo da seleção.</summary>
    public void Show(SelectionSet selection, ModelDocument document)
    {
        _selection = selection;
        _document = document;
        Rows.Clear();
        HasSelection = !selection.IsEmpty;
        if (selection.IsEmpty)
            return;

        var c = _l.Culture;
        if (selection.Count == 1 && selection.Nodes.Count == 1 && document.Nodes.TryGetValue(selection.Nodes.Min, out var n))
        {
            SelectionTitle = _l.Format("properties.node", n.Id);
            Rows.Add(new("X", n.X.ToString("0.000", c) + " m"));
            Rows.Add(new("Y", n.Y.ToString("0.000", c) + " m"));
            Rows.Add(new("Z", n.Z.ToString("0.000", c) + " m"));
            Rows.Add(new(_l["properties.support"], document.Supports.ContainsKey(n.Id) ? _l["properties.yes"] : _l["properties.no"]));
            return;
        }

        if (selection.Count == 1 && selection.Members.Count == 1 && document.Members.TryGetValue(selection.Members.Min, out var m))
        {
            SelectionTitle = _l.Format("properties.member", m.Id);
            var a = document.Nodes.GetValueOrDefault(m.Start.Id) ?? m.Start;
            var b = document.Nodes.GetValueOrDefault(m.End.Id) ?? m.End;
            var length = Math.Sqrt(Math.Pow(b.X - a.X, 2) + Math.Pow(b.Y - a.Y, 2) + Math.Pow(b.Z - a.Z, 2));
            Rows.Add(new(_l["properties.nodes"], $"{a.Id} → {b.Id}"));
            Rows.Add(new(_l["properties.section"], m.Section.Name));
            Rows.Add(new(_l["properties.material"], m.Material.Name));
            Rows.Add(new(_l["properties.length"], length.ToString("0.000", c) + " m"));
            return;
        }

        SelectionTitle = _l.Format("properties.many", selection.Count);
        if (!selection.Nodes.IsEmpty)
            Rows.Add(new(_l["properties.nodesCount"], selection.Nodes.Count.ToString(c)));
        if (!selection.Members.IsEmpty)
        {
            Rows.Add(new(_l["properties.membersCount"], selection.Members.Count.ToString(c)));
            var sections = selection.Members.Where(document.Members.ContainsKey)
                .GroupBy(id => document.Members[id].Section.Name)
                .OrderByDescending(g => g.Count());
            foreach (var g in sections)
                Rows.Add(new("  " + g.Key, g.Count().ToString(c)));
        }
    }

    private void Refresh()
    {
        Title = _l["pane.properties"];
        EmptyTitle = _l["properties.empty.title"];
        EmptyHint = _l["properties.empty.hint"];
        FilterTitle = _l["properties.filter"];
        FilterNodesLabel = _l["properties.filter.nodes"];
        FilterMembersLabel = _l["properties.filter.members"];
        ComingSoon = _l["properties.editSoon"];
        RefreshTool();
        Show(_selection, _document);
    }
}
