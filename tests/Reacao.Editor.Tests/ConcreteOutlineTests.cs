using Reacao.Catalogs;
using Reacao.Catalogs.Profiles;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Seções de concreto paramétricas (ADR 0060) desenhadas em perfil real: a designação vira o contorno do catálogo, com a
/// mesma área da seção (não ficam só como linha).
/// </summary>
public sealed class ConcreteOutlineTests
{
    [Theory]
    [InlineData("Ret 20x50", 1)]
    [InlineData("Cir Ø40", 1)]
    [InlineData("T 20x60 mesa 80x12", 1)]
    [InlineData("L 20x60 mesa 50x12", 1)]
    [InlineData("I 20x80 mesas 60x15 40x20", 1)]
    [InlineData("Ret 60x120 vazada 15", 2)]
    [InlineData("Cir Ø60 vazada 10", 2)]
    [InlineData("Caixão 300x180 lajes 25 20 almas 30 células 2", 3)]
    public void Concreto_desenhado_pelo_contorno_com_a_area_da_secao(string name, int loops)
    {
        var profile = ProfileCatalogs.FindAll(name).Single();
        var outline = new CatalogOutlineSource().Find(profile.ToCoreSection());
        Assert.NotNull(outline);
        Assert.Equal(loops, outline!.Loops.Count);
        // Os círculos são polígonos no contorno: área dentro de 0,1 %.
        Assert.Equal(1, outline.Area / profile.Properties.Area, 3);
    }

    [Fact]
    public void Misula_por_cota_desenha_cada_estacao()
    {
        // Viga 20x50 de 6 m com mísulas de 1 m nos dois apoios: cada estação é uma seção retangular de altura própria.
        var span = ProfileCatalogs.FindAll("Ret 20x50").Single();
        var stations = ConcreteSections.HaunchStations(span, 6, (1.0, 300), (1.0, 300));
        Assert.True(stations.Select(s => s.Profile.Properties.Area).Distinct().Count() > 1);
        Assert.All(stations, s =>
        {
            var outline = new CatalogOutlineSource().Find(s.Profile.ToCoreSection());
            Assert.NotNull(outline);
            Assert.Equal(s.Profile.Properties.Area, outline!.Area, 9);
            Assert.Equal(s.Profile.Dimensions["h"] * 1e-3, outline.Loops[0].Points.Max(p => p.V) - outline.Loops[0].Points.Min(p => p.V), 9);
        });
    }
}
