using Xunit;
using Reacao.Connections.Design;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;

namespace Reacao.App.Tests;

// Bases do galpão de 2 naves da galeria (vento 30 m/s), corrigidas no commit 75c0654b5: nenhum detalhe serve a todas as bases iguais, e o agrupamento
// repetia a escada da base (que parte da medida atual e devolve o degrau mais alto quando nada passa) de encontro em
// encontro e de rodada em rodada. A placa crescia 10 cm por vez até 7 × 15 m, e a malha dela estourava a memória em
// "Propor ligações do projeto".
public sealed class GalleryBasesTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public async Task Two_bay_shed_bases_keep_a_sane_plate()
    {
        var vm = _s.Vm;
        vm.Registry.Run("file.new");
        vm.Registry.Run("model.generators");
        var g = vm.Generators!;
        g.Kind = g.Kinds.Single(k => k.Key == "shed");
        g.ShedNavesText = "2";
        Assert.True(g.Generate(), g.Summary);
        Assert.True(vm.Registry.Run("loads.wind"));
        vm.Wind!.V0 = "30";
        vm.Wind.GenerateCommand.Execute(null);
        await vm.RunAnalysisAsync();

        var model = ModelBridge.ToModel(vm.Session.Document);
        var bases = ConnectionGenerator.GeneratePreferred(model, new ConnectionPreference(), new ResultDesignForces(vm.LastResults!), nodes: ConnectionGenerator.Bearing(model).ToHashSet())
            .Connections.OfType<ColumnBaseConnection>().ToList();
        Assert.NotEmpty(bases);
        // A escada de uma base sobe o a_1 até 10 cm acima do pré-dimensionamento (4 cm).
        Assert.All(bases, b => Assert.True(b.A1 <= 0.15, $"base {b.Id}, nó {b.Node}: a_1 = {b.A1:0.000} m"));
    }
}
