using Reacao.Codes.Concrete;
using Reacao.Codes.Design;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.App.Tests;

// Exemplo do prédio de concreto da aba Arquivo (montado em ExampleModelsTests, no Editor): aberto e calculado, as vigas, os
// pilares e as sapatas atendem; o exemplo mostra o módulo Concreto e o módulo Fundações sem nada a corrigir.
public sealed class ConcreteExampleTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public async Task Concrete_example_members_and_footings_pass()
    {
        await _s.Vm.OpenExampleAsync("predio-concreto.reacao");
        _s.Vm.RunAnalysisNow();
        var model = ModelBridge.ToModel(_s.Vm.Session.Document);
        var forces = new ResultDesignForces(_s.Vm.ResultsView.Set);
        var members = new ConcreteMemberDesigner().Check(model, forces, null, TestContext.Current.CancellationToken);
        Assert.Equal(model.Members.Count, members.Count);
        Assert.All(members, r => Assert.Equal(CheckStatus.Ok, r.Status));
        var footings = FoundationChecks.Run(model, _s.Vm.ResultsView.Set);
        Assert.Equal(9, footings.Count);
        Assert.All(footings, f => Assert.Equal(CheckStatus.Ok, f.Result.Status));
    }
}
