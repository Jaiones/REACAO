using Reacao.App.ViewModels;
using Reacao.App.ViewModels.Panes;
using Reacao.Catalogs.Profiles;
using Reacao.Core.Model;
using Reacao.Editor.Editing;
using Xunit;

namespace Reacao.App.Tests;

/// <summary>Passo "Disposição" da janela de seção (pedido do consolidador, depois do PR #131 do Catálogo).</summary>
public sealed class SectionArrangementTests : IDisposable
{
    private static readonly System.Globalization.CultureInfo PtBr = System.Globalization.CultureInfo.GetCultureInfo("pt-BR");
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public void Only_valid_arrangements_with_drawing_and_the_assembled_properties()
    {
        // Na mesma tela do perfil: as disposições já estão lá, começando pela simples.
        var vm = new SectionPickerViewModel(PtBr, "U 152 x 12,2");
        Assert.False(vm.IsComposite);

        // As do formato U, sem as que pedem segundo perfil; a primeira é a simples; todas com desenho.
        var profile = vm.Selected!.Profile;
        var expected = CompositeSection.OptionsFor(profile.Shape).Where(o => o.Second != SecondProfile.Required).Select(o => o.Arrangement);
        Assert.Equal(expected, vm.Arrangements.Select(a => a.Option.Arrangement));
        Assert.Equal(CompositeArrangement.Single, vm.Arrangements[0].Option.Arrangement);
        Assert.All(vm.Arrangements, a => Assert.True(a.Outline is not null, a.Option.Arrangement + " sem desenho"));

        // Caixão: ligações da disposição, dados dela, seção montada com o dobro da área.
        var box = vm.Arrangements.Single(a => a.Option.Arrangement == CompositeArrangement.DoubleBox);
        vm.SelectArrangement(box);
        Assert.Equal(box.Option.Connections, vm.Connections.Select(c => c.Value));
        // Soldada: sem os campos das presilhas nem da chapa contínua; com presilhas, os delas aparecem.
        Assert.DoesNotContain(vm.DataFields, f => f.Name.StartsWith("Batten", StringComparison.Ordinal));
        vm.SelectedConnection = vm.Connections.Single(c => c.Value == CompositeConnection.BattenPlates);
        Assert.Contains(vm.DataFields, f => f.Name == nameof(CompositeData.BattenSpacing));
        vm.SelectedConnection = vm.Connections[0];
        Assert.NotNull(vm.Composite);
        Assert.Equal(2 * profile.Properties.Area, vm.Composite!.Properties.Area, 9);
        Assert.Contains(vm.CompositeProperties, r => r.Symbol == "A");
        Assert.NotNull(vm.CompositeOutline);
        Assert.True(vm.CanAccept);
        var result = vm.Result!;
        Assert.Equal(vm.Composite.Name, result.Name);
        Assert.Equal(vm.Composite.Properties.Area, result.Area, 12);

        // Dado inválido: diz o motivo e bloqueia o OK; corrigido, volta.
        var sep = vm.DataFields.FirstOrDefault(f => f.Name == nameof(CompositeData.Separation));
        if (sep is not null)
        {
            sep.Text = "-3";
            Assert.False(vm.CanAccept);
            Assert.NotEmpty(vm.CompositeError);
            sep.Text = "0";
            Assert.True(vm.CanAccept);
        }

        // Outro U: a disposição escolhida fica; voltando à simples, sai o perfil.
        var other = vm.Profiles.First(p => p.Profile != profile);
        vm.Selected = other;
        Assert.Equal(CompositeArrangement.DoubleBox, vm.SelectedArrangement!.Option.Arrangement);
        Assert.True(vm.IsComposite);
        vm.SelectArrangement(vm.Arrangements[0]);
        Assert.Equal(other.Designation, vm.Result!.Name);
    }

    [Fact]
    public async Task Choosing_an_arrangement_in_the_inspector_is_one_undo_step()
    {
        var dialogs = new FakeDialogs();
        _s.Vm.Dialogs = dialogs;
        await _s.Vm.OpenExampleAsync();
        var id = _s.Vm.Session.Document.Members.Keys.First();
        var before = _s.Vm.Session.Document.Members[id].Section;
        _s.Vm.Interaction.Selection = SelectionSet.Of(members: [id]);

        var picker = new SectionPickerViewModel(PtBr, "U 152 x 12,2");
        picker.SelectArrangement(picker.Arrangements.Single(a => a.Option.Arrangement == CompositeArrangement.DoubleBox));
        dialogs.Sections.Enqueue(picker.Result!);
        var field = Assert.IsType<PickerField>(_s.Vm.Dock.Properties.Fields.Single(f => f.Label == "Seção"));
        await field.PickCommand.ExecuteAsync(null);

        Assert.Equal(picker.Composite!.Name, _s.Vm.Session.Document.Members[id].Section.Name);
        _s.Vm.Registry.Run("edit.undo");
        Assert.Equal(before, _s.Vm.Session.Document.Members[id].Section);
    }

