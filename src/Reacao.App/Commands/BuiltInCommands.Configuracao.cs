namespace Reacao.App.Commands;

// Comandos da aba Configuracao. Cada aba num arquivo, para frentes em paralelo não mexerem no mesmo trecho.
public static partial class BuiltInCommands
{
    private static void CriteriaTab(CommandRegistry r, IShellActions shell)
    {
        // Critérios
        Ready(r, "criteria.project", RibbonTab.Criteria, "projectData", "report", () => shell.OpenCriteria(ViewModels.Panes.CriteriaSection.General));
        Ready(r, "criteria.actions", RibbonTab.Criteria, "codes", "combination", () => shell.OpenCriteria(ViewModels.Panes.CriteriaSection.Actions));
        Ready(r, "criteria.equations", RibbonTab.Criteria, "codes", "equation", () => shell.OpenCriteria(ViewModels.Panes.CriteriaSection.Equations));
        Ready(r, "criteria.check", RibbonTab.Criteria, "codes", "verify", shell.CheckCriteria);
        Ready(r, "criteria.units", RibbonTab.Criteria, "config", "grid", () => shell.OpenCriteria(ViewModels.Panes.CriteriaSection.Units));
        Ready(r, "criteria.analysis", RibbonTab.Criteria, "config", "run", () => shell.OpenCriteria(ViewModels.Panes.CriteriaSection.Analysis));
        Ready(r, "criteria.library", RibbonTab.Criteria, "catalog", "beam", () => shell.OpenCriteria(ViewModels.Panes.CriteriaSection.Library));
        Ready(r, "criteria.concrete", RibbonTab.Criteria, "design", "verify", shell.OpenConcreteSettings);
        // Aço (com os formados a frio da NBR 14762 na mesma página), vento e sismo já existem: os botões levam às telas deles.
        Ready(r, "criteria.steel", RibbonTab.Criteria, "design", "verify", () => shell.OpenCriteria(ViewModels.Panes.CriteriaSection.Steel));
        Ready(r, "criteria.wind", RibbonTab.Criteria, "design", "wind", shell.OpenWind);
        Ready(r, "criteria.seismic", RibbonTab.Criteria, "design", "seismic", shell.OpenSeismic);
    }
}
