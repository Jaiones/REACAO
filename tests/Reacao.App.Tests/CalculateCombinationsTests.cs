using Reacao.Core.Model;
using Reacao.Editor.Editing;
using Xunit;

namespace Reacao.App.Tests;

// Teste de usuário novo (22/12): o prédio calculado sem combinações não passava na verificação do aço ("calcule com pelo
// menos uma combinação última"). Calcular gera as da NBR 8681 quando o projeto não tem nenhuma.
public sealed class CalculateCombinationsTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public async Task Calculating_without_combinations_generates_the_nbr8681_ones_first()
    {
        var vm = _s.Vm;
        vm.Registry.Run("file.new");
        vm.Registry.Run("model.generators");
        var g = vm.Generators!;
        g.Refresh();
        vm.Session.History.Execute(GeneratorEdits.PlaneFrame(new(0, 0, 0), [6], [3], false, g.ColumnSection!, g.BeamSection!, g.Material!,
            SupportType.Fixed));
        Assert.Empty(vm.Session.Document.Combinations);
        var expected = CombinationEdits.Nbr8681(vm.Session.Document).Entries;
        Assert.NotEmpty(expected);

        await vm.RunAnalysisAsync();
        Assert.True(vm.HasResults);
        Assert.Equal(expected.Select(c => c.Name), vm.Session.Document.Combinations.Select(c => c.Name));
        Assert.EndsWith(_s.L.Format("analysis.combinationsGenerated", expected.Count), vm.Message, StringComparison.Ordinal);

        // Com combinação no projeto, Calcular não mexe nelas.
        vm.Session.History.Execute(PropertyEdits.ReplaceGenerated([]));
        vm.Session.History.Execute(PropertyEdits.AddCombination("Minha", [new(vm.Session.Document.LoadCases[0].Key, 1.4)]));
        await vm.RunAnalysisAsync();
        Assert.Equal("Minha", Assert.Single(vm.Session.Document.Combinations).Name);
    }
}
