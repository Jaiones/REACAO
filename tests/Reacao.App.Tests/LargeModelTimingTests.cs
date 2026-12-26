using System.Diagnostics;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Reacao.App.Localization;
using Reacao.App.Settings;
using Reacao.App.ViewModels;
using Reacao.App.Views;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Xunit;

namespace Reacao.App.Tests;

/// <summary>
/// Tempos da modelagem num modelo grande (pedido do João, 22/12: eficiência): prédio de 16 × 16 pilares e 8 pavimentos,
/// 2 304 nós e 5 888 barras, com a janela de verdade (vista, Propriedades e desfazer).
/// </summary>
public sealed class LargeModelTimingTests(ITestOutputHelper output)
{
    internal static string Building(int n = 16, int floors = 8)
    {
        var example = ModelBridge.ToModel(ModelBridge.FromModel(ModelFile.FromJson(ExampleJson())));
        var proto = example.Members.First();
        var m = new StructuralModel();
        int Id(int i, int j, int k) => 1 + i + n * (j + n * k);
        for (var k = 0; k <= floors; k++)
            for (var j = 0; j < n; j++)
                for (var i = 0; i < n; i++)
                    m.AddNode(Id(i, j, k), 6.0 * i, 6.0 * j, 3.0 * k);
        var id = 1;
        for (var k = 0; k < floors; k++)
            for (var j = 0; j < n; j++)
                for (var i = 0; i < n; i++)
                {
                    m.AddMember(new Member(id++, m.GetNode(Id(i, j, k)), m.GetNode(Id(i, j, k + 1)), proto.Section, proto.Material));
                    if (i + 1 < n)
                        m.AddMember(new Member(id++, m.GetNode(Id(i, j, k + 1)), m.GetNode(Id(i + 1, j, k + 1)), proto.Section, proto.Material));
                    if (j + 1 < n)
                        m.AddMember(new Member(id++, m.GetNode(Id(i, j, k + 1)), m.GetNode(Id(i, j + 1, k + 1)), proto.Section, proto.Material));
                }
        for (var j = 0; j < n; j++)
            for (var i = 0; i < n; i++)
                m.AddSupport(Support.Fixed(m.GetNode(Id(i, j, 0))));
        m.AddLoadCase(new LoadCase("G"));
        return ModelFile.ToJson(m);
    }

    private static string ExampleJson()
    {
        using var s = typeof(MainWindowViewModel).Assembly.GetManifestResourceStream(
            typeof(MainWindowViewModel).Assembly.GetManifestResourceNames().First(r => r.EndsWith(".reacao", StringComparison.Ordinal)))!;
        return new StreamReader(s).ReadToEnd();
    }

    private static void Dispatch()
    {
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
    }

    [AvaloniaFact]
    public void Editing_a_large_model_stays_responsive()
    {
        var json = Building();
        var dir = Path.Combine(Path.GetTempPath(), "reacao-big-" + Guid.NewGuid().ToString("N"));
        var vm = new MainWindowViewModel(Localizer.Instance, new UserSettingsStore(Path.Combine(dir, "settings.json")), (App)Application.Current!);
        var w = new MainWindow { DataContext = vm, Width = 1600, Height = 940 };
        w.Show();
        Dispatch();
        var times = new List<(string Step, long Ms)>();
        void Time(string step, Action a)
        {
            var sw = Stopwatch.StartNew();
            a();
            var logic = sw.ElapsedMilliseconds;
            Dispatch();
            var jobs = sw.ElapsedMilliseconds;
            w.CaptureRenderedFrame();
            output.WriteLine($"   {step}: lógica {logic} ms, fila {jobs - logic} ms, desenho {sw.ElapsedMilliseconds - jobs} ms");
            times.Add((step, sw.ElapsedMilliseconds));
        }

        Time("abrir", () => vm.Session.OpenJson(json));
        Assert.Equal(5888, vm.Session.Document.Members.Count);
        Time("selecionar tudo", () => vm.Registry.Run("select.all"));
        Time("limpar", () => vm.Registry.Run("select.clear"));
        var some = vm.Session.Document.Members.Keys.Take(300).ToList();
        Time("selecionar 300 barras", () => vm.Interaction.Selection = SelectionSet.Of(members: some));
        Time("mover 300 barras", () => vm.Session.History.Execute(DrawEdits.Move(vm.Interaction.Selection, new Reacao.Editor.Scene.Vec3(0, 0, 0.5))));
        Time("desfazer", () => vm.Registry.Run("edit.undo"));
        Time("refazer", () => vm.Registry.Run("edit.redo"));
        Time("copiar 300 barras", () => vm.Session.History.Execute(DrawEdits.Copy(vm.Interaction.Selection, new Reacao.Editor.Scene.Vec3(0, 0, 30))));
        Time("redesenhar", () => { });
        foreach (var (step, ms) in times)
            output.WriteLine($"{step}: {ms} ms");

        // Os grupos de nós do painel Projeto eram contados nó a nó contra todas as barras (segundos a cada edição);
        // numa passada, os quatro grupos saem em milissegundos. Os tempos da janela só se imprimem: no CI, com os testes em
        // paralelo, abrir chega a 4–5 s e um limite neles falharia sem regressão.
        var sw = Stopwatch.StartNew();
        foreach (var g in Enum.GetValues<NodeGroup>())
            Classification.Nodes(vm.Session.Document, g);
        Assert.True(sw.ElapsedMilliseconds < 1000, $"Grupos de nós: {sw.ElapsedMilliseconds} ms");
        w.Close();
    }

    [AvaloniaFact]
    public async Task Moving_the_camera_draws_axes_only_and_stopping_brings_the_profiles_back()
    {
        using var shell = new Shell();
        shell.Vm.Session.OpenJson(Building(12, 4));
        var view = shell.Vm.ActiveView!;
        Assert.Contains(view.BuildFrame(1200, 800).Body, b => b is Reacao.Editor.Scene.FacePrim);

        view.Orbit(20, 5);
        Assert.All(view.BuildFrame(1200, 800).Body, b => Assert.IsType<Reacao.Editor.Scene.LinePrim>(b));

        for (var i = 0; i < 100 && view.Simplified; i++)
        {
            await Task.Delay(20, TestContext.Current.CancellationToken);
            Dispatch();
        }

        Assert.Contains(view.BuildFrame(1200, 800).Body, b => b is Reacao.Editor.Scene.FacePrim);
    }
}
