using Reacao.Catalogs;
using Reacao.Catalogs.Profiles;
using Xunit;

namespace Reacao.App.Tests;

// Pedido do coordenador (25/12): o gerador de galpão avisa na tela quando o módulo longo com terça leve faz a P-Delta perder
// combinações. Bateria de galpões gerados (Reacao.Editor, 25/12): 30 m × 7,5 m com Ue 200 × 75 × 20 × 2,00 perdeu de 22 a
// 32 das 96 combinações (a terça flamba de lado com as correntes frouxas); com Ue 300 × 100 × 25 × 3,00 fechou todas, e com
// módulos de 6 m fecharam de 12 a 30 m.
public sealed class ShedLongBayWarningTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Theory]
    [InlineData("5x7,5", "Ue 200 x 75 x 20 x 2,00", true)]
    [InlineData("5x7,5", "Ue 300 x 100 x 25 x 3,00", false)]
    [InlineData("6x6", "Ue 200 x 75 x 20 x 2,00", false)]
    public void Long_bay_with_a_light_purlin_is_flagged_before_generating(string bays, string purlin, bool warned)
    {
        var vm = _s.Vm;
        vm.Registry.Run("file.new");
        vm.Registry.Run("model.generators");
        var g = vm.Generators!;
        g.Kind = g.Kinds.Single(k => k.Key == "shed");
        g.ShedSpanText = "30";
        g.ShedBaysText = bays;
        g.ShedEaveText = "10";
        g.ShedRidgeText = "11,5";
        g.PurlinSection = ProfileCatalogs.FindAll(purlin).First(p => p.Designation == purlin).ToCoreSection();
        var warning = _s.L["gen.shed.warn.longBay"][..20];
        Assert.True(warned == g.Summary.Contains(warning), g.Summary);
    }

    // Módulo de 8 m: nenhuma Ue do catálogo atende como terça (a mais pesada, Ue 300 x 85 x 25 x 6,30, a 128 % na flecha,
    // galpão da galeria com vento de 30 m/s). O gerador propõe terça laminada W 150 x 22,5, a que a troca pelo mais leve escolhe,
    // e longarina W 150 x 29,8 (com o peso do fechamento, a W 150 x 22,5 deitada ia a 101 % na flecha); voltando a 7,5 m,
    // volta a Ue. A escolha do usuário fica.
    [Fact]
    public void Long_bay_swaps_the_default_purlin_for_a_rolled_one()
    {
        var vm = _s.Vm;
        vm.Registry.Run("file.new");
        vm.Registry.Run("model.generators");
        var g = vm.Generators!;
        g.Kind = g.Kinds.Single(k => k.Key == "shed");
        var (purlin, girt) = (g.PurlinSection!.Name, g.GirtSection!.Name);
        g.ShedBaysText = "4x8";
        Assert.Equal(("W 150 x 22,5", "W 150 x 29,8"), (g.PurlinSection!.Name, g.GirtSection!.Name));
        g.ShedBaysText = "4x7,5";
        Assert.Equal((purlin, girt), (g.PurlinSection!.Name, g.GirtSection!.Name));

        g.PurlinSection = ProfileCatalogs.FindAll("Ue 300 x 100 x 25 x 4,75").First(p => p.Designation == "Ue 300 x 100 x 25 x 4,75").ToCoreSection();
        g.ShedBaysText = "4x8";
        Assert.Equal("Ue 300 x 100 x 25 x 4,75", g.PurlinSection!.Name);
    }

    [Fact]
    public async Task Shed_with_8_m_bays_passes_every_check()
    {
        var vm = _s.Vm;
        vm.Registry.Run("file.new");
        vm.Registry.Run("model.generators");
        var g = vm.Generators!;
        g.Kind = g.Kinds.Single(k => k.Key == "shed");
        g.ShedBaysText = "4x8";
        Assert.True(g.Generate(), g.Summary);
        Assert.True(vm.Registry.Run("loads.wind"));
        vm.Wind!.V0 = "30";
        vm.Wind.GenerateCommand.Execute(null);
        await vm.RunAnalysisAsync();
        await vm.OpenMemberChecksAsync();
        var failing = vm.MemberChecks!.Rows.Where(r => r.Result.Status != Reacao.Codes.Design.CheckStatus.Ok)
            .Select(r => $"{r.Section} {r.Result.Status} {r.Governing} {r.Result.Utilization:P0} barra {r.Member} z {vm.Session.Document.Members[r.Member].Start.Z:0.0}-{vm.Session.Document.Members[r.Member].End.Z:0.0} x {vm.Session.Document.Members[r.Member].Start.X:0.0} {r.Combination}").Distinct().ToList();
        Assert.True(failing.Count == 0, string.Join(" · ", failing));
    }

    // Terças a até 2,55 m e longarinas a até 2,2 m, como no galpão da galeria, e duas linhas de corrente acima de 6,5 m de
    // módulo, enquanto o usuário não mexe na contagem. Vão de 30 m (água de 15,07 m): 6 trechos; pé-direito de 12 m: 6.
    [Fact]
    public void Purlin_girt_and_sag_rod_counts_follow_the_size_until_edited()
    {
        var vm = _s.Vm;
        vm.Registry.Run("file.new");
        vm.Registry.Run("model.generators");
        var g = vm.Generators!;
        g.Kind = g.Kinds.Single(k => k.Key == "shed");
        Assert.Equal(("4", "3", "1"), (g.ShedPurlinsText, g.ShedGirtsText, g.ShedSagRodsText));
        g.ShedSpanText = "30";
        g.ShedEaveText = "12";
        g.ShedRidgeText = "13,5";
        g.ShedBaysText = "4x8";
        Assert.Equal(("6", "6", "2"), (g.ShedPurlinsText, g.ShedGirtsText, g.ShedSagRodsText));
        Assert.Contains(_s.L["gen.shed.warn.defaults"], g.Summary, StringComparison.Ordinal);
        g.ShedPurlinsText = "5";
        g.ShedSpanText = "20";
        Assert.Equal("5", g.ShedPurlinsText);
    }

    [Fact]
    public void Default_sections_beyond_the_gallery_sizes_are_flagged()
    {
        var vm = _s.Vm;
        vm.Registry.Run("file.new");
        vm.Registry.Run("model.generators");
        var g = vm.Generators!;
        g.Kind = g.Kinds.Single(k => k.Key == "shed");
        Assert.DoesNotContain(_s.L["gen.shed.warn.defaults"], g.Summary, StringComparison.Ordinal);
        g.Kind = g.Kinds.Single(k => k.Key == "space");
        Assert.DoesNotContain(_s.L["gen.warn.defaults"], g.Summary, StringComparison.Ordinal);
        g.SpansText = "3x9";
        Assert.Contains(_s.L["gen.warn.defaults"], g.Summary, StringComparison.Ordinal);
    }

    // NBR 6120:2019, 6.4: a partir de 5 % de inclinação o empoçamento do Anexo D está dispensado. Vão de 20 m.
    [Theory]
    [InlineData("6,4", false, true)]  // 4 % em duas águas
    [InlineData("6,5", false, false)] // 5 %
    [InlineData("6,8", true, true)]   // 4 % em uma água
    [InlineData("7", true, false)]    // 5 %
    public void Almost_flat_roof_asks_for_the_ponding_check(string ridge, bool mono, bool warned)
    {
        var vm = _s.Vm;
        vm.Registry.Run("file.new");
        vm.Registry.Run("model.generators");
        var g = vm.Generators!;
        g.Kind = g.Kinds.Single(k => k.Key == "shed");
        g.ShedMonoSlope = mono;
        g.ShedSpanText = "20";
        g.ShedEaveText = "6";
        g.ShedRidgeText = ridge;
        Assert.True(warned == g.Summary.Contains(_s.L.Format("gen.shed.warn.flatRoof", "4", "5")), g.Summary);
    }

    // NBR 6120:2019, Anexo D, equações 1 a 3, refeitas aqui com os perfis padrão da galeria: viga do pórtico biapoiada do
    // beiral à cumeeira (L = 10 m), inércia forte por metro do módulo de 6 m, terça como secundário a um espaço de terça da
    // borda (flecha 5·g·s·B⁴/384EI), g = telhas 0,06 kN/m² + aço de terças e vigas por m², p = 150 mm/h.
    [Theory]
    [InlineData("6,4", true)]  // 4 %
    [InlineData("6,1", false)] // 1 %: a equação 1 fica abaixo do mínimo de 1 %
    public void Rain_intensity_turns_the_ponding_warning_into_the_annex_d_check(string ridge, bool passes)
    {
        var vm = _s.Vm;
        vm.Registry.Run("file.new");
        vm.Registry.Run("model.generators");
        var g = vm.Generators!;
        g.Kind = g.Kinds.Single(k => k.Key == "shed");
        g.ShedSpanText = "20";
        g.ShedEaveText = "6";
        Assert.False(g.ShedNeedsRain); // 7,5 m: 15 %
        g.ShedRidgeText = ridge;
        Assert.True(g.ShedNeedsRain);
        Assert.DoesNotContain("Anexo D)", g.Summary, StringComparison.Ordinal); // sem chuva: só o aviso
        g.ShedRainText = "150";

        var slope = 100 * (double.Parse(ridge, System.Globalization.CultureInfo.GetCultureInfo("pt-BR")) - 6) / 10;
        var (beam, purlin, m) = (g.BeamSection!, g.PurlinSection!, g.Material!);
        var n = int.Parse(g.ShedPurlinsText, System.Globalization.CultureInfo.InvariantCulture);
        double s = 10.0 / n, bay = 6, e = m.ElasticModulus;
        var dead = 0.06 + m.UnitWeight * (purlin.Area / s + beam.Area / bay);
        var a = 5 * dead * s * Math.Pow(bay, 4) / (384 * e * Math.Max(purlin.InertiaY, purlin.InertiaZ));
        var k = 100 * Math.Pow(10, 3) / (24 * e * Math.Max(beam.InertiaY, beam.InertiaZ) / bay);
        var eq1 = slope - a * 100 / s - k * dead;
        var eq2 = slope - a * 100 / s - k * (dead + 0.01 * 150);
        Assert.Equal(passes, eq1 >= 1 && eq2 > 0);
        var c = _s.L.Culture;
        var text = _s.L.Format(passes ? "gen.shed.ponding.ok" : "gen.shed.ponding.fails", "150", eq1.ToString("0.##", c), "1", eq2.ToString("0.##", c));
        Assert.Contains(text, g.Summary, StringComparison.Ordinal);
        Assert.DoesNotContain(_s.L.Format("gen.shed.warn.flatRoof", slope.ToString("0.##", c), "5"), g.Summary, StringComparison.Ordinal);
    }

    // Mola lateral da telha nas terças (AnalysisSettings.SheetingLateralStiffness, PR 1821 do Motor): sem valor padrão; digitada,
    // troca o aviso do módulo longo pela nota do valor e vai para a análise ao gerar. No galpão de 40 m com 2 naves o Motor
    // mediu: 10 kN/m por m fecha 3 de 6 combinações da P-Delta, 1.000 fecha as 6.
    [Fact]
    public void Sheeting_stiffness_is_typed_by_the_user_and_goes_to_the_analysis()
    {
        var vm = _s.Vm;
        vm.Registry.Run("file.new");
        vm.Registry.Run("model.generators");
        var g = vm.Generators!;
        g.Kind = g.Kinds.Single(k => k.Key == "shed");
        Assert.Equal("", g.ShedSheetingStiffnessText);
        g.ShedBaysText = "4x7,5";
        var warning = _s.L.Format("gen.shed.warn.longBay", "7,5");
        // Vazio: nada vai para a análise.
        Assert.True(g.Generate(), g.Summary);
        Assert.Null(vm.Session.Document.Analysis.SheetingLateralStiffness);
        g.ShedSheetingStiffnessText = "abc";
        Assert.False(g.CanGenerate);
        g.ShedSheetingStiffnessText = "1000";
        Assert.True(g.CanGenerate);
        Assert.Contains(_s.L.Format("gen.shed.sheetingSpring", "1000"), g.Summary, StringComparison.Ordinal);
        Assert.DoesNotContain(warning, g.Summary, StringComparison.Ordinal);
        g.ReplaceExisting = true;
        Assert.True(g.Generate(), g.Summary);
        Assert.Equal(1000, vm.Session.Document.Analysis.SheetingLateralStiffness);

    }
}
