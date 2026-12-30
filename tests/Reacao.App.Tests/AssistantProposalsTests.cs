using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Reacao.App.Localization;
using Reacao.App.Settings;
using Reacao.App.ViewModels;
using Reacao.App.ViewModels.Panes;
using Reacao.App.Views;
using Reacao.Editor.Assistant;
using Reacao.Editor.Editing;
using Xunit;

namespace Reacao.App.Tests;

/// <summary>
/// Painel de propostas do assistente na janela sem tela (issue #89, ADR 0091). A regra é do Reacao.Editor.Assistant;
/// aqui se confere que a tela a usa: recebe pelo canal, aprova em parte, avisa a desatualizada, recusa e marca o desfazer.
/// </summary>
public class AssistantProposalsTests
{
    /// <summary>O cartão agrupa pelo nome da operação: sem a tradução, quem usa pela primeira vez lia "ShedOp (1)".</summary>
    [Fact]
    public void Toda_operacao_da_proposta_tem_nome_nas_duas_linguas()
    {
        var types = typeof(ProposalOperation).GetCustomAttributes(typeof(System.Text.Json.Serialization.JsonDerivedTypeAttribute), false)
            .Cast<System.Text.Json.Serialization.JsonDerivedTypeAttribute>().Select(a => a.DerivedType.Name).ToList();
        Assert.NotEmpty(types);
        foreach (var language in Localizer.Languages)
        {
            var l = new Localizer(language);
            Assert.DoesNotContain(types, t => l["assistant.op." + t].StartsWith('['));
        }
    }

    private static (MainWindow window, MainWindowViewModel vm) Open()
    {
        var dir = Path.Combine(Path.GetTempPath(), "reacao-ui-" + Guid.NewGuid().ToString("N"));
        var vm = new MainWindowViewModel(Localizer.Instance, new UserSettingsStore(Path.Combine(dir, "settings.json")), (App)Application.Current!);
        var window = new MainWindow { DataContext = vm, Width = 1600, Height = 940 };
        window.Show();
        Dispatch();
        return (window, vm);
    }

    /// <summary>
    /// Fechar a última aba do grupo ao lado do 3D desmonta o grupo: o painel seguinte ia para o grupo solto e o botão
    /// Assistente não abria mais nada até reiniciar (João, 30/12/2026).
    /// </summary>
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void O_painel_abre_depois_de_fechar_o_ultimo_painel_do_grupo_ao_lado(bool floated)
    {
        var (w, vm) = Open();
        bool Shown() => w.GetVisualDescendants().OfType<Reacao.App.Views.Panes.AssistantProposalsView>().Any(v => v.IsEffectivelyVisible);
        var messages = vm.Dock.Bottom!.Proportion;
        vm.OpenUnderlays();
        Dispatch();
        if (floated)
            vm.Dock.FloatDockable(vm.Underlays!);
        else
            vm.Dock.CloseDockable(vm.Underlays!);
        Dispatch();

        vm.OpenProposals();
        Dispatch();
        Assert.True(Shown());

        vm.Dock.CloseDockable(vm.Proposals!);
        Dispatch();
        Assert.False(Shown());
        Assert.Equal(messages, vm.Dock.Bottom.Proportion, 6); // o espaço volta para o 3D, não para as mensagens
        vm.OpenProposals();
        Dispatch();
        Assert.True(Shown());
        w.Close();
    }

    private static void Dispatch()
    {
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
    }

    /// <summary>Espera uma tarefa rodando a fila da tela (o canal posta nela).</summary>
    private static T Pump<T>(Task<T> task)
    {
        var limit = DateTime.UtcNow.AddSeconds(120); // a proposta de 3000 barras leva perto de 30 s no runner do CI
        while (!task.IsCompleted && DateTime.UtcNow < limit)
        {
            Dispatch();
            Thread.Sleep(5);
        }

        Assert.True(task.IsCompleted, "A tarefa não terminou em 120 s.");
        var result = task.GetAwaiter().GetResult();
        Dispatch();
        return result;
    }

