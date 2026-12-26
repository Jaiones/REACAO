using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Reacao.App.Localization;
using Reacao.App.Settings;
using Reacao.App.ViewModels;
using Reacao.App.ViewModels.Panes;
using Reacao.App.Views;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Results;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.App.Tests;

/// <summary>
/// Uso prolongado na janela de verdade: centenas de edições, desfazer e refazer, telas abertas, calcular e cancelar, em
/// ordem sorteada. O arquivo, o desfazer, o resultado e a memória têm de sair como numa sessão curta. Com
/// REACAO_SESSAO=semente:passos:exemplo roda outro sorteio, mais longo.
/// </summary>
public sealed class LongSessionTests
{
    // Telas e ferramentas que não pedem arquivo, outro programa nem cálculo demorado.
    private static readonly string[] Commands =
    [
        "loads.nodal", "loads.member", "loads.surface", "loads.manager", "loads.cases", "loads.combinations", "loads.wind",
        "criteria.project", "criteria.actions", "criteria.check", "criteria.analysis", "criteria.library", "criteria.steel",
        "model.generators", "model.layers", "model.node", "model.member", "model.support", "model.slab", "loads.panel", "model.stories", "model.section",
        "model.releases", "select.tool", "select.all", "select.invert", "select.similar", "select.clear", "model.joinPiece", "model.splitPiece",
        "edit.move", "edit.copy", "edit.mirror", "edit.array", "edit.measure", "model.groupMembers", "model.ungroupMembers", "model.material",
        "analysis.verify", "analysis.review", "analysis.steps", "model.connections", "model.foundations", "model.levels", "model.grid",
        "view.3d", "view.plan", "view.elevation", "view.split", "view.tables", "view.zoomFit", "results.deformed", "results.reactions",
        "results.diagrams", "results.stresses", "results.tables", "results.extremes", "results.summary", "design.steel", "report.quantities",
    ];

