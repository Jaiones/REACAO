using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Reacao.App.Localization;
using Reacao.App.Settings;
using Reacao.App.ViewModels;
using Reacao.App.Views;
using Xunit;

namespace Reacao.App.Tests;

// Engenheiro que nunca abriu o Reação (pedido do coordenador, 26/12): sobrado de concreto pela planta IFC de arquitetura e
// galpão pelo gerador, do arquivo novo ao memorial, na janela de verdade e só com o que a tela oferece. Com
// REACAO_SCREENSHOTS, cada passo vira uma imagem (novato-*.png) e as mensagens da barra vão para novato-mensagens.txt.
public sealed class NoviceWalkthroughTests
{
    private static void Dispatch()
    {
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
    }

    private static void Pump(Task task, int seconds = 240)
    {
        var limit = DateTime.UtcNow.AddSeconds(seconds);
        while (!task.IsCompleted && DateTime.UtcNow < limit)
        {
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Thread.Sleep(5);
        }

        Assert.True(task.IsCompleted, $"A tarefa não terminou em {seconds} s.");
        task.GetAwaiter().GetResult();
        Dispatch();
    }

    private static void Shot(Window w, MainWindowViewModel vm, string name)
    {
        var dir = Environment.GetEnvironmentVariable("REACAO_SCREENSHOTS");
        if (string.IsNullOrEmpty(dir))
            return;
        Directory.CreateDirectory(dir);
        Dispatch();
        w.CaptureRenderedFrame()?.Save(Path.Combine(dir, $"novato-{name}.png"), new PngBitmapEncoderOptions());
        var i = 0;
        foreach (var o in w.OwnedWindows)
            o.CaptureRenderedFrame()?.Save(Path.Combine(dir, $"novato-{name}-janela{++i}.png"), new PngBitmapEncoderOptions());
        File.AppendAllText(Path.Combine(dir, "novato-mensagens.txt"), $"{name}: {vm.Message}{Environment.NewLine}");
    }

