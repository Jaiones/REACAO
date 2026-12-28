using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Reacao.App.Localization;
using Reacao.App.Settings;
using Reacao.App.ViewModels;
using Reacao.App.Views;
using Reacao.Core.Model;
using Reacao.Editor.Assistant;
using Reacao.Editor.Editing;
using Xunit;

namespace Reacao.App.Tests;

/// <summary>Botão "Propor carga das paredes" no painel Máscaras: do IFC às cargas aprovadas, com a troca de material.</summary>
public sealed class WallLoadsButtonTests
{
    [AvaloniaFact]
    public void Button_loads_the_model_after_approval_and_a_new_material_replaces_the_loads()
    {
        var dir = Directory.CreateTempSubdirectory("reacao-paredes-").FullName;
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
        Assert.True(w.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, "Propor carga das paredes") && b.Command == pane.ProposeWallLoadsCommand).IsEffectivelyVisible);
        pane.ProposeWallLoadsCommand.Execute(null);
        Assert.Equal(Localizer.Instance["underlays.wallLoads.noModel"], pane.Error);

        // uma viga embaixo da parede do térreo (y = 0,1) e outra embaixo da do pavimento 1 (y = 3,1)
        foreach (var (y, z) in new[] { (0.1, 0.0), (3.1, 3.0) })
            vm.Session.History.Execute(DrawEdits.AddMember(new Reacao.Editor.Scene.Vec3(0, y, z), new Reacao.Editor.Scene.Vec3(4, y, z), new Section("20x40", 0.08, 1.067e-3, 2.67e-4, 7.3e-4), new Material("C25", 28e6, 25, 11.7e6), role: MemberRole.Beam));

        double Weight()
        {
            pane.ProposeWallLoadsCommand.Execute(null);
            Assert.Equal("", pane.Error);
            Assert.Single(vm.Assistant.Pending);
            Assert.All(vm.Assistant.Pending[0].Operations, o => Assert.IsType<WallLoadsOp>(o));
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Assert.Single(vm.Proposals!.Cards).ApproveCommand.Execute(null);
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            var loads = vm.Session.Document.LoadCases.Single(c => c.Name == "Paredes").Loads;
            Assert.NotEmpty(loads);
            return -loads.Sum(l => l switch
            {
                MemberUniformLoad u => u.Value * u.Member.Length,
                MemberDistributedLoad p => p.StartValue * (p.EndPosition!.Value - p.StartPosition),
                PlateLineLoad s => s.Value * s.Length,
                _ => throw new InvalidOperationException(),
            });
        }

        // Bloco de furo horizontal com 2 cm por face em parede de 20 cm (miolo de 16) contra drywall de 0,5 kN/m² (NBR 6120, Tabelas 2 e 3).
        var ceramic = IfcWallLoads.Materials.Single(m => m.Id == "Bloco cerâmico vazado (furo horizontal)").Weight(0.2, 2).Weight;
        // (o peso por metro da proposta é arredondado a 0,01 kN/m)
        var first = Weight();
        var type = Assert.Single(pane.WallLoadTypes);
        type.Selected = type.Options.Single(o => o.Value?.Id == "Drywall");
        Assert.Equal(0.5 / ceramic, Weight() / first, 3);

        // o mesmo de novo: nada a propor, sem erro
        pane.ProposeWallLoadsCommand.Execute(null);
        Assert.Equal("", pane.Error);
        Assert.StartsWith(Localizer.Instance["underlays.wallLoads.unchanged"], pane.Notice, StringComparison.Ordinal);
        Assert.Empty(vm.Assistant.Pending);
        w.Close();
    }
}
