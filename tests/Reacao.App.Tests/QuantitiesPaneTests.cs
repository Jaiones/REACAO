using Reacao.Catalogs.Quantities;
using Reacao.Connections.Model;
using Reacao.Editor.Document;
using Xunit;

namespace Reacao.App.Tests;

// Quantitativo do modelo (5.3b) no exemplo completo: a tela e o CSV mostram o que Quantities.Of (5.3a, conferido em
// Reacao.Catalogs.Tests) e ConnectionQuantities.Of (conferido em Reacao.Connections.Tests) calculam, com os totais.
public sealed class QuantitiesPaneTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public async Task Pane_and_csv_list_members_and_connections_of_the_model()
    {
        await _s.Vm.OpenExampleAsync(Reacao.App.ViewModels.MainWindowViewModel.FullExample);
        Assert.True(_s.Vm.Registry.Run("report.quantities"));
        var vm = _s.Vm.QuantitiesPane!;

        var model = ModelBridge.ToModel(_s.Vm.Session.Document);
        var lines = Quantities.Of(model.Members);
        var takeoff = ConnectionQuantities.Of(model);
        Assert.Equal(lines.Count + 1, vm.Members.Count); // mais a linha do total
        Assert.Equal(lines.Sum(l => l.Count).ToString(_s.L.Culture), vm.Members[^1].B);
        Assert.Equal(takeoff.Plates.Count, vm.Plates.Count);
        Assert.Equal(takeoff.Bolts.Count, vm.Bolts.Count);
        Assert.Equal(takeoff.Welds.Count, vm.Welds.Count);

        var csv = vm.Csv();
        Assert.StartsWith("# Barras por seção e material\nsecao;material;barras;", csv, StringComparison.Ordinal);
        Assert.Contains("# Ligações: chapas por espessura e aço\n", csv, StringComparison.Ordinal);
        Assert.Contains("# Ligações: solda de filete\n", csv, StringComparison.Ordinal);
        var total = csv.Split('\n').Single(r => r.StartsWith("total;", StringComparison.Ordinal)).Split(';');
        Assert.Equal(lines.Sum(l => l.Mass), double.Parse(total[6], _s.L.Culture), 1e-4); // o CSV leva 10 algarismos

        // Acompanha o documento: apagar uma barra muda a tabela.
        var before = vm.Members[^1].B;
        _s.Vm.Session.History.Execute(Reacao.Editor.Editing.ModelEdits.DeleteMembers([model.Members.First().Id]));
        Assert.NotEqual(before, vm.Members[^1].B);
    }

    // Conta à mão no galpão 20 × 18 m: barras e comprimentos tirados do arquivo, massa pela massa nominal do catálogo
    // (kg/m da tabela da Gerdau: W 360 × 32,9; W 410 × 46,1; U 152 × 12,2; L 50,80 × 4,76 com 3,65 kg/m).
    // A massa do Reação sai da área pela geometria (raios de laminação equivalentes): fica a menos de 1 % da nominal.
    [Fact]
    public async Task Galpao_bate_com_a_conta_a_mao()
    {
        await _s.Vm.OpenExampleAsync("galpao-20x18.reacao");
        Assert.True(_s.Vm.Registry.Run("report.quantities"));
        var vm = _s.Vm.QuantitiesPane!;
        var model = ModelBridge.ToModel(_s.Vm.Session.Document);

        var pieces = Quantities.Pieces(model.Members);
        Assert.Equal(16, pieces.Single(p => p.Section == "W 410 x 46,1").Count);
        Assert.Equal(5.08, pieces.Single(p => p.Section == "W 410 x 46,1").Length, 2);
        Assert.Equal(8, pieces.Single(p => p.Section == "W 360 x 32,9" && p.Length == 6.0).Count);
        Assert.Equal(15, pieces.Single(p => p.Section == "U 152 x 12,2" && p.Length == 6.0).Count);
        Assert.Equal(8, pieces.Single(p => p.Section == "L 50,80 x 4,76").Count);

        double hand = 32.9 * 8 * 6 + 46.1 * 16 * 5.0804 + 12.2 * 15 * 6 + 3.65 * 8 * 8.4853;
        var steel = Quantities.SteelMass(model.Members);
        Assert.InRange(steel / hand, 0.99, 1.01);
        Assert.Equal(360, Quantities.PlanArea(model.Members), 6); // 20 × 18 m
        Assert.InRange(steel / 360, 18.3, 18.8);
        Assert.Equal(pieces.Count, vm.Pieces.Count);
        Assert.Contains("kg/m²", vm.Message, StringComparison.Ordinal);
        Assert.Contains("# Peças iguais\n", vm.Csv(), StringComparison.Ordinal);
        Assert.Contains("# Resumo do aço\n", vm.Csv(), StringComparison.Ordinal);
    }
}
