using Reacao.Codes.Design;
using Reacao.Connections.Design;
using Reacao.Core.Model;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.App.Tests;

// Treliça espacial da galeria do começo ao fim (fila do coordenador, 26/12): 12 m × 12 m em módulos de 2 m, 1,5 m de altura,
// apoiada no contorno, telhado 0,15 e sobrecarga de cobertura 0,25 kN/m² (NBR 8800:2024, B.5.1), combinações que o programa
// gera, verificar as barras, gerar as ligações dos nós e verificá-las. Nada reprovado e nenhum nó sem ligação.
public sealed class SpaceTrussGalleryTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public async Task Space_truss_with_gallery_defaults_passes_members_and_nodes()
    {
        var vm = _s.Vm;
        vm.Registry.Run("file.new");
        vm.Registry.Run("model.generators");
        var g = vm.Generators!;
        g.Kind = g.Kinds.Single(k => k.Key == "spacetruss");
        Assert.True(g.Generate(), g.Summary);
        await vm.RunAnalysisAsync();
        Assert.True(vm.HasResults, vm.Message);

        await vm.OpenMemberChecksAsync();
        var failing = vm.MemberChecks!.Rows.Where(r => r.Result.Status != CheckStatus.Ok).Select(r => $"{r.Member} {r.Section} {r.Result.Status} {r.Result.Utilization:P0} {r.Result.Governing?.Title}").ToList();
        Assert.True(failing.Count == 0, string.Join(" · ", failing));

        Assert.Contains("vários planos", vm.MemberChecks.Pendencies); // nós de tipos misturados: pendência dita na tela
        Assert.True(vm.Registry.Run("model.connections"));
        await vm.Connections!.GenerateCommand.ExecuteAsync(null);
        await vm.RunAnalysisAsync();
        var model = vm.LastResults.Model!;
        var checks = ConnectionChecks.Run(model, new ResultDesignForces(vm.LastResults));
        var loose = model.Nodes.Where(n => model.Members.Count(m => m.Start == n || m.End == n) > 1 && !checks.Any(c => c.Connection.Node == n.Id)).Select(n => n.Id).ToList();
        Assert.True(loose.Count == 0, $"nós sem ligação: {loose.Count} de {model.Nodes.Count}: {string.Join(",", loose.Take(20))}");
        MultiplanarPending.Dump("trelica-espacial", checks, model);
        var bad = checks.Where(r => (r.Problem is not null || r.Trail?.Verdict?.Ok != true) && !MultiplanarPending.Only(r))
            .Select(r => $"{r.Connection.Node} {(r.Connection as GenericConnection)?.Template}: {r.Problem} {r.Trail?.Verdict?.Utilization:0.00} "
                + string.Join("; ", r.Trail?.All().Where(x => x.Verdict is { Ok: false } && x.Steps.Count == 0).Select(x => $"{x.Title} {x.Verdict!.Utilization:0.00} {x.Comment}") ?? []) + $" @{model.Nodes.First(n => n.Id == r.Connection.Node).X},{model.Nodes.First(n => n.Id == r.Connection.Node).Y},{model.Nodes.First(n => n.Id == r.Connection.Node).Z} s{r.Connection.SupportingMember} " + string.Join("+", (r.Connection as GenericConnection)?.OtherMembers ?? [])).ToList();
        Assert.True(bad.Count == 0, $"{bad.Count} de {checks.Count}: " + string.Join(" · ", bad.Take(12)));
    }
}
