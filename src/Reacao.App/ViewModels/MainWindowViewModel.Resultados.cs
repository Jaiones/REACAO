using Reacao.App.ViewModels.Panes;
using Reacao.Editor.Results;

namespace Reacao.App.ViewModels;

// Ações da aba Resultados que não são de exibição (exportar). Arquivo próprio da frente de resultados.
public sealed partial class MainWindowViewModel
{
    public void ExportResults() => Track(ExportResultsAsync());

    /// <summary>Tabelas de resultados (documento criado ao abrir; acompanha a troca de estado).</summary>
    public ResultTablesViewModel? ResultTables { get; private set; }

    public void OpenResultTables()
    {
        if (!HasResults)
            return;
        // Fechado pelo usuário, o documento sai do grupo: recria em vez de reabrir um que o Dock já descartou.
        if (ResultTables?.Owner is not Dock.Model.Core.IDock { VisibleDockables: { } open } || !open.Contains(ResultTables))
        {
            if (ResultTables is null)
                ResultsView.PropertyChanged += (_, e) =>
                {
                    if (e.PropertyName == nameof(ResultsDisplay.SelectedState))
                        RefreshResultTables();
                };
            ResultTables = new ResultTablesViewModel(_l);
        }

        RefreshResultTables();
        Dock.AddDocument(ResultTables);
    }

    /// <summary>Redução de cargas da NBR 6120 (documento criado ao abrir; refeito a cada cálculo aberto).</summary>
    public LoadReductionViewModel? LoadReduction { get; private set; }

    public void OpenLoadReduction()
    {
        if (!HasResults)
            return;
        if (LoadReduction?.Owner is not Dock.Model.Core.IDock { VisibleDockables: { } open } || !open.Contains(LoadReduction))
            LoadReduction = new LoadReductionViewModel(_l) { Document = () => Session.Document, Run = e => Session.History.Execute(e) };
        LoadReduction.Show(ResultsView.Set);
        ShowsResultsOf(LoadReduction, ResultsView.Set);
        Dock.AddDocument(LoadReduction);
    }

    /// <summary>Verificações por barra (4.1b): documento criado ao abrir; cada abertura verifica de novo.</summary>
    public MemberChecksViewModel? MemberChecks { get; private set; }

    public void OpenMemberChecks() => Track(OpenMemberChecksAsync());

    public Task OpenMemberChecksAsync() => OpenChecksAsync(MemberChecks, () => MemberChecks = new MemberChecksViewModel(_l));

    /// <summary>Verificações das barras de concreto (NBR 6118), separadas das do aço.</summary>
    public MemberChecksViewModel? ConcreteChecks { get; private set; }

    public void OpenConcreteChecks() => Track(OpenConcreteChecksAsync());

    public Task OpenConcreteChecksAsync() => OpenChecksAsync(ConcreteChecks, () => ConcreteChecks = MemberChecksViewModel.Concrete(_l));

    private async Task OpenChecksAsync(MemberChecksViewModel? current, Func<MemberChecksViewModel> create)
    {
        if (!HasResults)
            return;
        if (LoadLibrary is { } loads)
            loads.Paint = false; // as cores passam a ser as da verificação
        var checks = current;
        if (checks?.Owner is not Dock.Model.Core.IDock { VisibleDockables: { } open } || !open.Contains(checks))
        {
            checks = create();
            checks.Work = this;
            checks.SelectMember = id =>
            {
                Interaction.Tool = ToolMode.Select;
                Interaction.Selection = Reacao.Editor.Editing.SelectionSet.Of(members: [id]);
            };
            checks.OpenSheet = id => Track(OpenMemberSheetAsync(id));
            if (checks.IsConcrete)
                checks.OpenElement = OpenConcreteElement;
            else if (!checks.IsTimber)
                checks.SwapProfile = SwapProfileAsync;
            checks.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(MemberChecksViewModel.Colors) && !IsOutdated(checks))
                {
                    Display.MemberColorOverride = checks.Colors;
                    Display.PlateColorOverride = checks.Colors is null ? null : checks.PlateColors;
                    Display.MemberHoverNotes = checks.Colors is null ? null : checks.HoverNotes;
                    ResultsView.DesignView = checks.Colors is not null;
                }
            };
            // Clicar a barra no desenho mostra a verificação dela embaixo.
            System.ComponentModel.PropertyChangedEventHandler select = (_, e) =>
            {
                if (e.PropertyName == nameof(InteractionState.Selection) && Interaction.Selection.Members.Count == 1)
                    checks.ShowMember(Interaction.Selection.Members.First());
            };
            Interaction.PropertyChanged += select;
            // Fechar a faixa devolve as cores e os resultados normais.
            WhenClosed(checks, () =>
            {
                Interaction.PropertyChanged -= select;
                checks.Abandon();
                checks.ClearColorsCommand.Execute(null);
            });
        }

        // Faixa embaixo, na frente das mensagens, e o 3D só com o dimensionamento (sem deformada, diagramas nem a barra
        // de resultados) colorido pelo aproveitamento.
        ResultsView.ShowDeformed = false;
        ResultsView.DesignView = true;
        Dock.ActivateView(Dock.View3D);
        Dock.AddBottom(checks);
        var set = ResultsView.Set;
        ShowsResultsOf(checks, set);
        await checks.RunAsync(set, MemorialModel());
        // Pendências iguais juntas na faixa de mensagens: clicar seleciona todas as peças do motivo.
        ShowPendingGroups(Reacao.Codes.Memorial.PendingGroups.Of(checks.Rows.Select(r =>
            new Reacao.Codes.Memorial.ApostilaElement($"Barra {r.Member}", null, r.Result.Checks, r.Result.Notes) { Member = r.Member })));
    }

    private void RefreshResultTables()
    {
        if (ResultTables is null)
            return;
        ResultTables.Show(ResultsView.Scene, ResultsView.Current, ResultsView.SelectedState?.Label ?? "", Units);
        ShowsResultsOf(ResultTables, ResultsView.Set);
    }

    /// <summary>Pergunta onde gravar e grava o CSV dos resultados (casos e combinações) do último cálculo.</summary>
    public async Task ExportResultsAsync()
    {
        if (!HasResults)
            return;
        var path = await Files.PickCsvSaveAsync((Session.FileName ?? ExampleName ?? _l["title.untitled"]) + "-resultados");
        if (path is null)
            return;
        try
        {
            // Direto no arquivo: com mil combinações o texto passa de 1 GB e não cabe numa string.
            var (scene, set, units) = (ResultsView.Scene, ResultsView.Set, Units);
            await Task.Run(() =>
            {
                using var writer = new StreamWriter(path, false, new System.Text.UTF8Encoding(true));
                ResultsCsv.Write(writer, scene, set, units);
            });
            Message = _l.Format("results.export.done", path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            await Dialogs.ShowErrorAsync(_l["dialog.saveError.title"], e.Message);
        }
    }
}
