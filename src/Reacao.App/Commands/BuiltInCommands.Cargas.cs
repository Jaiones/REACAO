namespace Reacao.App.Commands;

// Comandos da aba Cargas. Cada aba num arquivo, para frentes em paralelo não mexerem no mesmo trecho.
public static partial class BuiltInCommands
{
    private static void LoadsTab(CommandRegistry r, IShellActions shell)
    {
        // Cargas: lançamento primeiro, depois casos e combinações.
        Ready(r, "loads.nodal", RibbonTab.Loads, "apply", "loadNode", () => shell.StartTool(ViewModels.ToolMode.NodalLoad));
        Ready(r, "loads.member", RibbonTab.Loads, "apply", "loadMember", () => shell.StartTool(ViewModels.ToolMode.MemberLoad));
        Ready(r, "loads.surface", RibbonTab.Loads, "apply", "loadSurface", () => shell.StartTool(ViewModels.ToolMode.ShellLoad));
        Ready(r, "loads.slabLine", RibbonTab.Loads, "apply", "wall", () => shell.StartTool(ViewModels.ToolMode.SlabLine));
        Ready(r, "loads.thermal", RibbonTab.Loads, "apply", "thermal", shell.StartTemperatureLoad);
        Ready(r, "loads.library", RibbonTab.Loads, "apply", "loadSurface", () => shell.OpenLoadLibrary(audit: false));
        Ready(r, "loads.audit", RibbonTab.Loads, "apply", "loadCase", () => shell.OpenLoadLibrary(audit: true));
        Ready(r, "loads.manager", RibbonTab.Loads, "cases", "loadCase", shell.OpenLoadCases);
        Ready(r, "loads.cases", RibbonTab.Loads, "cases", "loadCase", () => shell.OpenTables(ViewModels.Panes.TableTab.Cases));
        Ready(r, "loads.combinations", RibbonTab.Loads, "cases", "combination", () => shell.OpenTables(ViewModels.Panes.TableTab.Combinations));
        Ready(r, "loads.wind", RibbonTab.Loads, "generate", "wind", shell.OpenWind);
        Ready(r, "loads.seismic", RibbonTab.Loads, "generate", "seismic", shell.OpenSeismic);
        Ready(r, "loads.dynamicWind", RibbonTab.Loads, "generate", "wind", shell.OpenDynamicWind);
        Ready(r, "loads.vehicleImpact", RibbonTab.Loads, "generate", "warning", shell.OpenVehicleImpact);
        Ready(r, "loads.wallPressure", RibbonTab.Loads, "generate", "wall", shell.OpenWallPressure);
        Ready(r, "loads.windTunnel", RibbonTab.Loads, "generate", "tunnel", shell.OpenOpenFoam);
    }
}
