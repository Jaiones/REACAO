using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Reacao.App.Localization;
using Reacao.App.Settings;
using Reacao.App.ViewModels;
using Reacao.App.Views;
using Reacao.Core.Model;
using Reacao.Editor.Editing;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.App.Tests;

/// <summary>Botão "Conferir interferência" no painel Máscaras: a lista na tela e o Mostrar, que seleciona a peça.</summary>
public sealed class ArchitectureClashButtonTests
{
    [AvaloniaFact]
    public void Button_lists_the_clashes_and_show_selects_the_member()
    {
        var dir = Directory.CreateTempSubdirectory("reacao-interferencia-").FullName;
        var vm = new MainWindowViewModel(Localizer.Instance, new UserSettingsStore(Path.Combine(dir, "settings.json")), (App)Application.Current!);
        var w = new MainWindow { DataContext = vm, Width = 1600, Height = 940 };
        w.Show();
        vm.Registry.Run("file.new");
        vm.Registry.Run("model.underlay");
        var pane = vm.Underlays!;
        var path = Path.Combine(dir, "arquitetura.ifc");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Amostras", "arquitetura-2-pavimentos.ifc"), path);
        Assert.NotNull(pane.Import(path));
        pane.CheckArchitectureCommand.Execute(null);
        Assert.Equal(Localizer.Instance["underlays.clash.noModel"], pane.Error);

        // pilar solto, a mais de 1 m da parede do térreo (y = 0,1)
        vm.Session.History.Execute(DrawEdits.AddMember(new Vec3(2, 1.5, 0), new Vec3(2, 1.5, 2.8), new Section("20x20", 0.04, 1.333e-4, 1.333e-4, 2.25e-4) { Bounds = new(-0.1, 0.1, -0.1, 0.1) }, new Material("C25", 28e6, 25, 11.7e6), role: MemberRole.Column));
        pane.CheckArchitectureCommand.Execute(null);
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.Equal("", pane.Error);
        var row = Assert.Single(pane.Clashes);
        Assert.EndsWith("não encosta em nenhuma parede.", row.Text, StringComparison.Ordinal);
        Assert.StartsWith("1 interferência(s).", pane.ClashSummary, StringComparison.Ordinal);
        Assert.Contains(w.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == row.Text);
        w.GetVisualDescendants().OfType<Button>().Single(b => b.Command == row.Show).Command!.Execute(null);
        Assert.Equal(row.Item.Member, Assert.Single(vm.Interaction.Selection.Members));
        w.Close();
    }
}
