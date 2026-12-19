using Reacao.App.Localization;
using Reacao.App.Settings;
using Reacao.App.ViewModels;
using Reacao.App.ViewModels.Panes;
using Reacao.Editor.Catalog;
using Xunit;

namespace Reacao.App.Tests;

// Cadastro de perfis do usuário: formulário, prévia, gravação no arquivo ao lado das preferências e a biblioteca da
// escolha de seção. As propriedades vêm de Reacao.Catalogs (ver UserProfilesTests no editor).

public sealed class UserProfilesWorkflowTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    private UserProfilesViewModel U => _s.Vm.UserProfiles!;

    private void Type(string name, string text) => U.Dimensions.Single(d => d.Name == name).Text = text;

    private void FillLippedChannel(string designation)
    {
        U.Shape = U.Shapes.Single(s => s.Value.Key == "UE-dobrado");
        U.Designation = designation;
        Type("bw", "150");
        Type("bf", "60");
        Type("D", "20");
        Type("t", "2,25");
    }

    [Fact]
    public void User_profiles_open_inside_the_profile_library()
    {
        Assert.Null(_s.Vm.Registry.All.FirstOrDefault(c => c.Id == "model.userProfiles"));
        _s.Vm.OpenUserProfiles();
        Assert.Contains(_s.Vm.Criteria!, _s.Vm.Dock.Views!.VisibleDockables!);
        Assert.Equal((int)Reacao.App.ViewModels.Panes.CriteriaSection.Library, _s.Vm.Criteria!.SelectedSection);
        Assert.Equal(1, _s.Vm.Criteria.LibraryPage);
        Assert.Equal("Perfis do usuário", U.Title);
        Assert.False(U.HasProfiles);
        Assert.Equal("Novo perfil", U.Heading);
        Assert.EndsWith(UserProfileStore.FileName, U.FilePath);
    }

    [Fact]
    public void Preview_follows_the_dimensions_and_suggests_the_bend_radius()
    {
        _s.Vm.OpenUserProfiles();
        FillLippedChannel("");
        // Sem designação a prévia já aparece; o aviso é só para gravar.
        Assert.NotNull(U.Outline);
        Assert.Equal("Informe a designação para gravar.", U.Error);
        Assert.False(U.CanSave);
        Assert.Equal("sugerido: 2,25", U.Dimensions.Single(d => d.Name == "ri").Placeholder);
        Assert.Contains(U.Properties, p => p.Symbol == "A");

        U.Designation = "Ue 150 x 60 x 20 x 2,25 especial";
        Assert.True(U.CanSave);
        // O raio em branco entra com o sugerido (ri = t).
        Assert.Equal(2.25, U.Current().Dimensions["ri"]);

        Type("bf", "6o");
        Assert.Equal("A cota bf não é um número.", U.Error);
        Assert.Null(U.Outline);
        Assert.Empty(U.Properties);
    }

    [Fact]
    public void Saved_profile_goes_to_the_file_the_library_and_comes_back_on_next_start()
    {
        _s.Vm.OpenUserProfiles();
        FillLippedChannel("Ue especial");
        Assert.True(U.Save());
        Assert.Equal("Perfil Ue especial cadastrado.", U.Message);
        Assert.True(File.Exists(_s.Vm.ProfileStore.Path));
        Assert.Single(U.Profiles);
        Assert.True(U.IsEditing);

        // A escolha de seção encontra o perfil pela busca, na série do usuário.
        var picker = new SectionPickerViewModel(_s.L.Culture, library: _s.Vm.UserProfileRegistry.Library) { Search = "especial" };
        var item = Assert.Single(picker.Profiles);
        Assert.Equal("Ue especial", item.Designation);
        picker.Selected = item;
        Assert.Equal("Ue especial", picker.Result!.Name);

        // A ferramenta Barra também oferece o perfil.
        Assert.Contains(_s.Vm.Tools.Options.Sections, x => x.Name == "Ue especial");

        // Nova sessão do programa com as mesmas preferências: o perfil volta.
        var again = new MainWindowViewModel(new Localizer(), _s.Store, _s.Theme);
        Assert.Equal("Ue especial", Assert.Single(again.UserProfileRegistry.Profiles).Designation);
    }

    [Fact]
    public void Edit_rename_duplicate_and_delete()
    {
        _s.Vm.OpenUserProfiles();
        FillLippedChannel("Ue A");
        U.Save();

        U.Duplicate();
        Assert.False(U.IsEditing);
        Assert.Equal("Ue A (cópia)", U.Designation);
        U.Designation = "Ue B";
        Type("t", "3");
        U.Save();
        Assert.Equal(2, U.Profiles.Count);

        // Renomear o perfil aberto não cria outro.
        U.Selected = U.Profiles.Single(p => p.Designation == "Ue A");
        Assert.Equal("Editando Ue A", U.Heading);
        Assert.Equal("150", U.Dimensions.Single(d => d.Name == "bw").Text);
        U.Designation = "Ue A1";
        Assert.True(U.Save());
        Assert.Equal(["Ue A1", "Ue B"], U.Profiles.Select(p => p.Designation));
        Assert.Equal("Perfil Ue A1 atualizado.", U.Message);

        // Nome repetido não grava.
        U.Designation = "ue b";
        Assert.False(U.CanSave);
        Assert.False(U.Save());

        U.Selected = U.Profiles.Single(p => p.Designation == "Ue B");
        Assert.True(U.Delete());
        Assert.Equal("Ue A1", Assert.Single(_s.Vm.UserProfileRegistry.Profiles).Designation);
        Assert.False(U.IsEditing);
    }

    [Fact]
    public void Changing_the_shape_keeps_dimensions_with_the_same_name()
    {
        _s.Vm.OpenUserProfiles();
        FillLippedChannel("X");
        U.Shape = U.Shapes.Single(s => s.Value.Key == "U-dobrado");
        Assert.Equal(["bw", "bf", "t", "ri"], U.Dimensions.Select(d => d.Name));
        Assert.Equal("60", U.Dimensions.Single(d => d.Name == "bf").Text);
        Assert.NotNull(U.Outline);
    }

    [Fact]
    public void Unreadable_file_starts_empty_and_says_why()
    {
        var store = UserProfileStore.Beside(_s.Store);
        Directory.CreateDirectory(Path.GetDirectoryName(store.Path)!);
        File.WriteAllText(store.Path, "{ não é json");
        var vm = new MainWindowViewModel(new Localizer(), _s.Store, _s.Theme);
        Assert.Empty(vm.UserProfileRegistry.Profiles);
        Assert.StartsWith("Os perfis do usuário não foram carregados", vm.Message);
    }

    [Fact]
    public void Material_and_timber_class_change_the_mass_and_are_saved()
    {
        _s.Vm.OpenUserProfiles();
        U.Shape = U.Shapes.Single(s => s.Value.Key == "chata");
        U.Designation = "Tábua 150x50";
        Type("b", "150");
        Type("t", "50");
        Assert.False(U.IsTimber);
        Assert.Equal("58,88", U.Properties.Single(p => p.Symbol == "m").Value); // 0,0075 m² × 7850 kg/m³

        U.Material = U.Materials.Single(m => m.Value == Reacao.Catalogs.Profiles.ProfileMaterial.Timber);
        Assert.True(U.IsTimber);
        Assert.Equal("4,50", U.Properties.Single(p => p.Symbol == "m").Value); // sem classe: 600 kg/m³
        U.TimberClass = U.TimberClassChoices.Single(c => c.Value == "D30");
        Assert.Equal("4,69", U.Properties.Single(p => p.Symbol == "m").Value); // D30: 625 kg/m³

        Assert.True(U.Save());
        var saved = _s.Vm.UserProfileRegistry.Profiles.Single();
        Assert.Equal(Reacao.Catalogs.Profiles.ProfileMaterial.Timber, saved.Material);
        Assert.Equal("D30", saved.TimberClass);
        Assert.Contains("Madeira D30", U.Profiles.Single().Shape);

        U.NewProfile();
        Assert.False(U.IsTimber);
        U.Edit(saved);
        Assert.Equal("D30", U.TimberClass!.Value);
    }

    [Fact]
    public void Rail_and_z_variants_are_offered_with_their_own_labels()
    {
        _s.Vm.OpenUserProfiles();
        U.Shape = U.Shapes.Single(s => s.Value.Key == "trilho");
        Assert.Equal("", U.Dimensions.Single(d => d.Name == "i").Unit);
        Assert.Equal("mm", U.Dimensions.Single(d => d.Name == "h").Unit);
        Assert.Equal("Largura do patim", U.Dimensions.Single(d => d.Name == "b").Label);
        Assert.Contains(U.Shapes, s => s.Label.EndsWith("enrijecedor a 45°") && s.Value.LipAngle == 45);
        Assert.DoesNotContain(U.Shapes, s => s.Label.Contains('['));
        Assert.All(U.Shapes.SelectMany(s => s.Value.Dimensions), d => Assert.DoesNotContain("[", U.L["userProfiles.dim." + d.Name]));
    }
}
