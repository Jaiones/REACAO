using Reacao.App.Localization;
using Reacao.App.Modules.Concreto;
using Reacao.Core.Model;
using Reacao.Editor.Assistant;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Xunit;

namespace Reacao.App.Tests;

// "Lançar no modelo" na aba Escada: a conta e a troca estão em Reacao.Editor.Tests (StairEditsTests) e as reações nas vigas em
// Reacao.Codes.Tests (Format61Tests). Aqui, que os campos chegam em m, que a lista mostra a escada e que apagar funciona.
public sealed class StairLaunchTests
{
    [Fact]
    public void Launching_lists_the_stair_with_its_reactions_and_removes_it()
    {
        var d = ModelDocument.Empty();
        var beam = new Reacao.Core.Model.Section("Ret 20x40", 0.08, 1e-3, 1e-3, 1e-3);
        var concrete = new Material("C25", 25e6, 25);
        var model = new StructuralModel();
        model.AddMember(new Member(7, model.AddNode(1, 0, 0, 0), model.AddNode(2, 5, 0, 0), beam, concrete));
        model.AddMember(new Member(8, model.AddNode(3, 0, 3.72, 1.75), model.AddNode(4, 5, 3.72, 1.75), beam, concrete));
        d = ModelBridge.FromModel(model);
        ConcreteModuleViewModel vm = null!;
        vm = new ConcreteModuleViewModel(new Localizer(), null, edit => vm.Refresh(d = edit.Apply(d)));
        vm.Refresh(d);
        Assert.Equal("Uso", vm.StairLiveCase);

        vm.LaunchStairCommand.Execute(null);
        Assert.Empty(d.Stairs); // sem as vigas, só a mensagem
        Assert.StartsWith("Informe o número", vm.StairLaunchResult, StringComparison.Ordinal);

        vm.SuggestStairBeams([8, 7]);
        Assert.Equal(("7", "8"), (vm.StairBeamA, vm.StairBeamB));
        vm.StairOffset = "0,4";
        vm.LaunchStairCommand.Execute(null);
        var stair = Assert.Single(d.Stairs);
        Assert.Equal((0.12, 1.2, 10, 1.2), (stair.Thickness, stair.Width, stair.Risers, stair.StartLanding));
        Assert.Equal(1.0, stair.Start.X, 9);
        var text = Assert.Single(vm.Stairs).Text;
        Assert.Contains("viga 7", text, StringComparison.Ordinal);
        Assert.Contains("viga 8", text, StringComparison.Ordinal);
        Assert.DoesNotContain("ATENÇÃO", text, StringComparison.Ordinal);

        vm.Stairs[0].Remove.Execute(null);
        Assert.Empty(d.Stairs);
        Assert.Empty(vm.Stairs);
    }
}
