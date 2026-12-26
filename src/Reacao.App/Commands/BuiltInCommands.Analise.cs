namespace Reacao.App.Commands;

// Comandos da aba Analise. Cada aba num arquivo, para frentes em paralelo não mexerem no mesmo trecho.
public static partial class BuiltInCommands
{
    private static void AnalysisTab(CommandRegistry r, IShellActions shell)
    {
        // Análise
        Ready(r, "analysis.verify", RibbonTab.Analysis, "check", "verify", shell.VerifyModel);
        Ready(r, "analysis.review", RibbonTab.Analysis, "check", "check", shell.OpenModelReview);
        Ready(r, "analysis.steps", RibbonTab.Analysis, "check", "check", shell.OpenProjectSteps);
        Ready(r, "analysis.run", RibbonTab.Analysis, "run", "run", shell.RunAnalysis, gesture: "F5", quick: true,
            canExecute: () => shell.CanRunAnalysis, detail: () => shell.EngineLabel);
        Ready(r, "analysis.modal", RibbonTab.Analysis, "run", "modal", shell.RunModal, canExecute: () => shell.CanRunAnalysis);
        Ready(r, "analysis.buckling", RibbonTab.Analysis, "run", "buckling", shell.RunBuckling, canExecute: () => shell.CanRunAnalysis);
        Ready(r, "analysis.pdelta", RibbonTab.Analysis, "run", "pdelta", shell.RunPDelta, canExecute: () => shell.CanRunAnalysis);
        Ready(r, "analysis.gammaZ", RibbonTab.Analysis, "stability", "gammaZ", shell.OpenGlobalStability, canExecute: () => shell.HasResults);
        Ready(r, "analysis.engine", RibbonTab.Analysis, "engine", "engine", shell.OpenEngines);
        Ready(r, "analysis.comparison", RibbonTab.Analysis, "engine", "compare", shell.OpenComparison, canExecute: () => shell.HasComparison);
        // Módulos auxiliares em janela própria (ADR 0100), na Análise com o túnel de vento (João, 20/12).
        Ready(r, "model.connections", RibbonTab.Analysis, "modules", "connection", shell.OpenConnections);
        Ready(r, "model.foundations", RibbonTab.Analysis, "modules", "foundation", shell.OpenFoundations);
        Ready(r, "loads.openfoam", RibbonTab.Analysis, "modules", "tunnel", shell.OpenOpenFoam);
    }
}
