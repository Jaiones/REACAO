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

// Vistas, painel Projeto e abas. Parte da MainWindowViewModel.cs: cada área num arquivo, para frentes em paralelo não mexerem no mesmo trecho.
public sealed partial class MainWindowViewModel
{
    // Vistas

    public void OpenView(ViewKind kind)
    {
        var view = NewView(kind);
        Dock.AddView(view, ActiveView);
        ActiveView = view;
    }

    /// <summary>Nova vista 3D só dos elementos selecionados (CYPE 3D, "3D de uma seleção"), ADR 0038.</summary>
    public void OpenSelectionView()
    {
        if (Interaction.Selection.IsEmpty)
        {
            Message = _l["view.selection.empty"];
            return;
        }

        var view = NewView(ViewKind.ThreeD);
        var name = ViewEdits.NextName(Session.Document, _l["view.selection.prefix"]);
        view.Isolate(Interaction.Selection, name);
        Dock.AddView(view, ActiveView);
        ActiveView = view;
        SaveView(view, name);
    }

    /// <summary>
    /// Pontos dados na ferramenta de corte (a linha desenhada na planta) ou de plano por três pontos: abre a vista 2D e
    /// a guarda no arquivo com um nome livre, com desfazer (formato 9, ADR 0039).
    /// </summary>
    private void OpenPlaneView(ToolMode tool, Reacao.Editor.Scene.Vec3[] p)
    {
        var view = NewView(ViewKind.Section);
        var name = ViewEdits.NextName(Session.Document, _l[tool == ToolMode.ViewSection ? "view.cut.prefix" : "view.plane.prefix"]);
        if (tool == ToolMode.ViewSection)
        {
            // O terceiro ponto diz o lado e a profundidade; do outro lado, a linha é invertida (olha-se para a esquerda).
            var (a, b) = (p[0], p[1]);
            var mark = new Reacao.Editor.Scene.SectionMark(name, a, b, 0);
            var side = Reacao.Editor.Scene.Vec3.Dot(p[2] - a, mark.Look);
            if (side < 0)
                (a, b) = (b, a);
            view.UseCutLine(a, b, name);
            view.SetCutDepth(Math.Abs(side));
        }
        else
            view.UsePoints(p[0], p[1], p[2], name);
        Dock.AddView(view, ActiveView);
        ActiveView = view;
        SaveView(view, name);
    }

    /// <summary>Guarda a aba como vista com o nome dado (troca a de mesmo nome; renomeia se a aba já tinha outro).</summary>
    private string? SaveView(ViewDocumentViewModel view, string name)
    {
        var d = Session.Document;
        var target = name.Trim();
        var old = view.SavedName is { } s && ViewEdits.Find(d, s) is not null ? s : null;
        if (ViewEdits.NameProblem(d, target, old) is { } problem)
            return problem;
        var save = ViewEdits.Save(view.ToModelView(target));
        var edit = old is null || string.Equals(old, target, StringComparison.Ordinal)
            ? save
            : new Reacao.Editor.Editing.EditCommand("edit.saveView", x => save.Apply(ViewEdits.Rename(old, target).Apply(x)), target);
        if (!Session.History.Execute(edit))
            return "views.error.invalid";
        view.Link(target);
        Dock.Project.SetTree(BuildTree(Session.Document));
        UpdateActiveViewPanel();
        return null;
    }

    /// <summary>Salva a vista ativa (barra de propriedades sem seleção ou aba Vista): nome digitado ou o da aba.</summary>
    public string? SaveActiveView(string? name = null)
    {
        if (ActiveView is not { } v)
            return "views.error.noView";
        var target = string.IsNullOrWhiteSpace(name) ? v.SavedName ?? ViewEdits.NextName(Session.Document, v.Title) : name;
        return SaveView(v, target);
    }

    /// <summary>Apaga do arquivo a vista guardada da aba ativa (a aba continua aberta, sem nome guardado).</summary>
    public void DeleteActiveView()
    {
        if (ActiveView is not { SavedName: { } name } v)
            return;
        Session.History.Execute(ViewEdits.Delete(name));
        v.Link(null);
        Dock.Project.SetTree(BuildTree(Session.Document));
        UpdateActiveViewPanel();
    }

