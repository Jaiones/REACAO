using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Reacao.App.Localization;
using Reacao.App.Settings;
using Reacao.App.ViewModels;
using Reacao.App.Views;
using Xunit;

namespace Reacao.App.Tests;

// Botão "Propor estrutura" no painel Máscaras (coordenador, 26/12; núcleo da frente IFC no #1207): aparece com uma máscara
// e manda a proposta ao quadro, sem mudar o modelo.
public sealed class ProposeStructureButtonTests
{
    [AvaloniaFact]
    public void Button_in_the_underlays_pane_sends_the_proposal()
    {
        var dir = Directory.CreateTempSubdirectory("reacao-propor-").FullName;
        var vm = new MainWindowViewModel(Localizer.Instance, new UserSettingsStore(Path.Combine(dir, "settings.json")), (App)Application.Current!);
        var w = new MainWindow { DataContext = vm, Width = 1600, Height = 940 };
        w.Show();
        vm.Registry.Run("file.new");
        vm.Registry.Run("model.underlay");
        var pane = vm.Underlays!;
        var path = Path.Combine(dir, "arquitetura.ifc");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Amostras", "arquitetura-2-pavimentos.ifc"), path);
        Assert.NotNull(pane.Import(path));
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();

        var button = w.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, "Propor estrutura"));
        Assert.True(button.IsEffectivelyVisible);
        var members = vm.Session.Document.Members.Count;
        button.Command!.Execute(null);
        Assert.Equal("", pane.Error);
        Assert.StartsWith("Proposta com", pane.Notice, StringComparison.Ordinal);
        Assert.Equal(members, vm.Session.Document.Members.Count); // nada entra sem aprovar
        w.Close();
    }
}
