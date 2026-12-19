using Reacao.App.ViewModels.Panes;
using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Editor.Editing;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.App.Tests;

/// <summary>Mísulas por cota nas Propriedades de uma viga de concreto (roadmap 4.6c).</summary>
public sealed class HaunchScreenTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    private TextField Field(string label) => _s.Vm.Dock.Properties.Fields.OfType<TextField>().Single(f => f.Label == label);

    [Fact]
    public void Concrete_beam_edits_the_haunches_with_undo_and_steel_does_not_show_them()
    {
        Assert.True(ConcreteSections.TryParse("Ret 20x50", out var p));
        _s.Vm.Session.History.Execute(DrawEdits.AddMember(new Vec3(0, 0, 3), new Vec3(6, 0, 3), p!.ToCoreSection(),
            Concrete.FromFck(30).ToCoreMaterial()));
        var id = _s.Vm.Session.Document.Members.Keys.Single();
        _s.Vm.Interaction.Selection = SelectionSet.Of(members: [id]);

        Assert.Equal("0", Field("Mísula inicial: comprimento").Text);
        var length = Field("Mísula inicial: comprimento");
        length.Text = "1";
        length.CommitCommand.Execute(null);
        Assert.Equal("25", Field("Mísula inicial: altura a mais").Text); // h/2 do vão
        var depth = Field("Mísula inicial: altura a mais");
        depth.Text = "30";
        depth.CommitCommand.Execute(null);
        Assert.Equal("Ret 20x80", _s.Vm.Session.Document.Members[id].Section.Name);

        var end = Field("Mísula final: comprimento");
        end.Text = "5,5";
        end.CommitCommand.Execute(null);
        Assert.Equal("As duas mísulas juntas não cabem no comprimento da barra.", end.Error);

        _s.Vm.Registry.Run("edit.undo");
        Assert.Equal("Ret 20x75", _s.Vm.Session.Document.Members[id].Section.Name);

        _s.Vm.Session.History.Execute(DrawEdits.AddMember(new Vec3(0, 0, 0), new Vec3(4, 0, 0),
            ProfileCatalogs.All.SelectMany(c => c.Profiles).First(x => x.Designation.StartsWith("W 150")).ToCoreSection(),
            SteelGrades.MR250.ToCoreMaterial()));
        var steel = _s.Vm.Session.Document.Members.Keys.Max();
        _s.Vm.Interaction.Selection = SelectionSet.Of(members: [steel]);
        Assert.DoesNotContain(_s.Vm.Dock.Properties.Fields, f => f.Label.StartsWith("Mísula"));
    }
}
