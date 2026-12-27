using Reacao.Codes.Design;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.App.Tests;

// Estudo do galpão inteiro pela tela (fila do coordenador, 26/12): galpão de 12 × 18 m da galeria, vento de 30 m/s. Módulos
// de 4,5, 6 e 9 m, cada um de alma cheia e de tesoura, com a troca pelo mais leve: as três melhores vêm da menor taxa de aço
// para a maior, a escolhida entra num projeto vazio e calcula sem barra reprovada.
[Trait("Parte", "longos")] // máquina própria no CI (ci.yml)
public sealed class ShedStudyTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public async Task Study_lists_the_lightest_variants_and_the_chosen_one_passes()
    {
        var vm = _s.Vm;
        vm.Registry.Run("file.new");
        vm.Registry.Run("model.generators");
        var g = vm.Generators!;
        g.Kind = g.Kinds.Single(k => k.Key == "shed");
        (g.ShedSpanText, g.ShedBaysText, g.ShedEaveText, g.ShedRidgeText) = ("12", "3x6", "5", "5,9");
        var beam = g.BeamSection;
        var w = System.Diagnostics.Stopwatch.StartNew();
        await g.StudyShedCommand.ExecuteAsync(null);
        TestContext.Current.TestOutputHelper?.WriteLine($"{w.Elapsed.TotalSeconds:0} s: {g.StudyStatus}");
        foreach (var r in g.StudyRows)
            TestContext.Current.TestOutputHelper?.WriteLine(r.Text);

        Assert.Same(beam, g.BeamSection); // a tela volta como estava
        Assert.False(g.ShedTruss);
        Assert.InRange(g.StudyRows.Count, 1, 3);
        var rates = g.StudyRows.Select(r => r.Option.Rate).ToList();
        Assert.Equal(rates.Order(), rates);
        Assert.All(rates, r => Assert.InRange(r, 5, 40)); // faixa de sanidade, não valor de referência

        // Ligações geradas e verificadas em cada variante; o peso delas entra na taxa, e o do contraventamento aparece à parte.
        Assert.All(g.StudyRows, r =>
        {
            Assert.NotEmpty(r.Option.Document.Connections);
            Assert.True(r.Option.ConnectionMass > 0);
            Assert.InRange(r.Option.BracingMass, 1, r.Option.Mass / 2);
            Assert.Equal((r.Option.Mass + r.Option.ConnectionMass) / r.Option.Area, r.Option.Rate, 9);
        });

        var best = g.StudyRows[0];
        g.UseStudyRowCommand.Execute(best);
        Assert.False(g.MessageIsError, g.Message);
        Assert.Equal(best.Option.Document.Members.Count, vm.Session.Document.Members.Count);
        await vm.RunAnalysisAsync();
        Assert.True(vm.HasResults);
        await vm.OpenMemberChecksAsync();
        var failing = vm.MemberChecks!.Rows.Where(r => r.Result.Status == CheckStatus.Fails).Select(r => $"{r.Section} {r.Result.Utilization:P0}").Distinct().ToList();
        Assert.True(failing.Count == 0, string.Join(" · ", failing));
        Assert.Equal(best.Option.Document.Connections.Count, vm.Session.Document.Connections.Count);
        var checks = new ResultDesignForces(vm.LastResults).ConnectionChecks();
        var bad = checks.Where(r => (r.Problem is not null || r.Trail?.Verdict?.Ok != true) && !MultiplanarPending.Only(r))
            .Select(r => $"{r.Connection.Node} {r.Problem} {r.Trail?.Verdict?.Utilization:0.00}").ToList();
        Assert.True(bad.Count == 0, string.Join(" · ", bad));

        g.UseStudyRowCommand.Execute(best); // num projeto que já tem barras não entra
        Assert.True(g.MessageIsError);
    }
}
