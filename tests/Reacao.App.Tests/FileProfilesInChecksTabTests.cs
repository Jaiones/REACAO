using Reacao.Catalogs;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Editor.Catalog;
using Xunit;

namespace Reacao.App.Tests;

// Perfil do usuário que só existe dentro do arquivo (formato 37): a aba de verificação deixava as barras dele "não
// verificadas" por seção sem catálogo, embora o memorial as verificasse (galpão IBLab da v1.0: 347 de 1.023 barras, 01/01).
public sealed class FileProfilesInChecksTabTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public async Task Barra_com_perfil_so_do_arquivo_e_verificada_na_aba()
    {
        var profile = new UserProfile("U aba 140 x 50 x 2,25", "U-dobrado", new Dictionary<string, double> { ["bw"] = 140, ["bf"] = 50, ["t"] = 2.25, ["ri"] = 2.25 });
        var section = UserProfiles.ToCatalog([profile]).Find(profile.Designation).ToCoreSection() with
        {
            Profile = new CatalogReference(UserProfiles.CatalogName, profile.Designation),
        };
        var m = new StructuralModel { ProfileDefinitions = [UserProfiles.ToDefinition(profile)] };
        var steel = Reacao.Catalogs.Materials.SteelGrades.A36.ToCoreMaterial();
        m.AddNode(1, 0, 0, 0);
        m.AddNode(2, 3, 0, 0);
        var beam = m.AddMember(new Member(1, m.GetNode(1), m.GetNode(2), section, steel));
        m.AddSupport(new Support(m.GetNode(1), [true, true, true, true, false, false]));
        m.AddSupport(new Support(m.GetNode(2), [false, true, true, false, false, false]));
        var lc = new LoadCase("G");
        lc.Add(new MemberDistributedLoad(beam, LoadDirection.GlobalZ, -0.3, -0.3));
        m.AddLoadCase(lc);
        m.AddCombination("ELU", (lc, 1.4));

        var vm = _s.Vm;
        vm.Session.OpenJson(ModelFile.ToJson(m));
        await vm.RunAnalysisAsync();
        await vm.OpenMemberChecksAsync();

        var row = Assert.Single(vm.MemberChecks!.Rows);
        Assert.NotEqual(CheckStatus.NotChecked, row.Result.Status);
    }
}