    [AvaloniaFact]
    public void Hundreds_of_edits_undos_panes_and_cancelled_runs_leave_file_results_and_memory_right()
    {
        var setup = (Environment.GetEnvironmentVariable("REACAO_SESSAO") ?? "26:120:galpao-20x18").Split(':');
        var (random, steps, model) = (new Random(int.Parse(setup[0])), int.Parse(setup[1]), setup[2]);
        var dir = Directory.CreateTempSubdirectory("reacao-sessao-").FullName;
        var vm = new MainWindowViewModel(Localizer.Instance, new UserSettingsStore(Path.Combine(dir, "settings.json")), (App)Application.Current!);
        var dialogs = new FakeDialogs();
        var window = new MainWindow { DataContext = vm, Width = 1600, Height = 940 };
        window.Show();
        (vm.Dialogs, vm.Files) = (dialogs, dialogs);
        var last = "";
        try
        {
            vm.Session.OpenJson(File.Exists(model) ? File.ReadAllText(model) : Examples.Read(model + ".reacao"));
            Render(window);
            var history = vm.Session.History;
            var start = Json(vm);
            var known = new Dictionary<long, string> { [history.Version] = start };
            var seen = new List<WeakReference>(); // cada documento e cada cálculo da sessão
            var compared = 0;
            for (var i = 0; i < steps; i++)
            {
                var clock = System.Diagnostics.Stopwatch.StartNew();
                last = $"passo {i}: " + Act(vm, random, window);
                if (clock.Elapsed.TotalSeconds > 5)
                    TestContext.Current.TestOutputHelper!.WriteLine($"{last}: {clock.Elapsed.TotalSeconds:0} s");
                Watch(vm, seen);
                // A versão identifica o documento: voltar a ela pelo desfazer traz o mesmo arquivo.
                var json = Json(vm);
                if (known.TryGetValue(history.Version, out var before))
                    Assert.True(before == json, last + ": a versão voltou com outro conteúdo");
                known[history.Version] = json;
                if (vm.IsRunning)
                    Assert.Fail(last + ": o cálculo não terminou");
                if (i % 40 == 39)
                {
                    Pump(window, vm.RunAnalysisAsync());
                    // Edição sorteada deixa muita peça solta: desfaz até a estrutura voltar a calcular.
                    for (var back = 0; back < 40 && !Calculated(vm) && history.Undo(); back++)
                        Pump(window, vm.RunAnalysisAsync());
                    SameAsFresh(vm, last, ref compared);
                    Watch(vm, seen);
                    known[history.Version] = Json(vm);
                }
            }

            Assert.Empty(dialogs.Errors);
            Assert.True(compared > 0, "nenhum cálculo com resultado para comparar");

            last = "salvar e abrir";
            var path = Path.Combine(dir, "sessao.reacao");
            vm.Session.Save(path);
            Assert.False(vm.Session.IsDirty);
            var reopened = new Reacao.Editor.Session.DocumentSession();
            reopened.Open(path);
            Assert.Equal(Json(vm), ModelFile.ToJson(reopened.BuildModel()));

            last = "desfazer e refazer tudo";
            var final = Json(vm);
            var end = history.Version;
            while (history.Undo())
                Assert.Equal(known[history.Version], Json(vm));
            Assert.True(start == Json(vm), $"desfazer tudo parou na versão {history.Version}, transação aberta: {history.InTransaction}, ferramenta {vm.Interaction.Tool}");
            while (history.Version != end)
                Assert.True(history.Redo());

            Render(window);
            Assert.Equal(final, Json(vm));

            // Fechar as telas e começar outro projeto: o que a sessão ocupou (passos do desfazer, resultados) sai da memória.
            last = "projeto novo";
            ClosePanes(vm);
            var versions = history.Version;
            dialogs.Answers.Enqueue(Reacao.App.Services.SaveChoice.Discard);
            known.Clear();
            Pump(window, vm.NewProjectAsync());
            var kept = Left(vm, seen);
            for (var i = 0; i < 100 && kept.Count > 0; i++) // uma tela fechada no meio da conta só a solta quando termina
            {
                Thread.Sleep(100);
                Render(window);
                kept = Left(vm, seen);
            }

            TestContext.Current.TestOutputHelper!.WriteLine($"{compared} cálculos comparados; {versions} versões");
            Assert.True(kept.Count == 0, $"presos na memória depois de começar um projeto novo: {string.Join(", ", kept)}");
        }
        catch (Exception e) when (e is not Xunit.Sdk.XunitException)
        {
            throw new InvalidOperationException(last, e);
        }
        finally
        {
            TestContext.Current.TestOutputHelper!.WriteLine(last);
            vm.CancelAnalysis();
            window.DataContext = null;
            // A janela de Ligações e a de Fundações são uma só no processo: aberta, ficaria para o teste seguinte.
            foreach (var module in window.OwnedWindows.ToList())
                module.Close();
            Directory.Delete(dir, recursive: true);
        }
    }

