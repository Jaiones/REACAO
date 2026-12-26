namespace Reacao.App.Commands;

// Comandos da aba Resultados. Cada aba num arquivo, para frentes em paralelo não mexerem no mesmo trecho.
public static partial class BuiltInCommands
{
    private static void ResultsTab(CommandRegistry r, IShellActions shell)
    {
        // Resultados
        Ready(r, "results.deformed", RibbonTab.Results, "resultType", "deformed", shell.ToggleDeformed, canExecute: () => shell.HasResults);
        Ready(r, "results.reactions", RibbonTab.Results, "resultType", "reactions", shell.ToggleReactions, canExecute: () => shell.HasResults);
        Ready(r, "results.diagrams", RibbonTab.Results, "resultType", "diagrams", shell.ToggleDiagrams, canExecute: () => shell.HasResults);
        Ready(r, "results.maps", RibbonTab.Results, "resultType", "maps", () => shell.ShowShellMap(null), canExecute: () => shell.HasResults);
        Ready(r, "results.stresses", RibbonTab.Results, "resultType", "maps", shell.ToggleStresses, canExecute: () => shell.HasResults);
        r.Replace(r.Get("results.maps") with { DynamicMenu = shell.ShellMapMenu });
        Ready(r, "results.probe", RibbonTab.Results, "tools", "probe", shell.ToggleProbe, canExecute: () => shell.HasResults);
        Ready(r, "results.tables", RibbonTab.Results, "tools", "table", shell.OpenResultTables, canExecute: () => shell.HasResults);
        Ready(r, "results.export", RibbonTab.Results, "tools", "export", shell.ExportResults, canExecute: () => shell.HasResults);
        Ready(r, "results.loadReduction", RibbonTab.Results, "tools", "level", shell.OpenLoadReduction, canExecute: () => shell.HasResults);
        Ready(r, "results.extremes", RibbonTab.Results, "tools", "extremes", shell.ShowExtremes, canExecute: () => shell.HasResults);
        Ready(r, "results.summary", RibbonTab.Results, "tools", "table", shell.OpenProjectSummary, canExecute: () => shell.HasResults);
        Ready(r, "results.compareRuns", RibbonTab.Results, "tools", "table", shell.CompareRuns, canExecute: () => shell.HasResults);
        Ready(r, "results.compareRevision", RibbonTab.Results, "tools", "table", shell.CompareRevision, canExecute: () => shell.HasResults);
        Ready(r, "results.exportChecks", RibbonTab.Results, "tools", "export", shell.ExportChecks, canExecute: () => shell.HasResults);
        Ready(r, "results.memberSheet", RibbonTab.Results, "tools", "table", shell.OpenMemberSheet, canExecute: () => shell.HasResults);
        Ready(r, "design.steel", RibbonTab.Results, "design", "verify", shell.OpenMemberChecks, canExecute: () => shell.HasResults);
        Ready(r, "design.concrete", RibbonTab.Results, "design", "verify", shell.OpenConcreteChecks, canExecute: () => shell.HasResults);
        Ready(r, "design.timber", RibbonTab.Results, "design", "verify", shell.OpenTimberChecks, canExecute: () => shell.HasResults);
        Ready(r, "design.concreteElement", RibbonTab.Results, "design", "beam", shell.OpenConcreteModule, canExecute: () => shell.HasResults);
        Ready(r, "design.connections", RibbonTab.Results, "design", "connection", shell.OpenConnectionChecks, canExecute: () => shell.HasResults);
        Ready(r, "design.optimizeGroups", RibbonTab.Results, "design", "verify", shell.OptimizeGroups, canExecute: () => shell.HasResults);
    }
}
