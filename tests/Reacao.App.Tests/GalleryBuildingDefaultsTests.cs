using Reacao.Codes.Design;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.App.Tests;

// Prédio de aço com laje mista da galeria, com os valores que ela já traz: gerar, vento de 30 m/s, calcular e verificar,
// sem nada reprovado (percurso de primeiro uso, 26/12: 49 de 96 barras reprovavam, os pisos saíam sem carga, a secundária
// era U laminado e o X de cantoneira trabalhava como pórtico).
public sealed class GalleryBuildingDefaultsTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public async Task Steel_building_with_gallery_defaults_passes_every_check()
    {
        var vm = _s.Vm;
        vm.Registry.Run("file.new");
        vm.Registry.Run("model.generators");
        var g = vm.Generators!;
        g.Kind = g.Kinds.Single(k => k.Key == "space");
        g.SteelDeck = true;
        Assert.True(g.Generate(), g.Summary);
        Assert.EndsWith(_s.L["gen.steel.floorLive"], g.Message, StringComparison.Ordinal);

        // Sobrecarga da NBR 6120:2019, Tabela 10: 2,5 kN/m² no pavimento de escritório e 1,0 kN/m² na cobertura.
        var d = vm.Session.Document;
        // A sobrecarga vai na laje de steel deck, lançada em cada vão; o peso dela entra no peso próprio.
        var live = d.LoadCases.Single(c => c.Name == "Sobrecarga de uso").Loads.OfType<PlatePressure>().ToList();
        Assert.Equal(d.Plates.Count, live.Count);
        Assert.All(d.Plates.Values, p => Assert.Equal(SlabType.SteelDeck, p.System!.Type));
        var top = live.Max(l => d.Plates[l.Plate].Outline[0].Z);
        Assert.All(live, l => Assert.Equal(Math.Abs(d.Plates[l.Plate].Outline[0].Z - top) < 1e-6 ? -1.0 : -2.5, l.Value));
        // X de barra redonda: só tração, montada apertada e em pares.
        var braces = d.Members.Values.Where(m => m.Design?.Role == MemberRole.Brace).ToList();
        Assert.All(braces, m => Assert.Equal(AxialLimit.TensionOnly, m.AxialLimit));
        Assert.Equal(braces.Count / 2, d.BracingPairs.Count);

        Assert.True(vm.Registry.Run("loads.wind"));
        vm.Wind!.V0 = "30";
        vm.Wind.GenerateCommand.Execute(null);
        Assert.Equal("", vm.Wind.Error);
        // P-Delta ligada pelo gerador (NBR 8800:2024, 4.10.7.1.4 a): sem ela, os pilares mais carregados ficam com pendência.
        Assert.True(vm.Session.Document.Analysis.PDelta.Enabled);
        // Desaprumo h/333 em X e Y para o peso próprio e a sobrecarga (4.10.7.1.1), refeito a cada cálculo.
        Assert.Equal(4, vm.Session.Document.LoadCases.Count(c => c.Imperfection is { Angle: 1.0 / 333 }));
        await vm.RunAnalysisAsync();
        Assert.True(vm.HasResults);

        await vm.OpenMemberChecksAsync();
        var rows = vm.MemberChecks!.Rows;
        Assert.NotEmpty(rows);
        var failing = rows.Where(r => r.Result.Status != CheckStatus.Ok).Select(r => $"{r.Section} {r.Result.Status} {r.Governing} {r.Result.Utilization:P0}").Distinct().ToList();
        Assert.True(failing.Count == 0, string.Join(" · ", failing));
        // Vibração do piso verificada (Anexo I): escritório com forro, sem divisórias, gravado pelo gerador nas vigas de piso.
        Assert.Contains(rows, r => r.Result.Checks.Any(c => c.Id.Contains("vibracao", StringComparison.Ordinal)));
        Assert.DoesNotContain(rows, r => r.Result.Notes.Any(n => n.Id == "VIBRACAO_NAO_VERIFICADA"));
        Assert.DoesNotContain(rows, r => r.Result.Notes.Any(n => n.Id == "ESFORCOS_SEM_2A_ORDEM"));
    }
}
