namespace Reacao.App.Commands;

/// <summary>
/// Ações da janela que os comandos prontos chamam. Mantém o catálogo de comandos sem dependência de tela.
/// </summary>
public interface IShellActions
{
    void ToggleTheme();
    void ToggleLanguage();
    void ToggleFutureFeatures();

    void NewProject();
    void OpenProject();
    void OpenExample();
    void SaveProject();
    void SaveProjectAs();

    void Undo();
    void Redo();
    bool CanUndo { get; }
    bool CanRedo { get; }

    /// <summary>Descrição da edição que será desfeita, já traduzida (nulo se não houver).</summary>
    string? UndoDetail { get; }

    /// <summary>Descrição da edição que será refeita, já traduzida (nulo se não houver).</summary>
    string? RedoDetail { get; }

    /// <summary>Abre uma vista nova do tipo dado.</summary>
    void OpenView(ViewModels.Panes.ViewKind kind);

    /// <summary>Põe uma segunda vista ao lado da ativa.</summary>
    void SplitViews();

    /// <summary>Enquadra o modelo na vista ativa.</summary>
    void ZoomFit();

    void SelectTool();
    void SelectAll();
    void InvertSelection();
    void SelectSameSection();

    /// <summary>Esc: sai da ferramenta ativa ou, sem ferramenta, limpa a seleção.</summary>
    void Escape();
    void DeleteSelection();
    void NodeTool();

    void RunAnalysis();
    void VerifyModel();
    bool CanRunAnalysis { get; }
    bool HasResults { get; }
    void ToggleDeformed();
    void ToggleReactions();
    void ToggleDiagrams();
    void ToggleProbe();
    void ShowExtremes();

    /// <summary>Abre os critérios do projeto na seção pedida.</summary>
    void OpenCriteria(ViewModels.Panes.CriteriaSection section);

    /// <summary>Confere os critérios contra a norma; as observações vão para o painel Mensagens.</summary>
    void CheckCriteria();

    /// <summary>Abre o gerador de eixos e níveis.</summary>
    void OpenReferences();

    void OpenLayers();

    void OpenMemberDesign();

    /// <summary>Painel de propostas do assistente.</summary>
    void OpenProposals();

    /// <summary>Abre o gerenciador de casos de carga.</summary>
    void OpenLoadCases();

    /// <summary>Abre o seletor de motor e o painel do OpenSees.</summary>
    void OpenEngines();

    /// <summary>Abre a última comparação dos motores.</summary>
    void OpenComparison();

    bool HasComparison { get; }

    /// <summary>Nome do motor escolhido, para a dica do Calcular.</summary>
    string EngineLabel { get; }

    /// <summary>Abre o cadastro de perfis do usuário.</summary>
    void OpenUserProfiles();

    /// <summary>Abre as tabelas do modelo na aba pedida.</summary>
    void OpenTables(ViewModels.Panes.TableTab tab);

    /// <summary>Liga uma ferramenta de desenho ou edição.</summary>
    void StartTool(ViewModels.ToolMode tool);
    bool HasSelection { get; }
    bool HasMemberSelection { get; }
}

