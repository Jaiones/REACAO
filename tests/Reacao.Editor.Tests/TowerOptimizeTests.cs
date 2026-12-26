using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Nbr;
using Reacao.Codes.Wind;
using Reacao.Core.Model;
using Reacao.Editor.Catalog;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Torre da galeria (quadrada, faces de 3 m na base e 1,5 m no topo, K de cantoneiras, painéis de ~2,5 m) com vento de torre
/// reticulada (NBR 6123:2023, Seção 8, 0°, 45° e 90°, categoria III, classe B) passada pela troca pelo mais leve: de 10 a
/// 30 m e de V0 30 a 45 m/s todo grupo acha perfil; numa torre de 80 m, alta demais para essa base, a troca diz por que
/// nenhum perfil atende (o que reprova no mais pesado da família e em qual barra), em vez de só "nenhum atende".
/// </summary>
public class TowerOptimizeTests
{
    private static ModelDocument Tower(double height, double v0)
    {
        static Section Find(string n) => ProfileCatalogs.FindAll(n).First().ToCoreSection();
        var panels = (int)Math.Round(height / 2.5);
        var d = GeneratorEdits.Tower(new Vec3(0, 0, 0), 4, 3, 1.5, height, panels, TowerBracing.K, Find("L 101,60 x 9,53"), Find("L 76,20 x 6,35"),
            Find("L 76,20 x 6,35"), SteelGrades.MR250.ToCoreMaterial()).Apply(ModelDocument.Empty());
        var m = ModelBridge.ToModel(d);
        var q = MemberWindLoads.Pressure(Nbr6123.Edition2023, v0, 1, TerrainCategory.III, BuildingClass.B, 2);
        var g = m.AddLoadCase(new LoadCase("G", includeSelfWeight: true));
        foreach (var a in new[] { 0.0, 45, 90 })
        {
            var w = MemberWindLoads.Tower($"V{a}", m.Members, Nbr6123.Edition2023, TowerSection.Square, q, a);
            m.AddLoadCase(w.Case);
            m.AddCombination(new LoadCombination($"ELU V{a}", [(g, 1.0), (w.Case, 1.4)]) { Kind = CombinationKind.UltimateNormal });
            m.AddCombination(new LoadCombination($"ELU G V{a}", [(g, 1.25), (w.Case, 1.4)]) { Kind = CombinationKind.UltimateNormal });
        }

        return ModelBridge.FromModel(m);
    }

    [Theory]
    [InlineData(10, 30)]
    [InlineData(10, 45)]
    [InlineData(15, 30)]
    [InlineData(15, 45)]
    [InlineData(20, 30)]
    [InlineData(20, 45)]
    [InlineData(30, 30)]
    [InlineData(30, 45)]
    public void Troca_acha_perfil_em_toda_torre_da_faixa(double height, double v0)
    {
        var doc = Tower(height, v0);
        var r = GroupOptimizer.Run(doc, GroupOptimizer.ByRole(doc), cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(r.Converged);
        Assert.Equal(3, r.Groups.Count); // pernas, horizontais e diagonais
        Assert.All(r.Groups, g => Assert.True(g.Ok, $"{g.Name}: {g.Reason}"));
        Assert.All(r.Groups, g => Assert.Null(g.Reason));
    }

    [Fact]
    public void Torre_alta_demais_diz_por_que_nenhum_perfil_atende()
    {
        var doc = Tower(80, 45);
        var r = GroupOptimizer.Run(doc, GroupOptimizer.ByRole(doc), cancellationToken: TestContext.Current.CancellationToken);
        var legs = r.Groups.Single(g => g.Name.StartsWith("Column", StringComparison.Ordinal));
        Assert.False(legs.Ok);
        Assert.StartsWith("nem o mais pesado da família (L 203,20 x 19,05) atende:", legs.Reason);
        Assert.Contains("% na barra ", legs.Reason);
    }
}
