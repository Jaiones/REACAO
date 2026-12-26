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
        var beforeApproval = vm.Session.History.Current;
        card.ApproveCommand.Execute(null);
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        // Aprovar a proposta é um passo só: desfazer uma vez volta ao modelo de antes, refazer traz tudo.
        var approved = vm.Session.History.Current;
        Assert.True(vm.Session.History.Undo());
        Assert.Same(beforeApproval, vm.Session.History.Current);
        Assert.True(vm.Session.History.Redo());
        Assert.Same(approved, vm.Session.History.Current);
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

// Paredes que levam estrutura (#1316 da frente IFC; coordenador, 26/12): tipos de parede com caixa, marcada pela regra;
// tirar um tipo e propor de novo troca o cartão por um com menos estrutura.
public sealed class WallTypeChoiceTests
{
    [AvaloniaFact]
    public void Unchecking_a_wall_type_and_proposing_again_replaces_the_card_with_less_structure()
    {
        var dir = Directory.CreateTempSubdirectory("reacao-vedacao-").FullName;
        var vm = new MainWindowViewModel(Localizer.Instance, new UserSettingsStore(Path.Combine(dir, "settings.json")), (App)Application.Current!);
        var w = new MainWindow { DataContext = vm, Width = 1600, Height = 940 };
        w.Show();
        vm.Registry.Run("file.new");
        vm.Registry.Run("model.underlay");
        var pane = vm.Underlays!;
        var path = Path.Combine(dir, "arquitetura.ifc");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Amostras", "arquitetura-2-pavimentos.ifc"), path);
        Assert.NotNull(pane.Import(path));
        pane.ProposeStructureCommand.Execute(null);
        Assert.Equal("", pane.Error);
        Assert.True(pane.HasWallTypes);
        var firstChanges = Assert.Single(vm.Assistant.Pending).Changes.Sum(c => c.Count);

        // A amostra só tem paredes de 20 cm: sem elas não sobra estrutura, e a tela diz isso (o cartão anterior fica).
        var type = Assert.Single(pane.WallTypes);
        Assert.True(type.Included);
        type.Included = false;
        pane.ProposeStructureCommand.Execute(null);
        Assert.Equal(Localizer.Instance["underlays.structure.none"], pane.Error);
        Assert.Single(vm.Assistant.Pending);
        Assert.False(pane.WallTypes.Single().Included); // a escolha fica entre uma proposta e outra
        Avalonia.Threading.Dispatcher.UIThread.RunJobs(); // o painel de propostas abre por Post
        vm.Registry.Run("model.underlay"); // e divide o grupo com as máscaras: traz as máscaras para a frente
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.Contains(w.GetVisualDescendants().OfType<CheckBox>(), c => Equals(c.Content, type.Label));

        // De volta, a proposta nova substitui a anterior, em vez de somar outro cartão.
        pane.WallTypes.Single().Included = true;
        var old = vm.Assistant.Pending[0];
        pane.ProposeStructureCommand.Execute(null);
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        var again = Assert.Single(vm.Assistant.Pending);
        Assert.NotSame(old, again);
        Assert.Equal(firstChanges, again.Changes.Sum(c => c.Count));
        Assert.Single(vm.Proposals!.Cards);
        w.Close();
    }
}
