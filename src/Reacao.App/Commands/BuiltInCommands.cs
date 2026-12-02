namespace Reacao.App.Commands;

/// <summary>
/// Ações da janela que os comandos prontos chamam. Mantém o catálogo de comandos sem dependência de tela.
/// </summary>
public interface IShellActions
{
    void ToggleTheme();
    void ToggleLanguage();
    void ToggleFutureFeatures();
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
        Dev(r, "file.new", RibbonTab.File, "project", "new", gesture: "Ctrl+N");
        Dev(r, "file.open", RibbonTab.File, "project", "open", gesture: "Ctrl+O");
        Dev(r, "file.save", RibbonTab.File, "project", "save", gesture: "Ctrl+S", quick: true);
        Dev(r, "file.saveAs", RibbonTab.File, "project", "saveAs", gesture: "Ctrl+Shift+S");
        Dev(r, "edit.undo", RibbonTab.File, "history", "undo", gesture: "Ctrl+Z", quick: true);
        Dev(r, "edit.redo", RibbonTab.File, "history", "redo", gesture: "Ctrl+Y", quick: true);
        Dev(r, "file.importCsv", RibbonTab.File, "exchange", "import");
        Plan(r, "file.importIfc", RibbonTab.File, "exchange", "ifc", "0.6");
        Plan(r, "file.importDxf", RibbonTab.File, "exchange", "dxf", "0.6");
        Dev(r, "report.memorial", RibbonTab.File, "report", "report");
        Ready(r, "app.theme", RibbonTab.File, "preferences", "theme", shell.ToggleTheme);
        Ready(r, "app.language", RibbonTab.File, "preferences", "globe", shell.ToggleLanguage);
        Ready(r, "app.futureFeatures", RibbonTab.File, "preferences", "eye", shell.ToggleFutureFeatures);

        // Modelo
        Dev(r, "model.grid", RibbonTab.Model, "references", "grid");
        Dev(r, "model.levels", RibbonTab.Model, "references", "level");
        Dev(r, "model.node", RibbonTab.Model, "draw", "node");
        Dev(r, "model.member", RibbonTab.Model, "draw", "beam");
        Dev(r, "model.support", RibbonTab.Model, "draw", "support");
        Dev(r, "edit.move", RibbonTab.Model, "edit", "move", small: true);
        Dev(r, "edit.copy", RibbonTab.Model, "edit", "copy", small: true);
        Dev(r, "edit.mirror", RibbonTab.Model, "edit", "mirror", small: true);
        Dev(r, "edit.array", RibbonTab.Model, "edit", "array", small: true);
        Dev(r, "edit.measure", RibbonTab.Model, "edit", "measure", small: true);
        Dev(r, "edit.delete", RibbonTab.Model, "edit", "delete", small: true, gesture: "Delete");
        Dev(r, "model.section", RibbonTab.Model, "attributes", "section");
        Dev(r, "model.material", RibbonTab.Model, "attributes", "material");
        Dev(r, "model.releases", RibbonTab.Model, "attributes", "release");
        Plan(r, "model.slab", RibbonTab.Model, "surfaces", "slab", "0.7");
        Plan(r, "model.wall", RibbonTab.Model, "surfaces", "wall", "0.7");
        Plan(r, "model.generators", RibbonTab.Model, "organize", "generator", "0.5");
        Plan(r, "model.layers", RibbonTab.Model, "organize", "layers", "0.5");
        Plan(r, "ai.assistant", RibbonTab.Model, "assistant", "assistant", "0.3");

        // Cargas
        Dev(r, "loads.cases", RibbonTab.Loads, "cases", "loadCase");
        Dev(r, "loads.combinations", RibbonTab.Loads, "cases", "combination");
        Dev(r, "loads.nodal", RibbonTab.Loads, "apply", "loadNode");
        Dev(r, "loads.member", RibbonTab.Loads, "apply", "loadMember");
        Dev(r, "loads.surface", RibbonTab.Loads, "apply", "loadSurface");
        Dev(r, "loads.thermal", RibbonTab.Loads, "apply", "thermal");
        Plan(r, "loads.wind", RibbonTab.Loads, "generate", "wind", "0.5");
        Plan(r, "loads.seismic", RibbonTab.Loads, "generate", "seismic", "0.7");
        Plan(r, "loads.windTunnel", RibbonTab.Loads, "generate", "tunnel", "0.9");

        // Análise
        Dev(r, "analysis.verify", RibbonTab.Analysis, "check", "verify");
        Dev(r, "analysis.run", RibbonTab.Analysis, "run", "run", gesture: "F5", quick: true);
        Dev(r, "analysis.modal", RibbonTab.Analysis, "run", "modal");
        Dev(r, "analysis.buckling", RibbonTab.Analysis, "run", "buckling");
        Dev(r, "analysis.pdelta", RibbonTab.Analysis, "run", "pdelta");
        Plan(r, "analysis.gammaZ", RibbonTab.Analysis, "stability", "gammaZ", "0.4");

        // Resultados
        Dev(r, "results.deformed", RibbonTab.Results, "resultType", "deformed");
        Dev(r, "results.reactions", RibbonTab.Results, "resultType", "reactions");
        Dev(r, "results.diagrams", RibbonTab.Results, "resultType", "diagrams");
        Dev(r, "results.maps", RibbonTab.Results, "resultType", "maps");
        Dev(r, "results.probe", RibbonTab.Results, "tools", "probe");
        Dev(r, "results.tables", RibbonTab.Results, "tools", "table");
        Dev(r, "results.export", RibbonTab.Results, "tools", "export");
        Dev(r, "results.extremes", RibbonTab.Results, "tools", "extremes");
        Plan(r, "design.steel", RibbonTab.Results, "design", "verify", "0.4");
        Plan(r, "design.coldFormed", RibbonTab.Results, "design", "coldFormed", "0.6");
        Plan(r, "design.connections", RibbonTab.Results, "design", "connection", "0.8");

        // Vista
        Dev(r, "view.3d", RibbonTab.View, "views", "cube");
        Dev(r, "view.plan", RibbonTab.View, "views", "plan");
        Dev(r, "view.elevation", RibbonTab.View, "views", "elevation");
        Dev(r, "view.section", RibbonTab.View, "views", "cut");
        Dev(r, "view.split", RibbonTab.View, "layout", "split");
        Dev(r, "view.zoomFit", RibbonTab.View, "navigate", "fit", gesture: "Ctrl+Shift+F");
        Plan(r, "revit.link", RibbonTab.View, "integration", "revit", "1.0");

        return r;
    }

    private static void Ready(CommandRegistry r, string id, RibbonTab tab, string group, string icon, Action action) =>
        r.Register(new AppCommand(id, tab, "grp." + group, "cmd." + id, icon, CommandStatus.Ready, CommandRegistry.CurrentVersion)
        {
            Execute = action,
            TooltipKey = "tip." + id,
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