    [Fact]
    public async Task The_section_button_sets_the_selected_members_in_one_undo_step()
    {
        // Tela de 08/12 (noite), item 5: o botão Seção da aba Modelo deixou de ser "em desenvolvimento".
        var dialogs = new FakeDialogs();
        _s.Vm.Dialogs = dialogs;
        await _s.Vm.OpenExampleAsync();
        var ids = _s.Vm.Session.Document.Members.Keys.Take(3).ToList();
        var before = ids.Select(i => _s.Vm.Session.Document.Members[i].Section).ToList();
        Assert.False(_s.Vm.Registry.Get("model.section").IsEnabled);
        _s.Vm.Interaction.Selection = SelectionSet.Of(members: ids);
        Assert.True(_s.Vm.Registry.Get("model.section").IsEnabled);

        var chosen = new SectionPickerViewModel(PtBr, "U 152 x 12,2").Result!;
        dialogs.Sections.Enqueue(chosen);
        await _s.Vm.AssignSectionAsync();
        Assert.All(ids, i => Assert.Equal(chosen, _s.Vm.Session.Document.Members[i].Section));
        _s.Vm.Registry.Run("edit.undo");
        Assert.Equal(before, ids.Select(i => _s.Vm.Session.Document.Members[i].Section));
    }

    [Fact]
    public void The_result_carries_the_four_parts_and_reopens_on_the_same_choice()
    {
        var vm = new SectionPickerViewModel(PtBr, "U 152 x 12,2");
        vm.SelectArrangement(vm.Arrangements.Single(a => a.Option.Arrangement == CompositeArrangement.DoubleBox));
        vm.SelectedConnection = vm.Connections.Single(c => c.Value == CompositeConnection.BattenPlates);
        vm.DataFields.Single(f => f.Name == nameof(CompositeData.BattenSpacing)).Text = "550";
        var reference = vm.Result!.Profile!;
        Assert.Equal(("U 152 x 12,2", "DoubleBox", "BattenPlates"), (reference.Designation, reference.Arrangement, reference.Connection));
        Assert.Equal(550, reference.Data![nameof(CompositeData.BattenSpacing)]);

        var again = new SectionPickerViewModel(PtBr, vm.Result.Name);
        again.OpenComposite(reference);
        Assert.True(again.IsComposite);
        Assert.Equal(CompositeArrangement.DoubleBox, again.SelectedArrangement!.Option.Arrangement);
        Assert.Equal(CompositeConnection.BattenPlates, again.SelectedConnection!.Value);
        Assert.Equal("550", again.DataFields.Single(f => f.Name == nameof(CompositeData.BattenSpacing)).Text);
        Assert.Equal(vm.Result, again.Result);
    }

    [Fact]
    public void Second_profile_is_offered_saved_and_reopened()
    {
        // I com U de capa: a disposição pede o segundo perfil e já vem com um U que monta.
        var vm = new SectionPickerViewModel(PtBr, "W 200 x 15,0");
        vm.SelectArrangement(vm.Arrangements.Single(a => a.Option.Arrangement == CompositeArrangement.CapChannel));
        Assert.True(vm.HasSecond);
        Assert.DoesNotContain(vm.SecondChoices, c => c.Value is null);
        Assert.True(vm.Composite is not null, vm.CompositeError + " / " + vm.SelectedSecond?.Label);
        Assert.Equal(vm.SelectedSecond!.Value, vm.Composite!.Second);
        var reference = vm.Result!.Profile!;
        Assert.Equal(vm.SelectedSecond.Value!.Designation, reference.Second);

        var again = new SectionPickerViewModel(PtBr, vm.Result.Name);
        again.OpenComposite(reference);
        Assert.Equal(CompositeArrangement.CapChannel, again.SelectedArrangement!.Option.Arrangement);
        Assert.Equal(vm.Result, again.Result);

        // Duplo de peças diferentes: "o mesmo perfil" primeiro; outro da família muda a área.
        var pair = new SectionPickerViewModel(PtBr, "U 152 x 12,2");
        pair.SelectArrangement(pair.Arrangements.Single(a => a.Option.Arrangement == CompositeArrangement.DoubleBox));
        Assert.Null(pair.SecondChoices[0].Value);
        var area = pair.Composite!.Properties.Area;
        // A lista só traz os que montam: o caixão pede a mesma altura.
        Assert.All(pair.SecondChoices.Skip(1), c => Assert.Equal(pair.Selected!.Profile.Properties.Height, c.Value!.Properties.Height, 6));
        var other = pair.SecondChoices.First(c => c.Value is { } p && p != pair.Selected!.Profile);
        pair.SelectedSecond = other;
        Assert.Equal(other.Value, pair.Composite!.Second);
        Assert.NotEqual(area, pair.Composite.Properties.Area);

        // Disposição de um perfil só: sem a escolha.
        pair.SelectArrangement(pair.Arrangements[0]);
        Assert.False(pair.HasSecond);
    }

    [Fact]
    public void Every_arrangement_of_every_shape_has_a_drawing_and_builds_with_the_defaults()
    {
        // Tela de 08/12 (noite), item 3: "Com chapas laterais" e "Com mísula" vinham sem desenho.
        var missing = new List<string>();
        foreach (var profile in ProfileCatalogs.All.SelectMany(c => c.Profiles).GroupBy(p => p.Shape).Select(g => g.ElementAt(g.Count() / 2)))
        {
            var vm = new SectionPickerViewModel(PtBr, profile.Designation);
            if (vm.Selected?.Profile != profile)
                continue;
            foreach (var tile in vm.Arrangements.ToList())
            {
                vm.SelectArrangement(tile);
                if (tile.Outline is null || vm.Composite is null && tile.Option.Arrangement != CompositeArrangement.Single)
                    missing.Add($"{profile.Designation} / {tile.Option.Arrangement}: {vm.CompositeError}");
            }
        }

        Assert.True(missing.Count == 0, string.Join("\n", missing));
    }
}
