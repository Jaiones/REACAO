using Reacao.Core.Model;
using Xunit;

namespace Reacao.App.Tests;

/// <summary>
/// Soma das cargas de cada modelo da galeria, gerado pela tela (02/01/2027). Pega a classe de falha do prédio com steel deck
/// (laje sem peso em caso nenhum), do galpão (telhas sem peso, mezanino sem carga) e da passarela (peso das barras duas
/// vezes): o peso próprio entra num caso só, a reação dele é o peso das barras (mais o das lajes, quando há), e todo pano
/// que recebe uso ou sobrecarga também recebe o peso do que ele representa (telha, piso) num caso permanente.
/// </summary>
public sealed class GalleryLoadSumTests : IDisposable
{
    private readonly Shell _s = new();
    public void Dispose() => _s.Dispose();

    [Theory]
    [InlineData("frame", "")]
    [InlineData("shed", "")]
    [InlineData("shed", "mezz")]
    [InlineData("shed", "truss")]
    [InlineData("shed", "naves2")]
    [InlineData("shed", "mono")]
    [InlineData("space", "")]
    [InlineData("space", "deck")]
    [InlineData("truss", "")]
    [InlineData("walkway", "")]
    [InlineData("spacetruss", "")]
    [InlineData("tower", "")]
    public async Task Peso_proprio_uma_vez_e_todo_pano_com_uso_tem_peso(string kind, string variant)
    {
        var vm = _s.Vm;
        vm.Registry.Run("file.new");
        vm.Registry.Run("model.generators");
        var g = vm.Generators!;
        g.Kind = g.Kinds.Single(k => k.Key == kind);
        switch (variant)
        {
            case "mezz": g.ShedMezzanineWidthText = "6"; g.ShedMezzanineHeightText = "3"; break;
            case "truss": g.ShedTruss = true; break;
            case "naves2": g.ShedNavesText = "2"; break;
            case "mono": g.ShedMonoSlope = true; break;
            case "deck": g.SteelDeck = true; break;
        }
        Assert.True(g.Generate(), g.Summary);
        var d = vm.Session.Document;

        var own = Assert.Single(d.LoadCases, c => c.IncludeSelfWeight);
        var permanent = d.LoadCases.Where(c => c.Nature == LoadNature.Permanent).SelectMany(c => c.Loads.OfType<PanelLoad>()).Select(l => l.Panel).ToHashSet();
        var used = d.LoadCases.Where(c => c.Nature == LoadNature.Variable).SelectMany(c => c.Loads.OfType<PanelLoad>()).Select(l => l.Panel).Distinct();
        Assert.All(used, id => Assert.True(permanent.Contains(id), $"pano \"{d.LoadPanels[id].Name}\" com uso e sem peso"));

        await vm.RunAnalysisAsync();
        var m = Reacao.Editor.Document.ModelBridge.ToModel(d);
        var state = vm.LastResults!.States.First(x => x.Name == own.Name).State!;
        var reaction = m.Supports.Sum(x => state.Reaction(x.Node.Id).Fz);
        var bars = m.Members.Sum(x => x.Section.Area * x.Material.UnitWeight * x.Length);
        if (m.Plates.Count == 0)
            Assert.Equal(bars, reaction, 0.005 * bars);
        else
            Assert.True(reaction > bars, $"peso próprio {reaction:0.0} kN, só as barras {bars:0.0} kN");
    }
}