    /// <summary>Renomeia a vista guardada pela lista do Projeto (botão direito); a aba aberta acompanha.</summary>
    private string? RenameSavedView(string name, string newName)
    {
        if (string.IsNullOrWhiteSpace(newName))
            return "views.error.empty";
        try
        {
            if (!Session.History.Execute(ViewEdits.Rename(name, newName)))
                return "views.error.invalid";
        }
        catch (InvalidOperationException e)
        {
            return e.Message;
        }

        foreach (var v in _views.Where(v => string.Equals(v.SavedName, name, StringComparison.OrdinalIgnoreCase)))
            v.Link(newName.Trim());
        Dock.Project.SetTree(BuildTree(Session.Document));
        UpdateActiveViewPanel();
        return null;
    }

    /// <summary>Copia a vista guardada com o próximo nome livre ("Corte 1 (2)").</summary>
    private void CopySavedView(string name)
    {
        if (ViewEdits.Find(Session.Document, name) is not { } view)
            return;
        Session.History.Execute(ViewEdits.Save(view with { Name = ViewEdits.NextName(Session.Document, name) }));
        Dock.Project.SetTree(BuildTree(Session.Document));
    }

    /// <summary>Apaga a vista guardada; a aba aberta continua, sem nome guardado.</summary>
    private void DeleteSavedView(string name)
    {
        Session.History.Execute(ViewEdits.Delete(name));
        foreach (var v in _views.Where(v => string.Equals(v.SavedName, name, StringComparison.OrdinalIgnoreCase)))
            v.Link(null);
        Dock.Project.SetTree(BuildTree(Session.Document));
        UpdateActiveViewPanel();
    }

    /// <summary>Abre (ou traz para a frente) a aba da vista guardada com esse nome.</summary>
    private void OpenSavedView(string name)
    {
        if (ViewEdits.Find(Session.Document, name) is not { } saved)
            return;
        var view = _views.FirstOrDefault(v => string.Equals(v.SavedName, saved.Name, StringComparison.OrdinalIgnoreCase));
        if (view is null)
        {
            view = NewView(saved.Kind switch
            {
                Reacao.Core.Model.ModelViewKind.Plan => ViewKind.Plan,
                Reacao.Core.Model.ModelViewKind.Elevation => ViewKind.Elevation,
                Reacao.Core.Model.ModelViewKind.ThreeD => ViewKind.ThreeD,
                _ => ViewKind.Section,
            });
            view.Apply(saved);
            Dock.AddView(view, ActiveView);
        }

        Dock.ActivateView(view);
        ActiveView = view;
    }

    /// <summary>
    /// Projeto aberto ou novo: as abas do projeto anterior fecham e as vistas salvas no arquivo abrem
    /// sozinhas (formato 9, ADR 0039); o 3D fica na frente.
    /// </summary>
    private void OpenSavedViews(Reacao.Editor.Document.ModelDocument d)
    {
        // As abas do projeto anterior fecham (o 3D fica): a tela volta ao que o arquivo guardou.
        foreach (var v in _views.Where(v => !ReferenceEquals(v, Dock.View3D)).ToList())
        {
            Dock.RemoveDockable(v, collapse: false);
            Dock.OnDockableClosed(v); // RemoveDockable não avisa que fechou, e a janela guardaria a tela da vista
        }
        foreach (var saved in d.Views)
            OpenSavedView(saved.Name);
        Dock.ActivateView(Dock.View3D);
        ActiveView = Dock.View3D;
        UpdateActiveViewPanel(); // o 3D pode já ser a ativa: a barra da vista não pode ficar com a da última aberta
    }

    /// <summary>Inverte o sentido do corte da vista ativa e, se ela está guardada, guarda de novo.</summary>
    public void FlipActiveCut()
    {
        if (ActiveView is not { } v || v.CutDepth is null)
            return;
        v.FlipCut();
        if (v.SavedName is { } name && ViewEdits.Find(Session.Document, name) is not null)
            SaveView(v, name);
    }

    /// <summary>Profundidade do corte por linha da vista ativa (m); ignora outras vistas.</summary>
    public void SetActiveCutDepth(double depth) => ActiveView?.SetCutDepth(depth);

    private void UpdateActiveViewPanel()
    {
        var saved = ActiveView?.SavedName is { } n && ViewEdits.Find(Session.Document, n) is not null;
        Dock.Properties.SetActiveView(ActiveView?.Title, saved, ActiveView?.CutDepth, ActiveView?.IsCutByLine == true);
    }

