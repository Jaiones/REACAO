using Reacao.App.ViewModels.Panes;
using Reacao.Codes.Design;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.App.Tests;

/// <summary>
/// Galpão de 30 m em tesoura de tubo, do gerador à proposta de ligações: o banzo sobe de parede até aguentar as cartelas dos
/// travamentos (45 kN da NBR 8800), e o nó central, fora do domínio do nó soldado, vem com a cartela. Antes: 31 pendências.
/// </summary>
[Trait("Parte", "longos")]
public sealed class TubeTrussShedTests : IDisposable
{
    private readonly Shell s = new();
    public void Dispose() => s.Dispose();

    [Fact]
    public async Task Tesoura_de_30_m_fecha_com_todas_as_ligacoes()
    {
        var vm = s.Vm;
        vm.Registry.Run("file.new");
        vm.Registry.Run("model.generators");
        var g = vm.Generators!;
        g.Kind = g.Kinds.Single(x => x.Key == "shed");
        (g.ShedTruss, g.ShedSpanText, g.ShedEaveText, g.ShedRidgeText) = (true, "30", "7", "9,5");
        Assert.True(g.Generate(), g.Summary);
        vm.Registry.Run("loads.wind");
        vm.Wind!.V0 = "30";
        vm.Wind.GenerateCommand.Execute(null);
        await vm.RunAnalysisAsync();
        var opt = new GroupOptimizeViewModel(s.L, vm.Session.Document);
        opt.Cancel();
        await opt.RunAsync(TestContext.Current.CancellationToken);
        vm.Session.History.Execute(opt.Accept()!);
        await vm.RunAnalysisAsync();
        vm.Registry.Run("model.connections");
        var c = vm.Connections!;
        await c.ProposeProjectCommand.ExecuteAsync(null);
        Assert.Empty(c.ProjectUnresolved.Select(u => u.Text));
        c.ApproveProjectCommand.Execute(null);
        await vm.RunAnalysisAsync();
        await vm.OpenMemberChecksAsync();
        Assert.All(vm.MemberChecks!.Rows, r => Assert.Equal(CheckStatus.Ok, r.Result.Status));
        Assert.All(new ResultDesignForces(vm.LastResults!).ConnectionChecks(), r => Assert.True(r is { Problem: null, Trail.Verdict.Ok: true }, $"{r.Connection.Id} {r.Problem}"));
    }
}
