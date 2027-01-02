using System.Globalization;
using Reacao.OpenSees;
using Reacao.Editor.Results;
using Reacao.Editor.Catalog;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dock.Model.Controls;
using Reacao.App.Commands;
using Reacao.App.Docking;
using Reacao.App.Localization;
using Reacao.App.Services;
using Reacao.App.Settings;
using Reacao.App.Themes;
using Reacao.App.ViewModels.Panes;
using Reacao.Editor.Assistant;
using Reacao.Editor.Editing;
using Reacao.Editor.Session;

namespace Reacao.App.ViewModels;

// Seleção, ferramentas e coordenadas. Parte da MainWindowViewModel.cs: cada área num arquivo, para frentes em paralelo não mexerem no mesmo trecho.
public sealed partial class MainWindowViewModel
{
    // Seleção e ferramentas

    public bool HasSelection => !Interaction.Selection.IsEmpty;

    public bool HasMemberSelection => !Interaction.Selection.Members.IsEmpty;

    public void SelectTool() => Interaction.Tool = ToolMode.Select;

    public void SelectAll() => Interaction.Selection = SelectionSet.All(Session.Document, Interaction.Filter);

    public void InvertSelection() => Interaction.Selection = Interaction.Selection.Invert(Session.Document, Interaction.Filter);

    public void SelectSameSection()
    {
        Interaction.Selection = Interaction.Selection.SameSection(Session.Document);
        // Diz quantas entraram: terças e longarinas com o mesmo Ue vêm juntas, e a troca em lote pega todas.
        var names = Interaction.Selection.Members.Where(Session.Document.Members.ContainsKey).Select(id => Session.Document.Members[id].Section.Name).Distinct();
        Message = _l.Format("select.similar.done", Interaction.Selection.Members.Count, string.Join(", ", names));
    }

    public void Escape()
    {
        if (Interaction.Tool != ToolMode.Select)
        {
            Tools.Escape();
            return;
        }

        // Fora de ferramenta, Esc sai de tudo: limpa a seleção, tira deformada, diagrama e reações e, se uma tabela ou
        // tela ocupa o centro, volta à vista 3D.
        Interaction.Selection = SelectionSet.Empty;
        ResultsView.ShowDeformed = false;
        ResultsView.ShowReactions = false;
        ResultsView.SetQuantity(Reacao.Editor.Results.DiagramQuantity.None);
        if (Dock.Views?.ActiveDockable is not ViewDocumentViewModel)
            Dock.ActivateView(Dock.View3D);
    }

    public void DeleteSelection()
    {
        if (Interaction.Selection.IsEmpty)
            return;
        var before = Session.Document;
        var count = Interaction.Selection.Count;
        var chosenSupports = Interaction.Selection.Supports.Count;
        Session.History.Execute(ModelEdits.DeleteSelection(Interaction.Selection));
        Interaction.Selection = SelectionSet.Empty;
        // O que foi junto (ligação, sapata, carga, armadura, lugar em grupo) não some calado.
        var (connections, foundations, loads, bars, groups) = DrawEdits.Dropped(before, Session.Document);
        var parts = new List<string>();
        if (connections > 0) parts.Add(_l.Format("delete.with.connections", connections));
        // Apoio da ponta que ficou sem barra (pé do pórtico apagado) vai junto.
        if (before.Supports.Count - Session.Document.Supports.Count - chosenSupports is > 0 and var supports) parts.Add(_l.Format("delete.with.supports", supports));
        if (foundations > 0) parts.Add(_l.Format("delete.with.foundations", foundations));
        if (loads > 0) parts.Add(_l.Format("delete.with.loads", loads));
        if (bars > 0) parts.Add(_l.Format("delete.with.reinforcements", bars));
        if (groups > 0) parts.Add(_l.Format("delete.with.groups", groups));
        if (!ReferenceEquals(before, Session.Document))
            Message = parts.Count == 0 ? _l.Format("delete.done", count) : _l.Format("delete.doneWith", count, string.Join(", ", parts));
    }

    /// <summary>Executor das ferramentas de desenho e edição (pontos e cliques das vistas).</summary>
    public ToolRunner Tools { get; }

    public void NodeTool() => StartTool(ToolMode.Node);

    /// <summary>Liga uma ferramenta; as de carga também ligam a exibição das cargas.</summary>
    public void StartTemperatureLoad()
    {
        StartTool(ToolMode.MemberLoad);
        Tools.Options.LoadType = Reacao.Editor.Editing.MemberLoadType.Temperature;
    }

