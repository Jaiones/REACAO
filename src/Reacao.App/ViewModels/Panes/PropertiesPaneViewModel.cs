using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dock.Model.Mvvm.Controls;
using Reacao.App.Localization;
using Reacao.Editor.Document;
using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Core.Model;
using Reacao.Editor.Editing;

namespace Reacao.App.ViewModels.Panes;

/// <summary>Carga de um elemento selecionado: caso (com a cor), texto e o botão para apagar.</summary>
public sealed partial class SelectionLoadRow(PropertiesPaneViewModel owner, LoadRef reference, string caseName, string swatch, string text, bool active)
{
    public LoadRef Ref { get; } = reference;

    public string CaseName { get; } = caseName;

    public string Swatch { get; } = swatch;

    public string Text { get; } = text;

    /// <summary>Carga do caso ativo (aparece em destaque).</summary>
    public bool IsActiveCase { get; } = active;

    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void Delete() => owner.DeleteLoad(this);
}

/// <summary>
/// Painel Propriedades: opções da ferramenta ativa, filtro de seleção e o inspetor da seleção, com edição em lote
/// (roteiro v0.2, itens 4 a 6).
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

    /// <summary>Executor das ferramentas (opções da ferramenta ativa).</summary>
    [ObservableProperty]
    private ToolRunner? _tools;

    [ObservableProperty]
    private string _toolTitle = "";

    /// <summary>Cor do caso ativo para a janela de carga (nula usa a do tema).</summary>
    [ObservableProperty]
    private Avalonia.Media.IBrush? _loadBrush;

    /// <summary>"Caso ativo: Q — sobrecarga" (ou o aviso para escolher um caso).</summary>
    [ObservableProperty]
    private string _activeCaseText = "";

    public void SetActiveCase(string? name, uint? color)
    {
        LoadBrush = color is { } c ? new Avalonia.Media.Immutable.ImmutableSolidColorBrush(Avalonia.Media.Color.FromUInt32(c)) : null;
        ActiveCaseText = name is null ? _l["load.noCase"] : _l.Format("load.activeCase", name);
        if (HasSelection)
            BuildSelectionLoads();
    }

    public bool ShowTool => Interaction.Tool != ToolMode.Select;

    public bool ShowSelectionPanel => !ShowTool;

    public bool IsMemberTool => Interaction.Tool == ToolMode.Member;

    public bool IsSupportTool => Interaction.Tool == ToolMode.Support;

    public bool IsNodalLoadTool => Interaction.Tool == ToolMode.NodalLoad;

    public bool IsMemberLoadTool => Interaction.Tool == ToolMode.MemberLoad;

    public bool IsArrayTool => Interaction.Tool == ToolMode.Array;

    public bool IsPlateTool => Interaction.Tool == ToolMode.Plate;

    public bool IsShellLoadTool => Interaction.Tool == ToolMode.ShellLoad;

    public bool IsPanelTool => Interaction.Tool == ToolMode.LoadPanel;

    [RelayCommand]
    private void FinishPanel() => Tools?.FinishPanel();

    /// <summary>Fecha o contorno da placa e gera a malha (botão da ferramenta, além do clique no primeiro canto).</summary>
    [RelayCommand]
    private void FinishPlate() => Tools?.FinishPlate();

    private void RefreshTool()
    {
        ToolTitle = ShowTool ? _l[ToolTitleKey(Interaction.Tool)] : "";
        foreach (var n in new[] { nameof(ShowTool), nameof(ShowSelectionPanel), nameof(IsMemberTool), nameof(IsSupportTool),
                     nameof(IsNodalLoadTool), nameof(IsMemberLoadTool), nameof(IsArrayTool), nameof(IsPlateTool), nameof(IsShellLoadTool), nameof(IsPanelTool) })
            OnPropertyChanged(n);
    }

    private static string ToolTitleKey(ToolMode t) => t switch
    {
        ToolMode.Node => "cmd.model.node",
        ToolMode.Member => "cmd.model.member",
        ToolMode.Support => "cmd.model.support",
        ToolMode.NodalLoad => "cmd.loads.nodal",
        ToolMode.MemberLoad => "cmd.loads.member",
        ToolMode.Plate => "cmd.model.slab",
        ToolMode.ShellLoad => "cmd.loads.surface",
        ToolMode.LoadPanel => "cmd.loads.panel",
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


    /// <summary>Cargas nos nós e barras selecionados, em todos os casos (item 4 da segunda avaliação, ADR 0028).</summary>
    public ObservableCollection<SelectionLoadRow> SelectionLoads { get; } = [];

    public bool HasSelectionLoads => SelectionLoads.Count > 0;

    /// <summary>Casos para onde copiar as cargas da seleção (todos menos o ativo).</summary>
    public ObservableCollection<Choice<int>> CopyTargets { get; } = [];

    [ObservableProperty]
    private Choice<int>? _copyTarget;

    /// <summary>Abre a janela Tipo de barra (flambagem, flecha, disposição) para as barras selecionadas.</summary>
    public Action? OpenMemberDesign { get; set; }

    public bool HasMembersSelected => HasSelection && !_selection.Members.IsEmpty;

    [RelayCommand]
    private void ShowMemberDesign() => OpenMemberDesign?.Invoke();

    /// <summary>Caso ativo (chave), para apagar e copiar só as cargas dele; a janela principal liga.</summary>
    public Func<int?>? ActiveCaseKey { get; set; }

    [ObservableProperty]
    private string _loadsMessage = "";

    private void BuildSelectionLoads()
    {
        SelectionLoads.Clear();
        CopyTargets.Clear();
        var active = ActiveCaseKey?.Invoke();
        for (var i = 0; i < _document.LoadCases.Count; i++)
        {
            var c = _document.LoadCases[i];
            var swatch = CasePalette.Hex(i);
            foreach (var r in LoadEdits.On(_document, _selection, c.Key))
                SelectionLoads.Add(new SelectionLoadRow(this, r, c.Name, swatch, LoadText.Describe(r.Load, _l), c.Key == active));
            if (c.Key != active)
                CopyTargets.Add(new Choice<int>(c.Name, c.Key));
        }

        CopyTarget = CopyTargets.FirstOrDefault();
        OnPropertyChanged(nameof(HasSelectionLoads));
    }

    internal void DeleteLoad(SelectionLoadRow row) => Run(PropertyEdits.DeleteLoads(row.Ref.CaseKey, [row.Ref.Index]));

    /// <summary>Apaga as cargas da seleção no caso ativo.</summary>
    [RelayCommand]
    private void DeleteActiveCaseLoads()
    {
        if (ActiveCaseKey?.Invoke() is { } key)
            Run(LoadEdits.DeleteOn(_selection, key));
    }

    /// <summary>Apaga as cargas da seleção em todos os casos.</summary>
    [RelayCommand]
    private void DeleteAllLoads() => Run(LoadEdits.DeleteOn(_selection));

    /// <summary>Copia as cargas da seleção do caso ativo para o caso escolhido.</summary>
    [RelayCommand]
    private void CopyLoads()
    {
        if (ActiveCaseKey?.Invoke() is not { } from || CopyTarget is not { } to)
            return;
        var count = LoadEdits.On(_document, _selection, from).Count;
        LoadsMessage = Run(LoadEdits.CopyTo(from, to.Value, _selection)) ? _l.Format("selectionLoads.copied", count, to.Label) : _l["selectionLoads.nothing"];
    }

    /// <summary>Campos do inspetor para a seleção atual.</summary>
    public ObservableCollection<InspectorField> Fields { get; } = [];

    /// <summary>Executa uma edição no documento (com desfazer); a janela principal liga à sessão.</summary>
    public Func<EditCommand, bool>? Execute { get; set; }

    /// <summary>Abre a escolha de seção no catálogo (nulo se o usuário cancelar).</summary>
    public Func<string?, Task<Section?>>? PickSection { get; set; }

    /// <summary>Mostra a seleção com os campos editáveis (em lote quando há mais de um elemento).</summary>
    public void Show(SelectionSet selection, ModelDocument document)
    {
        _selection = selection.Prune(document);
        _document = document;
        Fields.Clear();
        LoadsMessage = "";
        HasSelection = !_selection.IsEmpty;
        if (_selection.IsEmpty)
        {
            SelectionLoads.Clear();
            OnPropertyChanged(nameof(HasSelectionLoads));
            return;
        }

        SelectionTitle = _selection.Count == 1
            ? _selection.Nodes.Count == 1 ? _l.Format("properties.node", _selection.Nodes.Min)
            : _selection.Members.Count == 1 ? _l.Format("properties.member", _selection.Members.Min)
            : _l.Format("properties.panel", _selection.Panels.Min)
            : _l.Format("properties.many", _selection.Count);
        if (!_selection.Nodes.IsEmpty)
            AddNodeFields();
        if (!_selection.Members.IsEmpty)
            AddMemberFields();
        if (!_selection.Panels.IsEmpty)
            AddPanelFields();
        if (!_selection.Nodes.IsEmpty || !_selection.Members.IsEmpty)
            AddLayerField();
        BuildSelectionLoads();
        OnPropertyChanged(nameof(HasMembersSelected));
    }

    /// <summary>Panos de carga (ADR 0031): distribuição, direção do vão e carga no caso ativo.</summary>
    private void AddPanelFields()
    {
        var ids = _selection.Panels;
        var panels = ids.Select(id => _document.LoadPanels[id]).ToList();
        if (_selection.Count > ids.Count)
            Fields.Add(new HeaderField(_l.Format("properties.header.panels", ids.Count)));
        if (ids.Count == 1)
            Fields.Add(new ReadOnlyField(_l["properties.panel.area"], PanelEdits.Area(panels[0]).ToString("0.##", _l.Culture) + " m²"));

        // Distribuição: duas direções, ou numa direção com o vão em X ou em Y (o núcleo projeta no plano do pano).
        object Mode(Reacao.Core.Model.LoadPanel p) => p.Distribution == Reacao.Core.Model.PanelDistribution.TwoWay ? "two"
            : p.SpanDirection is { } v && Math.Abs(v.X) >= Math.Abs(v.Y) ? "x" : "y";
        var modes = panels.Select(Mode).Distinct().ToList();
        Fields.Add(new ChoiceField(_l["properties.panel.distribution"],
            [new(_l["panel.mode.two"], "two"), new(_l["panel.mode.x"], "x"), new(_l["panel.mode.y"], "y")],
            modes.Count == 1 ? modes[0] : null,
            v => Run((string)v switch
            {
                "two" => PanelEdits.SetDistribution(ids, Reacao.Core.Model.PanelDistribution.TwoWay, null),
                "x" => PanelEdits.SetDistribution(ids, Reacao.Core.Model.PanelDistribution.OneWay, new Reacao.Editor.Scene.Vec3(1, 0, 0)),
                _ => PanelEdits.SetDistribution(ids, Reacao.Core.Model.PanelDistribution.OneWay, new Reacao.Editor.Scene.Vec3(0, 1, 0)),
            }), Many));

        if (ActiveCaseKey?.Invoke() is { } key)
        {
            var loads = ids.Select(id => PanelEdits.LoadIn(_document, id, key)).Distinct().ToList();
            Fields.Add(new TextField(_l["properties.panel.load"], loads.Count == 1 ? loads[0].ToString("0.###", _l.Culture) : "", Many, text =>
            {
                if (Number(text, out var q) is { } error)
                    return error;
                Run(PanelEdits.SetLoad(ids, key, q));
                return null;
            }, "kN/m²"));
        }
    }

    /// <summary>Camada da seleção inteira (nós, barras e os apoios dos nós), quando o modelo tem camadas (ADR 0026).</summary>
    private void AddLayerField()
    {
        if (_document.Layers.IsEmpty)
            return;
        var common = LayerEdits.CommonLayer(_document, _selection);
        var items = new[] { new Choice<object>(_l["layers.none"], "") }
            .Concat(_document.Layers.Select(l => new Choice<object>(l.Visible ? l.Name : l.Name + " " + _l["project.layer.hidden"], l.Name)));
        Fields.Add(new ChoiceField(_l["inspector.layer"], items, common == "*" ? null : common ?? "",
            v => Run(LayerEdits.Assign(_selection, (string)v is { Length: > 0 } name ? name : null)), Many));
    }

    private string Many => _l["properties.many.placeholder"];

    private static string? Common<T>(IEnumerable<T> values, Func<T, string> text)
    {
        var distinct = values.Select(text).Distinct().Take(2).ToList();
        return distinct.Count == 1 ? distinct[0] : null;
    }

    private bool Run(EditCommand edit) => Execute?.Invoke(edit) ?? false;

    private string? Number(string text, out double value)
    {
        var t = text.Trim().Replace('−', '-').Replace(',', '.');
        if (double.TryParse(t, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out value) && double.IsFinite(value))
            return null;
        return _l["properties.error.number"];
    }

    private void AddNodeFields()
    {
        var ids = _selection.Nodes;
        var nodes = ids.Select(id => _document.Nodes[id]).ToList();
        var c = _l.Culture;
        if (!_selection.Members.IsEmpty)
            Fields.Add(new HeaderField(_l.Format("properties.header.nodes", ids.Count)));

        TextField Coord(string name, Func<Node, double> get, Func<double, EditCommand> edit) =>
            new(name, Common(nodes, n => get(n).ToString("0.####", c)) ?? "", Many, text =>
            {
                if (Number(text, out var v) is { } error)
                    return error;
                Run(edit(Math.Round(v, 6)));
                return null;
            }, "m");

        Fields.Add(Coord("X", n => n.X, v => PropertyEdits.SetNodes(ids, v, null, null)));
        Fields.Add(Coord("Y", n => n.Y, v => PropertyEdits.SetNodes(ids, null, v, null)));
        Fields.Add(Coord("Z", n => n.Z, v => PropertyEdits.SetNodes(ids, null, null, v)));

        var kinds = nodes.Select(n => SupportOf(n.Id)).Distinct().ToList();
        Fields.Add(new ChoiceField(_l["properties.support"],
            Enum.GetValues<SupportType>().Select(t => new Choice<object>(_l["support." + t.ToString().ToLowerInvariant()], t)),
            kinds.Count == 1 ? kinds[0] : null,
            v => Run(DrawEdits.SetSupports(ids, (SupportType)v)), Many));
    }

    /// <summary>Tipo de apoio do nó na lista da ferramenta (nulo para apoios com molas ou restrições fora da lista).</summary>
    private object? SupportOf(int nodeId)
    {
        if (!_document.Supports.TryGetValue(nodeId, out var s))
            return SupportType.None;
        return Classification.SupportKind(s);
    }

    private void AddMemberFields()
    {
        var ids = _selection.Members;
        var members = ids.Select(id => _document.Members[id]).ToList();
        var c = _l.Culture;
        if (!_selection.Nodes.IsEmpty)
            Fields.Add(new HeaderField(_l.Format("properties.header.members", ids.Count)));

        if (members.Count == 1)
        {
            var m = members[0];
            var a = _document.Nodes.GetValueOrDefault(m.Start.Id) ?? m.Start;
            var b = _document.Nodes.GetValueOrDefault(m.End.Id) ?? m.End;
            var length = Math.Sqrt(Math.Pow(b.X - a.X, 2) + Math.Pow(b.Y - a.Y, 2) + Math.Pow(b.Z - a.Z, 2));
            Fields.Add(new ReadOnlyField(_l["properties.nodes"], $"{a.Id} → {b.Id}"));
            Fields.Add(new ReadOnlyField(_l["properties.length"], length.ToString("0.000", c) + " m"));
        }

        var section = Common(members, m => m.Section.Name);
        Fields.Add(new PickerField(_l["properties.section"], section ?? "", Many, async () =>
        {
            if (PickSection is null)
                return;
            var chosen = await PickSection(section);
            if (chosen is not null)
                Run(PropertyEdits.SetMembers(ids, new MemberChanges { Section = chosen }));
        }));

        var materials = MaterialChoices(_document);
        var material = Common(members, m => m.Material.Name);
        Fields.Add(new ChoiceField(_l["properties.material"], materials.Select(m => new Choice<object>(m.Name, m.Name)), material,
            v => Run(PropertyEdits.SetMembers(ids, new MemberChanges { Material = materials.First(m => m.Name == (string)v) })), Many));

        Fields.Add(new TextField(_l["properties.roll"], Common(members, m => (m.RollAngle * 180 / Math.PI).ToString("0.##", c)) ?? "", Many, text =>
        {
            if (Number(text, out var deg) is { } error)
                return error;
            Run(PropertyEdits.SetMembers(ids, new MemberChanges { RollAngle = deg * Math.PI / 180 }));
            return null;
        }, "°"));

        // Semirrígida: mola à rotação nas duas flexões (padrão 10 000 kN·m/rad, editável no campo de rigidez).
        var semiDefault = new EndConnection(My: 1e4, Mz: 1e4);
        Choice<object>[] Connections(object? current) =>
        [
            new(_l["properties.connection.rigid"], EndConnection.Rigid),
            new(_l["properties.connection.pinned"], EndConnection.Pinned),
            current is EndConnection { } cur && Classification.Of(cur) == JointKind.SemiRigid
                ? new(_l["properties.connection.semi"], cur)
                : new(_l["properties.connection.semi"], semiDefault),
        ];
        object? CommonConnection(Func<Member, EndConnection> get)
        {
            var list = members.Select(get).Distinct().ToList();
            return list.Count == 1 ? list[0] : null;
        }

        void Connection(string key, Func<Member, EndConnection> get, Func<EndConnection, MemberChanges> change)
        {
            var current = CommonConnection(get);
            Fields.Add(new ChoiceField(_l[key], Connections(current), current, v => Run(PropertyEdits.SetMembers(ids, change((EndConnection)v))), Many));
            if (current is EndConnection { } c && Classification.Of(c) == JointKind.SemiRigid)
            {
                Fields.Add(new TextField(_l["properties.connection.stiffness"], c.My.ToString("0.###", _l.Culture), "", text =>
                {
                    if (Number(text, out var k) is { } error)
                        return error;
                    if (k <= 0)
                        return _l["properties.connection.stiffness.positive"];
                    Run(PropertyEdits.SetMembers(ids, change(c with { My = k, Mz = k })));
                    return null;
                }, "kN·m/rad"));
            }
        }

        Connection("properties.connection.start", m => m.ConnectionAtStart, v => new MemberChanges { ConnectionAtStart = v });
        Connection("properties.connection.end", m => m.ConnectionAtEnd, v => new MemberChanges { ConnectionAtEnd = v });

        var behaviors = members.Select(m => m.Behavior).Distinct().ToList();
        Fields.Add(new ChoiceField(_l["properties.behavior"],
            Enum.GetValues<MemberBehavior>().Select(b => new Choice<object>(_l["behavior." + b], b)),
            behaviors.Count == 1 ? behaviors[0] : null,
            v => Run(PropertyEdits.SetMembers(ids, new MemberChanges { Behavior = (MemberBehavior)v })), Many));

        // Só tração ou só compressão (contraventamento, tirante, escora): a análise linear itera até cada barra ficar
        // no estado certo (ADR 0027).
        var axial = members.Select(m => m.AxialLimit).Distinct().ToList();
        Fields.Add(new ChoiceField(_l["properties.axial"],
            Enum.GetValues<AxialLimit>().Select(a => new Choice<object>(_l["axial." + a], a)),
            axial.Count == 1 ? axial[0] : null,
            v => Run(PropertyEdits.SetMembers(ids, new MemberChanges { AxialLimit = (AxialLimit)v })), Many));
    }

    /// <summary>Materiais oferecidos: os em uso e os aços e concretos usuais do catálogo.</summary>
    public static IReadOnlyList<Material> MaterialChoices(ModelDocument document)
    {
        var list = document.MaterialsInUse.ToList();
        void Add(Material m)
        {
            if (list.All(x => x.Name != m.Name))
                list.Add(m);
        }

        foreach (var g in new[] { SteelGrades.A572Grade50, SteelGrades.A36, SteelGrades.MR250, SteelGrades.AR350 })
            Add(g.ToCoreMaterial());
        foreach (var fck in new[] { 25.0, 30, 35, 40 })
            Add(Concrete.FromFck(fck).ToCoreMaterial());
        return list;
    }

    private void Refresh()
    {
        Title = _l["pane.properties"];
        EmptyTitle = _l["properties.empty.title"];
        EmptyHint = _l["properties.empty.hint"];
        FilterTitle = _l["properties.filter"];
        FilterNodesLabel = _l["properties.filter.nodes"];
        FilterMembersLabel = _l["properties.filter.members"];
        RefreshTool();
        Show(_selection, _document);
    }
}
