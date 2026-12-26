using Reacao.Catalogs;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Memorial;
using Reacao.Core.Model;
using Reacao.Editor.Catalog;
using Reacao.Editor.Document;
using Reacao.Editor.Reports;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

// Perfil do usuário que só existe dentro do arquivo (formato 37): o memorial montado fora da tela (varredura dos projetos,
// Comparar revisões com a revisão antiga) deixava as barras dele "não verificadas" por seção sem catálogo. Achado da
// comparação de memoriais de 26/12: as 347 barras U 140 x 50 x 2,25 do galpão IBLab 10 x 20 m.
public sealed class MemorialFileProfilesTests
{
    [Fact]
    public void Barra_com_perfil_so_do_arquivo_e_verificada_no_memorial()
    {
        var profile = new UserProfile("U teste 140 x 50 x 2,25", "U-dobrado", new Dictionary<string, double> { ["bw"] = 140, ["bf"] = 50, ["t"] = 2.25, ["ri"] = 2.25 });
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
        var doc = ModelBridge.FromModel(m);
        Assert.Single(doc.ProfileDefinitions);

        var set = AnalysisRunner.Run(doc, 1, TestContext.Current.CancellationToken);
        var memorial = ProjectMemorial.Build(ModelBridge.ToModel(doc), set, ApostilaLevel.Technical);
        Assert.DoesNotContain("não veio de um perfil de catálogo", memorial.ToHtml());
    }
}
