using Avalonia.Headless.XUnit;
using Reacao.App.ViewModels;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Xunit;

namespace Reacao.App.Tests;

// O que acontece quando o usuário não espera: cancela, edita, fecha a tela ou troca de projeto com o cálculo, a verificação
// ou o memorial no meio. Nenhum número do que ficou para trás pode aparecer como atual.
public sealed class InterruptedWorkTests : IDisposable
{
    private readonly Shell _s = new();
    private readonly FakeDialogs _d = new();

    public InterruptedWorkTests() => (_s.Vm.Dialogs, _s.Vm.Files) = (_d, _d);

    public void Dispose() => _s.Dispose();

    private MainWindowViewModel Vm => _s.Vm;

    private void MoveOneMember(double dx = 0.1) =>
        Vm.Session.History.Execute(DrawEdits.Move(SelectionSet.Of(members: [Vm.Session.Document.Members.Keys.First()]), new(dx, 0, 0)));

    [AvaloniaFact]
    public async Task Cancelled_analysis_leaves_no_results_and_the_next_one_uses_the_edited_model()
    {
        await Vm.OpenExampleAsync(MainWindowViewModel.FullExample);
        var run = Vm.RunAnalysisAsync();
        Vm.CancelAnalysis();
        MoveOneMember();
        await run;
        Assert.False(Vm.HasResults);
        Assert.Equal(_s.L["status.analysis.cancelled"], Vm.StatusBar.Analysis);

        await Vm.RunAnalysisAsync();
        Assert.Equal(ResultsState.Available, Vm.Results);
        var start = Vm.Session.Document.Members.Values.First().Start.Id;
        Assert.Equal(Vm.Session.Document.Nodes[start].X, Vm.LastResults.Plumb!.Nodes.First(n => n.Id == start).X, 6);
    }