    private static string Act(MainWindowViewModel vm, Random random, MainWindow window)
    {
        var d = vm.Session.Document;
        int Member() => d.Members.Keys.ElementAt(random.Next(d.Members.Count));
        int Node() => d.Nodes.Keys.ElementAt(random.Next(d.Nodes.Count));
        double Step() => random.Next(-4, 5) * 0.25;
        string Edit(EditCommand edit)
        {
            vm.Session.History.Execute(edit);
            return edit.NameKey;
        }

        string Done(string name)
        {
            Render(window);
            return name;
        }

        if (d.Members.Count < 20)
        {
            vm.Session.History.Undo();
            return Done("poucas barras: desfazer");
        }

        switch (random.Next(22))
        {
            case 0 or 1:
                return Done(Edit(ModelEdits.MoveNodes([Node(), Node()], Step(), Step(), Step())));
            case 2:
                var (a, b) = (d.Nodes[Node()], d.Nodes[Node()]);
                var like = d.Members[Member()];
                return Done(Edit(DrawEdits.AddMember(new Vec3(a.X, a.Y, a.Z), new Vec3(b.X, b.Y, b.Z), like.Section, like.Material)));
            case 3:
                return Done(Edit(ModelEdits.DeleteMembers([Member()])));
            case 4:
                return Done(Edit(PropertyEdits.SetMembers([Member(), Member()], new MemberChanges { Section = d.Members[Member()].Section })));
            case 5:
                return Done(Edit(DrawEdits.AddMemberLoads(d.LoadCases[random.Next(d.LoadCases.Count)].Key, [Member()], LoadDirection.GlobalZ, -random.Next(1, 9))));
            case 6:
                return Done(Edit(DrawEdits.AddNodalLoads(d.LoadCases[random.Next(d.LoadCases.Count)].Key, [Node()], random.Next(5), 0, -random.Next(9))));
            case 7:
                return Done(Edit(DrawEdits.Copy(SelectionSet.Of(members: [Member(), Member()]), new Vec3(0, 0, 1 + random.Next(3)))));
            case 8:
                return Done(Edit(DrawEdits.SetSupports([Node()], (SupportType)random.Next(3))));
            case 9 or 10 or 11:
                var n = random.Next(1, 8);
                for (var i = 0; i < n; i++)
                    vm.Registry.Run("edit.undo");
                return Done($"desfazer {n}");
            case 12:
                n = random.Next(1, 8);
                for (var i = 0; i < n; i++)
                    vm.Registry.Run("edit.redo");
                return Done($"refazer {n}");
            case 13:
                vm.Interaction.Selection = SelectionSet.Of(members: [Member(), Member()], nodes: [Node()]);
                if (random.Next(3) == 0)
                    vm.Registry.Run("edit.delete");
                return Done("selecionar ou apagar");
            case 14:
                // Calcular e cancelar em algum ponto do caminho.
                var run = vm.RunAnalysisAsync(secondOrder: random.Next(2) == 0);
                Thread.Sleep(random.Next(60));
                vm.CancelAnalysis();
                Pump(window, run);
                return "calcular e cancelar";
            case 15:
                vm.Dock.View3D.Orbit(random.Next(-50, 50), random.Next(-20, 20));
                return Done("girar");
            case 16:
                if (d.Plates.Count > 0)
                {
                    var plate = d.Plates.Values.ElementAt(random.Next(d.Plates.Count));
                    vm.Interaction.Selection = SelectionSet.Of(plates: [plate.Id]);
                    if (random.Next(2) == 0)
                        vm.Registry.Run("edit.delete");
                }
                else if (d.LoadPanels.Count > 0)
                {
                    var panel = d.LoadPanels.Keys.ElementAt(random.Next(d.LoadPanels.Count));
                    return Done(Edit(PanelEdits.SetLoad([panel], d.LoadCases[random.Next(d.LoadCases.Count)].Key, -random.Next(1, 5))));
                }

                return Done("laje");
            case 17:
                // Os botões que refazem muita coisa de uma vez.
                switch (random.Next(4))
                {
                    case 0:
                        vm.OpenWind();
                        vm.Wind!.GenerateCommand.Execute(null);
                        return Done("gerar vento");
                    case 1 when vm.HasResults:
                        vm.OpenFoundations();
                        vm.Foundations!.GenerateFootingsCommand.Execute(null);
                        return Done("gerar sapatas");
                    case 2 when vm.HasResults:
                        vm.OpenConnections();
                        Pump(window, vm.Connections!.GenerateCommand.ExecuteAsync(null));
                        return "gerar ligações";
                    default:
                        Pump(window, vm.RunAnalysisAsync(secondOrder: true));
                        return "P-Delta";
                }

            default:
                var id = Commands[random.Next(Commands.Length)];
                vm.Registry.Run(id);
                Pump(window, vm.LastOperation);
                return id;
        }
    }

