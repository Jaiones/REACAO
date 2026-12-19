namespace Reacao.App.Commands;

// Comandos da aba Vista. Cada aba num arquivo, para frentes em paralelo não mexerem no mesmo trecho.
public static partial class BuiltInCommands
{
    private static void ViewTab(CommandRegistry r, IShellActions shell)
    {
        // Vista. Níveis e eixos na frente, cada um com a sua tela (avaliação de 06/12, itens 3 e 6).
        Ready(r, "model.levels", RibbonTab.View, "references", "level", shell.OpenLevels);
        Ready(r, "model.grid", RibbonTab.View, "references", "grid", shell.OpenAxes);
        // Os tipos de vista só pela Nova vista (e pela busca de comandos).
        ViewOnly(r, "view.3d", "cube", () => shell.OpenView(ViewModels.Panes.ViewKind.ThreeD));
        ViewOnly(r, "view.plan", "plan", () => shell.OpenView(ViewModels.Panes.ViewKind.Plan));
        ViewOnly(r, "view.elevation", "elevation", () => shell.OpenView(ViewModels.Panes.ViewKind.Elevation));
        ViewOnly(r, "view.section", "cut", () => shell.OpenView(ViewModels.Panes.ViewKind.Section));
        // Nova vista como no CYPE 3D (Janela › Abrir nova): o botão abre a lista com ícones (ADR 0038).
        r.Register(new AppCommand("view.new", RibbonTab.View, "grp.views", "cmd.view.new", "viewNew", CommandStatus.Ready, CommandRegistry.CurrentVersion)
        {
            Execute = () => shell.StartTool(ViewModels.ToolMode.ViewSection),
            TooltipKey = "tip.view.new",
            MenuOnly = true,
            Menu =
            [
                new("cmd.view.new.3d", () => shell.OpenView(ViewModels.Panes.ViewKind.ThreeD), "cube"),
                new("cmd.view.new.plan", () => shell.OpenView(ViewModels.Panes.ViewKind.Plan), "plan"),
                new("cmd.view.new.elevation", () => shell.OpenView(ViewModels.Panes.ViewKind.Elevation), "elevation"),
                new("cmd.view.new.section", () => shell.StartTool(ViewModels.ToolMode.ViewSection), "cut"),
                new("cmd.view.new.plane", () => shell.StartTool(ViewModels.ToolMode.ViewPlane), "viewNew"),
                new("cmd.view.new.selection", shell.OpenSelectionView, "selectSimilar"),
            ],
        });
        Ready(r, "view.split", RibbonTab.View, "layout", "split", shell.SplitViews);
        Ready(r, "view.tables", RibbonTab.View, "layout", "table", () => shell.OpenTables(ViewModels.Panes.TableTab.Nodes));
        Ready(r, "view.zoomFit", RibbonTab.View, "navigate", "fit", shell.ZoomFit, gesture: "Ctrl+Shift+F");
        Plan(r, "revit.link", RibbonTab.View, "integration", "revit", "1.0");
    }
}
