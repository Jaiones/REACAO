using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dock.Model.Mvvm.Controls;
using Reacao.App.Localization;
using Reacao.Editor.Document;
using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Codes.Concrete.Foundations;
using Reacao.Core.Model;
using Reacao.Editor.Editing;
using Reacao.Editor.Results;
using Reacao.Editor.Scene;

namespace Reacao.App.ViewModels.Panes;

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
        _l.OnLanguageChange(this, () => Refresh());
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
    }

    public bool ShowTool => Interaction.Tool != ToolMode.Select;

    public bool ShowSelectionPanel => !ShowTool;

    /// <summary>Nome da vista ativa, para salvar ou renomear (formato 9, ADR 0039); aparece quando nada está selecionado.</summary>
    [ObservableProperty]
    private string _viewName = "";

    /// <summary>A vista ativa está guardada no arquivo.</summary>
    [ObservableProperty]
    private bool _isSavedView;

    /// <summary>Resposta da última ação de vista (salva, nome repetido...).</summary>
    [ObservableProperty]
    private string _viewMessage = "";

    /// <summary>Salva a vista ativa com o nome dado; devolve a chave do erro ou nulo.</summary>
    public Func<string?, string?>? SaveView { get; set; }

    /// <summary>Apaga do arquivo a vista guardada ativa.</summary>
    public Action? DeleteView { get; set; }

    /// <summary>A vista ativa é um corte por linha: mostra o campo de profundidade.</summary>
    [ObservableProperty]
    private bool _hasCutDepth;

    /// <summary>Profundidade do corte por linha (m), como texto.</summary>
    [ObservableProperty]
    private string _viewDepth = "";

    /// <summary>Muda a profundidade do corte da vista ativa (m).</summary>
    public Action<double>? SetCutDepth { get; set; }

    private bool _settingView;

    /// <summary>Atualiza o bloco da vista ativa (chamado quando a aba ou o documento muda).</summary>
    /// <summary>A vista ativa é um corte por linha: mostra o botão de inverter o sentido.</summary>
    [ObservableProperty]
    private bool _isCutByLine;

    /// <summary>Inverte o sentido do corte ativo.</summary>
    public Action? FlipCut { get; set; }

    [RelayCommand]
    private void FlipActiveCut() => FlipCut?.Invoke();

    public void SetActiveView(string? title, bool saved, double? cutDepth = null, bool cutByLine = false)
    {
        _settingView = true;
        IsCutByLine = cutByLine;
        ViewName = title ?? "";
        IsSavedView = saved;
        HasCutDepth = cutDepth is not null;
        ViewDepth = cutDepth?.ToString("0.###", _l.Culture) ?? "";
        _settingView = false;
    }

    partial void OnViewDepthChanged(string value)
    {
        if (_settingView)
            return;
        if (double.TryParse(value.Trim().Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var depth) && double.IsFinite(depth) && depth >= 0)
            SetCutDepth?.Invoke(depth);
    }

    [RelayCommand]
    private void SaveActiveView()
    {
        var error = SaveView?.Invoke(ViewName);
        ViewMessage = error is null ? _l.Format("views.saved", ViewName) : _l[error];
    }

    [RelayCommand]
    private void DeleteActiveView()
    {
        var name = ViewName;
        DeleteView?.Invoke();
        ViewMessage = _l.Format("views.deleted", name);
    }

    public bool IsMemberTool => Interaction.Tool is ToolMode.Member;

    public bool IsSupportTool => Interaction.Tool == ToolMode.Support;

    public bool IsNodalLoadTool => Interaction.Tool == ToolMode.NodalLoad;

    public bool IsMemberLoadTool => Interaction.Tool == ToolMode.MemberLoad;

    public bool IsArrayTool => Interaction.Tool == ToolMode.Array;

    public bool IsPlateTool => Interaction.Tool == ToolMode.Plate;

    public bool IsShellLoadTool => Interaction.Tool == ToolMode.ShellLoad;

    public bool IsWallTool => Interaction.Tool == ToolMode.Wall;

    public bool IsSlabLineTool => Interaction.Tool == ToolMode.SlabLine;

    public bool IsStairTool => Interaction.Tool == ToolMode.Stair;

    public bool IsPanelTool => Interaction.Tool == ToolMode.LoadPanel;

    [RelayCommand]
    private void FinishPanel() => Tools?.FinishPanel();

    /// <summary>Fecha o contorno da placa e gera a malha (botão da ferramenta, além do clique no primeiro canto).</summary>
    [RelayCommand]
    private void FinishPlate() => Tools?.FinishPlate();

    /// <summary>Ferramenta Barra: qualquer perfil do catálogo (tubos, U, cantoneiras, formados a frio...), não só os da lista.</summary>
    [RelayCommand]
    private async Task PickToolSection()
    {
        if (PickSection is null || Tools is null)
            return;
        if (await PickSection(Tools.Options.Section?.Name) is { } chosen)
            Tools.Options.UseSection(chosen);
    }

    private void RefreshTool()
    {
        ToolTitle = ShowTool ? _l[ToolTitleKey(Interaction.Tool)] : "";
        foreach (var n in new[] { nameof(ShowTool), nameof(ShowSelectionPanel), nameof(IsMemberTool), nameof(IsSupportTool),
                     nameof(IsNodalLoadTool), nameof(IsMemberLoadTool), nameof(IsArrayTool), nameof(IsPlateTool), nameof(IsShellLoadTool), nameof(IsPanelTool), nameof(IsWallTool), nameof(IsStairTool), nameof(IsSlabLineTool) })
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
        ToolMode.Wall => "cmd.model.wall",
        ToolMode.Stair => "cmd.model.stair",
        ToolMode.Opening => "cmd.model.opening",
        ToolMode.ShellLoad => "cmd.loads.surface",
        ToolMode.SlabLine => "cmd.loads.slabLine",
        ToolMode.LoadPanel => "cmd.loads.panel",
        ToolMode.ViewSection => "cmd.view.new.section",
        ToolMode.ViewPlane => "cmd.view.new.plane",
        ToolMode.UnderlayMeasure => "underlays.measure",
        ToolMode.UnderlayMove => "underlays.move",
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
    private string _filterSupportsLabel = "";


    /// <summary>Abre a janela Tipo de barra (flambagem, flecha, disposição) para as barras selecionadas.</summary>
    public Action? OpenMemberDesign { get; set; }

    public bool HasMembersSelected => HasSelection && !_selection.Members.IsEmpty;

    [RelayCommand]
    private void ShowMemberDesign() => OpenMemberDesign?.Invoke();

    /// <summary>Abre a explicação de como a barra trabalha (pórtico, treliça, tirante, escora).</summary>
    public Action? OpenBehaviorHelp { get; set; }

    [RelayCommand]
    private void ShowBehaviorHelp() => OpenBehaviorHelp?.Invoke();

    /// <summary>Caso ativo (chave), para apagar e copiar só as cargas dele; a janela principal liga.</summary>
    public Func<int?>? ActiveCaseKey { get; set; }

    /// <summary>Campos do inspetor para a seleção atual.</summary>
    public ObservableCollection<InspectorField> Fields { get; } = [];

    /// <summary>Executa uma edição no documento (com desfazer); a janela principal liga à sessão.</summary>
    public Func<EditCommand, bool>? Execute { get; set; }

    /// <summary>Abre a escolha de seção no catálogo (nulo se o usuário cancelar).</summary>
    public Func<string?, Task<Section?>>? PickSection { get; set; }

    /// <summary>Unidades de exibição (as coordenadas dos nós se digitam nelas).</summary>
    public Func<Reacao.Editor.Scene.DisplayUnits> Units { get; set; } = () => Reacao.Editor.Scene.DisplayUnits.Default;

    /// <summary>Mostra a seleção com os campos editáveis (em lote quando há mais de um elemento).</summary>
    public void Show(SelectionSet selection, ModelDocument document)
    {
        _selection = selection.Prune(document);
        _document = document;
        Fields.Clear();
        HasSelection = !_selection.IsEmpty;
        if (_selection.IsEmpty)
            return;

        SelectionTitle = _selection.Count == 1
            ? _selection.Nodes.Count == 1 ? _l.Format("properties.node", _selection.Nodes.Min)
            : _selection.Members.Count == 1 ? _l.Format("properties.member", _selection.Members.Min)
            : _selection.Panels.Count == 1 ? _l.Format("properties.panel", _selection.Panels.Min)
            : _selection.Supports.Count == 1 ? _l.Format("properties.supportOf", _selection.Supports.Min)
            : _selection.Shells.Count == 1 ? _l.Format("properties.shell", _selection.Shells.Min)
            : _selection.Loads.Count == 1 ? _l["properties.load"]
            : _selection.Solids.Count == 1 ? _l.Format("properties.solid", _selection.Solids.Min)
            : _selection.Stairs.Count == 1 ? _l.Format("properties.stair", _selection.Stairs.Min)
            : _l.Format("properties.plate", _selection.Plates.Min)
            : _l.Format("properties.many", _selection.Count);
        // Camada em primeiro (avaliação de 06/12): é o que mais se troca ao organizar o modelo.
        if (!_selection.Nodes.IsEmpty || !_selection.Members.IsEmpty)
            AddLayerField();
        if (!_selection.Nodes.IsEmpty)
            AddNodeFields();
        if (_selection.Nodes.Count == 1)
            AddTimberJointFields(_selection.Nodes.Min);
        if (!_selection.Members.IsEmpty)
            AddMemberFields();
        if (!_selection.Panels.IsEmpty)
            AddPanelFields();
        if (!_selection.Plates.IsEmpty)
            AddPlateFields();
        if (!_selection.Stairs.IsEmpty)
            AddStairFields();
        if (!_selection.Supports.IsEmpty)
            AddSupportFields();
        if (!_selection.Shells.IsEmpty)
            AddShellFields();
        if (!_selection.Loads.IsEmpty)
            AddLoadFields();
        else if (LoadEdits.On(_document, _selection) is { Count: > 0 } on)
            // Elementos com carga: um clique seleciona as cargas deles (todos os casos) para editar valor, direção e caso.
            Fields.Add(new ActionField(_l["properties.loads.on"], _l.Format("properties.loads.onValue", on.Count), _l["properties.loads.select"],
                () => Interaction.Selection = _selection with { Loads = SelectionSet.LoadSet(on.Select(r => r.Load)) }));
        if (!_selection.Solids.IsEmpty)
            AddSolidFields();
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

        // Com vários panos a lista fica vazia (cada um tem as suas) e acrescentar põe a carga em todos; antes era um "q no caso
        // ativo" com sinal, e 0,12 digitado pelo novato virava carga para cima (passeio do galpão IBLab, 26/12).
        AddPanelLoads(ids);
    }

    /// <summary>Direções das cargas de pano: (eixo global, sinal) na ordem da lista.</summary>
    internal static readonly (Reacao.Core.Model.LoadDirection Axis, int Sign)[] PanelDirections =
    [
        (Reacao.Core.Model.LoadDirection.GlobalZ, -1), (Reacao.Core.Model.LoadDirection.GlobalZ, 1),
        (Reacao.Core.Model.LoadDirection.GlobalX, 1), (Reacao.Core.Model.LoadDirection.GlobalX, -1),
        (Reacao.Core.Model.LoadDirection.GlobalY, 1), (Reacao.Core.Model.LoadDirection.GlobalY, -1),
        // Normal do pano (regra da mão direita do contorno), para o pano inclinado (5.4c).
        (Reacao.Core.Model.LoadDirection.LocalZ, 1), (Reacao.Core.Model.LoadDirection.LocalZ, -1),
    ];

    /// <summary>Cargas de um pano em todos os casos, com acrescentar, inverter e apagar (item 2 de 05/12).</summary>
    private void AddPanelLoads(IReadOnlyCollection<int> panelIds)
    {
        var panelId = panelIds.Min();
        string DirectionLabel(Reacao.Core.Model.LoadDirection axis, double value) =>
            _l["panel.dir." + Array.IndexOf(PanelDirections, (axis, value < 0 ? -1 : 1))];
        var rows = new List<PanelLoadRow>();
        foreach (var c in panelIds.Count == 1 ? _document.LoadCases : [])
        {
            for (var i = 0; i < c.Loads.Count; i++)
            {
                if (c.Loads[i] is not Reacao.Core.Model.PanelLoad pl || pl.Panel != panelId)
                    continue;
                var (key, index) = (c.Key, i);
                rows.Add(new PanelLoadRow(
                    $"{Math.Abs(pl.Value).ToString("0.###", _l.Culture)} kN/m² · {DirectionLabel(pl.Direction, pl.Value)}", c.Name,
                    new RelayCommand(() => Run(PanelEdits.FlipLoad(key, index))),
                    new RelayCommand(() => Run(PropertyEdits.DeleteLoads(key, [index])))));
            }
        }

        var directions = PanelDirections.Select((_, i) => new Choice<int>(_l["panel.dir." + i], i)).ToList();
        Fields.Add(new PanelLoadsField(_l["panel.loads"], rows, _document.LoadCases.Select(c => new Choice<int>(c.Name, c.Key)).ToList(),
            ActiveCaseKey?.Invoke(), directions, (caseKey, magnitude, dir) =>
            {
                var (axis, sign) = PanelDirections[dir];
                return Run(PanelEdits.AddLoad(panelIds, caseKey, sign * magnitude, axis)) ? null : _l["panel.loads.failed"];
            }, _l["panel.loads.invalid"]));
    }

    /// <summary>Lajes (ADR 0036): espessura, tamanho da malha, material e, com uma só, as cargas por área.</summary>
    /// <summary>Apoios selecionados (5.4a): o tipo, entre os prontos; apoio com molas ou fora da lista aparece como "Personalizado".</summary>
    private void AddSupportFields()
    {
        var ids = _selection.Supports;
        if (_selection.Count > ids.Count)
            Fields.Add(new HeaderField(_l.Format("properties.header.supports", ids.Count)));
        object TypeOf(Reacao.Core.Model.Support s) =>
            s.Springs.Any(v => v > 0) ? "custom"
            : (object?)SupportPresets.All.FirstOrDefault(p => p.Fixes.SequenceEqual(s.Fixes))?.Type ?? "custom";
        var types = ids.Select(id => TypeOf(_document.Supports[id])).Distinct().ToList();
        var choices = SupportPresets.All.Select(p => new Choice<object>(_l["support." + p.Type.ToString().ToLowerInvariant()], p.Type))
            .Append(new Choice<object>(_l["support.custom"], "custom")).ToList();
        Fields.Add(new ChoiceField(_l["properties.support.type"], choices, types.Count == 1 ? types[0] : null,
            v => { if (v is SupportType t) Run(DrawEdits.SetSupports(ids, t)); }, Many));

        // Inclinação no plano XZ (5.4d); apoio com outros eixos (vindos do arquivo) mostra vazio.
        var angles = ids.Select(id => DrawEdits.SupportAngle(_document.Supports[id])).Distinct().ToList();
        Fields.Add(new TextField(_l["properties.support.angle"], angles is [double one] ? one.ToString("0.###", _l.Culture) : "", "°", text =>
        {
            if (!double.TryParse(text.Trim().Replace(',', '.'), System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var deg) || !double.IsFinite(deg) || Math.Abs(deg) > 90)
                return _l["properties.support.angle.error"];
            Run(DrawEdits.SetSupportAngle(ids, deg));
            return null;
        }));
    }

    /// <summary>Cascas: espessura e material, só leitura (a casca se edita pelo arquivo ou pelo assistente).</summary>
    private void AddShellFields()
    {
        var shells = _selection.Shells.Select(id => _document.Shells[id]).ToList();
        if (_selection.Count > shells.Count)
            Fields.Add(new HeaderField(_l.Format("properties.header.shells", shells.Count)));
        Fields.Add(new ReadOnlyField(_l["plate.thickness"], Common(shells, x => x.Thickness.ToString("0.###", _l.Culture)) ?? Many));
        Fields.Add(new ReadOnlyField(_l["plate.material"], Common(shells, x => x.Material.Name) ?? Many));
    }

    /// <summary>
    /// Cargas selecionadas na vista: a lista (caso e texto) e, para todas de uma vez, o caso, o valor e a direção (e as
    /// componentes da nodal), com desfazer. Antes era só leitura e mudar uma carga era apagar e lançar de novo.
    /// </summary>
    private void AddLoadFields()
    {
        if (_selection.Count > _selection.Loads.Count)
            Fields.Add(new HeaderField(_l.Format("properties.header.loads", _selection.Loads.Count)));
        var picked = new List<(int Case, object Load)>();
        foreach (var c in _document.LoadCases)
        {
            foreach (var load in c.Loads.Where(_selection.Loads.Contains))
            {
                Fields.Add(new ReadOnlyField(c.Name, LoadText.Describe(load, _l)));
                picked.Add((c.Key, load));
            }
        }

        if (picked.Count == 0)
            return;
        var loads = picked.Select(x => x.Load).ToList();
        var cases = picked.Select(x => x.Case).Distinct().ToList();
        Fields.Add(new ChoiceField(_l["properties.load.case"], _document.LoadCases.Select(c => new Choice<object>(c.Name, c.Key)),
            cases.Count == 1 ? cases[0] : null, v => ChangeLoads(loads, null, (int)v), Many));

        // Valor com sinal, como na tabela: pano, laje, barra (distribuída ou concentrada).
        if (loads.All(l => ValueOf(l) is not null))
        {
            var values = loads.Select(l => ValueOf(l)!.Value).Distinct().ToList();
            Fields.Add(new TextField(_l["properties.load.value"], values.Count == 1 ? values[0].ToString("0.###", _l.Culture) : "", Many, text =>
            {
                if (Number(text, out var v) is { } error)
                    return error;
                ChangeLoads(loads, l => WithValue(l, v), null);
                return null;
            }));
        }

        if (loads.All(l => l is PanelLoad or MemberUniformLoad or MemberPointLoad))
        {
            var dirs = loads.Select(l => (object)DirectionOf(l)!).Distinct().ToList();
            Fields.Add(new ChoiceField(_l["properties.load.direction"], Enum.GetValues<LoadDirection>().Select(x => new Choice<object>(_l["direction." + x], x)),
                dirs.Count == 1 ? dirs[0] : null, v => ChangeLoads(loads, l => WithDirection(l, (LoadDirection)v), null), Many));
        }
        else if (loads.All(l => l is PlatePressure or ShellPressure))
        {
            var dirs = loads.Select(l => (object)(l is PlatePressure pp ? pp.Direction : ((ShellPressure)l).Direction)).Distinct().ToList();
            Fields.Add(new ChoiceField(_l["properties.load.direction"], Enum.GetValues<ShellLoadDirection>().Select(x => new Choice<object>(_l["direction." + x], x)),
                dirs.Count == 1 ? dirs[0] : null, v => ChangeLoads(loads, l => l switch
                {
                    PlatePressure pp => pp with { Direction = (ShellLoadDirection)v },
                    ShellPressure sp => sp with { Direction = (ShellLoadDirection)v },
                    _ => l,
                }, null), Many));
        }

        // Nodal: cada componente, comum a todas ou em branco.
        if (loads.All(l => l is NodalLoad))
        {
            var nodal = loads.Cast<NodalLoad>().ToList();
            void Component(string name, Func<NodalLoad, double> get, Func<NodalLoad, double, NodalLoad> set, string unit)
            {
                var values = nodal.Select(get).Distinct().ToList();
                Fields.Add(new TextField(name, values.Count == 1 ? values[0].ToString("0.###", _l.Culture) : "", Many, text =>
                {
                    if (Number(text, out var v) is { } error)
                        return error;
                    ChangeLoads(loads, l => set((NodalLoad)l, v), null);
                    return null;
                }, unit));
            }

            Component("Fx", n => n.Fx, (n, v) => n with { Fx = v }, "kN");
            Component("Fy", n => n.Fy, (n, v) => n with { Fy = v }, "kN");
            Component("Fz", n => n.Fz, (n, v) => n with { Fz = v }, "kN");
            Component("Mx", n => n.Mx, (n, v) => n with { Mx = v }, "kN·m");
            Component("My", n => n.My, (n, v) => n with { My = v }, "kN·m");
            Component("Mz", n => n.Mz, (n, v) => n with { Mz = v }, "kN·m");
        }
    }

    private static double? ValueOf(object l) => l switch
    {
        PanelLoad x => x.Value, PlateLineLoad x => x.Value, PlatePressure x => x.Value, ShellPressure x => x.Value,
        MemberUniformLoad x => x.Value, MemberPointLoad x => x.Value, _ => null,
    };

    private static object WithValue(object l, double v) => l switch
    {
        PanelLoad x => x with { Value = v }, PlateLineLoad x => x with { Value = v }, PlatePressure x => x with { Value = v }, ShellPressure x => x with { Value = v },
        MemberUniformLoad x => x with { Value = v }, MemberPointLoad x => x with { Value = v }, _ => l,
    };

    private static LoadDirection? DirectionOf(object l) => l switch
    {
        PanelLoad x => x.Direction, MemberUniformLoad x => x.Direction, MemberPointLoad x => x.Direction, _ => null,
    };

    private static object WithDirection(object l, LoadDirection d) => l switch
    {
        PanelLoad x => x with { Direction = d }, MemberUniformLoad x => x with { Direction = d }, MemberPointLoad x => x with { Direction = d }, _ => l,
    };

    /// <summary>Muda as cargas e mantém selecionadas as novas (a seleção de cargas é por referência).</summary>
    private void ChangeLoads(IReadOnlyCollection<object> loads, Func<object, object>? change, int? toCase)
    {
        var made = new List<object>();
        if (!Run(LoadEdits.Change(loads, l => { var n = change?.Invoke(l) ?? l; made.Add(n); return n; }, toCase)))
            return;
        Interaction.Selection = _selection with { Loads = SelectionSet.LoadSet(made) };
    }

    /// <summary>Sólidos: tipo e material, só leitura (o sólido se lança pelo gerador ou pelo arquivo).</summary>
    private void AddSolidFields()
    {
        var solids = _selection.Solids.Select(id => _document.Solids[id]).ToList();
        if (_selection.Count > solids.Count)
            Fields.Add(new HeaderField(_l.Format("properties.header.solids", solids.Count)));
        Fields.Add(new ReadOnlyField(_l["solid.type"], Common(solids, x => _l[x.IsHexahedron ? "solid.hexahedron" : "solid.tetrahedron"]) ?? Many));
        Fields.Add(new ReadOnlyField(_l["plate.material"], Common(solids, x => x.Material.Name) ?? Many));
    }

    private void AddPlateFields()
    {
        var ids = _selection.Plates;
        var plates = ids.Select(id => _document.Plates[id]).ToList();
        if (_selection.Count > ids.Count)
            Fields.Add(new HeaderField(_l.Format("properties.plates", ids.Count)));
        Fields.Add(new TextField(_l["plate.thickness"], Common(plates, p => p.Thickness.ToString("0.###", _l.Culture)) ?? "", Many, text =>
        {
            if (Number(text, out var t) is { } error)
                return error;
            return t > 0 && Run(PlateEdits.SetPlates(ids, thickness: t)) ? null : _l["properties.error.number"];
        }));
        Fields.Add(new TextField(_l["plate.meshSize"], Common(plates, p => p.MeshSize.ToString("0.##", _l.Culture)) ?? "", Many, text =>
        {
            if (Number(text, out var size) is { } error)
                return error;
            return size > 0 && Run(PlateEdits.SetPlates(ids, meshSize: size)) ? null : _l["properties.error.number"];
        }));
        Fields.Add(new ChoiceField(_l["plate.kind"],
            Enum.GetValues<PlateKind>().Select(k => new Choice<object>(_l["plate.kind." + k], k)),
            plates.Select(p => p.Kind).Distinct().Count() == 1 ? plates[0].Kind : null,
            v => { if (v is PlateKind k) Run(PlateEdits.SetKind(ids, k)); }, Many));
        var materials = ToolOptions.PlateMaterialChoices(_document);
        var common = Common(plates, p => p.Material.Name);
        Fields.Add(new ChoiceField(_l["plate.material"], materials.Select(m => new Choice<object>(m.Name, m.Name)),
            common, v => Run(PlateEdits.SetPlates(ids, material: materials.First(m => m.Name == (string)v))), Many));
        AddSlabSystemFields(ids, plates);
        // Nas nervuras em barras o apoio é o da vigota; a protendida só é contínua (ADR 0279).
        if (plates.All(p => p.Kind == PlateKind.Slab && p.Tendons is not { Count: > 0 } && (p.System is null || p.System is { Type: SlabType.Ribbed, TwoWay: true })))
        {
            Fields.Add(new ChoiceField(_l["plate.edgeSupport"], [new(_l["plate.edgeSupport.continuous"], false), new(_l["plate.edgeSupport.hinged"], true)],
                plates.Select(p => p.Hinged).Distinct().Count() == 1 ? plates[0].Hinged : null,
                v => { if (v is bool hinged) Run(PlateEdits.SetPlates(ids, hinged: hinged)); }, Many));
        }

        AddSoilFields(ids, plates);
        if (ids.Count != 1)
        {
            // Lajes do prédio inteiro de uma vez: revestimento e uso iguais em todos os pisos (prédio de concreto pela tela, 25/12).
            AddPlateLoads(ids);
            return;
        }

        var id = ids.Min;
        // A malha do prédio inteiro leva ~1 s num modelo grande: conta fora da tela, para escolher a laje (e desfazer) não travar.
        var elements = new ReadOnlyField(_l["plate.elements"], "…");
        Fields.Add(elements);
        var (doc, ui) = (_document, SynchronizationContext.Current);
        _ = Task.Run(() =>
        {
            string text;
            try
            {
                text = PlateEdits.Mesh(doc, id).Shells.ToString(_l.Culture);
            }
            catch (Exception)
            {
                text = "—"; // malha que não fecha (contorno ruim) não impede mostrar o resto do inspetor
            }

            if (ui is null)
                elements.Value = text;
            else
                ui.Post(_ => elements.Value = text, null);
        });

        AddPlateCorners(id);
        AddPlateOpenings(id);
        AddPlateLoads([id]);
    }

    /// <summary>Radier: coeficiente de reação e tensão admissível do solo sob a laje maciça horizontal; em branco, laje sem solo.</summary>
    private void AddSoilFields(IReadOnlyCollection<int> ids, List<Reacao.Core.Model.Plate> plates)
    {
        if (!plates.All(p => p.Kind == PlateKind.Slab && p.System is null or { IsSolid: true } && !(p with { FoundationModulus = 1 }).Validate().Except(p.Validate()).Any()))
            return;
        string Text(double? v) => v?.ToString("0.###", _l.Culture) ?? "";
        void Add(string label, Func<Reacao.Core.Model.Plate, double?> read, Func<double?, EditCommand> edit) =>
            Fields.Add(new TextField(_l[label], Common(plates, p => Text(read(p))) ?? "", Common(plates, p => Text(read(p))) is null ? Many : "", text =>
            {
                double value = 0;
                if (!string.IsNullOrWhiteSpace(text) && Number(text, out value) is { } error)
                    return error;
                return string.IsNullOrWhiteSpace(text) ? Run(edit(null)) ? null : _l["properties.error.number"]
                    : value > 0 && Run(edit(value)) ? null : _l["properties.error.number"];
            }));
        Add("plate.soilModulus", p => p.FoundationModulus, v => PlateEdits.SetSoilModulus(ids, v));
        // Na laje ainda sem solo, a tensão admissível já traz o coeficiente da tabela.
        Add("plate.soilPressure", p => p.SoilPressure, v => PlateEdits.SetSoilPressure(ids, v));
        if (plates.Select(p => p.SoilPressure).Distinct().ToList() is [{ } allowable] && SoilSubgrade.Modulus(allowable) is { } table && plates.Any(p => p.FoundationModulus != Math.Round(table)))
            Fields.Add(new ActionField(_l["plate.soilTable"], _l.Format("plate.soilTable.value", table.ToString("0", _l.Culture)), _l["plate.soil.use"],
                () => Run(PlateEdits.SetSoilPressure(ids, allowable, newModulus: true))));
        if (plates.Count == 1 && SlabChecks.SoilFromBorings(_document.Foundations, plates[0]) is { } boring && plates[0].SoilPressure != Math.Round(boring.Allowable))
            Fields.Add(new ActionField(_l["plate.soilSpt"], _l.Format("plate.soilSpt.value", boring.N.ToString("0.#", _l.Culture), boring.Allowable.ToString("0", _l.Culture)), _l["plate.soil.use"],
                () => Run(PlateEdits.SetSoilPressure(ids, Math.Round(boring.Allowable), newModulus: true))));
    }

    /// <summary>Aberturas da laje: cantos e área, com o botão que tira a abertura.</summary>
    private void AddPlateOpenings(int id)
    {
        var openings = _document.Plates[id].Openings ?? [];
        for (var i = 0; i < openings.Count; i++)
        {
            var index = i;
            var area = Reacao.Core.Model.PlaneGeometry.Area(openings[i]);
            Fields.Add(new ActionField(_l.Format("plate.opening", i + 1),
                _l.Format("plate.opening.value", openings[i].Count, area.ToString("0.##", _l.Culture)), _l["plate.opening.remove"],
                () => Run(PlateEdits.RemoveOpening(id, index))));
        }
    }

    /// <summary>Cantos do contorno (7.1d): "x; y; z" na unidade de comprimento de exibição, um campo por canto.</summary>
    private void AddPlateCorners(int id)
    {
        var u = Units();
        var c = _l.Culture;
        var outline = _document.Plates[id].Outline;
        string Text(Reacao.Core.Model.Vector3 p) =>
            string.Join("; ", new[] { p.X, p.Y, p.Z }.Select(v => u.Convert(v, Reacao.Editor.Scene.Quantity.Length).ToString("0.####", c)));
        for (var i = 0; i < outline.Count; i++)
        {
            var index = i;
            Fields.Add(new TextField(_l.Format("plate.corner", i + 1), Text(outline[i]), "", text =>
            {
                var parts = text.Split(';', StringSplitOptions.TrimEntries);
                var xyz = new double[3];
                if (parts.Length != 3)
                    return _l["plate.corner.format"];
                for (var k = 0; k < 3; k++)
                {
                    if (Number(parts[k], out var v) is { } error)
                        return error;
                    xyz[k] = Math.Round(u.ToBase(v, Reacao.Editor.Scene.Quantity.Length), 6);
                }

                var corners = _document.Plates[id].Outline.Select(p => new Reacao.Editor.Scene.Vec3(p.X, p.Y, p.Z)).ToList();
                corners[index] = new Reacao.Editor.Scene.Vec3(xyz[0], xyz[1], xyz[2]);
                if (PlateEdits.OutlineProblem(_document, id, corners) is { } problem)
                    return problem;
                Run(PlateEdits.SetOutline(id, corners));
                return null;
            }, u.LengthSymbol));
        }

        // Incluir e tirar cantos pelo número: o canto novo nasce no meio do lado e se leva ao lugar no campo dele.
        string? Corner(string text, Func<int, IReadOnlyList<Reacao.Editor.Scene.Vec3>?> outlineFor, string refusal)
        {
            var count = _document.Plates[id].Outline.Count;
            if (!int.TryParse(text.Trim(), out var n) || n < 1 || n > count)
                return _l.Format("plate.corner.number", count);
            if (outlineFor(n - 1) is not { } next)
                return refusal;
            if (PlateEdits.OutlineProblem(_document, id, next) is { } problem)
                return problem;
            Run(PlateEdits.SetOutline(id, next));
            return null;
        }

        Fields.Add(new TextField(_l["plate.corner.insert"], "", _l["plate.corner.placeholder"],
            text => Corner(text, i => PlateEdits.WithCornerAfter(_document, id, i), _l.Format("plate.corner.number", outline.Count))));
        if (outline.Count > 3)
            Fields.Add(new TextField(_l["plate.corner.remove"], "", _l["plate.corner.placeholder"],
                text => Corner(text, i => PlateEdits.WithoutCorner(_document, id, i), _l["plate.corner.minimum"])));
    }

    /// <summary>Direções das cargas de laje: (direção do núcleo, sinal) na ordem da lista; as seis globais são as do pano.</summary>
    internal static readonly (Reacao.Core.Model.ShellLoadDirection Axis, int Sign)[] PlateDirections =
    [
        (Reacao.Core.Model.ShellLoadDirection.GlobalZ, -1), (Reacao.Core.Model.ShellLoadDirection.GlobalZ, 1),
        (Reacao.Core.Model.ShellLoadDirection.GlobalX, 1), (Reacao.Core.Model.ShellLoadDirection.GlobalX, -1),
        (Reacao.Core.Model.ShellLoadDirection.GlobalY, 1), (Reacao.Core.Model.ShellLoadDirection.GlobalY, -1),
        (Reacao.Core.Model.ShellLoadDirection.LocalZ, -1), (Reacao.Core.Model.ShellLoadDirection.LocalZ, 1),
    ];

    private string PlateDirectionLabel(int i) => i < 6 ? _l["panel.dir." + i] : _l["plate.dir." + i];

    /// <summary>Cargas de uma laje em todos os casos, com acrescentar, inverter e apagar (mesma lista do pano).</summary>
    private void AddPlateLoads(IReadOnlyCollection<int> plateIds)
    {
        var rows = new List<PanelLoadRow>();
        var plateId = plateIds.Min();
        // Com várias lajes a lista fica vazia (cada uma tem as suas) e acrescentar põe a carga em todas, num passo de desfazer.
        foreach (var c in plateIds.Count == 1 ? _document.LoadCases : [])
        {
            for (var i = 0; i < c.Loads.Count; i++)
            {
                var (key, index) = (c.Key, i);
                if (c.Loads[i] is PlateLineLoad line && line.Plate == plateId || c.Loads[i] is PlatePressure { Gradient: not null } earth && earth.Plate == plateId)
                {
                    rows.Add(new PanelLoadRow(LoadText.Describe(c.Loads[i], _l), c.Name,
                        new RelayCommand(() => Run(PlateEdits.FlipPlatePressure(key, index))),
                        new RelayCommand(() => Run(PropertyEdits.DeleteLoads(key, [index])))));
                    continue;
                }

                if (c.Loads[i] is not Reacao.Core.Model.PlatePressure pp || pp.Plate != plateId)
                    continue;
                var dir = Array.IndexOf(PlateDirections, (pp.Direction, pp.Value < 0 ? -1 : 1));
                rows.Add(new PanelLoadRow(
                    $"{Math.Abs(pp.Value).ToString("0.###", _l.Culture)} kN/m² · {PlateDirectionLabel(dir)}", c.Name,
                    new RelayCommand(() => Run(PlateEdits.FlipPlatePressure(key, index))),
                    new RelayCommand(() => Run(PropertyEdits.DeleteLoads(key, [index])))));
            }
        }

        var directions = PlateDirections.Select((_, i) => new Choice<int>(PlateDirectionLabel(i), i)).ToList();
        Fields.Add(new PanelLoadsField(_l["plate.loads"], rows, _document.LoadCases.Select(c => new Choice<int>(c.Name, c.Key)).ToList(),
            ActiveCaseKey?.Invoke(), directions, (caseKey, magnitude, dir) =>
            {
                var (axis, sign) = PlateDirections[dir];
                return Run(PlateEdits.AddPlatePressure(plateIds, caseKey, sign * magnitude, axis)) ? null : _l["panel.loads.failed"];
            }, _l["panel.loads.invalid"]));
    }

    /// <summary>
    /// Camada da seleção inteira (nós, barras e os apoios dos nós), ADR 0026. Aparece sempre, mesmo sem camadas no modelo
    /// ("sem camada"), para mostrar onde a barra está (item 6 de 05/12).
    /// </summary>
    private void AddLayerField()
    {        var common = LayerEdits.CommonLayer(_document, _selection);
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

        // Coordenadas na unidade de comprimento de exibição; o modelo recebe metros.
        var u = Units();
        TextField Coord(string name, Func<Node, double> get, Func<double, EditCommand> edit) =>
            new(name, Common(nodes, n => u.Convert(get(n), Reacao.Editor.Scene.Quantity.Length).ToString("0.####", c)) ?? "", Many, text =>
            {
                if (Number(text, out var v) is { } error)
                    return error;
                Run(edit(Math.Round(u.ToBase(v, Reacao.Editor.Scene.Quantity.Length), 6)));
                return null;
            }, u.LengthSymbol);

        Fields.Add(Coord("X", n => n.X, v => PropertyEdits.SetNodes(ids, v, null, null)));
        Fields.Add(Coord("Y", n => n.Y, v => PropertyEdits.SetNodes(ids, null, v, null)));
        Fields.Add(Coord("Z", n => n.Z, v => PropertyEdits.SetNodes(ids, null, null, v)));

        // Ligação das barras no nó (tela de 07/12); o apoio se lança com a ferramenta Apoio.
        var frameEnds = _document.Members.Values.Where(m => m.Behavior == MemberBehavior.Frame)
            .SelectMany(m => new[] { (Node: m.Start.Id, C: m.ConnectionAtStart), (Node: m.End.Id, C: m.ConnectionAtEnd) })
            .Where(e => ids.Contains(e.Node)).Select(e => e.C).Distinct().ToList();
        if (frameEnds.Count == 0)
            return;
        var current = frameEnds.Count == 1 ? frameEnds[0] : null;
        var semiDefault = new EndConnection(My: 1e4, Mz: 1e4);
        Fields.Add(new ChoiceField(_l["properties.nodeJoint"],
        [
            new(_l["properties.connection.rigid"], EndConnection.Rigid),
            new(_l["properties.connection.pinned"], EndConnection.Pinned),
            current is { } cur && Classification.Of(cur) == JointKind.SemiRigid
                ? new(_l["properties.connection.semi"], cur)
                : new(_l["properties.connection.semi"], semiDefault),
        ], current, v => Run(ReleaseEdits.AtNodes(ids, (EndConnection)v)), Many));
        if (current is { } c2 && Classification.Of(c2) == JointKind.SemiRigid)
        {
            Fields.Add(new TextField(_l["properties.connection.stiffness"], c2.My.ToString("0.###", _l.Culture), "", text =>
            {
                if (Number(text, out var k) is { } error)
                    return error;
                if (k <= 0)
                    return _l["properties.connection.stiffness.positive"];
                Run(ReleaseEdits.AtNodes(ids, c2 with { My = k, Mz = k }));
                return null;
            }, "kN·m/rad"));
        }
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
            if ((Reacao.Editor.Editing.PieceEdits.PieceOf(_document, m.Id)?.Name ?? Reacao.Editor.Editing.MemberGroupEdits.GroupOf(_document, m.Id)?.Name) is { } pieceName)
                Fields.Add(new TextField(_l["piece.name"], pieceName, "", text =>
                    text.Trim() == pieceName ? null : Run(Reacao.Editor.Editing.NamingEdits.Rename(pieceName, text)) ? null : _l["piece.name.taken"]));
            Fields.Add(new ReadOnlyField(_l["properties.nodes"], $"{a.Id} → {b.Id}"));
            Fields.Add(new ReadOnlyField(_l["properties.length"], Units().Format(length, Reacao.Editor.Scene.Quantity.Length, c, "0.###")));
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

        AddHaunchFields(ids, members);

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

        // Como a barra trabalha (tela de 07/12): um campo só no lugar de "comportamento" e "esforço axial"; o botão
        // "Como escolher" abre a explicação de cada opção.
        var kinds = members.Select(MemberKinds.KindOf).Distinct().ToList();
        Fields.Add(new ChoiceField(_l["properties.kind"],
            Enum.GetValues<MemberKind>().Select(k => new Choice<object>(_l["memberKind." + k], k)),
            kinds.Count == 1 && kinds[0] is { } k0 ? k0 : null,
            v => Run(MemberKinds.Set(ids, (MemberKind)v)), Many));
        if (kinds.Contains(null))
            Fields.Add(new ReadOnlyField("", _l["memberKind.Other"]));

        // Par de contraventamento (issue #101): as duas diagonais de um X de tirantes ficam com meia rigidez quando as duas
        // afrouxam, na flambagem, na 2ª ordem e na modal.
        var paired = ids.Select(id => BracingEdits.PairOf(_document, id)).OfType<BracingPair>().Distinct().ToList();
        if (paired.Count > 0)
            Fields.Add(new ActionField(_l["properties.bracingPair"],
                string.Join("; ", paired.Select(q => string.Format(c, _l["properties.bracingPair.members"], q.MemberA, q.MemberB))),
                _l["properties.bracingPair.remove"], () => Run(BracingEdits.Unpair(ids))));
        else if (ids.ToList() is [var pa, var pb] && BracingEdits.IsValidPair(_document, pa, pb, ignoreOtherPairs: false))
            Fields.Add(new ActionField(_l["properties.bracingPair"], _l["properties.bracingPair.none"],
                _l["properties.bracingPair.add"], () => Run(BracingEdits.Pair(pa, pb))));
        // Diagonais de um X que comprimem (treliça sem "só tração") desenhadas à mão: nó no cruzamento, como nos geradores.
        if (members is [var da, var db] && CrossesInside(da, db))
            Fields.Add(new ActionField(_l["properties.bracingJoin"], _l["properties.bracingJoin.none"],
                _l["properties.bracingJoin.add"], () => Run(BracingEdits.JoinCrossing(da.Id, db.Id))));
        if (members.Count == 1)
        {
            AddTimberBuiltUpFields(members[0]);
            var a = _document.Nodes.GetValueOrDefault(members[0].Start.Id) ?? members[0].Start;
            var b = _document.Nodes.GetValueOrDefault(members[0].End.Id) ?? members[0].End;
            AddWebOpeningFields(members[0], Math.Sqrt(Math.Pow(b.X - a.X, 2) + Math.Pow(b.Y - a.Y, 2) + Math.Pow(b.Z - a.Z, 2)));
        }
        else
            AddWebOpeningBatch(members);
    }

    private bool CrossesInside(Member a, Member b)
    {
        if (a.Behavior != MemberBehavior.Truss || b.Behavior != MemberBehavior.Truss || a.AxialLimit == AxialLimit.TensionOnly || b.AxialLimit == AxialLimit.TensionOnly)
            return false;
        Vec3 P(Node n) => _document.Nodes.GetValueOrDefault(n.Id) is { } m ? new Vec3(m.X, m.Y, m.Z) : new Vec3(n.X, n.Y, n.Z);
        var ends = new[] { P(a.Start), P(a.End), P(b.Start), P(b.End) };
        return DrawEdits.Crossing(ends[0], ends[1], ends[2], ends[3]) is { } x && ends.All(e => (e - x).Length > DrawEdits.CrossingTolerance);
    }

    /// <summary>Mísulas por cota (4.6c), só quando todas as barras são de concreto com altura h do catálogo.</summary>
    private void AddHaunchFields(IReadOnlyCollection<int> ids, IReadOnlyList<Member> members)
    {
        var read = members.Select(HaunchEdits.Read).ToList();
        if (read.Count == 0 || read.Any(r => r is null))
            return;
        var haunches = read.Select(r => r!.Value).ToList();
        var c = _l.Culture;
        TextField Field(string key, Func<(Reacao.Catalogs.Profiles.CatalogProfile Span, Haunch Start, Haunch End), double> get, string unit, double scale,
            Func<double, EditCommand> edit) =>
            new(_l[key], Common(haunches, h => (get(h) / scale).ToString("0.###", c)) ?? "", Many, text =>
            {
                if (Number(text, out var v) is { } error)
                    return error;
                if (v < 0)
                    return _l["properties.haunch.negative"];
                var command = edit(v * scale);
                try
                {
                    command.Apply(_document);
                }
                catch (ArgumentException)
                {
                    return _l["properties.haunch.tooLong"];
                }

                Run(command);
                return null;
            }, unit);

        Fields.Add(Field("properties.haunch.startLength", h => h.Start.Length, "m", 1, v => HaunchEdits.Set(ids, startLength: v)));
        Fields.Add(Field("properties.haunch.startDepth", h => h.Start.Depth, "cm", 10, v => HaunchEdits.Set(ids, startDepth: v)));
        Fields.Add(Field("properties.haunch.endLength", h => h.End.Length, "m", 1, v => HaunchEdits.Set(ids, endLength: v)));
        Fields.Add(Field("properties.haunch.endDepth", h => h.End.Depth, "cm", 10, v => HaunchEdits.Set(ids, endDepth: v)));
    }

    /// <summary>Materiais oferecidos para as barras (<see cref="Reacao.Editor.Catalog.MaterialChoices"/>).</summary>
    public static IReadOnlyList<Material> MaterialChoices(ModelDocument document) => Reacao.Editor.Catalog.MaterialChoices.For(document);

    private void Refresh()
    {
        Title = _l["pane.properties"];
        EmptyTitle = _l["properties.empty.title"];
        EmptyHint = _l["properties.empty.hint"];
        FilterTitle = _l["properties.filter"];
        FilterNodesLabel = _l["properties.filter.nodes"];
        FilterMembersLabel = _l["properties.filter.members"];
        FilterSupportsLabel = _l["properties.filter.supports"];
        RefreshTool();
        Show(_selection, _document);
    }
}
