namespace Reacao.App.Commands;

/// <summary>
/// Ações da janela que os comandos prontos chamam. Mantém o catálogo de comandos sem dependência de tela.
/// Parcial: um recurso novo pode declarar as ações dele num arquivo próprio.
/// </summary>
public partial interface IShellActions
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

    /// <summary>Nova vista 3D só da seleção (ADR 0038).</summary>
    void OpenSelectionView();

    /// <summary>Máscaras DWG de lançamento (ADR 0038, revisão de 06/12).</summary>
    void OpenUnderlays();

    void OpenGenerators();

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

    /// <summary>Combinações com P-Delta (2ª ordem), pelo motor do Reação.</summary>
    void RunPDelta();

    /// <summary>Análise modal com as configurações do projeto; os modos entram nos resultados.</summary>
    void RunModal();

    /// <summary>Flambagem linear com as configurações do projeto; os modos entram nos resultados.</summary>
    void RunBuckling();

    void VerifyModel();
    bool CanRunAnalysis { get; }
    bool HasResults { get; }
    void ToggleDeformed();
    void ToggleReactions();
    void ToggleDiagrams();
    void ToggleProbe();
    void ShowExtremes();

    /// <summary>Grava os resultados dos casos e combinações numa planilha CSV.</summary>
    void ExportResults() { }

    /// <summary>Abre as tabelas de resultados do estado mostrado.</summary>
    void OpenResultTables() { }

    /// <summary>Abre o assistente de vento da NBR 6123 (5.1d).</summary>
    void OpenWind() { }

    /// <summary>Abre a redução de cargas variáveis nos pilares (NBR 6120, 6.12).</summary>
    void OpenLoadReduction() { }

    /// <summary>Verifica as barras pela norma e abre a lista com o aproveitamento.</summary>
    void OpenMemberChecks() { }

    /// <summary>Abre os critérios do projeto na seção pedida.</summary>
    void OpenCriteria(ViewModels.Panes.CriteriaSection section);

    /// <summary>Confere os critérios contra a norma; as observações vão para o painel Mensagens.</summary>
    void CheckCriteria();

    /// <summary>Abre o gerador de eixos e níveis.</summary>
    void OpenAxes();

    void OpenLevels();

    void OpenLayers();

    void OpenMemberDesign();

    /// <summary>Abre a janela Tipo de barra direto numa aba (0 verificação … 4 disposição).</summary>
    void OpenMemberDesignAt(int tab);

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

    /// <summary>Liberações das extremidades das barras selecionadas.</summary>
    void OpenReleases();

    /// <summary>Reaproveitar pavimento (copiar o andar e propagar mudanças).</summary>
    void OpenStories();

    /// <summary>Escolhe no catálogo a seção das barras selecionadas (um passo do desfazer).</summary>
    void AssignSection();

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
public static partial class BuiltInCommands
{
    public static CommandRegistry Create(IShellActions shell)
    {
        var r = new CommandRegistry();
        FileTab(r, shell);
        CriteriaTab(r, shell);
        ModelTab(r, shell);
        LoadsTab(r, shell);
        AnalysisTab(r, shell);
        ResultsTab(r, shell);
        ViewTab(r, shell);
        Shortcuts(r);

        return r;
    }

    private static void Ready(CommandRegistry r, string id, RibbonTab tab, string group, string icon, Action action,
        string? gesture = null, bool quick = false, Func<bool>? canExecute = null, Func<string?>? detail = null, bool small = false,
        bool ribbon = true) =>
        r.Register(new AppCommand(id, tab, "grp." + group, "cmd." + id, icon, CommandStatus.Ready, CommandRegistry.CurrentVersion)
        {
            Size = small ? CommandSize.Small : CommandSize.Large,
            Execute = action,
            TooltipKey = "tip." + id,
            Gesture = gesture,
            InQuickAccess = quick,
            CanExecute = canExecute,
            Detail = detail,
            InRibbon = ribbon,
        });

    private static void ViewOnly(CommandRegistry r, string id, string icon, Action action) =>
        r.Register(new AppCommand(id, RibbonTab.View, "grp.views", "cmd." + id, icon, CommandStatus.Ready, CommandRegistry.CurrentVersion)
        {
            Execute = action,
            TooltipKey = "tip." + id,
            InRibbon = false,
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