    public void StartTool(ToolMode tool)
    {
        // O corte se desenha na planta: fora dela, vai para uma planta aberta ou abre uma.
        if (tool == ToolMode.ViewSection && ActiveView?.Kind != ViewKind.Plan)
        {
            if (_views.FirstOrDefault(v => v.Kind == ViewKind.Plan && v.CustomPlane is null) is { } plan)
            {
                Dock.ActivateView(plan);
                ActiveView = plan;
            }
            else
                OpenView(ViewKind.Plan);
        }

        if (!Tools.Start(tool))
            return;
        if (tool is ToolMode.NodalLoad or ToolMode.MemberLoad)
        {
            var t = StatusBar.Toggles.First(t => t.Key == "status.loads");
            if (!t.IsOn)
                t.IsOn = true;
        }
    }

    // O seletor do caso ativo só aparece quando as cargas estão à vista ou na aba Cargas (pedido do João, 20/12).
    private void SyncActiveCase()
    {
        if (Dock is not null)
            Dock.Project.ShowActiveCase = Display.ShowLoads || Ribbon.SelectedTab?.Tab == RibbonTab.Loads;
    }

    /// <summary>Caso de carga ativo (chave no documento), ou nulo sem casos.</summary>
    public int? ActiveCaseKey => Dock.Project.SelectedCase?.Value;

    /// <summary>Cor do caso ativo (setas e janela de carga) e o texto do caso nas opções da ferramenta.</summary>
    private void SyncCaseColor()
    {
        var d = Session.Document;
        var i = ActiveCaseKey is { } k ? d.LoadCases.FindIndex(c => c.Key == k) : -1;
        Display.ActiveCaseColor = i >= 0 ? CasePalette.Of(d.LoadCases[i], i) : null;
        Dock.Properties.SetActiveCase(i >= 0 ? d.LoadCases[i].Name : null, i >= 0 ? CasePalette.Of(d.LoadCases[i], i) : null);
    }

    /// <summary>Enter na caixa de coordenadas: entrega o ponto à ferramenta; sem ferramenta, só confere o ponto.</summary>
    public void SubmitCoordinates()
    {
        var view = ActiveView ?? _views.FirstOrDefault();
        if (view is null)
            return;
        var parse = Reacao.Editor.Scene.CoordinateInput.Parse(CoordinateText, view.WorkPlane, Interaction.LastPoint,
            Interaction.IsPointTool ? Interaction.CursorPoint : null, Units.MetersPerUnit);
        if (!parse.Ok)
        {
            Message = _l[parse.ErrorKey!];
            return;
        }

        CoordinateText = "";
        if (Interaction.IsPointTool)
        {
            Tools.Point(parse.Point!.Value, view.WorkPlane);
        }
        else
        {
            Interaction.LastPoint = parse.Point;
            Message = view.FormatPoint(parse.Point!.Value);
        }
    }

    private void OnInteractionChanged(string? property)
    {
        if (property is nameof(InteractionState.Selection))
        {
            RememberSelection();
            Dock.Properties.Show(Interaction.Selection, Session.Document);
            Layers?.SelectionChanged();
            MemberDesign?.Refresh(Session.Document, Interaction.Selection);
            Releases?.Refresh(Session.Document, Interaction.Selection);
            Ribbon.RefreshState();
        }

        if (property is nameof(InteractionState.Tool))
        {
            OnPropertyChanged(nameof(ShowCoordinateBox));
            if (Interaction.Tool == ToolMode.Select)
                Message = "";
        }
    }

    private void SyncDisplay()
    {
        bool On(string key) => StatusBar.Toggles.First(t => t.Key == key).IsOn;
        if (Interaction is not null)
        {
            Interaction.Snap = On("status.snap");
            Interaction.Ortho = On("status.ortho");
            Interaction.Grid = On("status.grid");
        }

        if (Tools is not null)
            Tools.Options.NodeAtCrossings = On("status.crossNodes");

        OnPropertyChanged(nameof(ShowCoordinateBox));
        Display.ShowGrid = On("status.grid");
        Display.ShowProfiles = On("status.profiles");
        Display.ShowSupports = On("status.supports");
        Display.ShowNodeNumbers = On("status.nodeNumbers");
        Display.ShowPieceNames = On("status.names");
        Display.ShowJoints = On("status.joints");
        Display.ShowLoads = On("status.loads");
        SyncActiveCase();
        Display.ShowLayerColors = On("status.layerColors");
        Display.ShowPlateMesh = On("status.plateMesh");
        Display.ShowUnderlay = On("status.underlay");
    }
}
