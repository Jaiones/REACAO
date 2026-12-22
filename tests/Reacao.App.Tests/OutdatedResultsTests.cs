using Reacao.App.ViewModels;
using Reacao.Editor.Editing;
using Xunit;

namespace Reacao.App.Tests;

// Uma verificação que ficou aberta continuava dizendo "63 atendem", com o 3D verde, depois de trocar o modelo, e o memorial
// saía com os esforços do cálculo velho. Editar tem de marcar, desfazer tem de devolver, calcular de novo não pode limpar
// a marca de quem não foi refeito.
public sealed class OutdatedResultsTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public async Task Open_checks_and_the_memorial_do_not_pass_old_results_as_current()
    {
        var vm = _s.Vm;
        await vm.OpenExampleAsync(MainWindowViewModel.FullExample);
        vm.RunAnalysisNow();
        await vm.OpenMemberChecksAsync();
        vm.OpenResultTables();
        var checks = vm.MemberChecks!;
        var title = checks.Title;
        Assert.NotNull(vm.Display.MemberColorOverride);

        vm.Session.History.Execute(DrawEdits.Move(SelectionSet.Of(members: [vm.Session.Document.Members.Keys.First()]), new(0.1, 0, 0)));
        Assert.Equal(title + " · desatualizado", checks.Title);
        Assert.EndsWith(" · desatualizado", vm.ResultTables!.Title);
        Assert.Null(vm.Display.MemberColorOverride);
        vm.OpenMemorial();
        Assert.Null(await vm.Memorial!.BuildAsync());

        vm.Undo();
        Assert.Equal(title, checks.Title);
        Assert.Same(checks.Colors, vm.Display.MemberColorOverride);

        vm.Redo();
        vm.RunAnalysisNow();
        Assert.Equal(title + " · desatualizado", checks.Title); // a verificação ainda é do cálculo anterior
        Assert.False(vm.ResultsView.DesignView); // e a barra de resultados do cálculo novo aparece
        Assert.DoesNotContain("desatualizado", vm.ResultTables!.Title); // as tabelas acompanham o cálculo novo

        await vm.OpenMemberChecksAsync();
        Assert.Equal(title, vm.MemberChecks!.Title);
        Assert.NotNull(vm.Display.MemberColorOverride);
    }
}