/// <summary>
/// Catálogo dos comandos do Reação, organizado pelas abas do fluxo de trabalho.
/// Comandos de versões futuras seguem o roteiro (docs/roteiro.md) e a decisão 7 da ADR 0020.
/// </summary>
public static class BuiltInCommands
{
    public static CommandRegistry Create(IShellActions shell)
    {
        var r = new CommandRegistry();

        // Arquivo
        Ready(r, "file.new", RibbonTab.File, "project", "new", shell.NewProject, gesture: "Ctrl+N");
        Ready(r, "file.open", RibbonTab.File, "project", "open", shell.OpenProject, gesture: "Ctrl+O");
        Ready(r, "file.save", RibbonTab.File, "project", "save", shell.SaveProject, gesture: "Ctrl+S", quick: true);
        Ready(r, "file.saveAs", RibbonTab.File, "project", "saveAs", shell.SaveProjectAs, gesture: "Ctrl+Shift+S");
        Ready(r, "file.openExample", RibbonTab.File, "project", "example", shell.OpenExample);
        Ready(r, "edit.undo", RibbonTab.File, "history", "undo", shell.Undo, gesture: "Ctrl+Z", quick: true,
            canExecute: () => shell.CanUndo, detail: () => shell.UndoDetail);
        Ready(r, "edit.redo", RibbonTab.File, "history", "redo", shell.Redo, gesture: "Ctrl+Y", quick: true,
            canExecute: () => shell.CanRedo, detail: () => shell.RedoDetail);
        Dev(r, "file.importCsv", RibbonTab.File, "exchange", "import");
        Plan(r, "file.importIfc", RibbonTab.File, "exchange", "ifc", "0.6");
        Plan(r, "file.importDxf", RibbonTab.File, "exchange", "dxf", "0.6");
        Dev(r, "report.memorial", RibbonTab.File, "report", "report");
        Ready(r, "app.theme", RibbonTab.File, "preferences", "theme", shell.ToggleTheme);
        Ready(r, "app.language", RibbonTab.File, "preferences", "globe", shell.ToggleLanguage);
        Ready(r, "app.futureFeatures", RibbonTab.File, "preferences", "eye", shell.ToggleFutureFeatures);

        // Critérios
        Ready(r, "criteria.project", RibbonTab.Criteria, "projectData", "report", () => shell.OpenCriteria(ViewModels.Panes.CriteriaSection.General));
        Ready(r, "criteria.actions", RibbonTab.Criteria, "codes", "combination", () => shell.OpenCriteria(ViewModels.Panes.CriteriaSection.Actions));
        Ready(r, "criteria.equations", RibbonTab.Criteria, "codes", "equation", () => shell.OpenCriteria(ViewModels.Panes.CriteriaSection.Equations));
        Ready(r, "criteria.check", RibbonTab.Criteria, "codes", "verify", shell.CheckCriteria);
        Ready(r, "criteria.units", RibbonTab.Criteria, "config", "grid", () => shell.OpenCriteria(ViewModels.Panes.CriteriaSection.Units));
        Ready(r, "criteria.analysis", RibbonTab.Criteria, "config", "run", () => shell.OpenCriteria(ViewModels.Panes.CriteriaSection.Analysis));
        Ready(r, "criteria.library", RibbonTab.Criteria, "catalog", "beam", () => shell.OpenCriteria(ViewModels.Panes.CriteriaSection.Library));
        Plan(r, "criteria.steel", RibbonTab.Criteria, "design", "verify", "0.4");
        Plan(r, "criteria.wind", RibbonTab.Criteria, "design", "wind", "0.5");
        Plan(r, "criteria.coldFormed", RibbonTab.Criteria, "design", "coldFormed", "0.6");
        Plan(r, "criteria.seismic", RibbonTab.Criteria, "design", "seismic", "0.7");

        // Modelo
        Ready(r, "model.grid", RibbonTab.Model, "references", "grid", shell.OpenReferences);
        Ready(r, "model.levels", RibbonTab.Model, "references", "level", shell.OpenReferences);
        Ready(r, "select.tool", RibbonTab.Model, "selection", "cursor", shell.SelectTool);
        Ready(r, "select.all", RibbonTab.Model, "selection", "selectAll", shell.SelectAll, gesture: "Ctrl+A", small: true);
        Ready(r, "select.invert", RibbonTab.Model, "selection", "selectInvert", shell.InvertSelection, small: true);
        Ready(r, "select.similar", RibbonTab.Model, "selection", "selectSimilar", shell.SelectSameSection, small: true,
            canExecute: () => shell.HasMemberSelection);
        Ready(r, "select.clear", RibbonTab.Model, "selection", "selectClear", shell.Escape, gesture: "Escape", small: true);
        Ready(r, "model.node", RibbonTab.Model, "draw", "node", shell.NodeTool);
        Ready(r, "model.member", RibbonTab.Model, "draw", "beam", () => shell.StartTool(ViewModels.ToolMode.Member));
        Ready(r, "model.support", RibbonTab.Model, "draw", "support", () => shell.StartTool(ViewModels.ToolMode.Support));
        Ready(r, "edit.move", RibbonTab.Model, "edit", "move", () => shell.StartTool(ViewModels.ToolMode.Move), small: true,
            canExecute: () => shell.HasSelection);
        Ready(r, "edit.copy", RibbonTab.Model, "edit", "copy", () => shell.StartTool(ViewModels.ToolMode.Copy), small: true,
            canExecute: () => shell.HasSelection);
        Ready(r, "edit.mirror", RibbonTab.Model, "edit", "mirror", () => shell.StartTool(ViewModels.ToolMode.Mirror), small: true,
            canExecute: () => shell.HasSelection);
        Ready(r, "edit.array", RibbonTab.Model, "edit", "array", () => shell.StartTool(ViewModels.ToolMode.Array), small: true,
            canExecute: () => shell.HasSelection);
        Ready(r, "edit.measure", RibbonTab.Model, "edit", "measure", () => shell.StartTool(ViewModels.ToolMode.Measure), small: true);
        Ready(r, "edit.delete", RibbonTab.Model, "edit", "delete", shell.DeleteSelection, gesture: "Delete", small: true,
            canExecute: () => shell.HasSelection);
        Dev(r, "model.section", RibbonTab.Model, "attributes", "section");
        // Material, perfis do usuário e biblioteca ficam na aba Configuração (item 13 da avaliação).
        Ready(r, "model.material", RibbonTab.Criteria, "catalog", "material", () => shell.OpenCriteria(ViewModels.Panes.CriteriaSection.Materials));
        Ready(r, "model.userProfiles", RibbonTab.Criteria, "catalog", "section", shell.OpenUserProfiles);
        Dev(r, "model.releases", RibbonTab.Model, "attributes", "release");
        Ready(r, "model.memberDesign", RibbonTab.Model, "attributes", "beam", shell.OpenMemberDesign, canExecute: () => shell.HasMemberSelection);
        Ready(r, "model.slab", RibbonTab.Model, "surfaces", "slab", () => shell.StartTool(ViewModels.ToolMode.Plate));
        Plan(r, "model.wall", RibbonTab.Model, "surfaces", "wall", "0.7");
        Plan(r, "model.generators", RibbonTab.Model, "organize", "generator", "0.5");
        Ready(r, "model.layers", RibbonTab.Model, "organize", "layers", shell.OpenLayers);
        Ready(r, "ai.assistant", RibbonTab.Model, "assistant", "assistant", shell.OpenProposals);

        // Cargas
        Ready(r, "loads.manager", RibbonTab.Loads, "cases", "loadCase", shell.OpenLoadCases);
        Ready(r, "loads.cases", RibbonTab.Loads, "cases", "loadCase", () => shell.OpenTables(ViewModels.Panes.TableTab.Cases));
        Ready(r, "loads.combinations", RibbonTab.Loads, "cases", "combination", () => shell.OpenTables(ViewModels.Panes.TableTab.Combinations));
        Ready(r, "loads.nodal", RibbonTab.Loads, "apply", "loadNode", () => shell.StartTool(ViewModels.ToolMode.NodalLoad));
        Ready(r, "loads.member", RibbonTab.Loads, "apply", "loadMember", () => shell.StartTool(ViewModels.ToolMode.MemberLoad));
        Ready(r, "loads.surface", RibbonTab.Loads, "apply", "loadSurface", () => shell.StartTool(ViewModels.ToolMode.ShellLoad));
        Ready(r, "loads.panel", RibbonTab.Loads, "apply", "slab", () => shell.StartTool(ViewModels.ToolMode.LoadPanel));
        Dev(r, "loads.thermal", RibbonTab.Loads, "apply", "thermal");
        Plan(r, "loads.wind", RibbonTab.Loads, "generate", "wind", "0.5");
        Plan(r, "loads.seismic", RibbonTab.Loads, "generate", "seismic", "0.7");
        Plan(r, "loads.windTunnel", RibbonTab.Loads, "generate", "tunnel", "0.9");

        // Análise
        Ready(r, "analysis.verify", RibbonTab.Analysis, "check", "verify", shell.VerifyModel);
        Ready(r, "analysis.run", RibbonTab.Analysis, "run", "run", shell.RunAnalysis, gesture: "F5", quick: true,
            canExecute: () => shell.CanRunAnalysis, detail: () => shell.EngineLabel);
        Dev(r, "analysis.modal", RibbonTab.Analysis, "run", "modal");
        Dev(r, "analysis.buckling", RibbonTab.Analysis, "run", "buckling");
        Dev(r, "analysis.pdelta", RibbonTab.Analysis, "run", "pdelta");
        Plan(r, "analysis.gammaZ", RibbonTab.Analysis, "stability", "gammaZ", "0.4");
        Ready(r, "analysis.engine", RibbonTab.Analysis, "engine", "engine", shell.OpenEngines);
        Ready(r, "analysis.comparison", RibbonTab.Analysis, "engine", "compare", shell.OpenComparison, canExecute: () => shell.HasComparison);

        // Resultados
        Ready(r, "results.deformed", RibbonTab.Results, "resultType", "deformed", shell.ToggleDeformed, canExecute: () => shell.HasResults);
        Ready(r, "results.reactions", RibbonTab.Results, "resultType", "reactions", shell.ToggleReactions, canExecute: () => shell.HasResults);
        Ready(r, "results.diagrams", RibbonTab.Results, "resultType", "diagrams", shell.ToggleDiagrams, canExecute: () => shell.HasResults);
        Dev(r, "results.maps", RibbonTab.Results, "resultType", "maps");
        Ready(r, "results.probe", RibbonTab.Results, "tools", "probe", shell.ToggleProbe, canExecute: () => shell.HasResults);
        Dev(r, "results.tables", RibbonTab.Results, "tools", "table");
        Dev(r, "results.export", RibbonTab.Results, "tools", "export");
        Ready(r, "results.extremes", RibbonTab.Results, "tools", "extremes", shell.ShowExtremes, canExecute: () => shell.HasResults);
        Plan(r, "design.steel", RibbonTab.Results, "design", "verify", "0.4");
        Plan(r, "design.coldFormed", RibbonTab.Results, "design", "coldFormed", "0.6");
        Plan(r, "design.connections", RibbonTab.Results, "design", "connection", "0.8");

        // Vista
        Ready(r, "view.3d", RibbonTab.View, "views", "cube", () => shell.OpenView(ViewModels.Panes.ViewKind.ThreeD));
        Ready(r, "view.plan", RibbonTab.View, "views", "plan", () => shell.OpenView(ViewModels.Panes.ViewKind.Plan));
        Ready(r, "view.elevation", RibbonTab.View, "views", "elevation", () => shell.OpenView(ViewModels.Panes.ViewKind.Elevation));
        Ready(r, "view.section", RibbonTab.View, "views", "cut", () => shell.OpenView(ViewModels.Panes.ViewKind.Section));
        Ready(r, "view.split", RibbonTab.View, "layout", "split", shell.SplitViews);
        Ready(r, "view.tables", RibbonTab.View, "layout", "table", () => shell.OpenTables(ViewModels.Panes.TableTab.Nodes));
        Ready(r, "view.zoomFit", RibbonTab.View, "navigate", "fit", shell.ZoomFit, gesture: "Ctrl+Shift+F");
        Plan(r, "revit.link", RibbonTab.View, "integration", "revit", "1.0");

        return r;
    }