    /// <summary>Abre (ou traz para a frente) a planta, elevação ou corte no plano dado.</summary>
    private void ShowViewAt(ViewKind kind, double value)
    {
        var view = _views.FirstOrDefault(v => v.Kind == kind && v.CustomPlane is null && v.SelectedPlane?.Value is { } x && Math.Abs(x - value) < 1e-3);
        if (view is null)
        {
            view = NewView(kind);
            view.SelectedPlane = view.Planes.FirstOrDefault(p => p.Value is { } x && Math.Abs(x - value) < 1e-3) ?? view.SelectedPlane;
            Dock.AddView(view, ActiveView);
        }

        Dock.ActivateView(view);
        ActiveView = view;
    }

    public void SplitViews()
    {
        var beside = ActiveView ?? Dock.View3D;
        var view = NewView(beside.Kind == ViewKind.ThreeD ? ViewKind.Plan : ViewKind.ThreeD);
        Dock.SplitRight(view, beside);
        ActiveView = view;
    }

    public void ZoomFit() => ActiveView?.FitAll();

    /// <summary>
    /// Clique numa linha do painel Projeto (inspetor do modelo): seleciona os elementos, ativa o caso ou abre a tabela.
    /// </summary>
    public void ActivateProjectItem(string key)
    {
        var d = Session.Document;
        if (key.StartsWith("case:", StringComparison.Ordinal) && int.TryParse(key[5..], out var caseKey))
        {
            Dock.Project.SelectedCase = Dock.Project.Cases.FirstOrDefault(c => c.Value == caseKey) ?? Dock.Project.SelectedCase;
            return;
        }

        if (key.StartsWith("view:", StringComparison.Ordinal))
        {
            var parts = key.Split(':', 3);
            double At() => double.Parse(parts[2], CultureInfo.InvariantCulture);
            switch (parts[1])
            {
                case "3d":
                    Dock.ActivateView(Dock.View3D);
                    ActiveView = Dock.View3D;
                    break;
                case "plan":
                    ShowViewAt(ViewKind.Plan, At());
                    break;
                case "elev":
                    ShowViewAt(ViewKind.Elevation, At());
                    break;
                case "sect":
                    ShowViewAt(ViewKind.Section, At());
                    break;
                case "saved":
                    OpenSavedView(parts[2]);
                    break;
            }

            return;
        }

        switch (key)
        {
            case "tables:cases":
                OpenTables(TableTab.Cases);
                return;
            case "tables:combinations":
                OpenTables(TableTab.Combinations);
                return;
            case "layers":
                OpenLayers();
                return;
        }

        Interaction.Tool = ToolMode.Select;
        Interaction.Selection = key switch
        {
            "select:nodes" => SelectionSet.Of(nodes: d.Nodes.Keys),
            "select:members" => SelectionSet.Of(members: d.Members.Keys),
            "select:supports" => SelectionSet.Of(nodes: d.Supports.Keys),
            "select:panels" => SelectionSet.Of(panels: d.LoadPanels.Keys),
            "select:plates" => SelectionSet.Of(plates: d.Plates.Keys),
            "select:stairs" => SelectionSet.Of(stairs: d.Stairs.Select(s => s.Id)),
            _ when key.StartsWith("select:stair:", StringComparison.Ordinal) && int.TryParse(key[13..], out var sid) =>
                SelectionSet.Of(stairs: [sid]),
            _ when key.StartsWith("select:plate:", StringComparison.Ordinal) && int.TryParse(key[13..], out var lid) =>
                SelectionSet.Of(plates: [lid]),
            _ when key.StartsWith("select:panel:", StringComparison.Ordinal) && int.TryParse(key[13..], out var pid) =>
                SelectionSet.Of(panels: [pid]),
            _ when key.StartsWith("select:nodes:", StringComparison.Ordinal) && Enum.TryParse<NodeGroup>(key[13..], out var g) =>
                SelectionSet.Of(nodes: Classification.Nodes(d, g)),
            _ when key.StartsWith("select:kind:", StringComparison.Ordinal) =>
                SelectionSet.Of(members: d.Members.Values.Where(m => (MemberKinds.KindOf(m)?.ToString() ?? "Other") == key[12..]).Select(m => m.Id)),
            _ when key.StartsWith("select:behavior:", StringComparison.Ordinal) =>
                SelectionSet.Of(members: d.Members.Values.Where(m => m.Behavior.ToString() == key[16..]).Select(m => m.Id)),
            _ when key.StartsWith("select:supportType:", StringComparison.Ordinal) =>
                SelectionSet.Of(nodes: d.Supports.Values.Where(x => (Classification.SupportKind(x)?.ToString() ?? "Other") == key[19..]).Select(x => x.Node.Id)),
            _ when key.StartsWith("select:grid:", StringComparison.Ordinal) && int.TryParse(key[12..], out var gi) && gi < d.GridAxes.Count =>
                Classification.OnAxis(d, d.GridAxes[gi]),
            _ when key.StartsWith("select:level:", StringComparison.Ordinal) && int.TryParse(key[13..], out var li) && li < d.Levels.Count =>
                Classification.OnLevel(d, d.Levels[li]),
            _ when key.StartsWith("select:section:", StringComparison.Ordinal) =>
                SelectionSet.Of(members: d.Members.Values.Where(m => m.Section.Name == key[15..]).Select(m => m.Id)),
            _ when key.StartsWith("select:layer:", StringComparison.Ordinal) => LayerEdits.Objects(d, key[13..]),
            _ when key.StartsWith("select:memberGroup:", StringComparison.Ordinal) =>
                SelectionSet.Of(members: d.MemberGroups.FirstOrDefault(g => g.Name == key[19..])?.Members ?? []),
            _ when key.StartsWith("select:material:", StringComparison.Ordinal) =>
                SelectionSet.Of(members: d.Members.Values.Where(m => m.Material.Name == key[16..]).Select(m => m.Id)),
            _ => Interaction.Selection,
        };
    }

