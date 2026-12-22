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
}