    /// <summary>O resultado desta sessão é o do arquivo aberto e calculado do zero.</summary>
    private static void SameAsFresh(MainWindowViewModel vm, string last, ref int compared)
    {
        var fresh = AnalysisRunner.Run(ModelBridge.FromModel(ModelFile.FromJson(Json(vm))), 1, secondOrder: vm.Session.Document.Analysis.PDelta.Enabled);
        var here = vm.LastResults;
        Assert.True(here.HasResults == fresh.HasResults, $"{last}: na sessão {here.HasResults} ({vm.Message}), do zero {fresh.HasResults}");
        if (!fresh.HasResults)
            return;
        Assert.Equal(fresh.States.Select(s => s.Name), here.States.Select(s => s.Name));
        compared++;
        foreach (var (a, b) in fresh.States.Zip(here.States).Where(x => x.First.State is not null))
        {
            foreach (var node in fresh.Model!.Nodes)
            {
                var (u, v) = (a.State!.Displacement(node.Id), b.State!.Displacement(node.Id));
                Assert.True(Math.Abs(u.Uz - v.Uz) + Math.Abs(u.Ux - v.Ux) + Math.Abs(u.Uy - v.Uy) <= 1e-9 + 1e-6 * (Math.Abs(u.Ux) + Math.Abs(u.Uy) + Math.Abs(u.Uz)),
                    $"{last}: {a.Name}, nó {node.Id}: {v} na sessão e {u} do zero");
            }
        }
    }

    private static IEnumerable<Dock.Model.Core.IDockable> Panes(Dock.Model.Core.IDockable? dockable) =>
        dockable is Dock.Model.Core.IDock dock ? (dock.VisibleDockables ?? []).ToList().SelectMany(Panes) : dockable is null ? [] : [dockable];

    // As plantas ficam para o projeto novo fechar. Fora do teste, para a pilha dele não segurar as telas.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ClosePanes(MainWindowViewModel vm)
    {
        foreach (var pane in Panes(vm.Dock.Views!.Owner).Where(p => p.CanClose && p is not ViewDocumentViewModel { Kind: ViewKind.Plan }).ToList())
            vm.Dock.CloseDockable(pane);
    }

    // Fora do teste pelo mesmo motivo: em Debug o método segura até o fim cada cálculo que leu.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool Calculated(MainWindowViewModel vm) => vm.HasResults && vm.LastResults.Version == vm.Session.History.Version;

    private static string Json(MainWindowViewModel vm) => ModelFile.ToJson(vm.Session.BuildModel());

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Watch(MainWindowViewModel vm, List<WeakReference> seen)
    {
        foreach (var item in new object[] { vm.Session.Document, vm.LastResults })
        {
            if (!seen.Any(w => ReferenceEquals(w.Target, item)))
                seen.Add(new(item));
        }
    }

    /// <summary>O que ainda está na memória sem ser do projeto aberto. Em bytes não dá: as áreas de trabalho do .NET pesam mais.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static List<string> Left(MainWindowViewModel vm, List<WeakReference> seen)
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        return [.. seen.Select((w, i) => (w.Target, i)).Where(x => x.Target is not null && x.Target != (object)vm.Session.Document && x.Target != (object)vm.LastResults)
            .Select(x => $"{x.Target!.GetType().Name} (o {x.i + 1}º dos {seen.Count} vistos)")];
    }

    private static void Pump(MainWindow window, Task task)
    {
        var limit = DateTime.UtcNow.AddSeconds(300);
        while (!task.IsCompleted && DateTime.UtcNow < limit)
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(2);
        }

        Assert.True(task.IsCompleted, "A tarefa não terminou em 5 min.");
        task.GetAwaiter().GetResult();
        Render(window);
    }

    private static void Render(MainWindow window)
    {
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        window.CaptureRenderedFrame()?.Dispose();
    }
}
