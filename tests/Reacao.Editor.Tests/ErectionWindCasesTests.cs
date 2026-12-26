using Reacao.Codes.Nbr;
using Reacao.Codes.Wind;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Os casos do vento na montagem vão para o arquivo como ação de construção, num grupo alternativo próprio, separados
/// do vento nas barras do prédio pronto: as combinações normais e de serviço não os veem.
/// </summary>
public class ErectionWindCasesTests
{
    [Fact]
    public void Erection_cases_get_their_own_group_and_the_construction_occurrence()
    {
        var doc = ModelBridge.FromModel(SampleModels.Frame());
        var members = ModelBridge.ToModel(doc).Members.ToList();
        var made = ErectionWind.Cases(members, Nbr6123.Edition2023, 30, 1, TerrainCategory.III, BuildingClass.A, [0, 90]);
        var d = WindEdits.AddMemberCases(made.Select(m => m.Case).ToList()).Apply(doc);
        var group = Assert.Single(d.LoadGroups, g => g.Name == WindEdits.ErectionGroupName);
        Assert.Equal(LoadGroupRelation.Alternative, group.Relation);
        Assert.Equal(2, group.CaseKeys.Length);
        Assert.All(d.LoadCases.Where(c => group.CaseKeys.Contains(c.Key)), c =>
        {
            Assert.Equal(LoadNature.Wind, c.Nature);
            Assert.Equal(LoadOccurrence.SpecialOrConstruction, c.Occurrence);
        });
        Assert.DoesNotContain(d.LoadGroups, g => g.Name == WindEdits.MemberGroupName);
        // Volta ao modelo do núcleo sem erro de grupo (todos os casos do grupo com a mesma ocorrência).
        Assert.Equal(LoadOccurrence.SpecialOrConstruction, ModelBridge.ToModel(d).LoadCases.First(c => c.Name == "Vento montagem 0°").Occurrence);
    }
}