    private static void Pump(Task task) => Pump(task.ContinueWith(t => { t.GetAwaiter().GetResult(); return 0; }, TaskScheduler.Default));

    private static IEnumerable<string> Texts(Visual root) =>
        root.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text ?? "");

    private static void Capture(Window w, string name)
    {
        Dispatch();
        var dir = Environment.GetEnvironmentVariable("REACAO_SCREENSHOTS");
        if (string.IsNullOrEmpty(dir) || w.CaptureRenderedFrame() is not { } frame)
            return;
        Directory.CreateDirectory(dir);
        frame.Save(Path.Combine(dir, name + ".png"), new PngBitmapEncoderOptions());
    }

    /// <summary>Proposta enviada de outra thread, como o canal faz; a tela recebe pela fila.</summary>
    private static Proposal Submit(MainWindowViewModel vm, params ProposalOperation[] ops)
    {
        var p = Pump(Task.Run(() => vm.Assistant.Submit("Claude", "pedido do usuário: três nós na linha", ops)));
        Assert.NotNull(vm.Proposals);
        return p;
    }

    private static ProposalCard Card(MainWindowViewModel vm, Proposal p) => vm.Proposals!.Cards.Single(c => c.Proposal == p);

    [AvaloniaFact]
    public void Proposal_received_through_the_channel_appears_in_the_panel()
    {
        var (window, vm) = Open();
        var pipe = "reacao-teste-" + Guid.NewGuid().ToString("N")[..8];
        Pump(vm.StartAssistantChannelAsync(pipe));
        Assert.Null(vm.AssistantChannelError);
        try
        {
            var response = Pump(AssistantChannel.SendAsync(new ChannelRequest("propor", "Claude", "pedido do usuário",
                [new AddNodeOp(1, 0, 0), new AddNodeOp(2, 0, 3)]), pipe, timeoutMs: 5000));
            Assert.True(response is { Ok: true }, response?.Erro);
            for (var i = 0; i < 100 && vm.Proposals is null; i++)
            {
                Dispatch();
                Thread.Sleep(10);
            }

            var card = Assert.Single(vm.Proposals!.Cards);
            Assert.Equal(2, card.Items.Count);
            Assert.Empty(vm.Session.Document.Nodes);
            Assert.Equal("Nova proposta do assistente no painel Propostas.", vm.Message);
            var texts = Texts(window).ToList();
            Assert.Contains("Claude propõe:", texts);
            Assert.Contains("nó novo (1)", texts);
            Assert.Contains("(2; 0; 3) m", texts);
            Capture(window, "assistente-propostas");
        }
        finally
        {
            Pump(vm.StopAssistantChannelAsync());
        }
    }

    [AvaloniaFact]
    public void Partial_approval_applies_only_checked_items_in_one_undo_step_marked_with_the_client()
    {
        var (_, vm) = Open();
        var p = Submit(vm, new AddNodeOp(0, 0, 0), new AddNodeOp(4, 0, 0), new AddNodeOp(8, 0, 0));
        var card = Card(vm, p);
        card.Items[2].IsChecked = false;
        card.ApproveCommand.Execute(null);
        Dispatch();

        Assert.Equal(2, vm.Session.Document.Nodes.Count);
        Assert.Equal(ProposalStatus.AplicadaEmParte, p.Status);
        Assert.Empty(vm.Proposals!.Cards);
        Assert.Equal("Proposta de Claude aplicada: 2 item(ns).", vm.Message);
        Assert.Equal("Desfazer: proposta do assistente (Claude): 2 item(ns) — feito pelo assistente (Claude)", vm.UndoDetail);

        vm.Undo();
        Assert.Empty(vm.Session.Document.Nodes);
        Assert.False(vm.CanUndo);
    }

    [AvaloniaFact]
    public void Removal_items_say_what_goes_and_approval_deletes_it()
    {
        var (_, vm) = Open();
        var first = Submit(vm, new AddMemberOp(0, 0, 0, 4, 0, 0, "W 150 x 13,0", "MR250"));
        Card(vm, first).ApproveCommand.Execute(null);
        Dispatch();
        var id = Assert.Single(vm.Session.Document.Members.Keys);

        var p = Submit(vm, new RemoveOp(Barras: [id]));
        var card = Card(vm, p);
        Assert.Equal("Remover", Assert.Single(card.Groups).Label.Split(" (")[0]);
        Assert.Equal($"Item 1 · barra {id}: removida", Assert.Single(card.Items).Label);
        card.ApproveCommand.Execute(null);
        Dispatch();
        Assert.Empty(vm.Session.Document.Members);
    }

    /// <summary>
    /// Antes e depois na tela: a viga biapoiada da MemberChecksTests (L = 6 m, q = 20 kN/m) recebe mais 20 kN/m. Pela
    /// estática da viga biapoiada, M = qL²/8 vai de 90 para 180 kN·m e cada reação de qL/2 = 60 para 120 kN; o modelo
    /// não muda até aprovar, e aprovar é um passo só do desfazer.
    /// </summary>
    [AvaloniaFact]
    public void Compare_shows_before_and_after_from_the_solver_without_changing_the_model()
    {
        var (window, vm) = Open();
        vm.Session.OpenJson(MemberChecksTests.Beam());
        var before = vm.Session.Document;
        var p = Submit(vm, new AddMemberLoadOp("Q", [1], -20));
        var card = Card(vm, p);

        Pump(card.CompareAsync());

        Assert.Same(before, vm.Session.Document);
        var elu = card.Comparison.Single(r => r.State == "ELU");
        Assert.Contains("M 90,0 kN·m", elu.Before);
        Assert.Contains("R 60,0 kN", elu.Before);
        Assert.Contains("M 180,0 kN·m", elu.After);
        Assert.Contains("R 120,0 kN", elu.After);
        Assert.Contains("Desfazer volta tudo", card.ComparisonNote);
        Assert.Contains(Texts(window), t => t == elu.After);
        Capture(window, "assistente-comparar");

        card.ApproveCommand.Execute(null);
        Dispatch();
        Assert.NotSame(before, vm.Session.Document);
        vm.Undo();
        Assert.Same(before, vm.Session.Document);
    }

    [AvaloniaFact]
    public void Stale_proposal_shows_the_warning_and_changes_nothing()
    {
        var (window, vm) = Open();
        vm.Session.History.Execute(ModelEdits.AddNode(0, 0, 0));
        var p = Submit(vm, new SetNodeOp(1, 0, 0, 3));
        vm.Session.History.Execute(PropertyEdits.SetNodes([1], 5, null, null));
        var before = vm.Session.Document;

        var card = Card(vm, p);
        card.ApproveCommand.Execute(null);
        Dispatch();

        Assert.True(card.IsStale);
        Assert.Equal(ProposalStatus.Desatualizada, p.Status);
        Assert.Same(before, vm.Session.Document);
        Assert.Contains(vm.Proposals!.Cards, c => c == card);
        Assert.Contains(Localizer.Instance["assistant.stale"], Texts(window));
        Capture(window, "assistente-desatualizada");

        card.DismissCommand.Execute(null);
        Assert.Empty(vm.Proposals.Cards);
    }

    [AvaloniaFact]
    public void Reject_does_not_change_the_model()
    {
        var (_, vm) = Open();
        vm.Session.History.Execute(ModelEdits.AddNode(0, 0, 0));
        var before = vm.Session.Document;
        var undo = vm.UndoDetail;
        var p = Submit(vm, new SetNodeOp(1, 0, 0, 3), new AddNodeOp(1, 1, 1));

        Card(vm, p).RejectCommand.Execute(null);
        Dispatch();

        Assert.Equal(ProposalStatus.Recusada, p.Status);
        Assert.Same(before, vm.Session.Document);
        Assert.Equal(undo, vm.UndoDetail);
        Assert.Empty(vm.Proposals!.Cards);
        Assert.Equal("Proposta de Claude recusada; o modelo não mudou.", vm.Message);
    }

    [AvaloniaFact]
    public void Second_app_on_a_busy_channel_goes_on_with_a_status_warning()
    {
        var (_, first) = Open();
        var (_, second) = Open();
        var pipe = "reacao-teste-" + Guid.NewGuid().ToString("N")[..8];
        Pump(first.StartAssistantChannelAsync(pipe));
        try
        {
            Pump(second.StartAssistantChannelAsync(pipe));
            Assert.Null(first.AssistantChannelError);
            Assert.NotNull(second.AssistantChannelError);
            // Diz qual janela atende (a primeira, com o exemplo ainda não salvo), não o erro do pipe.
            Assert.Equal("Assistente desligado nesta janela: o assistente atende a janela do Reação com o modelo ainda não salvo.", second.Message);
            second.Session.History.Execute(ModelEdits.AddNode(0, 0, 0));
            Assert.Single(second.Session.Document.Nodes);
        }
        finally
        {
            Pump(second.StopAssistantChannelAsync());
            Pump(first.StopAssistantChannelAsync());
        }
    }

    [AvaloniaFact]
    public void Stopping_the_channel_does_not_need_the_ui_thread()
    {
        // O fim do programa (desktop.Exit) espera a parada parado na thread da tela: se ela precisar da tela, o processo
        // fica rodando sem janela.
        var (_, vm) = Open();
        Pump(vm.StartAssistantChannelAsync("reacao-teste-" + Guid.NewGuid().ToString("N")[..8]));
#pragma warning disable xUnit1031 // bloquear é o que o teste confere
        Assert.True(vm.StopAssistantChannelAsync().Wait(TimeSpan.FromSeconds(10)));
#pragma warning restore xUnit1031
    }

    [AvaloniaFact]
    public void Large_proposal_is_grouped_by_operation_and_paged_and_approves_in_one_step()
    {
        // Issue #143: treliça de 1000 painéis (3000 barras, como no MemberPropertiesProposalTests) e dois nós soltos.
        var (window, vm) = Open();
        var ops = new List<ProposalOperation>();
        for (var i = 0; i < 1000; i++)
        {
            double x0 = i * 0.5, x1 = x0 + 0.5;
            ops.Add(new AddMemberOp(x0, 0, 0, x1, 0, 0, "W 150 x 13,0", "MR250", "trelica"));
            ops.Add(new AddMemberOp(x0, 0, 1, x1, 0, 1, "W 150 x 13,0", "MR250", "trelica"));
            ops.Add(new AddMemberOp(x0, 0, 0, x1, 0, 1, "W 150 x 13,0", "MR250", "trelica"));
        }

        var p = Submit(vm, [.. ops, new AddNodeOp(0, 5, 0), new AddNodeOp(1, 5, 0)]);
        var card = Card(vm, p);

        Assert.Equal(2, card.Groups.Count);
        var members = card.Groups[0];
        var nodes = card.Groups[1];
        Assert.Equal("Barras novas (3000)", members.Label);
        Assert.Equal("Nós novos (2)", nodes.Label);
        Assert.False(members.IsExpanded);
        Assert.True(nodes.IsExpanded);
        Assert.Equal(100, members.Items.Visible.Count);
        Assert.Equal("1–100 de 3000", members.Items.Text);
        members.Items.NextCommand.Execute(null);
        Assert.Equal(100, members.Items.Visible[0].Index);
        Assert.True(members.Items.PreviousCommand.CanExecute(null));

        // Desmarcar um item deixa o grupo em parte; o grupo desmarcado tira todos da aprovação.
        members.Items.All[5].IsChecked = false;
        Assert.Null(members.IsChecked);
        members.IsChecked = false;
        Assert.All(members.Items.All, i => Assert.False(i.IsChecked));
        Assert.Contains("Nós novos (2)", Texts(window));
        Capture(window, "assistente-agrupadas");

        members.IsChecked = true;
        card.ApproveCommand.Execute(null);
        Dispatch();
        Assert.Equal(3000, vm.Session.Document.Members.Count);
        vm.Undo();
        Assert.Empty(vm.Session.Document.Members);
    }
}
