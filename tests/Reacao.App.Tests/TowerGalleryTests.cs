using Reacao.Codes.Design;
using Reacao.Connections.Design;
using Reacao.Core.Model;
using Reacao.Editor.Editing;
using Xunit;

namespace Reacao.App.Tests;

// Torre da galeria do começo ao fim com os valores que ela já traz (fila do coordenador, 26/12): gerar, vento de 30 m/s na
// torre reticulada quadrada (NBR 6123, Seção 8), calcular, verificar as barras, gerar as ligações e as bases e verificá-las,
// sem nada reprovado.
public sealed class TowerGalleryTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public async Task Tower_with_gallery_defaults_passes_members_connections_and_bases()
    {
        var vm = _s.Vm;
        vm.Registry.Run("file.new");
        vm.Registry.Run("model.generators");
        var g = vm.Generators!;
        g.Kind = g.Kinds.Single(k => k.Key == "tower");
        Assert.True(g.Generate(), g.Summary);

        Assert.True(vm.Registry.Run("loads.wind"));
        vm.Session.History.Execute(WindEdits.Set(new WindSettings { V0 = 30, Category = "III", S3Group = 2, Cpi = [0.0] }));
        var t = vm.Wind!.Tools;
        vm.Interaction.Selection = SelectionSet.Of(members: vm.Session.Document.Members.Keys.ToList());
        t.MemberWindKind = t.MemberWindKinds.Single(k => k.Value == 1);
        t.MemberWindDirections = "0 45 90";
        t.GenerateMemberWindCommand.Execute(null);
        Assert.Equal(3, vm.Session.Document.LoadCases.Count(c => c.Nature == LoadNature.Wind && c.Loads.Count > 0));
        vm.Interaction.Selection = SelectionSet.Empty;
        await vm.RunAnalysisAsync();
        Assert.True(vm.HasResults);

        await vm.OpenMemberChecksAsync();
        var rows = vm.MemberChecks!.Rows;
        Assert.NotEmpty(rows);
        var failing = rows.Where(r => r.Result.Status != CheckStatus.Ok).Select(r => $"{r.Section} {r.Result.Status} {r.Result.Utilization:P0}").Distinct().ToList();
        Assert.True(failing.Count == 0, string.Join(" · ", failing));

        Assert.True(vm.Registry.Run("model.connections"));
        var c = vm.Connections!;
        await c.GenerateCommand.ExecuteAsync(null);
        var d = vm.Session.Document;
        var feet = d.Supports.Keys.ToList();
        Assert.All(feet, f => Assert.Contains(d.Connections, x => x.Node == f && x.SupportingMember == 0));
        // Perna com as abas nas faces: cada nó dela tem a chapa das horizontais e diagonais de cada uma das duas faces.
        // Com a perna a 45° (eixo padrão da barra inclinada) esses nós saíam sem ligação nenhuma.
        var legs = d.Members.Values.Where(m => m.Design?.Role == MemberRole.Column).SelectMany(m => new[] { m.Start.Id, m.End.Id }).Distinct().ToList();
        Assert.All(legs, n => Assert.Equal(2, d.Connections.Count(x => x.Node == n && (x as GenericConnection)?.Template == "Gusset")));
        await vm.RunAnalysisAsync();
        var checks = ConnectionChecks.Run(vm.LastResults.Model!, new Reacao.Editor.Results.ResultDesignForces(vm.LastResults));
        Assert.Equal(d.Connections.Count, checks.Count);
        var bad = checks.Where(r => r.Problem is not null || r.Trail?.Verdict?.Ok != true)
            .Select(r => $"{r.Connection.Node} {(r.Connection as GenericConnection)?.Template}: {r.Problem}").ToList();
        Assert.True(bad.Count == 0, string.Join(" · ", bad));
    }
}
