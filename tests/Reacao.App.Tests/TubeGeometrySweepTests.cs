using System.Globalization;
using Reacao.Codes.Design;
using Reacao.Connections.Design;
using Reacao.Core.Model;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.App.Tests;

// Sorteio nas geometrias da cobertura em treliça de tubo e da passarela (fila do coordenador, 26/12): vão, altura, inclinação,
// painéis e vento sorteados (semente fixa por caso, para repetir), gerados pela tela com os perfis padrão. Reprovar pode;
// ficar sem aviso, não: toda barra sai verificada (ou a tela de verificação diz quantas não foram), todo nó de tubo que não
// fecha aparece nas pendências, e todo nó com mais de uma barra fica numa ligação gerada e verificada (ou com o motivo).
public sealed class TubeGeometrySweepTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    private static string T(double v) => v.ToString("0.##", CultureInfo.GetCultureInfo("pt-BR"));

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public async Task Roof_truss_geometries_leave_nothing_without_warning(int seed)
    {
        var r = new Random(seed);
        var vm = _s.Vm;
        vm.Registry.Run("file.new");
        vm.Registry.Run("model.generators");
        var g = vm.Generators!;
        g.Kind = g.Kinds.Single(k => k.Key == "shed");
        g.ShedTruss = true;
        g.ShedMonoSlope = r.Next(4) == 0;
        g.ShedGableEnds = !g.ShedMonoSlope && r.Next(3) == 0;
        var span = 14 + 2 * r.Next(9); // 14 a 30 m
        var eave = 5 + r.Next(4); // 5 a 8 m
        var rise = Math.Round(span / 2 * (0.09 + 0.08 * r.NextDouble()), 1); // 5° a 10° na duas águas
        g.ShedSpanText = T(span);
        g.ShedBaysText = $"{3 + r.Next(4)}x{T(5 + r.Next(3))}";
        g.ShedEaveText = T(eave);
        g.ShedRidgeText = T(eave + (g.ShedMonoSlope ? 2 * rise : rise));
        g.ShedPurlinsText = T(Math.Max(3, (int)Math.Round(span / 5.0)));
        if (!g.ShedMonoSlope)
            g.ShedTrussDepthText = T(1.2 + 0.1 * r.Next(6));
        var v0 = 30 + 5 * r.Next(3);
        var setup = $"semente {seed}: vão {span}, módulos {g.ShedBaysText}, beiral {eave}, cumeeira {g.ShedRidgeText}, terças {g.ShedPurlinsText}, uma água {g.ShedMonoSlope}, oitão {g.ShedGableEnds}, altura {g.ShedTrussDepthText}, V0 {v0}";
        Assert.True(g.Generate(), setup + " · " + g.Summary);

        Assert.True(vm.Registry.Run("loads.wind"));
        vm.Wind!.V0 = v0.ToString(CultureInfo.InvariantCulture);
        vm.Wind.GenerateCommand.Execute(null);
        Assert.Equal("", vm.Wind.Error);
        await NothingUnwarned(vm, setup);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public async Task Walkway_geometries_leave_nothing_without_warning(int seed)
    {
        var r = new Random(seed);
        var vm = _s.Vm;
        vm.Registry.Run("file.new");
        vm.Registry.Run("model.generators");
        var g = vm.Generators!;
        g.Kind = g.Kinds.Single(k => k.Key == "walkway");
        var span = 10 + 2 * r.Next(8); // 10 a 24 m
        var panels = 2 * (3 + r.Next(4)); // 6 a 12
        g.TrussSpanText = T(span);
        g.TrussPanelsText = T(panels);
        g.TrussMidText = T(1.6 + 0.2 * r.Next(5));
        g.WalkwayWidthText = T(2 + 0.5 * r.Next(3));
        var setup = $"semente {seed}: vão {span}, painéis {panels}, altura {g.TrussMidText}, largura {g.WalkwayWidthText}";
        Assert.True(g.Generate(), setup + " · " + g.Summary);
        await NothingUnwarned(vm, setup);
    }

    private static async Task NothingUnwarned(ViewModels.MainWindowViewModel vm, string setup)
    {
        await vm.RunAnalysisAsync();
        Assert.True(vm.HasResults, setup + " · " + vm.Message);
        await vm.OpenMemberChecksAsync();
        var checks = vm.MemberChecks!;
        var pend = checks.Pendencies;
        var notChecked = checks.Rows.Count(x => x.Result.Status == CheckStatus.NotChecked);
        Assert.True(notChecked == 0 || pend.Contains(notChecked.ToString(CultureInfo.InvariantCulture)), $"{setup} · {notChecked} sem verificação e sem pendência: {pend}");
        var model = vm.LastResults.Model!;
        var forces = new ResultDesignForces(vm.LastResults);
        var open = TubeJoints.Check(model, forces, remedies: false).Where(j => j.Utilization > 1).Select(j => j.Node).Distinct().ToList();
        Assert.True(open.Count == 0 || pend.Contains("tubo"), $"{setup} · nós de tubo {string.Join(",", open)} sem pendência: {pend}");

        Assert.True(vm.Registry.Run("model.connections"));
        await vm.Connections!.GenerateCommand.ExecuteAsync(null);
        await vm.RunAnalysisAsync();
        model = vm.LastResults.Model!;
        var results = ConnectionChecks.Run(model, new ResultDesignForces(vm.LastResults));
        var loose = model.Nodes.Where(n => model.Members.Count(m => m.Start == n || m.End == n) > 1 && !results.Any(c => c.Connection.Node == n.Id))
            .Select(n => $"{n.Id}[{string.Join(",", model.Members.Where(m => m.Start == n || m.End == n).Select(m => $"{m.Design?.Role}:{m.Section.Name}"))}]").ToList();
        Assert.True(loose.Count == 0, $"{setup} · nós sem ligação nem aviso: {string.Join(" · ", loose)}");
        var silent = results.Where(c => c.Problem is null && c.Trail?.Verdict is null).Select(c => c.Connection.Node).ToList();
        Assert.True(silent.Count == 0, $"{setup} · ligações sem veredito nem motivo: {string.Join(",", silent)}");
        // Diagnóstico: com REACAO_SWEEP_SHOW definida, cada caso falha listando o que reprova (com aviso na tela), agrupado.
        if (Environment.GetEnvironmentVariable("REACAO_SWEEP_SHOW") is not null)
            Assert.Fail($"{setup}: barras " + string.Join("; ", checks.Rows.Where(x => x.Result.Status == CheckStatus.Fails).GroupBy(x => $"{x.Section} {x.Result.Governing?.Title}").Select(k => $"{k.Key} ×{k.Count()} até {k.Max(x => x.Result.Utilization):P0}"))
            + " | ligações " + string.Join("; ", results.Where(c => c.Trail?.Verdict is { Ok: false }).GroupBy(c => $"{(c.Connection as GenericConnection)?.Template} {c.Trail!.All().Where(x => x.Verdict is { Ok: false } && x.Steps.Count == 0).OrderByDescending(x => x.Verdict!.Utilization).FirstOrDefault()?.Title}").Select(k => $"{k.Key} ×{k.Count()} até {k.Max(c => c.Trail!.Verdict!.Utilization):0.00}")));
    }
}
