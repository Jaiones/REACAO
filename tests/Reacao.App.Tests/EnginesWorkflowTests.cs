using Reacao.App.Services;
using Reacao.App.Settings;
using Reacao.App.ViewModels.Panes;
using Reacao.Core.Diagnostics;
using Reacao.Core.Model;
using Reacao.Editor.Results;
using Reacao.OpenSees;
using Xunit;

namespace Reacao.App.Tests;

/// <summary>
/// Dublê da ponte: "instala" sem pip e "roda" no próprio Reação com o nome do OpenSees (deslocamentos multiplicados por
/// <see cref="Factor"/> para simular desvios). Nada do OpenSees é chamado.
/// </summary>
internal sealed class FakeOpenSees : IOpenSeesService
{
    public static readonly OpenSeesInstallation Ready = new("python3", [], "3.12.3", "3.8.0.0", "3.8.0");

    public static readonly OpenSeesInstallation PythonOnly = new("python3", [], "3.12.3", null, null);

    public OpenSeesInstallation? Installation { get; set; } = Ready;

    public double Factor { get; set; } = 1.0;

    public bool Block { get; set; }

    public int Runs { get; private set; }

    public TermsAcceptance? Accepted { get; private set; }

    public Task<LocateResult> LocateAsync(string? pythonPath, CancellationToken cancellationToken = default) =>
        Task.FromResult(new LocateResult(Installation,
            Installation is { IsUsable: false } i ? [i.MissingDiagnostic()] : []));

    public Task<UpdateCheck> CheckForUpdateAsync(OpenSeesInstallation? installation, CancellationToken cancellationToken = default) =>
        Task.FromResult(new UpdateCheck(installation?.PackageVersion, "3.8.1.0", true, []));

    public Task<OpenSeesTerms> FetchTermsAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(OpenSeesLicense.Terms with { FullText = "Texto oficial (dublê)." });

    public Task<InstallResult> InstallOrUpdateAsync(OpenSeesInstallation python, TermsAcceptance acceptance, CancellationToken cancellationToken = default)
    {
        Accepted = acceptance;
        Installation = Ready;
        return Task.FromResult(new InstallResult(true, new LocateResult(Ready, []), null, []));
    }

    public Task<BridgeRun> RunAsync(StructuralModel model, IReadOnlyList<EngineAnalysis> analyses, OpenSeesInstallation installation,
        CancellationToken cancellationToken = default)
    {
        Runs++;
        var engine = installation.Engine;
        if (Block)
        {
            var blocking = new[]
            {
                BridgeDiagnostics.Create(BridgeDiagnostics.ModeBlocked, ("quantidade", 1)),
                BridgeDiagnostics.Create(BridgeDiagnostics.NoEquivalent, ("recurso", "barra só de tração"), ("motivo", "sem equivalente exato"),
                    EntityRef.Member(model.Members.First().Id)),
            };
            return Task.FromResult(new BridgeRun(new ExportResult(null, blocking, [], analyses), null, EngineResults.Failed(engine, blocking)));
        }

        var own = ReacaoEngine.Run(model, analyses);
        var statics = own.Statics.Select(s => s with
        {
            Displacements = s.Displacements.ToDictionary(kv => kv.Key, kv => kv.Value with { Uz = kv.Value.Uz * Factor }),
        }).ToArray();
        return Task.FromResult(new BridgeRun(new ExportResult("# script", [], [], analyses), null, own with { Engine = engine, Statics = statics }));
    }
}

public sealed class EnginesWorkflowTests : IDisposable
{
    private readonly Shell _s = new();
    private readonly FakeOpenSees _fake = new();

    public EnginesWorkflowTests() => _s.Vm.OpenSees = _fake;

    public void Dispose() => _s.Dispose();

    private EnginesViewModel E => _s.Vm.Engines;

    private void Use(AnalysisEngine mode) => E.Selected = E.Choices.Single(c => c.Mode == mode);

    [Fact]
    public void Engine_command_opens_the_selector_and_the_choice_is_kept_in_the_preferences()
    {
        Assert.Equal(Reacao.App.Commands.CommandStatus.Ready, _s.Vm.Registry.Get("analysis.engine").Status);
        Assert.False(_s.Vm.Registry.Get("analysis.comparison").IsEnabled);
        _s.Vm.Registry.Run("analysis.engine");
        Assert.Contains(E, _s.Vm.Dock.Views!.VisibleDockables!);
        Assert.Equal(["Reação", "OpenSees", "Comparação"], E.Choices.Select(c => c.Label));
        Assert.Equal(AnalysisEngine.Reacao, E.Mode);
        Assert.Equal("Motor: Reação", _s.Vm.EngineLabel);

        Use(AnalysisEngine.Comparison);
        E.Python = "/opt/py/bin/python3";
        var saved = _s.Store.Load();
        Assert.Equal(AnalysisEngine.Comparison, saved.Engine);
        Assert.Equal("/opt/py/bin/python3", saved.OpenSeesPython);
        Assert.Equal("Motor: Comparação", _s.Vm.EngineLabel);
    }

    [Fact]
    public async Task OpenSees_mode_shows_its_results_in_the_views_with_the_engine_name()
    {
        await _s.Vm.OpenExampleAsync();
        Use(AnalysisEngine.OpenSees);
        await _s.Vm.RunAnalysisAsync();

        Assert.Equal(1, _fake.Runs);
        Assert.Equal(EngineInfo.OpenSeesName, _s.Vm.LastResults.Engine.Name);
        Assert.Equal(7, _s.Vm.LastResults.States.Count);
        Assert.Equal("7 estados calculados (OpenSees 3.8.0)", _s.Vm.StatusBar.Analysis);
        Assert.NotEmpty(_s.Vm.ResultsView.Overlay!.Deformed);
        Assert.Equal("Pronto: OpenSees 3.8.0.", E.Status);
    }