    private static void Ready(CommandRegistry r, string id, RibbonTab tab, string group, string icon, Action action,
        string? gesture = null, bool quick = false, Func<bool>? canExecute = null, Func<string?>? detail = null, bool small = false) =>
        r.Register(new AppCommand(id, tab, "grp." + group, "cmd." + id, icon, CommandStatus.Ready, CommandRegistry.CurrentVersion)
        {
            Size = small ? CommandSize.Small : CommandSize.Large,
            Execute = action,
            TooltipKey = "tip." + id,
            Gesture = gesture,
            InQuickAccess = quick,
            CanExecute = canExecute,
            Detail = detail,
        });

    private static void Dev(CommandRegistry r, string id, RibbonTab tab, string group, string icon,
        bool small = false, string? gesture = null, bool quick = false) =>
        r.Register(new AppCommand(id, tab, "grp." + group, "cmd." + id, icon, CommandStatus.InDevelopment, CommandRegistry.CurrentVersion)
        {
            Size = small ? CommandSize.Small : CommandSize.Large,
            Gesture = gesture,
            InQuickAccess = quick,
        });

    private static void Plan(CommandRegistry r, string id, RibbonTab tab, string group, string icon, string version) =>
        r.Register(new AppCommand(id, tab, "grp." + group, "cmd." + id, icon, CommandStatus.Planned, version));
}
