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

        // Pré-dimensionado (padrão): as seções não são todas a mesma do campo fixo.
        var proposal = Assert.Single(vm.Assistant.Pending);
        Assert.Contains(proposal.Operations, o => o is Reacao.Editor.Assistant.AddMemberOp { Funcao: "pilar" } m && m.Secao != pane.ColumnSection);

        // Aprovar por pavimento e por tipo: desmarcar "Vigas" tira todas as vigas, e o grupo de cada pavimento acompanha.
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        var card = Assert.Single(vm.Proposals!.Cards);
        // Percurso de novato (26/12): Propostas e Máscaras ficam ao lado do 3D, não por cima, e o item diz o que é.
        Assert.Same(vm.Dock.View3D, vm.Dock.Views!.ActiveDockable);
        Assert.NotSame(vm.Dock.Views, vm.Proposals.Owner);
        Assert.Same(vm.Proposals.Owner, pane.Owner);
        Assert.All(card.Items, i => Assert.Matches(@"^Item \d+ · .+", i.Label));
        Assert.Contains(card.Facets, f => f.Label.StartsWith("Pilares (", StringComparison.Ordinal));
        Assert.Contains(card.Facets, f => f.Label.StartsWith("Térreo (", StringComparison.Ordinal));
        var beams = card.Facets.Single(f => f.Label.StartsWith("Vigas (", StringComparison.Ordinal));
        beams.IsChecked = false;
        Assert.All(card.Items.Where(i => proposal.Operations[i.Index] is Reacao.Editor.Assistant.AddMemberOp { Funcao: "viga" }), i => Assert.False(i.IsChecked));
        Assert.Contains(card.Facets, f => f.IsChecked is null); // o pavimento com vigas ficou em parte
        Assert.Contains(w.GetVisualDescendants().OfType<CheckBox>(), c => Equals(c.Content, beams.Label));
        card.ApproveCommand.Execute(null);
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        var message = w.FindControl<SelectableTextBlock>("StatusMessage")!;
        Assert.True(message.IsEffectivelyVisible);
        Assert.Equal(vm.Message, message.Text); // texto inteiro, em faixa própria
        // Próximo passo encadeado: 3D na frente, "O que falta" ao lado com a primeira etapa por fazer destacada.
        Assert.Same(vm.Dock.View3D, vm.Dock.Views!.ActiveDockable);
        var steps = vm.ProjectSteps!;
        Assert.Same(pane.Owner, steps.Owner);
        var next = Assert.Single(steps.Rows, r => r.IsNext);
        Assert.False(next.Done);
        // Antes da destacada, tudo feito, menos os dados da obra (só vão para o memorial, não seguram o próximo passo).
        Assert.All(steps.Rows.TakeWhile(r => !r.IsNext).Where(r => r.Title != Localizer.Instance["steps.work"]), r => Assert.True(r.Done));
        Assert.StartsWith($"Estrutura aprovada. Próximo passo: {next.Title}.", vm.Message, StringComparison.Ordinal);
        var d = vm.Session.Document;
        Assert.True(d.Members.Count > members);
        Assert.All(d.Members.Values.Skip(members), m => Assert.NotEqual(m.Start.Z, m.End.Z)); // só pilares entraram
        w.Close();
    }
}