    [Fact]
    public async Task Missing_opensees_does_not_run_and_opens_the_engines_document()
    {
        _fake.Installation = FakeOpenSees.PythonOnly;
        await _s.Vm.OpenExampleAsync();
        Use(AnalysisEngine.OpenSees);
        await _s.Vm.RunAnalysisAsync();

        Assert.Equal(0, _fake.Runs);
        Assert.False(_s.Vm.LastResults.HasResults);
        Assert.Contains(E, _s.Vm.Dock.Views!.VisibleDockables!);
        Assert.Equal("Python encontrado, sem o OpenSeesPy.", E.Status);
        Assert.Contains("OpenSees não está pronto", _s.Vm.Message);
        Assert.Contains(E.Notes, n => n.Contains("OpenSeesPy", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Comparison_opens_the_report_and_tolerance_changes_without_running_again()
    {
        _fake.Factor = 1.01;
        await _s.Vm.OpenExampleAsync();
        Use(AnalysisEngine.Comparison);
        await _s.Vm.RunAnalysisAsync();

        var c = _s.Vm.Comparison!;
        Assert.Contains(c, _s.Vm.Dock.Views!.VisibleDockables!);
        Assert.True(_s.Vm.Registry.Get("analysis.comparison").IsEnabled);
        Assert.Equal(EngineInfo.ReacaoName, _s.Vm.LastResults.Engine.Name); // as vistas mostram a referência
        Assert.StartsWith("Reação ", c.Reference, StringComparison.Ordinal);
        Assert.StartsWith("OpenSees 3.8.0", c.Other, StringComparison.Ordinal);
        Assert.False(c.Agrees);
        Assert.Contains("fora da tolerância", c.Verdict);
        Assert.Contains(c.Summaries, s => s.Quantity == "Deslocamentos" && s.OutOfTolerance > 0);
        Assert.Contains(c.Comparison!.Messages, m => m.Code == BridgeDiagnostics.OutOfTolerance);
        Assert.Contains(_s.Vm.Dock.Messages!.Rows, m => m.IsWarning && m.Text.Contains("fora da tolerância", StringComparison.Ordinal));

        // Clique num desvio seleciona o nó.
        var row = c.Deviations.First(d => d.Entity is { Kind: EntityKind.Node });
        c.SelectedDeviation = row;
        Assert.Contains(row.Entity!.Value.Number, _s.Vm.Interaction.Selection.Nodes);
        Assert.StartsWith("nó ", row.Location, StringComparison.Ordinal);

        // Tolerância maior para os deslocamentos: concorda, sem rodar de novo.
        c.Tolerances.Single(t => t.Quantity == ComparedQuantity.Translation).Text = "0,02";
        Assert.True(c.ApplyTolerance());
        Assert.True(c.Agrees);
        Assert.Equal(1, _fake.Runs);
        Assert.DoesNotContain(_s.Vm.Dock.Messages!.Rows, m => m.Text.Contains("fora da tolerância", StringComparison.Ordinal));

        c.DefaultTolerance = "abc";
        Assert.False(c.ApplyTolerance());
        Assert.NotEmpty(c.ToleranceError);
    }

    [Fact]
    public async Task Blocked_comparison_lists_what_has_no_equivalent()
    {
        _fake.Block = true;
        await _s.Vm.OpenExampleAsync();
        Use(AnalysisEngine.Comparison);
        await _s.Vm.RunAnalysisAsync();

        var c = _s.Vm.Comparison!;
        Assert.True(c.IsBlocked);
        Assert.True(_s.Vm.LastResults.HasResults);
        var row = c.Blocking.Single(b => b.Entities.Count > 0);
        Assert.Contains("barra só de tração", row.Text);
        c.SelectBlockingCommand.Execute(row);
        Assert.Equal([row.Entities[0].Number], _s.Vm.Interaction.Selection.Members);
        Assert.Contains(_s.Vm.Dock.Messages!.Rows, m => m.IsError && m.Text.StartsWith("Sem equivalente no OpenSees", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Install_only_after_the_terms_are_shown_and_accepted()
    {
        _fake.Installation = FakeOpenSees.PythonOnly;
        await E.LocateAsync();
        Assert.False(E.IsUsable);

        await E.CheckUpdateAsync();
        Assert.Contains("3.8.1.0", E.Update);

        await E.ShowTermsAsync();
        Assert.True(E.TermsVisible);
        Assert.Equal(OpenSeesLicense.Terms.SummaryPtBr, E.TermsSummary);
        Assert.Equal("Texto oficial (dublê).", E.TermsText);
        Assert.Equal(OpenSeesLicense.Url, E.TermsUrl);
        E.DeclineTerms();
        Assert.False(E.TermsVisible);
        Assert.Null(_fake.Accepted);

        await E.ShowTermsAsync();
        await E.AcceptAndInstallAsync();
        Assert.NotNull(_fake.Accepted);
        Assert.Equal("Texto oficial (dublê).", _fake.Accepted!.Terms.FullText);
        Assert.True(E.IsUsable);
        Assert.Equal("Pronto: OpenSees 3.8.0.", E.Status);
        Assert.Equal("OpenSeesPy instalado ou atualizado.", E.Notes[0]);
    }

    [Fact]
    public void Settings_file_keeps_the_engine_as_text()
    {
        Use(AnalysisEngine.OpenSees);
        Assert.Contains("\"OpenSees\"", File.ReadAllText(_s.Store.Path));
        Assert.Equal(AnalysisEngine.OpenSees, new UserSettingsStore(_s.Store.Path).Load().Engine);
    }
}