    /// <summary>Grupos das setinhas do painel Projeto: eixos, níveis, nós por ligação, barras por comportamento e apoios por tipo.</summary>
    private ProjectTree BuildTree(Reacao.Editor.Document.ModelDocument d)
    {
        var c = System.Globalization.CultureInfo.CurrentCulture;
        var grid = d.GridAxes.Select((a, i) => (a.Name, Classification.OnAxis(d, a).Nodes.Count, "select:grid:" + i)).ToList();
        var levels = d.Levels.Select((v, i) => ($"{v.Name} ({(v.Elevation >= 0 ? "+" : "")}{v.Elevation.ToString("0.00", _l.Culture)})",
            Classification.OnLevel(d, v).Nodes.Count, "select:level:" + i)).ToList();
        var nodes = Enum.GetValues<NodeGroup>()
            .Select(g => (_l["project.nodes." + g.ToString().ToLowerInvariant()], Classification.Nodes(d, g).Count, "select:nodes:" + g))
            .Where(x => x.Item2 > 0).ToList();
        var members = d.Members.Values.GroupBy(m => MemberKinds.KindOf(m)?.ToString() ?? "Other").OrderBy(g => g.Key == "Other" ? 9 : (int)Enum.Parse<MemberKind>(g.Key))
            .Select(g => (_l["memberKind." + g.Key], g.Count(), "select:kind:" + g.Key)).ToList();
        var supports = d.Supports.Values.GroupBy(x => Classification.SupportKind(x)?.ToString() ?? "Other").OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => (_l["support." + g.Key.ToLowerInvariant()], g.Count(), "select:supportType:" + g.Key)).ToList();
        // Camadas: cor, nome (marcado quando escondida) e quantos objetos; o clique seleciona os objetos.
        var layers = d.Layers.Select(x =>
        {
            var (n, mm, _, _) = LayerEdits.Count(d, x.Name);
            return (x.Visible ? x.Name : x.Name + " " + _l["project.layer.hidden"], n + mm, "select:layer:" + x.Name);
        }).ToList();
        // Panos: rótulo com a distribuição e a área; a contagem é de casos com carga no pano.
        var panels = d.LoadPanels.Values.Select(p => (_l.Format(p.Distribution == Reacao.Core.Model.PanelDistribution.OneWay
                ? "project.panel.oneWay" : "project.panel.twoWay", p.Id, PanelEdits.Area(p).ToString("0.#", _l.Culture)),
                d.LoadCases.Count(c => c.Loads.OfType<Reacao.Core.Model.PanelLoad>().Any(l => l.Panel == p.Id)), "select:panel:" + p.Id))
            .ToList();
        var plates = d.Plates.Values.Select(p => (_l.Format("project.plate", p.Id, (p.Thickness * 100).ToString("0.#", _l.Culture), p.Material.Name),
                d.LoadCases.Count(c => c.Loads.OfType<Reacao.Core.Model.PlatePressure>().Any(l => l.Plate == p.Id)), "select:plate:" + p.Id))
            .ToList();
        // Vistas montadas do modelo, como no CYPE 3D: uma planta por nível e uma elevação ou corte por eixo (ADR 0038).
        var planViews = d.Levels.Select((v, i) => (levels[i].Item1, levels[i].Item2, "view:plan:" + v.Elevation.ToString("R", CultureInfo.InvariantCulture))).ToList();
        var axisViews = d.GridAxes.Select((a, i) => (a, i)).Where(x => Math.Abs(x.a.StartY - x.a.EndY) < 1e-6 || Math.Abs(x.a.StartX - x.a.EndX) < 1e-6)
            .Select(x => (_l.Format(Math.Abs(x.a.StartY - x.a.EndY) < 1e-6 ? "project.view.elevation" : "project.view.section", x.a.Name), grid[x.i].Item2,
                Math.Abs(x.a.StartY - x.a.EndY) < 1e-6 ? "view:elev:" + x.a.StartY.ToString("R", CultureInfo.InvariantCulture)
                    : "view:sect:" + x.a.StartX.ToString("R", CultureInfo.InvariantCulture)))
            .ToList();
        var customViews = d.Views.Select(v => (v.Name, -1, "view:saved:" + v.Name)).ToList();
        return new ProjectTree(grid, levels, nodes, members, supports)
        {
            PlanViews = planViews,
            AxisViews = axisViews,
            CustomViews = customViews,
            Panels = panels,
            Plates = plates,
            Stairs = d.Stairs.Select(s => (_l.Format("project.stair", s.Id, (s.Riser * 100).ToString("0.#", _l.Culture), (s.Tread * 100).ToString("0.#", _l.Culture)), s.Risers, "select:stair:" + s.Id)).ToList(),
            Layers = layers,
            UserMemberGroups = d.MemberGroups.Select(g => (g.Name, g.Members.Count, "select:memberGroup:" + g.Name)).ToList(),
            LayerColors = d.Layers.Select(x => x.Color).ToList(),
        };
    }

    private ViewDocumentViewModel NewView(ViewKind kind)
    {
        var number = _views.Where(v => v.Kind == kind).Select(v => v.Number).DefaultIfEmpty(0).Max() + 1;
        var view = new ViewDocumentViewModel(_l, kind, Display, number, Interaction, ResultsView) { OpenSection = OpenSavedView, ViewBar = Dock.Properties };
        Register(view);
        return view;
    }

    private void Register(ViewDocumentViewModel view)
    {
        _views.Add(view);
        view.SetDocument(Session?.Document ?? Reacao.Editor.Document.ModelDocument.Empty(), refit: true);
        view.PropertyChanged += (s, e) =>
        {
            if (s == ActiveView && e.PropertyName is nameof(ViewDocumentViewModel.CursorText) or nameof(ViewDocumentViewModel.HoverText))
                UpdateCursor();
            if (s == ActiveView && e.PropertyName == nameof(ViewDocumentViewModel.SelectedPlane))
                UpdateActiveViewPanel(); // "todos os planos" não tem profundidade; um plano só tem
        };
    }

    private void OnDockableActivated(Dock.Model.Core.IDockable? dockable)
    {
        if (dockable is ViewDocumentViewModel v && _views.Contains(v))
            ActiveView = v;
    }

    private void OnDockableClosed(Dock.Model.Core.IDockable? dockable)
    {
        if (dockable is TablesViewModel)
            Tables = null;
        if (dockable is CriteriaViewModel)
            Criteria = null;
        if (dockable is ComparisonViewModel)
            Comparison = null;
        if (dockable is LoadCasesViewModel)
            LoadCases = null;
        if (dockable is LoadLibraryViewModel)
        {
            LoadLibrary = null;
            ShowCheckColors(); // fechar a conferência devolve as cores normais
        }

        if (dockable == AxesPane)
            AxesPane = null;
        if (dockable == LevelsPane)
            LevelsPane = null;
        if (dockable is LayersViewModel)
            Layers = null;
        if (dockable is MemberDesignViewModel)
            MemberDesign = null;
        if (dockable is ReleasesViewModel)
            Releases = null;
        if (dockable is StoriesViewModel)
            Stories = null;
        if (dockable is AssistantProposalsViewModel)
            Proposals = null;
        if (dockable is not ViewDocumentViewModel v)
            return;
        _views.Remove(v);
        v.Detach();
        if (ActiveView == v)
            ActiveView = _views.LastOrDefault();
    }

    partial void OnActiveViewChanged(ViewDocumentViewModel? value)
    {
        foreach (var v in _views)
            v.IsActiveView = v == value;
        UpdateCursor();
        UpdateActiveViewPanel();
    }

    private void UpdateCursor()
    {
        var v = ActiveView;
        StatusBar.Cursor = v is null ? "" : string.IsNullOrEmpty(v.HoverText) ? v.CursorText : v.HoverText;
    }
}
