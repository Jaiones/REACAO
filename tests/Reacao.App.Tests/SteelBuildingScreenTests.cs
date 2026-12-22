using Reacao.Core.Model;
using Reacao.Editor.Editing;
using Xunit;

namespace Reacao.App.Tests;

// Prédio de aço com laje mista na galeria de geradores (GeneratorEdits.SteelBuilding, frente Catálogo #893; contas e
// critérios testados no Editor). A tela só lê os campos e gera o mesmo modelo.
public sealed class SteelBuildingScreenTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public void Steel_building_option_asks_for_secondaries_and_deck_and_generates_the_editor_model()
    {
        _s.Vm.Registry.Run("file.new");
        _s.Vm.Registry.Run("model.generators");
        var g = _s.Vm.Generators!;
        g.Kind = g.Kinds.Single(k => k.Key == "space");
        Assert.False(g.IsSteel);
        g.SteelDeck = true;
        Assert.True(g.IsSteel && g.HasPurlin && g.HasBrace);
        g.SpansText = "8 8";
        g.SpansYText = "6 6";
        g.HeightsText = "3.5 3";

        g.DeckFckText = "10";
        Assert.False(g.CanGenerate);
        Assert.StartsWith("Secundárias", g.Summary, StringComparison.Ordinal);
        g.DeckFckText = "25";

        var expected = GeneratorEdits.SteelBuilding(new(0, 0, 0), [8, 8], [6, 6], [3.5, 3], g.ColumnSection!, g.BeamSection!, g.PurlinSection!,
            g.BraceSection!, g.Material!, (SupportType)g.Support.Value, 2, deck: new DeckSlab(0.075, 0.065, 25))
            .Apply(Reacao.Editor.Document.ModelDocument.Empty());
        Assert.Contains($": {expected.Members.Count} barras, 2 secundária(s) por vão, laje mista de 14 cm.", g.Summary, StringComparison.Ordinal);
        Assert.True(g.Generate());
        var d = _s.Vm.Session.Document;
        Assert.Equal(expected.Members.Count, d.Members.Count);
        Assert.Equal(expected.LoadPanels.Count, d.LoadPanels.Count);
        Assert.Equal(expected.DesignCriteria.Count, d.DesignCriteria.Count);
    }

    [Fact]
    public void Shed_with_two_naves_mezzanine_and_steel_sheeting_matches_the_editor()
    {
        _s.Vm.Registry.Run("file.new");
        _s.Vm.Registry.Run("model.generators");
        var g = _s.Vm.Generators!;
        g.Kind = g.Kinds.Single(k => k.Key == "shed");
        Assert.True(g.ShedSteelSheeting);
        g.ShedNavesText = "2";
        g.ShedMezzanineWidthText = "6";
        g.ShedMezzanineHeightText = "3";
        g.ShedMezzanineHeightText = "-1";
        Assert.False(g.CanGenerate);
        g.ShedMezzanineHeightText = "3";
        Assert.True(g.Generate());

        var d = _s.Vm.Session.Document;
        var expected = GeneratorEdits.Shed(new(0, 0, 0), 20, [6, 6, 6, 6, 6], 6, 7.5, 4, g.ColumnSection!, g.BeamSection!, g.PurlinSection!,
            g.BraceSection!, g.Material!, (SupportType)g.Support.Value, g.ShedPanels, simplySupportedPurlins: true, naves: 2, mezzanineWidth: 6,
            mezzanineHeight: 3, steelSheeting: true).Apply(Reacao.Editor.Document.ModelDocument.Empty());
        Assert.Equal(expected.Members.Count, d.Members.Count);
        Assert.Contains(d.DesignCriteria, c => c.Name.Contains("terças e longarinas", StringComparison.Ordinal));
    }
}
