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

// Caminho de quem abre o Reação pela primeira vez (pedido do coordenador, 26/12): galpão e prédio só pela tela, da aba
// Arquivo até o memorial, na janela de verdade. Com REACAO_SCREENSHOTS, cada passo vira uma imagem (passeio-*.png).
public sealed class FirstUseWalkthroughTests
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

    private static void Shot(Window w, string name)
    {
        var dir = Environment.GetEnvironmentVariable("REACAO_SCREENSHOTS");
        if (string.IsNullOrEmpty(dir))
            return;
        Directory.CreateDirectory(dir);
        Dispatch();
        w.CaptureRenderedFrame()?.Save(Path.Combine(dir, $"passeio-{name}.png"), new PngBitmapEncoderOptions());
        var i = 0;
        foreach (var o in w.OwnedWindows)
            o.CaptureRenderedFrame()?.Save(Path.Combine(dir, $"passeio-{name}-janela{++i}.png"), new PngBitmapEncoderOptions());
    }

    private static (MainWindow, MainWindowViewModel) Open()
    {
        var dir = Path.Combine(Path.GetTempPath(), "reacao-ui-" + Guid.NewGuid().ToString("N"));
        var vm = new MainWindowViewModel(Localizer.Instance, new UserSettingsStore(Path.Combine(dir, "settings.json")), (App)Application.Current!);
        var w = new MainWindow { DataContext = vm, Width = 1600, Height = 940 };
        w.Show();
        Dispatch();
        return (w, vm);
    }

    [AvaloniaFact]
    public void Shed_from_the_file_tab_to_the_memorial()
    {
        var (w, vm) = Open();
        Shot(w, "galpao-01-abertura");
        vm.Registry.Run("file.new");
        Shot(w, "galpao-02-novo");
        vm.Registry.Run("model.generators");
        var g = vm.Generators!;
        g.Kind = g.Kinds.Single(k => k.Key == "shed");
        Shot(w, "galpao-03-gerador");
        Assert.True(g.Generate(), g.Summary);
        // Antes ficava na tela do gerador: o modelo só aparecia ao clicar na aba 3D.
        Assert.Same(vm.Dock.View3D, vm.Dock.Views!.ActiveDockable);
        Assert.Equal(g.Message, vm.Message);
        Shot(w, "galpao-04-gerado");
        Assert.True(vm.Registry.Run("loads.wind"));
        Shot(w, "galpao-05-vento");
        vm.Wind!.V0 = "30";
        vm.Wind.GenerateCommand.Execute(null);
        Shot(w, "galpao-06-vento-gerado");
        Pump(vm.RunAnalysisAsync());
        // Calculado com a tela do vento na frente: a 3D com os resultados vem para a frente.
        Assert.Same(vm.Dock.View3D, vm.Dock.Views!.ActiveDockable);
        Shot(w, "galpao-07-calculado");
        Pump(vm.OpenMemberChecksAsync());
        Shot(w, "galpao-08-verificacao");
        vm.Registry.Run("report.memorial");
        Shot(w, "galpao-09-memorial");
        w.Close();
    }

    [AvaloniaFact]
    public void Concrete_building_from_the_file_tab_to_the_memorial()
    {
        var (w, vm) = Open();
        vm.Registry.Run("file.new");
        vm.Registry.Run("model.generators");
        var g = vm.Generators!;
        g.Kind = g.Kinds.Single(k => k.Key == "space");
        Shot(w, "predio-01-gerador-aco");
        g.Material = g.Materials.Single(m => m.Name == "C30");
        Shot(w, "predio-02-gerador-concreto");
        Assert.True(g.Generate(), g.Message);
        Shot(w, "predio-03-gerado");
        var d = vm.Session.Document;
        vm.Interaction.Selection = vm.Interaction.Selection with { Plates = [.. d.Plates.Keys] };
        Shot(w, "predio-04-lajes");
        Pump(vm.RunAnalysisAsync());
        Shot(w, "predio-05-calculado");
        vm.Registry.Run("design.concrete");
        Dispatch();
        Shot(w, "predio-06-concreto");
        vm.Registry.Run("report.memorial");
        Shot(w, "predio-07-memorial");
        w.Close();
    }

    private static void Log(string line)
    {
        var dir = Environment.GetEnvironmentVariable("REACAO_SCREENSHOTS");
        if (string.IsNullOrEmpty(dir))
            return;
        Directory.CreateDirectory(dir);
        File.AppendAllText(Path.Combine(dir, "passeio-mensagens.txt"), line + Environment.NewLine);
    }

    [AvaloniaFact]
    public void Connections_and_foundations_on_a_generated_shed()
    {
        var (w, vm) = Open();
        vm.Registry.Run("file.new");
        // Quem abre os módulos antes de ter estrutura ou cálculo.
        vm.Registry.Run("model.connections");
        var c = vm.Connections!;
        Pump(c.GenerateCommand.ExecuteAsync(null));
        Log($"ligacoes, modelo vazio, Gerar: status='{c.Status}' erro='{c.Error}'");
        Assert.Equal(Localizer.Instance["connections.generate.empty"], c.Status);
        Shot(w, "modulos-01-ligacoes-vazio");
        foreach (var o in w.OwnedWindows.ToList())
            o.Close();
        Dispatch();
        vm.Registry.Run("model.foundations");
        var f = vm.Foundations!;
        f.GenerateFootingsCommand.Execute(null);
        Log($"fundacoes, modelo vazio, Gerar sapatas: erro='{f.Error}'");
        f.CheckCommand.Execute(null);
        Log($"fundacoes, modelo vazio, Verificar: erro='{f.Error}'");
        Shot(w, "modulos-02-fundacoes-vazio");
        foreach (var o in w.OwnedWindows.ToList())
            o.Close();
        Dispatch();

        vm.Registry.Run("model.generators");
        var g = vm.Generators!;
        g.Kind = g.Kinds.Single(k => k.Key == "shed");
        (g.ShedSpanText, g.ShedBaysText, g.ShedEaveText, g.ShedRidgeText, g.ShedSagRodsText, g.ShedGirtsText) = ("10", "4x5", "5", "5,5", "1", "3");
        Assert.True(g.Generate(), g.Summary);

        // Sem cálculo ainda.
        vm.Registry.Run("model.connections");
        c = vm.Connections!;
        Pump(c.GenerateCommand.ExecuteAsync(null));
        Log($"ligacoes, sem calculo, Gerar: status='{c.Status}' erro='{c.Error}'");
        c.CheckModelCommand.Execute(null);
        Log($"ligacoes, sem calculo, Verificar: status='{c.Status}' erro='{c.Error}'");
        Shot(w, "modulos-03-ligacoes-sem-calculo");
        foreach (var o in w.OwnedWindows.ToList())
            o.Close();
        Dispatch();
        vm.Registry.Run("model.foundations");
        f = vm.Foundations!;
        f.GenerateFootingsCommand.Execute(null);
        Log($"fundacoes, sem calculo, Gerar sapatas: erro='{f.Error}'");
        Shot(w, "modulos-04-fundacoes-sem-calculo");
        foreach (var o in w.OwnedWindows.ToList())
            o.Close();
        Dispatch();
        vm.Registry.Run("edit.undo");

        Pump(vm.RunAnalysisAsync());
        vm.Registry.Run("model.connections");
        c = vm.Connections!;
        Shot(w, "modulos-05-ligacoes-calculado");
        Pump(c.GenerateCommand.ExecuteAsync(null));
        Log($"ligacoes, calculado, Gerar: status='{c.Status}' erro='{c.Error}'");
        Shot(w, "modulos-06-ligacoes-geradas");
        c.CheckModelCommand.Execute(null);
        Dispatch();
        Log($"ligacoes, calculado, Verificar: status='{c.Status}' erro='{c.Error}'");
        // Calcular, gerar e verificar: antes dizia "a ligação mudou depois da análise".
        Assert.Equal("", c.Error);
        Assert.NotEmpty(c.ModelChecks);
        Assert.NotEqual("", c.KindText);
        Shot(w, "modulos-07-ligacoes-verificadas");
        foreach (var o in w.OwnedWindows.ToList())
            o.Close();
        Dispatch();
        vm.Registry.Run("model.foundations");
        f = vm.Foundations!;
        Shot(w, "modulos-08-fundacoes-calculado");
        f.GenerateFootingsCommand.Execute(null);
        Log($"fundacoes, calculado, Gerar sapatas: erro='{f.Error}'");
        Shot(w, "modulos-09-fundacoes-geradas");
        f.CheckCommand.Execute(null);
        Log($"fundacoes, calculado, Verificar: erro='{f.Error}'");
        // Gerar as sapatas e verificar: a primeira fica escolhida, com as reações.
        Assert.Equal("", f.Error);
        Assert.NotEmpty(f.Checks);
        Shot(w, "modulos-10-fundacoes-verificadas");
        // A janela do módulo é única (estática): fechar aqui, senão o próximo teste reencontra esta, presa a outra janela principal.
        foreach (var o in w.OwnedWindows.ToList())
            o.Close();
        Dispatch();
        w.Close();
    }

    [AvaloniaFact]
    public void Steel_building_with_composite_deck_to_the_checks()
    {
        var (w, vm) = Open();
        vm.Registry.Run("file.new");
        vm.Registry.Run("model.generators");
        var g = vm.Generators!;
        g.Kind = g.Kinds.Single(k => k.Key == "space");
        g.SteelDeck = true;
        Shot(w, "aco-01-gerador");
        Log($"aco, gerador: podeGerar={g.CanGenerate} resumo='{g.Summary}'");
        Assert.True(g.Generate(), g.Message);
        Log($"aco, gerado: '{g.Message}'");
        Shot(w, "aco-02-gerado");
        Pump(vm.RunAnalysisAsync());
        Log($"aco, calculado: '{vm.Message}'");
        Shot(w, "aco-03-calculado");
        Pump(vm.OpenMemberChecksAsync());
        Shot(w, "aco-04-verificacao");
        w.Close();
    }
}