    [AvaloniaFact]
    public async Task Editing_during_the_analysis_shows_its_results_as_outdated()
    {
        await Vm.OpenExampleAsync();
        var run = Vm.RunAnalysisAsync();
        MoveOneMember();
        await run;
        Assert.Equal(ResultsState.Outdated, Vm.Results);
        Assert.False(Vm.HasResults);
        Vm.Undo();
        Assert.Equal(ResultsState.Available, Vm.Results);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Another_project_during_the_analysis_does_not_receive_its_results(bool modal)
    {
        await Vm.OpenExampleAsync();
        var run = modal ? Vm.RunModeAnalysisAsync(Reacao.Editor.Results.ResultKind.Mode) : Vm.RunAnalysisAsync();
        await Vm.NewProjectAsync();
        await run;
        Assert.Equal(ResultsState.None, Vm.Results);
        Assert.False(Vm.LastResults.HasResults);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Checks_left_behind_do_not_paint_the_view(bool another)
    {
        await Vm.OpenExampleAsync();
        Vm.RunAnalysisNow();
        var checks = Vm.OpenMemberChecksAsync();
        if (another)
            await Vm.NewProjectAsync();
        else
            Vm.Dock.CloseDockable(Vm.MemberChecks!);
        await checks;
        Assert.Null(Vm.Display.MemberColorOverride);
        Assert.Null(Vm.Display.MemberHoverNotes);
    }

    [AvaloniaFact]
    public async Task Checking_again_before_the_first_ends_keeps_only_the_last()
    {
        await Vm.OpenExampleAsync();
        Vm.RunAnalysisNow();
        var first = Vm.OpenMemberChecksAsync();
        MoveOneMember();
        Vm.RunAnalysisNow();
        var last = Vm.OpenMemberChecksAsync();
        await Task.WhenAll(first, last);
        var checks = Vm.MemberChecks!;
        Assert.Same(Vm.LastResults, checks.Set);
        Assert.False(checks.IsBusy);
        Assert.Equal(checks.Rows.Select(r => r.Member).Distinct().Count(), checks.Rows.Count);

        var alone = Reacao.App.ViewModels.Panes.MemberChecksViewModel.ColorOf; // a verificação sozinha dá os mesmos números
        var expected = checks.Rows.ToDictionary(r => r.Member, r => (r.Utilization, alone(r.Result)));
        await Vm.OpenMemberChecksAsync();
        Assert.Equal(expected, checks.Rows.ToDictionary(r => r.Member, r => (r.Utilization, alone(r.Result))));
    }

    [AvaloniaTheory]
    [InlineData("edit")]
    [InlineData("close")]
    [InlineData("new")]
    public async Task Memorial_left_behind_is_not_saved(string interruption)
    {
        await Vm.OpenExampleAsync();
        Vm.RunAnalysisNow();
        Vm.OpenMemorial();
        var memorial = Vm.Memorial!;
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".html");
        _d.SavePaths.Enqueue(path);
        var made = memorial.GenerateCommand.ExecuteAsync(null);
        if (interruption == "edit")
            MoveOneMember();
        else if (interruption == "close")
            Vm.Dock.CloseDockable(memorial);
        else
            await Vm.NewProjectAsync();
        await made;
        Assert.False(File.Exists(path));
        Assert.Single(_d.SavePaths); // nem chegou a perguntar onde gravar
        if (interruption == "edit")
            Assert.Equal(_s.L["memorial.changed"], memorial.Message);
    }

    [AvaloniaFact]
    public async Task Dynamic_wind_reads_the_edited_model_and_does_not_save_an_old_case()
    {
        Vm.Session.OpenJson(DynamicWindScreenTests.Tower(10));
        Vm.OpenDynamicWind();
        var wind = Vm.DynamicWind!;
        wind.Width = "10";
        wind.Type = wind.Types.First(t => t.Value >= 0.01);
        var top = Vm.Session.Document.Nodes.Keys.Max();
        void Raise() => Vm.Session.History.Execute(ModelEdits.MoveNodes([top], 0, 0, 1));

        Raise(); // com a tela já aberta
        await wind.ComputeAsync();
        Assert.Equal("31", wind.Rows[^1].Z);

        Raise(); // depois de calcular
        wind.SaveCommand.Execute(null);
        Assert.Equal(_s.L["dynwind.error.changed"], wind.Error);
        Assert.Single(Vm.Session.Document.LoadCases);

        var compute = wind.ComputeAsync();
        Raise(); // durante a conta
        await compute;
        Assert.Equal(_s.L["dynwind.error.changed"], wind.Error);
        Assert.Empty(wind.Rows);
    }

    // 200 edições variadas, com cálculo no meio do caminho: cada passo volta ao documento exato, e o cálculo só vale nas
    // versões em que o modelo é o que foi calculado.
    [AvaloniaFact]
    public async Task Two_hundred_steps_back_and_forth_restore_each_document_and_its_results()
    {
        await Vm.OpenExampleAsync();
        var h = Vm.Session.History;
        h.MemoryTight = () => false; // com outras suítes ao lado a memória aperta e os passos antigos saem, por projeto
        var random = new Random(20261225);
        List<ModelDocument> docs = [h.Current];
        for (var tries = 0; docs.Count <= 200; tries++)
        {
            Assert.True(tries < 2000);
            var d = h.Current;
            var member = d.Members.Keys.ElementAt(random.Next(d.Members.Count));
            // Copiar, apagar e rotular deixam peças soltas: só depois do cálculo, que é no passo 100.
            var edit = (docs.Count % (docs.Count < 100 ? 5 : 8)) switch
            {
                0 => ModelEdits.MoveNodes([d.Nodes.Keys.ElementAt(random.Next(d.Nodes.Count))], 0.01 * random.Next(1, 9), 0, 0),
                1 => DrawEdits.AddMemberLoads(d.LoadCases[0].Key, [member], LoadDirection.GlobalZ, -random.Next(1, 9)),
                2 => ModelEdits.SetSection([member], d.Members.Values.ElementAt(random.Next(d.Members.Count)).Section),
                5 => DrawEdits.Copy(SelectionSet.Of(members: [member]), new(0, 0, 0.5)),
                6 => ModelEdits.DeleteMembers([member]),
                3 => PropertyEdits.AddLoadCase("Caso " + docs.Count, LoadNature.Variable),
                7 => ReleaseEdits.Set([member], [null, null, null, null, 0, 0], [null, null, null, null, null, null]),
                _ => CriteriaEdits.SetProject(d.Project with { Work = "Passo " + docs.Count }),
            };
            if (h.Execute(edit))
                docs.Add(h.Current);
            if (docs.Count == 101 && !Vm.LastResults.HasResults)
                Vm.RunAnalysisNow();
        }

        Assert.True(Vm.LastResults.HasResults, string.Join("\n", Vm.LastResults.Messages.Select(m => m.Text)));
        static string Json(ModelDocument d) => ModelFile.ToJson(ModelBridge.ToModel(d));
        var calculated = Input(docs[100]);
        var json = docs.Select(Json).ToList();
        void At(int i)
        {
            Assert.Same(docs[i], h.Current);
            Assert.Equal(json[i], Json(h.Current));
            Assert.Equal(Input(docs[i]) == calculated ? ResultsState.Available : ResultsState.Outdated, Vm.Results);
            Assert.Equal(Vm.Results == ResultsState.Available, Vm.HasResults);
        }

        for (var i = 199; i >= 0; i--)
        {
            Vm.Undo();
            At(i);
        }

        Assert.False(h.CanUndo);
        Assert.False(Vm.Session.IsDirty);
        for (var i = 1; i <= 200; i++)
        {
            Vm.Redo();
            At(i);
        }

        Assert.False(h.CanRedo);

        // O nome do projeto não entra no cálculo; o resto das edições acima entra.
        static ModelDocument Input(ModelDocument d) => d with { Project = ModelDocument.Empty().Project };
    }
}
