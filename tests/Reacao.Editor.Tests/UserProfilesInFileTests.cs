using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Editor.Catalog;
using Reacao.Editor.Scene;
using Reacao.Editor.Session;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Perfis do usuário dentro do arquivo (formato 37): quem grava leva só os perfis usados; quem abre em outro
/// computador, sem o cadastro, acha o perfil; o do arquivo vale sobre o do computador de mesmo nome.
/// </summary>
public sealed class UserProfilesInFileTests
{
    private static UserProfile Vs(double d) =>
        new("VS teste", "I", new Dictionary<string, double> { ["d"] = d, ["bf"] = 200, ["tw"] = 8, ["tf"] = 12.5 });

    [Fact]
    public void Perfil_do_usuario_vai_no_arquivo_e_abre_em_outro_computador()
    {
        var here = new UserProfileRegistry();
        here.Set([Vs(400), new UserProfile("Sem uso", "T", new Dictionary<string, double> { ["d"] = 100, ["bf"] = 100, ["tw"] = 6, ["tf"] = 8 })]);
        var session = new DocumentSession { Profiles = here };
        session.New();
        // Com o registro compartilhado a referência sai do ToCoreSection; aqui o registro é do teste.
        var section = here.Catalog!.Find("VS teste").ToCoreSection() with { Profile = new CatalogReference(UserProfiles.CatalogName, "VS teste") };
        session.History.Execute(Editing.DrawEdits.AddMember(new Vec3(0, 0, 0), new Vec3(6, 0, 0), section, SteelGrades.MR250.ToCoreMaterial()));

        var path = Path.Combine(Path.GetTempPath(), $"perfis-{Guid.NewGuid():N}.reacao");
        try
        {
            session.Save(path);
            var saved = ModelFile.Load(path);
            var definition = Assert.Single(saved.ProfileDefinitions); // só o usado
            Assert.Equal(("VS teste", "I", "aco", 400.0), (definition.Designation, definition.Shape, definition.Material, definition.Dimensions["d"]));

            // Outro computador, sem cadastro.
            var there = new UserProfileRegistry();
            new DocumentSession { Profiles = there }.Open(path);
            Assert.Equal(section.Area, there.Catalog!.Find("VS teste").Properties.Area, 12);

            // O computador tem um "VS teste" diferente: vale o do arquivo, e o cadastro local fica como estava.
            var other = new UserProfileRegistry();
            other.Set([Vs(600)]);
            new DocumentSession { Profiles = other }.Open(path);
            Assert.Equal(section.Area, other.Catalog!.Find("VS teste").Properties.Area, 12);
            Assert.Equal(600, Assert.Single(other.Profiles).Dimensions["d"]);

            // Projeto novo: os perfis do arquivo saem.
            new DocumentSession { Profiles = other }.New();
            Assert.Empty(other.FromFile);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Conversao_ida_e_volta_com_madeira()
    {
        var p = new UserProfile("Chata D30", "chata", new Dictionary<string, double> { ["b"] = 160, ["t"] = 60 },
            Catalogs.Profiles.ProfileMaterial.Timber, "D30");
        var d = UserProfiles.ToDefinition(p);
        Assert.Equal(("madeira", "D30"), (d.Material, d.TimberClass));
        var back = UserProfiles.FromDefinition(d);
        Assert.Equal((p.Designation, p.ShapeKey, p.Material, p.TimberClass), (back.Designation, back.ShapeKey, back.Material, back.TimberClass));
        Assert.Null(UserProfiles.ToDefinition(Vs(400)).TimberClass);
    }
}
