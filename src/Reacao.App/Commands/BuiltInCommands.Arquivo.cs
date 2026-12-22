using Reacao.Interop.Revit;

namespace Reacao.App.Commands;

// Comandos da aba Arquivo. Cada aba num arquivo, para frentes em paralelo não mexerem no mesmo trecho.
public static partial class BuiltInCommands
{
    private static void FileTab(CommandRegistry r, IShellActions shell)
    {
        // Arquivo
        Ready(r, "file.new", RibbonTab.File, "project", "new", shell.NewProject, gesture: "Ctrl+N");
        Ready(r, "file.open", RibbonTab.File, "project", "open", shell.OpenProject, gesture: "Ctrl+O");
        Ready(r, "file.recent", RibbonTab.File, "project", "open", shell.OpenLastProject, canExecute: () => shell.RecentFiles.Count > 0);
        r.Replace(r.Get("file.recent") with { DynamicMenu = () => shell.RecentFiles.Select(p => (p, (Action)(() => shell.OpenRecent(p)))).ToList() });
        Ready(r, "file.recover", RibbonTab.File, "project", "open", shell.RecoverLastCopy, canExecute: () => shell.RecoverableCopies.Count > 0);
        r.Replace(r.Get("file.recover") with { DynamicMenu = () => shell.RecoverableCopies.Select(p => (p, (Action)(() => shell.RecoverCopy(p)))).ToList() });
        Ready(r, "file.save", RibbonTab.File, "project", "save", shell.SaveProject, gesture: "Ctrl+S", quick: true);
        Ready(r, "file.saveAs", RibbonTab.File, "project", "saveAs", shell.SaveProjectAs, gesture: "Ctrl+Shift+S");
        Ready(r, "file.openExample", RibbonTab.File, "project", "example", shell.OpenExample);
        r.Replace(r.Get("file.openExample") with { DynamicMenu = () => shell.ExampleFiles.Select(e => (e.Label, (Action)(() => shell.OpenExampleFile(e.File)))).ToList() });
        // Fora da faixa (João, 20/12): Desfazer e Refazer ficam no acesso rápido e em Ctrl+Z/Ctrl+Y; Recursos futuros, na busca.
        Ready(r, "edit.undo", RibbonTab.File, "history", "undo", shell.Undo, gesture: "Ctrl+Z", quick: true, ribbon: false,
            canExecute: () => shell.CanUndo, detail: () => shell.UndoDetail);
        Ready(r, "edit.redo", RibbonTab.File, "history", "redo", shell.Redo, gesture: "Ctrl+Y", quick: true, ribbon: false,
            canExecute: () => shell.CanRedo, detail: () => shell.RedoDetail);
        Ready(r, "file.importIfc", RibbonTab.File, "exchange", "ifc", () => shell.ImportModel("ifc"));
        Ready(r, "file.importCsv", RibbonTab.File, "exchange", "import", () => shell.ImportModel("csv"));
        Ready(r, "file.exportIfc", RibbonTab.File, "exchange", "export", () => shell.ExportModel("ifc"));
        Ready(r, "file.exportIfcPhysical", RibbonTab.File, "exchange", "export", () => shell.ExportModel("ifc-fisico"));
        Ready(r, "file.exportCsv", RibbonTab.File, "exchange", "export", () => shell.ExportModel("csv"));
        Ready(r, "file.importDxf", RibbonTab.File, "exchange", "dxf", () => shell.ImportModel("dxf"));
        Ready(r, "file.exportDxf", RibbonTab.File, "exchange", "export", () => shell.ExportModel("dxf"));
        Ready(r, "file.importRevit", RibbonTab.File, "exchange", "import", () => shell.ImportModel(RevitPackage.Extension));
        Ready(r, "file.updateRevit", RibbonTab.File, "exchange", "import", shell.UpdateFromRevit);
        Ready(r, "file.exportRevit", RibbonTab.File, "exchange", "export", () => shell.ExportModel(RevitPackage.Extension));
        Ready(r, "report.memorial", RibbonTab.File, "report", "report", shell.OpenMemorial);
        Ready(r, "report.quantities", RibbonTab.File, "report", "table", shell.OpenQuantities);
        Ready(r, "app.theme", RibbonTab.File, "preferences", "theme", shell.ToggleTheme);
        Ready(r, "app.language", RibbonTab.File, "preferences", "globe", shell.ToggleLanguage);
        Ready(r, "app.futureFeatures", RibbonTab.File, "preferences", "eye", shell.ToggleFutureFeatures, ribbon: false);
        Ready(r, "app.openGl", RibbonTab.File, "preferences", "cube", shell.ToggleOpenGl, detail: () => shell.OpenGlDetail);
    }
}
