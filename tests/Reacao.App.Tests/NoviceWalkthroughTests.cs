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

    // Prédio de concreto de 8 pavimentos pelo gerador, do cálculo à armadura no módulo Concreto, às sapatas no de Fundações
    // e ao memorial (pedido do coordenador, 26/12 05h25).
    [AvaloniaFact]
    public void Eight_storey_concrete_building_through_the_concrete_and_foundation_modules()
    {
        var (w, vm, _) = Open();
        vm.Registry.Run("file.new");
        vm.Registry.Run("model.generators");
        var g = vm.Generators!;
        g.Kind = g.Kinds.Single(k => k.Key == "space");
        g.Material = g.Materials.Single(m => m.Name == "C30");
        g.SpansText = "3x5";
        g.SpansYText = "2x5";
        g.HeightsText = "8x3";
        g.SpaceSlabText = "0,12";
        Assert.True(g.Generate(), g.Message);
        Shot(w, vm, "predio8-01-gerado");
        var d = vm.Session.Document;
        var perm = d.LoadCases.First(c => c.Nature == Reacao.Core.Model.LoadNature.Permanent);
        var live = d.LoadCases.First(c => c.Nature == Reacao.Core.Model.LoadNature.Variable);
        vm.Interaction.Selection = vm.Interaction.Selection with { Plates = [.. d.Plates.Keys] };
        Dispatch();
        foreach (var (key, q) in new[] { (perm.Key, "1,5"), (live.Key, "2") })
        {
            var f = vm.Dock.Properties.Fields.OfType<Reacao.App.ViewModels.Panes.PanelLoadsField>().Single();
            f.Case = f.Cases.Single(c => c.Value == key);
            f.Magnitude = q;
            f.AddCommand.Execute(null);
            Assert.Equal("", f.Error);
        }

        Shot(w, vm, "predio8-02-cargas");
        Assert.True(vm.Registry.Run("loads.wind"));
        vm.Wind!.V0 = "30";
        vm.Wind.GenerateCommand.Execute(null);
        Assert.Equal("", vm.Wind.Error);
        vm.Interaction.Selection = Reacao.Editor.Editing.SelectionSet.Empty;
        Pump(vm.RunAnalysisAsync(), 600);
        Shot(w, vm, "predio8-03-calculado");
        Assert.True(vm.Registry.Run("design.concrete"));
        Pump(vm.LastOperation ?? Task.CompletedTask, 600);
        Shot(w, vm, "predio8-04-verificacao");

        // Viga do 1º piso no módulo Concreto: armadura, detalhamento e quantitativo.
        var beam = vm.Session.Document.Members.Values.First(m => m.Start.Z > 2.9 && m.Start.Z < 3.1 && Math.Abs(m.Start.Z - m.End.Z) < 1e-6).Id;
        vm.Interaction.Selection = Reacao.Editor.Editing.SelectionSet.Of(members: [beam]);
        Assert.True(vm.Registry.Run("design.concreteElement"));
        Shot(w, vm, "predio8-05-modulo-viga");
        var column = vm.Session.Document.Members.Values.First(m => m.Start.Z < 1e-6 && m.End.Z > 2.9).Id;
        vm.OpenConcreteElement(column);
        Shot(w, vm, "predio8-06-modulo-pilar");
        foreach (var o in w.OwnedWindows.ToList())
            o.Close();

        Assert.True(vm.Registry.Run("model.foundations"));
        vm.Foundations!.Soil = "300";
        vm.Foundations.GenerateFootingsCommand.Execute(null);
        Assert.Equal("", vm.Foundations.Error);
        Assert.Equal(Localizer.Instance.Format("foundations.generate.done", 12), vm.Foundations.Summary); // antes, nenhum retorno
        Shot(w, vm, "predio8-07-fundacoes");
        // A pendência "apoios sem fundação gravada" da verificação do concreto some ao gravar as sapatas.
        Assert.DoesNotContain("sem fundação gravada", vm.ConcreteChecks!.Pendencies, StringComparison.Ordinal);
        vm.Foundations.CheckCommand.Execute(null);
        Shot(w, vm, "predio8-08-sapata");
        foreach (var o in w.OwnedWindows.ToList())
            o.Close();

        vm.Registry.Run("analysis.steps");
        Shot(w, vm, "predio8-09-o-que-falta");
        vm.Registry.Run("report.memorial");
        Shot(w, vm, "predio8-10-memorial");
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
        // O quadro cobre a estrutura inteira: nó de tubo, contraventamento, terça e cumeeira também saem propostos ou com o motivo.
        Assert.Equal("", c.ProjectOutside);
        if (kind == "spacetruss")
            Assert.Contains("vários planos", Assert.Single(c.ProjectUnresolved).Text, StringComparison.Ordinal); // 272 encontros numa linha
        else
            Assert.Contains(c.ProjectGroups, x => x.Name == (kind == "shed" ? "Cleat" : "TubeJoint"));
        Assert.All(c.ProjectGroups, x => Assert.True(x.Ok, x.Label));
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
