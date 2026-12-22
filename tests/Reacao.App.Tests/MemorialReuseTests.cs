using Reacao.Codes.Memorial;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.App.Tests;

// Resumo e memorial montam o mesmo documento: a segunda vez reaproveita a montagem enquanto resultado e documento são os
// mesmos, e uma edição que mantém os resultados válidos (dados da obra) monta de novo.
public sealed class MemorialReuseTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public async Task Memorial_is_reused_until_the_document_changes()
    {
        _s.Vm.Session.OpenJson(GroupOptimizeTests.Beams());
        _s.Vm.RunAnalysisNow();
        await _s.Vm.OpenProjectSummaryAsync();
        _s.Vm.OpenMemorial();

        var first = await _s.Vm.Memorial!.BuildAsync();
        var second = await _s.Vm.Memorial.BuildAsync();
        Assert.NotNull(first);
        Assert.Same(first.Elements, second!.Elements);
        Assert.Equal(ApostilaLevel.Technical, second.Level);

        _s.Vm.Session.History.Execute(Reacao.Editor.Editing.CriteriaEdits.SetProject(new ProjectInfo { Work = "Obra Nova" }));
        var third = await _s.Vm.Memorial.BuildAsync();
        Assert.NotNull(third);
        Assert.NotSame(first.Elements, third.Elements);
    }
}
