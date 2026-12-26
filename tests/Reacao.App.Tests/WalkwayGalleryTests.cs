using Reacao.Codes.Design;
using Reacao.Core.Model;
using Reacao.Editor.Editing;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.App.Tests;

// Passarela em treliça de tubo da galeria do começo ao fim (fila do coordenador, 26/12): gerar com os valores da tela (12 m,
// 6 painéis, 2 m de altura, 2,5 m de largura, piso 1 kN/m² e multidão 5 kN/m² da NBR 7188), vento de 35 m/s nos reticulados
// planos (NBR 6123:2023, 8.3 e 8.4) a 90° e 270°, calcular com as combinações que o programa gera, verificar as barras e rodar o
// modal: a vibração pelo caminhar (NBR 8800:2024, Anexo I, pelo modo vertical) atende. Nada reprovado. Os nós soldados dos
// planos de contraventamento ainda não fecham (docs/limitacoes.md, "Passarela em treliça").
public sealed class WalkwayGalleryTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public async Task Walkway_with_gallery_defaults_passes_members_and_vibration()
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

        await vm.RunModeAnalysisAsync(ResultKind.Mode);
        var note = vm.LastResults.Messages.SingleOrDefault(m => m.Code == "VIBRACAO_PASSARELA");
        Assert.True(note is not null, string.Join(" · ", vm.LastResults.Messages.Select(m => m.Text)));
        Assert.True(note.Severity == MessageSeverity.Ok, note.Text);
    }
}
