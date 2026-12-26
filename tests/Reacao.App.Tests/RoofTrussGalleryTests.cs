using Reacao.Catalogs;
using Reacao.Codes.Design;
using Reacao.Connections.Design;
using Reacao.Core.Model;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.App.Tests;

// Cobertura em treliça de tubo de duas águas (fila do coordenador, 26/12): o galpão da galeria (20 m, 5 módulos de 6 m, beiral
// 6 m, cumeeira 7,5 m) com as tesouras treliçadas de tubo de 1,5 m no apoio, vento de 30 m/s pelos panos (NBR 6123:2023),
// calcular com as combinações que o programa gera, verificar as barras, gerar as ligações e verificá-las. Nada reprovado.
public sealed class RoofTrussGalleryTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    // Também com pilaretes de oitão, de uma água e com duas naves (fila do coordenador, 26/12).
    [Theory]
    [InlineData(false, false, 1)]
    [InlineData(true, false, 1)]
    [InlineData(false, true, 1)]
    [InlineData(false, false, 2)]
    public async Task Shed_with_tube_trusses_passes_members_and_connections(bool gableEnds, bool monoSlope, int naves)
    {
        var vm = _s.Vm;
        vm.Registry.Run("file.new");
        vm.Registry.Run("model.generators");
        var g = vm.Generators!;
        g.Kind = g.Kinds.Single(k => k.Key == "shed");
        g.ShedTruss = true;
        g.ShedGableEnds = gableEnds;
        g.ShedMonoSlope = monoSlope;
        g.ShedNavesText = naves.ToString();
        if (naves == 2)
        {
            // A fila do meio leva o vento longitudinal das duas naves pelo X dela e pela terça do vale: com os padrões da
            // galeria (Redondo 15,88 e Ue 300 x 100 x 25 x 2,65) o X reprova também no galpão de alma cheia (138 %); o usuário escolhe
            // os mais fortes.
            Section Pick(string name) => Reacao.Catalogs.Profiles.ProfileCatalogs.FindAll(name).First(p => p.Designation == name).ToCoreSection();
            g.BraceSection = Pick("Redondo 19,05");
            g.PurlinSection = Pick("Ue 300 x 100 x 25 x 3,00");
        }
        Assert.True(g.Generate(), g.Summary);
        var d = vm.Session.Document;
        Assert.Contains(d.Members.Values, m => m.Section.Name == "Tubo Ø 76,10 x 3,75" && m.Behavior == MemberBehavior.Truss);

        Assert.True(vm.Registry.Run("loads.wind"));
        vm.Wind!.V0 = "30";
        vm.Wind.GenerateCommand.Execute(null);
        Assert.Equal("", vm.Wind.Error);
        await vm.RunAnalysisAsync();
        Assert.True(vm.HasResults, vm.Message);

        await vm.OpenMemberChecksAsync();
        var rows = vm.MemberChecks!.Rows;
        var failing = rows.Where(r => r.Result.Status != CheckStatus.Ok).Select(r => $"{r.Member} {r.Section} {r.Result.Status} {r.Result.Utilization:P0} {r.Result.Governing?.Title} {r.Combination} @{d.Members[r.Member].Start.X:0.#},{d.Members[r.Member].Start.Y:0.#},{d.Members[r.Member].Start.Z:0.##}>{d.Members[r.Member].End.X:0.#},{d.Members[r.Member].End.Y:0.#},{d.Members[r.Member].End.Z:0.##}").Distinct().ToList();
        Assert.True(failing.Count == 0, string.Join(" · ", failing));

        Assert.Contains("vários planos", vm.MemberChecks.Pendencies); // nós de tipos misturados: pendência dita na tela
        Assert.True(vm.Registry.Run("model.connections"));
        await vm.Connections!.GenerateCommand.ExecuteAsync(null);
        await vm.RunAnalysisAsync();
        // Com a P-Delta do galpão gerado o cálculo divide as barras de pórtico em 2: as ligações vão no modelo de barras inteiras.
        var model = AnalysisRunner.WholeOf(vm.LastResults.Model!) ?? vm.LastResults.Model!;
        var forces = new ResultDesignForces(vm.LastResults);
        var checks = forces.ConnectionChecks();
        MultiplanarPending.Dump("tesoura", checks, model);
        var bad = checks.Where(r => (r.Problem is not null || r.Trail?.Verdict?.Ok != true) && !MultiplanarPending.Only(r))
            .Select(r => $"{r.Connection.Node} {(r.Connection as GenericConnection)?.Template} s{r.Connection.SupportingMember}>{r.Connection.SupportedMember}+{string.Join("+", (r.Connection as GenericConnection)?.OtherMembers ?? [])}: {r.Problem} {r.Trail?.Verdict?.Utilization:0.00} "
                + string.Join("; ", r.Trail?.All().Where(x => x.Verdict is { Ok: false } && x.Steps.Count == 0).Select(x => $"{x.Title} {x.Verdict!.Utilization:0.00} [{string.Join(", ", x.Symbols.Select(y => y.Name + "=" + y.Value.ToString("0.###") + " " + y.Meaning))}]") ?? [])
                + " | " + string.Join(",", model.Members.Where(m => m.Start.Id == r.Connection.Node || m.End.Id == r.Connection.Node).Select(m => $"{m.Id}:{m.Design?.Role}:{m.Section.Name}"))).ToList();
        Assert.True(bad.Count == 0, string.Join(" · ", bad));
    }
}