    private static (MainWindow, MainWindowViewModel, string) Open()
    {
        var dir = Path.Combine(Path.GetTempPath(), "reacao-novato-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var vm = new MainWindowViewModel(Localizer.Instance, new UserSettingsStore(Path.Combine(dir, "settings.json")), (App)Application.Current!);
        var w = new MainWindow { DataContext = vm, Width = 1600, Height = 940 };
        w.Show();
        Dispatch();
        return (w, vm, dir);
    }

    [AvaloniaFact]
    public void Concrete_house_from_the_architecture_ifc_to_the_memorial()
    {
        var (w, vm, dir) = Open();
        Shot(w, vm, "sobrado-01-abertura");
        vm.Registry.Run("file.new");
        Shot(w, vm, "sobrado-02-novo");
        vm.Registry.Run("analysis.steps");
        Shot(w, vm, "sobrado-03-o-que-falta");
        vm.Registry.Run("model.underlay");
        Shot(w, vm, "sobrado-04-mascaras");
        var pane = vm.Underlays!;
        var path = Path.Combine(dir, "arquitetura.ifc");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Amostras", "arquitetura-2-pavimentos.ifc"), path);
        Assert.NotNull(pane.Import(path));
        Shot(w, vm, "sobrado-05-ifc-importado");
        pane.ProposeStructureCommand.Execute(null);
        Assert.Equal("", pane.Error);
        Shot(w, vm, "sobrado-06-proposta");
        Dispatch(); // o painel de propostas abre por Post na thread da tela
        var card = Assert.Single(vm.Proposals!.Cards);
        card.ApproveCommand.Execute(null);
        Assert.NotEmpty(vm.Session.Document.Members);
        // Aprovada a última proposta, o modelo vem para a frente (antes ficava no quadro vazio).
        Assert.Same(vm.Dock.View3D, vm.Dock.Views!.ActiveDockable);
        Shot(w, vm, "sobrado-07-aprovado");
        vm.Registry.Run("analysis.steps");
        Shot(w, vm, "sobrado-08-o-que-falta");
        Pump(vm.RunAnalysisAsync());
        Shot(w, vm, "sobrado-09-calculado");
        Assert.True(vm.Registry.Run("design.concrete"));
        Pump(vm.LastOperation ?? Task.CompletedTask);
        Shot(w, vm, "sobrado-10-concreto");
        vm.Registry.Run("report.memorial");
        Shot(w, vm, "sobrado-11-memorial");
        foreach (var o in w.OwnedWindows.ToList())
            o.Close();
        w.Close();
    }

    [AvaloniaFact]
    public void Shed_from_the_generator_to_the_memorial()
    {
        var (w, vm, _) = Open();
        vm.Registry.Run("file.new");
        vm.Registry.Run("model.generators");
        var g = vm.Generators!;
        g.Kind = g.Kinds.Single(k => k.Key == "shed");
        Shot(w, vm, "galpao-01-gerador");
        Assert.True(g.Generate(), g.Summary);
        Shot(w, vm, "galpao-02-gerado");
        vm.Registry.Run("analysis.steps");
        Shot(w, vm, "galpao-03-o-que-falta");
        Assert.True(vm.Registry.Run("loads.wind"));
        Shot(w, vm, "galpao-04-vento");
        // Gerar sem V0 avisa ao lado do botão e não gera nada; o novato lê o mapa e digita.
        vm.Wind!.GenerateCommand.Execute(null);
        Assert.NotEqual("", vm.Wind.Error);
        vm.Wind.V0 = "30";
        vm.Wind.GenerateCommand.Execute(null);
        Assert.Equal("", vm.Wind.Error);
        Shot(w, vm, "galpao-05-vento-gerado");
        vm.Registry.Run("loads.combinations");
        Shot(w, vm, "galpao-06-combinacoes");
        Pump(vm.RunAnalysisAsync());
        Shot(w, vm, "galpao-07-calculado");
        Pump(vm.OpenMemberChecksAsync());
        Shot(w, vm, "galpao-08-verificacao");
        vm.Registry.Run("model.connections");
        Shot(w, vm, "galpao-09-ligacoes");
        foreach (var o in w.OwnedWindows.ToList())
            o.Close();
        Dispatch();
        vm.Registry.Run("report.memorial");
        Shot(w, vm, "galpao-10-memorial");
        w.Close();
    }

    /// <summary>
    /// Percurso de novato, 2ª rodada (coordenador, 26/12): passarela, tesoura (galpão em treliça) e treliça espacial pela
    /// galeria, calcular e pedir as ligações do projeto inteiro no quadro. O que não tem ligação que atenda (nós de tubo,
    /// por exemplo) aparece na lista dos sem tipo com o motivo, sem travar a janela.
    /// </summary>
    [AvaloniaTheory]
    [InlineData("walkway", false)]
    [InlineData("shed", true)]
    [InlineData("spacetruss", false)]
    public void Gallery_model_to_the_project_connections_board(string kind, bool truss)
    {
        var (w, vm, _) = Open();
        vm.Registry.Run("file.new");
        vm.Registry.Run("model.generators");
        var g = vm.Generators!;
        g.Kind = g.Kinds.Single(k => k.Key == kind);
        if (truss)
            g.ShedTruss = true;
        Assert.True(g.Generate(), g.Summary);
        Shot(w, vm, $"{kind}-01-gerado");
        Pump(vm.RunAnalysisAsync());
        Assert.True(vm.HasResults, vm.Message);
        Shot(w, vm, $"{kind}-02-calculado");
        Assert.True(vm.Registry.Run("model.connections"));
        Dispatch();
        var c = vm.Connections!;
        Pump(c.ProposeProjectCommand.ExecuteAsync(null), 600);
        Assert.Equal("", c.Error);
        Assert.True(c.ShowProjectBoard);
        // Treliças de tubo: o quadro diz que os nós ficaram fora e aponta "Gerar ligações em todo o modelo".
        if (kind != "shed")
            Assert.Contains("Gerar ligações em todo o modelo", c.ProjectOutside, StringComparison.Ordinal);
        Shot(w, vm, $"{kind}-03-quadro-ligacoes");
        var dir = Environment.GetEnvironmentVariable("REACAO_SCREENSHOTS");
        if (!string.IsNullOrEmpty(dir))
            File.AppendAllText(Path.Combine(dir, "novato-mensagens.txt"), $"{kind} quadro: {c.ProjectStatus} {c.ProjectOutside}{Environment.NewLine}"
                + string.Join(Environment.NewLine, c.ProjectGroups.Select(x => $"  {x.Label} | {x.Detail} | {x.Utilization}"))
                + Environment.NewLine + string.Join(Environment.NewLine, c.ProjectUnresolved.Take(12).Select(u => "  sem tipo: " + u.Text)) + Environment.NewLine);
        c.CancelProjectCommand.Execute(null);

        // O caminho que a linha aponta: gerar as ligações em todo o modelo, calcular e ver as pendências da verificação.
        Pump(c.GenerateCommand.ExecuteAsync(null), 600);
        Shot(w, vm, $"{kind}-04-ligacoes-geradas");
        Pump(vm.RunAnalysisAsync());
        Pump(vm.OpenMemberChecksAsync(), 600);
        Shot(w, vm, $"{kind}-05-verificacao");
        if (!string.IsNullOrEmpty(dir))
            File.AppendAllText(Path.Combine(dir, "novato-mensagens.txt"), $"{kind} ligações: {vm.Session.Document.Connections.Count}; pendências: {vm.MemberChecks?.Pendencies}{Environment.NewLine}");
        foreach (var o in w.OwnedWindows.ToList())
            o.Close();
        w.Close();
    }
}
