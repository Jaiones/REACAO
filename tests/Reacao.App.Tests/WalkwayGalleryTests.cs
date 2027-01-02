using Reacao.Codes.Design;
using Reacao.Connections.Design;
using Reacao.Core.Model;
using Reacao.Editor.Editing;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.App.Tests;

// Passarela em treliça de tubo da galeria do começo ao fim (fila do coordenador, 26/12): gerar com os valores da tela (12 m,
// 6 painéis, 2 m de altura, 2,5 m de largura, piso 1 kN/m² e multidão 5 kN/m² da NBR 7188), vento de 35 m/s nos reticulados
// planos (NBR 6123:2023, 8.3 e 8.4) a 90° e 270°, calcular com as combinações que o programa gera, verificar as barras, gerar as
// ligações (nós soldados de tubo, também nos planos de contraventamento) e verificá-las, e rodar o modal: a vibração pelo
// caminhar (NBR 8800:2024, Anexo I, pelo modo vertical) atende, e o modo lateral fica fora da
// faixa de 0,5 a 1,2 Hz (Sétra 2006). Nada reprovado.
public sealed class WalkwayGalleryTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public async Task Walkway_with_gallery_defaults_passes_members_joints_and_vibration()
    {
        var vm = _s.Vm;
        vm.Registry.Run("file.new");
        vm.Registry.Run("model.generators");
        var g = vm.Generators!;
        g.Kind = g.Kinds.Single(k => k.Key == "walkway");
        Assert.DoesNotContain("chega ao banzo", g.Summary);
        Assert.True(g.Generate(), g.Summary);
        Assert.Contains(vm.Session.Document.LoadCases, c => c.PsiClass == GeneratorEdits.WalkwayPsiClass);

        Assert.True(vm.Registry.Run("loads.wind"));
        vm.Session.History.Execute(WindEdits.Set(new WindSettings { V0 = 35, Category = "III", S3Group = 2, Cpi = [0.0] }));
        var t = vm.Wind!.Tools;
        vm.Interaction.Selection = SelectionSet.Of(members: vm.Session.Document.Members.Keys.ToList());
        t.MemberWindKind = t.MemberWindKinds.Single(k => k.Value == 0); // reticulados planos paralelos
        t.MemberWindDirections = "90 270";
        t.GenerateMemberWindCommand.Execute(null);
        Assert.Equal(2, vm.Session.Document.LoadCases.Count(c => c.Nature == LoadNature.Wind && c.Loads.Count > 0));
        vm.Interaction.Selection = SelectionSet.Empty;
        await vm.RunAnalysisAsync();
        Assert.True(vm.HasResults, vm.Message);

        await vm.OpenMemberChecksAsync();
        var rows = vm.MemberChecks!.Rows;
        Assert.NotEmpty(rows);
        var failing = rows.Where(r => r.Result.Status != CheckStatus.Ok).Select(r => $"{r.Section} {r.Result.Status} {r.Result.Utilization:P0} {r.Result.Governing?.Title}").Distinct().ToList();
        Assert.True(failing.Count == 0, string.Join(" · ", failing));
        // Nós do banzo com a transversina (K + T a 90°) ficam fora das tabelas da EN 1993-1-8: entram com o μ da calibração do Reação
        // (decisão do João, 26/12) e atendem, sem pendência.
        Assert.DoesNotContain("soldado(s) de tubo", vm.MemberChecks.Pendencies);
        Assert.DoesNotContain("vários planos", vm.MemberChecks.Pendencies);
        Assert.True(vm.Session.Document.Analysis.PDelta.Enabled);
        Assert.DoesNotContain(rows, r => r.Result.Notes.Any(n => n.Id == "ESFORCOS_SEM_2A_ORDEM"));

        Assert.True(vm.Registry.Run("model.connections"));
        await vm.Connections!.GenerateCommand.ExecuteAsync(null);
        await vm.RunAnalysisAsync();
        var model = vm.LastResults.Model!;
        var forces = new ResultDesignForces(vm.LastResults);
        var checks = ConnectionChecks.Run(model, forces);
        // Todo nó da passarela fica numa ligação verificada (nós soldados de tubo e apoios).
        // Nós do documento: a P-Delta divide as barras no modelo dos resultados.
        var d = vm.Session.Document;
        Assert.All(d.Nodes.Keys.Where(n => d.Members.Values.Count(m => m.Start.Id == n || m.End.Id == n) > 1),
            n => Assert.Contains(checks, c => c.Connection.Node == n));
        MultiplanarPending.Dump("passarela", checks, model);
        var bad = checks.Where(r => (r.Problem is not null || r.Trail?.Verdict?.Ok != true) && !MultiplanarPending.Only(r))
            .Select(r => $"{r.Connection.Node} {(r.Connection as GenericConnection)?.Template}: {r.Problem} {r.Trail?.Verdict?.Utilization:0.00} "
                + string.Join("; ", r.Trail?.All().Where(x => x.Verdict is { Ok: false } && x.Steps.Count == 0).Select(x => $"{x.Title} {x.Verdict!.Utilization:0.00} {x.Comment}") ?? [])
                + " | " + string.Join(",", model.Members.Where(m => m.Start.Id == r.Connection.Node || m.End.Id == r.Connection.Node).Select(m => $"{m.Id}:{m.Design?.Role}:{m.Section.Name}"))).ToList();
        Assert.True(bad.Count == 0, string.Join(" · ", bad));

        await vm.RunModeAnalysisAsync(ResultKind.Mode);
        var note = vm.LastResults.Messages.SingleOrDefault(m => m.Code == "VIBRACAO_PASSARELA");
        Assert.True(note is not null, string.Join(" · ", vm.LastResults.Messages.Select(m => m.Text)));
        Assert.True(note.Severity == MessageSeverity.Ok, note.Text);
        var lateral = vm.LastResults.Messages.Single(m => m.Code == "VIBRACAO_LATERAL_PASSARELA");
        Assert.True(lateral.Severity == MessageSeverity.Ok, lateral.Text);
    }
}
