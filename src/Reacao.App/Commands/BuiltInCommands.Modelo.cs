namespace Reacao.App.Commands;

// Comandos da aba Modelo. Cada aba num arquivo, para frentes em paralelo não mexerem no mesmo trecho.
public static partial class BuiltInCommands
{
    private static void ModelTab(CommandRegistry r, IShellActions shell)
    {
        // Modelo: camadas primeiro, depois lançamento (barras e apoios, superfícies, atributos), seleção e edição e, por
        // último, o assistente (avaliações de 05/12 e 06/12; eixos e níveis foram para a aba Vista).
        // Geradores paramétricos (issue #121, ADR 0094): o pórtico plano já pronto; os outros na galeria com a versão.
        Ready(r, "model.generators", RibbonTab.Model, "organize", "generator", shell.OpenGenerators);
        Ready(r, "model.layers", RibbonTab.Model, "organize", "layers", shell.OpenLayers);
        // Máscara DWG é desenho de referência importado: fica em Arquivo, ao lado das importações (avaliação de 06/12).
        Ready(r, "model.underlay", RibbonTab.File, "exchange", "dwg", shell.OpenUnderlays);
        Ready(r, "model.node", RibbonTab.Model, "draw", "node", shell.NodeTool);
        Ready(r, "model.member", RibbonTab.Model, "draw", "beam", () => shell.StartTool(ViewModels.ToolMode.Member));
        Ready(r, "model.support", RibbonTab.Model, "draw", "support", () => shell.StartTool(ViewModels.ToolMode.Support));
        Ready(r, "model.slab", RibbonTab.Model, "surfaces", "slab", () => shell.StartTool(ViewModels.ToolMode.Plate));
        // O pano é um elemento do modelo (lançado ao lado da laje); as cargas dele ficam nas propriedades do pano.
        Ready(r, "loads.panel", RibbonTab.Model, "surfaces", "panel", () => shell.StartTool(ViewModels.ToolMode.LoadPanel));
        Ready(r, "model.wall", RibbonTab.Model, "surfaces", "wall", () => shell.StartTool(ViewModels.ToolMode.Wall));
        Ready(r, "model.stair", RibbonTab.Model, "surfaces", "stairStraight", () => shell.StartTool(ViewModels.ToolMode.Stair));
        Ready(r, "model.stories", RibbonTab.Model, "surfaces", "slab", shell.OpenStories, small: true);
        Ready(r, "model.opening", RibbonTab.Model, "surfaces", "slab", () => shell.StartTool(ViewModels.ToolMode.Opening), small: true);
        // Seção, liberações e tipo de barra ficam nas Propriedades da barra; aqui só pela busca e pelos atalhos (João, 20/12).
        Ready(r, "model.section", RibbonTab.Model, "attributes", "section", shell.AssignSection, canExecute: () => shell.HasMemberSelection, ribbon: false);
        Ready(r, "model.releases", RibbonTab.Model, "attributes", "release", shell.OpenReleases, canExecute: () => shell.HasMemberSelection, ribbon: false);
        r.Register(new AppCommand("model.memberDesign", RibbonTab.Model, "grp.attributes", "cmd.model.memberDesign", "beam", CommandStatus.Ready,
            CommandRegistry.CurrentVersion)
        {
            Execute = shell.OpenMemberDesign,
            TooltipKey = "tip.model.memberDesign",
            CanExecute = () => shell.HasMemberSelection,
            InRibbon = false,
            // A seta ▾ abre direto em cada aba da janela (avaliação de 05/12, item 10).
            Menu = new[] { ("check", "verify"), ("buckling", "tab.buckling"), ("lateral", "tab.lateral"), ("deflection", "tab.deflection"), ("placement", "section") }
                .Select((k, i) => new MenuEntry("cmd.model.memberDesign." + k.Item1, () => shell.OpenMemberDesignAt(i), k.Item2)).ToList(),
        });
        Ready(r, "select.tool", RibbonTab.Model, "selection", "cursor", shell.SelectTool);
        Ready(r, "select.all", RibbonTab.Model, "selection", "selectAll", shell.SelectAll, gesture: "Ctrl+A", small: true);
        Ready(r, "select.invert", RibbonTab.Model, "selection", "selectInvert", shell.InvertSelection, small: true);
        Ready(r, "select.similar", RibbonTab.Model, "selection", "selectSimilar", shell.SelectSameSection, small: true,
            canExecute: () => shell.HasMemberSelection);
        Ready(r, "select.clear", RibbonTab.Model, "selection", "selectClear", shell.Escape, gesture: "Escape", small: true);
        // Peça à mão (ADR 00197): barras alinhadas verificadas como uma só; a recusa explica o porquê.
        Ready(r, "model.joinPiece", RibbonTab.Model, "edit", "beam", shell.JoinPiece, small: true, canExecute: () => shell.HasMemberSelection);
        Ready(r, "model.numberPieces", RibbonTab.Model, "edit", "layers", shell.NumberPieces, small: true);
        Ready(r, "model.splitPiece", RibbonTab.Model, "edit", "split", shell.SplitPiece, small: true, canExecute: () => shell.HasPieceSelection);
        Ready(r, "model.alignBeams", RibbonTab.Model, "edit", "beam", shell.OpenAlignBeams, small: true);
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
        // Grupos de barras do usuário: mudar uma muda as outras (João, 20/12).
        Ready(r, "model.groupMembers", RibbonTab.Model, "edit", "layers", shell.GroupMembers, small: true, canExecute: () => shell.HasMemberSelection);
        Ready(r, "model.ungroupMembers", RibbonTab.Model, "edit", "selectClear", shell.UngroupMembers, small: true,
            canExecute: () => shell.HasGroupedMemberSelection);
        // Material e biblioteca (com os perfis do usuário) ficam na aba Configuração.
        Ready(r, "model.material", RibbonTab.Criteria, "catalog", "material", () => shell.OpenCriteria(ViewModels.Panes.CriteriaSection.Materials));
        Ready(r, "ai.assistant", RibbonTab.Model, "assistant", "assistant", shell.OpenProposals);
    }
}
