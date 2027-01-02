using Reacao.Catalogs;
using Reacao.Codes.Design;
using Reacao.Core.Model;
using Reacao.Editor.Editing;
using Xunit;

namespace Reacao.App.Tests;

// Meta da v1.0 (26/12): o galpão IBLab 10 × 20 m gerado pela tela com os perfis do gabarito (/mnt/project-files/v1/galpao-iblab.reacao:
// tesoura de banzos U 150 x 50 x 4,75 com 0,5 m no apoio, pilar W 200 x 26,6, terça Ue 200 x 75 x 20 x 2,00 em três trechos por
// água, correntes e X de Redondo 12,70, sem longarinas; telhas 0,12 e fotovoltaico 0,18 kN/m²; V0 30 m/s, Cat. III). A alma do
// gabarito (U 140 x 50 x 2,25) está fora da NBR 6355: aqui vai a U 150 x 50 x 2,25 do catálogo. Antes, 46 barras reprovavam: as
// escoras do banzo inferior com a seção do banzo (esbeltez 346), o banzo de baixo da tesoura do oitão e a terça do beiral, carregados
// pela parede sem longarina (relato da Interface A).
public sealed class IblabTrussShedGeneratorTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public async Task Iblab_truss_shed_with_its_own_profiles_has_no_failing_member()
    {
        var vm = _s.Vm;
        vm.Registry.Run("file.new");
        vm.Registry.Run("model.generators");
        var g = vm.Generators!;
        g.Kind = g.Kinds.Single(k => k.Key == "shed");
        Section Pick(string name) => Reacao.Catalogs.Profiles.ProfileCatalogs.FindAll(name).First(p => p.Designation == name).ToCoreSection();
        g.ShedSpanText = "10";
        g.ShedBaysText = "4x5";
        g.ShedEaveText = "5,5";
        g.ShedRidgeText = "6";
        g.ShedPurlinsText = "3";
        g.ShedSagRodsText = "2";
        g.ShedGirtsText = "0";
        g.ShedTruss = true;
        g.ShedTrussDepthText = "0,5";
        g.ColumnSection = Pick("W 200 x 26,6");
        g.BeamSection = Pick("U 150 x 50 x 4,75");
        g.WebSection = Pick("U 150 x 50 x 2,25");
        g.PurlinSection = Pick("Ue 200 x 75 x 20 x 2,00");
        g.SagRodSection = Pick("Redondo 12,70");
        g.BraceSection = Pick("Redondo 12,70");
        Assert.True(g.Generate(), g.Summary + " | " + g.Message);
        var d = vm.Session.Document;

        // Telhas do memorial (0,12 kN/m²) só na cobertura, no caso de telhas que o gerador lança (0,06 em todos os panos), e
        // fotovoltaico num caso permanente novo (gerenciador de casos + inspetor do pano).
        var roof = d.LoadPanels.Values.Where(p => p.Outline.Min(v => v.Z) > 5.4).Select(p => p.Id).ToList();
        Assert.Equal(2, roof.Count);
        var sheeting = d.LoadCases.Single(c => c.Name == GeneratorEdits.SheetingCase).Key;
        vm.Session.History.Execute(PanelEdits.SetLoad(d.LoadPanels.Keys.Except(roof).ToList(), sheeting, 0));
        vm.Session.History.Execute(PanelEdits.SetLoad(roof, sheeting, -0.12));
        vm.OpenLoadCases();
        foreach (var q in new[] { "0,18" })
        {
            vm.LoadCases!.Add(vm.LoadCases.NewCase.Single(t => t.Nature == LoadNature.Permanent));
            var key = vm.Session.Document.LoadCases[^1].Key;
            Assert.Equal(key, vm.ActiveCaseKey); // o caso novo já fica ativo
            foreach (var pid in roof) vm.Session.History.Execute(PanelEdits.AddLoad(pid, key, -double.Parse(q, new System.Globalization.CultureInfo("pt-BR"))));
        }

        d = vm.Session.Document;
        Assert.Equal([-0.12, -0.12, -0.18, -0.18], d.LoadCases.Skip(2).SelectMany(c => c.Loads.OfType<PanelLoad>()).Select(l => l.Value));
        Assert.Equal(GeneratorEdits.SheetingCase, d.LoadCases[2].Name);
        vm.Interaction.Selection = SelectionSet.Empty;

        Assert.True(vm.Registry.Run("loads.wind"));
        vm.Wind!.V0 = "30";
        vm.Wind.Category = vm.Wind.Categories.Single(c => c.Value == "III");
        vm.Wind.GenerateCommand.Execute(null);
        Assert.Equal("", vm.Wind.Error);
        await vm.RunAnalysisAsync();
        Assert.True(vm.HasResults, vm.Message);

        await vm.OpenMemberChecksAsync();
        d = vm.Session.Document;
        var rows = vm.MemberChecks!.Rows;
        Assert.NotEmpty(rows);
        Assert.All(rows, r => Assert.True(r.Result.Status == CheckStatus.Ok, $"{r.Section}: {r.Status} {r.Utilization:F2} {r.Governing}"));
        // Escoras de 5 m ao longo do galpão: tubo do catálogo com esbeltez até 200, não o U do banzo.
        var struts = d.Members.Values.Where(m => m.Design?.Role == MemberRole.Brace && m.Section.Name.StartsWith("Tubo Ø")).ToList();
        Assert.NotEmpty(struts);
        Assert.All(struts, m => Assert.True(m.Length / Math.Sqrt(Math.Min(m.Section.InertiaY, m.Section.InertiaZ) / m.Section.Area) <= 200));
        // Parede sem longarina: numa direção, de pilar a pilar; só os pilares recebem.
        var walls = d.LoadPanels.Values.Where(p => p.Name is "Parede esquerda" or "Parede direita").ToList();
        Assert.Equal(2, walls.Count);
        Assert.All(walls, p => Assert.All(p.Members!, id => Assert.Equal(MemberRole.Column, d.Members[id].Design?.Role)));
    }
}
