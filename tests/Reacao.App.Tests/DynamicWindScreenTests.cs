using Reacao.Core.IO;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.App.Tests;

// Tela do vento dinâmico: a torre de 10 pavimentos de DynamicWindRunTests (30 m, 20 t por pavimento num caso permanente).
// V0 vem do vento do projeto; o caso calculado entra no modelo num passo de desfazer. Torre baixa (h < 25 m) fica fora das
// Figuras 20 a 24 e a tela mostra a mensagem da norma.
public sealed class DynamicWindScreenTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    internal static string Tower(int storeys, double tonnes = 20)
    {
        var m = new StructuralModel();
        var steel = new Material("aço", 2.0e8, 78.5, 7.7e7, 1.2e-5, 7.85);
        var section = new Section("pilar", 0.1, 8e-3, 8e-3, 1.6e-2);
        var nodes = Enumerable.Range(0, storeys + 1).Select(k => m.AddNode(k + 1, 0, 0, 3.0 * k)).ToList();
        for (var k = 0; k < storeys; k++)
            m.AddMember(new Member(k + 1, nodes[k], nodes[k + 1], section, steel));
        m.AddSupport(Support.Fixed(nodes[0]));
        var dead = new LoadCase("G") { Nature = LoadNature.Permanent };
        foreach (var n in nodes.Skip(1))
            dead.Add(new NodalLoad(n, Fz: -tonnes * 9.80665));
        m.AddLoadCase(dead);
        m.Wind = new WindSettings { V0 = 40, Category = "III" };
        return ModelFile.ToJson(m);
    }

    [Fact]
    public async Task Computes_the_first_mode_case_and_saves_it()
    {
        _s.Vm.Session.OpenJson(Tower(10));
        Assert.True(_s.Vm.Registry.Run("loads.dynamicWind"));
        var vm = _s.Vm.DynamicWind!;
        Assert.Equal("40", vm.V0);
        Assert.Equal(Reacao.Codes.Nbr.TerrainCategory.III, vm.Category.Value);
        vm.Width = "10";
        vm.Type = vm.Types.First(t => t.Value >= 0.01);

        await vm.ComputeAsync();

        Assert.Equal("", vm.Error);
        Assert.Equal(10, vm.Rows.Count);
        Assert.NotEmpty(vm.Warnings); // só o 1º modo
        vm.SaveCommand.Execute(null);
        var saved = Assert.Single(_s.Vm.Session.Document.LoadCases, c => c.Nature == LoadNature.Wind);
        Assert.Equal(10, saved.Loads.Count);
        Assert.Contains("Sem 2º modo", vm.Summary, StringComparison.Ordinal); // 2º modo fora da Figura 25 com 20 t
        _s.Vm.Session.History.Undo();
        Assert.DoesNotContain(_s.Vm.Session.Document.LoadCases, c => c.Nature == LoadNature.Wind);
    }

    [Fact]
    public async Task Low_building_shows_the_code_message()
    {
        _s.Vm.Session.OpenJson(Tower(5));
        Assert.True(_s.Vm.Registry.Run("loads.dynamicWind"));
        var vm = _s.Vm.DynamicWind!;
        vm.Type = vm.Types.First(t => t.Value >= 0.01);
        await vm.ComputeAsync();
        Assert.NotEqual("", vm.Error);
        Assert.Empty(vm.Rows);
    }
}
