using Reacao.App.Services;
using Reacao.App.ViewModels.Panes;
using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.App.Tests;

// Tela "Mais leve por grupo" (GroupOptimizer do Catálogo): duas vigas biapoiadas de 6 m com W 460 x 52,0 folgado sob
// 20 kN/m (M = qL²/8 = 90 kN·m) formam um grupo de vigas; a proposta é mais leve, atende e entra num passo de desfazer.
public sealed class GroupOptimizeTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    internal static string Beams()
    {
        var profile = ProfileCatalogs.Gerdau.TryFind("W 460 x 52,0", out var p) ? p : throw new InvalidOperationException();
        var m = new StructuralModel();
        var q = new LoadCase("Q");
        for (var i = 0; i < 2; i++)
        {
            var a = m.AddNode(10 * i + 1, 0, 3 * i, 0);
            var b = m.AddNode(10 * i + 2, 6, 3 * i, 0);
            var beam = m.AddMember(new Member(i + 1, a, b, profile.ToCoreSection(), SteelGrades.A572Grade50.ToCoreMaterial())
            {
                Design = new MemberDesign { Role = MemberRole.Beam, LateralBuckling = new() { Top = new() { UnbracedLength = 1.5 }, Bottom = new() { UnbracedLength = 1.5 } } },
            });
            m.AddSupport(new Support(a, [true, true, true, true, false, false]));
            m.AddSupport(new Support(b, [false, true, true, true, false, false]));
            q.Add(new MemberUniformLoad(beam, LoadDirection.GlobalZ, -20));
        }

        m.AddLoadCase(q);
        m.AddCombination("ELU", (q, 1.0));
        return ModelFile.ToJson(m);
    }

    internal sealed class ApplyAll : IDialogs
    {
        public GroupOptimizeViewModel? Seen { get; private set; }

        public Task<SaveChoice> AskSaveChangesAsync(string projectName) => Task.FromResult(SaveChoice.Cancel);

        public Task ShowErrorAsync(string title, string message) => Task.CompletedTask;

        public Task<Section?> PickSectionAsync(string? current, CatalogReference? composite = null, bool lying = false) => Task.FromResult<Section?>(null);

        public async Task<bool> ConfirmGroupOptimizationAsync(GroupOptimizeViewModel optimize)
        {
            Seen = optimize;
            while (optimize.IsBusy)
                await Task.Delay(10, TestContext.Current.CancellationToken);
            return true;
        }
    }

    [Fact]
    public async Task Beam_group_gets_a_lighter_profile_that_passes_and_undoes_in_one_step()
    {
        _s.Vm.Session.OpenJson(Beams());
        _s.Vm.RunAnalysisNow();
        var calculated = _s.Vm.LastResults;
        var dialogs = new ApplyAll();
        _s.Vm.Dialogs = dialogs;

        var beforeOptimize = _s.Vm.Session.History.Current;
        Assert.True(_s.Vm.Registry.Run("design.optimizeGroups"));
        // A janela já abriu quando o comando devolve, sem esperar o cálculo. Olhar IsBusy no diálogo dependia de a conta
        // não terminar antes dele.
        Assert.NotNull(dialogs.Seen);
        await _s.Vm.LastOperation;
        // A primeira volta usa a análise que já estava na tela, sem calcular de novo.
        Assert.Same(calculated, dialogs.Seen!.Linear);

        var row = Assert.Single(dialogs.Seen!.Rows);
        Assert.Equal(2, row.Count);
        Assert.True(row.Choice.Ok);
        Assert.True(row.Include);
        Assert.Equal("W 460 x 52,0", row.Before);
        Assert.NotEqual(row.Before, row.After);
        Assert.True(row.Choice.MassAfter < row.Choice.MassBefore);
        Assert.InRange(row.Choice.Utilization, 0.01, 1);
        Assert.NotEmpty(dialogs.Seen.Totals);

        // Aplicado: as duas barras com o perfil proposto, cálculo refeito e um passo só de desfazer.
        Assert.All(_s.Vm.Session.Document.Members.Values, m => Assert.Equal(row.After, m.Section.Name));
        Assert.Equal(Reacao.App.ViewModels.ResultsState.Available, _s.Vm.Results);
        var optimized = _s.Vm.Session.History.Current;
        Assert.True(_s.Vm.Session.History.Undo());
        Assert.Same(beforeOptimize, _s.Vm.Session.History.Current);
        Assert.All(_s.Vm.Session.Document.Members.Values, m => Assert.Equal("W 460 x 52,0", m.Section.Name));
        Assert.True(_s.Vm.Session.History.Redo());
        Assert.Same(optimized, _s.Vm.Session.History.Current);
    }

    [Fact]
    public async Task Proposal_from_the_screen_analysis_is_the_same_as_calculating_again()
    {
        _s.Vm.Session.OpenJson(Beams());
        _s.Vm.RunAnalysisNow();
        var fresh = new GroupOptimizeViewModel(_s.L, _s.Vm.Session.Document);
        await fresh.RunAsync(TestContext.Current.CancellationToken);
        var reused = new GroupOptimizeViewModel(_s.L, _s.Vm.Session.Document) { Linear = _s.Vm.LastResults };
        await reused.RunAsync(TestContext.Current.CancellationToken);
        Assert.Equal(fresh.Rows.Single().After, reused.Rows.Single().After);
        Assert.Equal(fresh.Message, reused.Message);
        Assert.Equal(fresh.Rows.Single().Choice.Utilization, reused.Rows.Single().Choice.Utilization, 9);
    }

    [Fact]
    public async Task Unticked_group_is_not_applied()
    {
        _s.Vm.Session.OpenJson(Beams());
        var optimize = new GroupOptimizeViewModel(_s.L, _s.Vm.Session.Document);
        await optimize.RunAsync(TestContext.Current.CancellationToken);
        Assert.NotNull(optimize.Accept());
        optimize.Rows.Single().Include = false;
        Assert.Null(optimize.Accept());
    }

    [Fact]
    public void Drift_limit_is_h_over_300_by_default_and_off_when_unticked_or_invalid()
    {
        _s.Vm.Session.OpenJson(Beams());
        var optimize = new GroupOptimizeViewModel(_s.L, _s.Vm.Session.Document);
        Assert.Equal(300, optimize.DriftRatio);
        optimize.DriftText = "abc";
        Assert.Null(optimize.DriftRatio);
        optimize.DriftText = "500";
        Assert.Equal(500, optimize.DriftRatio);
        optimize.LimitDrift = false;
        Assert.Null(optimize.DriftRatio);
        optimize.Cancel();
    }

    [Fact]
    public async Task Asking_again_after_a_run_without_groups_does_not_throw()
    {
        var optimize = new GroupOptimizeViewModel(_s.L, new Reacao.Editor.Document.ModelDocument());
        await optimize.RunAsync(TestContext.Current.CancellationToken);
        optimize.Cancel();
        await optimize.RunAsync(TestContext.Current.CancellationToken);
        Assert.Empty(optimize.Rows);
    }

    [Fact]
    public async Task Second_order_option_gives_a_proposal_that_passes()
    {
        // Vigas biapoiadas sem compressão: com ou sem P-Delta a proposta é a mesma e atende.
        _s.Vm.Session.OpenJson(Beams());
        var first = new GroupOptimizeViewModel(_s.L, _s.Vm.Session.Document);
        Assert.False(first.SecondOrder);
        await first.RunAsync(TestContext.Current.CancellationToken);
        var linear = first.Rows.Single().After;

        var optimize = new GroupOptimizeViewModel(_s.L, _s.Vm.Session.Document) { SecondOrder = true };
        optimize.Cancel();
        await optimize.RunAsync(TestContext.Current.CancellationToken);
        var row = optimize.Rows.Single();
        Assert.True(row.Choice.Ok);
        Assert.Equal(linear, row.After);
    }

    [Fact]
    public async Task Gallery_shed_swapped_in_second_order_passes_every_check()
    {
        // Galpão da galeria (P-Delta ligada): a troca começa em 2ª ordem e, sem convergir, confirma o arranjo final com mais
        // uma análise. Antes o pilar ficava em W 310 x 38,7, escolhido com a viga W 460 antiga, e o painel da alma (NBR 8800
        // 5.7.7) reprovava a 115 % com a viga W 250 da proposta.
        var vm = _s.Vm;
        vm.Registry.Run("file.new");
        vm.Registry.Run("model.generators");
        var g = vm.Generators!;
        g.Kind = g.Kinds.Single(k => k.Key == "shed");
        Assert.True(g.Generate(), g.Summary);
        Assert.True(vm.Registry.Run("loads.wind"));
        vm.Wind!.V0 = "30";
        vm.Wind.GenerateCommand.Execute(null);
        await vm.RunAnalysisAsync();

        var optimize = new GroupOptimizeViewModel(_s.L, vm.Session.Document);
        Assert.True(optimize.SecondOrder);
        optimize.Cancel();
        await optimize.RunAsync(TestContext.Current.CancellationToken);
        // O X da cobertura atravessa a alma da tesoura, não a da terça: contado como corrente, ele engrossava a terça de
        // Ue 300 x 100 x 25 x 2,65 para Ue 200 x 100 x 25 x 4,25, mais pesada que a da galeria.
        Assert.All(optimize.Rows.Where(r => r.Choice.Ok && r.Name.StartsWith("Purlin")), r => Assert.True(r.Choice.MassAfter <= r.Choice.MassBefore, $"{r.Name}: {r.Before} -> {r.After}"));
        vm.Session.History.Execute(optimize.Accept()!);
        await vm.RunAnalysisAsync();
        await vm.OpenMemberChecksAsync();
        var failing = vm.MemberChecks!.Rows.Where(r => r.Result.Status != Reacao.Codes.Design.CheckStatus.Ok)
            .Select(r => $"{r.Section} {r.Result.Utilization:P0} {string.Join(",", r.Result.Checks.Where(c => c.Utilization > 1).Select(c => c.Id))}").Distinct().ToList();
        Assert.True(failing.Count == 0, optimize.Message + " · " + string.Join(" · ", failing));
    }

    [Fact]
    public async Task Truss_shed_swap_reports_the_p_delta_of_the_final_arrangement()
    {
        // Galpão de tesoura de tubo da galeria: a P-Delta de um arranjo intermediário perdia combinações, e a janela dizia que
        // o modelo não estava pronto, embora o arranjo final feche todas na 2ª ordem (o aviso agora vem da última análise).
        var vm = _s.Vm;
        vm.Registry.Run("file.new");
        vm.Registry.Run("model.generators");
        var g = vm.Generators!;
        g.Kind = g.Kinds.Single(k => k.Key == "shed");
        g.ShedTruss = true;
        Assert.True(g.Generate(), g.Summary);
        Assert.True(vm.Registry.Run("loads.wind"));
        vm.Wind!.V0 = "30";
        vm.Wind.GenerateCommand.Execute(null);
        await vm.RunAnalysisAsync();

        var optimize = new GroupOptimizeViewModel(_s.L, vm.Session.Document);
        optimize.Cancel();
        await optimize.RunAsync(TestContext.Current.CancellationToken);
        Assert.DoesNotContain(_s.L["optgroups.pDeltaLost"], optimize.Message);
        vm.Session.History.Execute(optimize.Accept()!);
        await vm.RunAnalysisAsync();
        var set = vm.LastResults!;
        Assert.Equal(set.Model!.Combinations.Count, set.States.Count(s => s.Kind == Reacao.Editor.Results.ResultKind.Combination));
        await vm.OpenMemberChecksAsync();
        Assert.DoesNotContain(vm.MemberChecks!.Rows, r => r.Result.Status != Reacao.Codes.Design.CheckStatus.Ok);
    }

    [Fact]
    public async Task Lost_p_delta_combinations_say_nothing_was_checked_in_second_order()
    {
        // Pedido do coordenador (bateria de galpões, 25/12): a troca com P-Delta que perde combinações não pode parecer pronta.
        _s.Vm.Session.OpenJson(Beams());
        var optimize = new GroupOptimizeViewModel(_s.L, _s.Vm.Session.Document, _ => null) { SecondOrder = true };
        optimize.Cancel();
        // Muitas voltas: o progresso atrasado apagava o resumo final uma vez em cada cem, e o teste falhava no CI.
        for (var i = 0; i < 300; i++)
        {
            await optimize.RunAsync(TestContext.Current.CancellationToken);
            await Task.Yield();
            Assert.Contains(_s.L["optgroups.pDeltaLost"], optimize.Message);
        }

        Assert.DoesNotContain(_s.L["optgroups.firstOrder"], optimize.Message);
    }
}
