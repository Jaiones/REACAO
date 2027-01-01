using Reacao.App.ViewModels;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.App.Tests;

/// <summary>Perfil deitado pela janela de seção (ADR 0032 e 0046): as inércias trocam de eixo e o desenho vira deitado.</summary>
public sealed class LyingProfilePickerTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public async Task Reopening_the_window_on_a_lying_member_keeps_lying_checked()
    {
        var dialogs = new FakeDialogs();
        _s.Vm.Dialogs = dialogs;
        await _s.Vm.OpenExampleAsync();
        var id = _s.Vm.Session.Document.Members.Keys.First();
        var lying = new SectionPickerViewModel(PtBr, "W 200 x 15,0") { Lying = true }.Result!;
        _s.Vm.Session.History.Execute(Reacao.Editor.Editing.PropertyEdits.SetMembers([id], new Reacao.Editor.Editing.MemberChanges { Section = lying }));

        _s.Vm.Interaction.Selection = Reacao.Editor.Editing.SelectionSet.Of(members: [id]);
        var field = _s.Vm.Dock.Properties.Fields.OfType<Reacao.App.ViewModels.Panes.PickerField>().First();
        await field.PickCommand.ExecuteAsync(null);
        Assert.Equal([true], dialogs.LyingAsked); // antes voltava desmarcada e, ao confirmar, a barra ficava em pé
    }

    private static readonly System.Globalization.CultureInfo PtBr = System.Globalization.CultureInfo.GetCultureInfo("pt-BR");

    [Fact]
    public void Lying_swaps_the_inertias_and_marks_the_axis()
    {
        var vm = new SectionPickerViewModel(PtBr, "W 200 x 15,0");
        var upright = vm.Result!;
        Assert.Equal(SectionAxis.X, upright.AxisOnLocalY);

        vm.Lying = true;
        var lying = vm.Result!;
        Assert.Equal(SectionAxis.Y, lying.AxisOnLocalY);
        Assert.Equal((upright.InertiaZ, upright.InertiaY), (lying.InertiaY, lying.InertiaZ));
        Assert.Equal(upright.Name, lying.Name);
        Assert.True(lying.InertiaY < lying.InertiaZ);
    }
}
