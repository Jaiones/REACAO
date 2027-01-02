using Reacao.Catalogs;
using Reacao.Codes.Design;
using Reacao.Core.Model;
using Reacao.App.ViewModels.Panes;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Xunit;

namespace Reacao.App.Tests;

// Meta da v1.0, etapa 1 (João, 26/12): o galpão IBLab 10 × 20 m (memorial "Galpão metálico 5" e "projeto teste") refeito como
// novato, só pela tela, do arquivo novo às ligações e sapatas. Gabarito: /mnt/project-files/v1/galpao-iblab.reacao (tesoura de
// banzos U 150 x 50 x 4,75 e alma U 140 x 50 x 2,25 com 0,5 m no apoio, pilar W 200 x 26,6, terça Ue 200 x 75 x 20 x 2,00 com
// três trechos por água, correntes e X de Redondo 12,70; telhas 0,12 kN/m², fotovoltaico 0,18 kN/m², sobrecarga 0,25 kN/m²;
// V0 30 m/s, Cat. III; solo 150 kPa, aterro 0,6 m, μ 0,4).
// O registro do programa (Shared) é o que põe o perfil cadastrado ao alcance da verificação, como no aplicativo.
[Collection(nameof(Reacao.Editor.Catalog.UserProfileRegistry))]
public sealed class IblabShedFromScreenTests : IDisposable
{
    private readonly Shell _s = new(profiles: Reacao.Editor.Catalog.UserProfileRegistry.Shared);

    public void Dispose()
    {
        Reacao.Editor.Catalog.UserProfileRegistry.Shared.Set([]);
        _s.Dispose();
    }

    [Fact]
    public async Task Iblab_shed_from_new_file_to_connections_and_footings()
    {
        var vm = _s.Vm;
        // A alma da tesoura é um U fora da NBR 6355: o novato cadastra em "Perfis do usuário".
        vm.OpenUserProfiles();
        var u = vm.UserProfiles!;
        u.NewProfile();
        u.Shape = u.Shapes.Single(x => x.Value.Key == "U-dobrado");
        u.Designation = "U 140 x 50 x 2,25";
        foreach (var (n, t) in new[] { ("bw", "140"), ("bf", "50"), ("t", "2,25") })
            u.Dimensions.Single(x => x.Name == n).Text = t;
        Assert.True(u.Save(), u.Error);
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
        var userU = g.Sections.FirstOrDefault(x => x.Name == "U 140 x 50 x 2,25");
        Assert.True(userU is not null, "perfil do usuário fora da lista do gerador: " + string.Join(", ", g.Sections.Select(x => x.Name).Where(x => x.StartsWith('U'))));
        g.WebSection = userU;
        g.PurlinSection = Pick("Ue 200 x 75 x 20 x 2,00");
        g.SagRodSection = Pick("Redondo 12,70");
        g.BraceSection = Pick("Redondo 12,70");
        Assert.True(g.Generate(), g.Summary + " | " + g.Message);
        var d = vm.Session.Document;

        // Telhas e fotovoltaico nos panos da cobertura, num caso permanente novo cada (gerenciador de casos + inspetor do pano).
        // As telhas do memorial ficam no lugar das do gerador (0,06 kN/m² em todos os panos), que sai.
        var roof = d.LoadPanels.Values.Where(p => p.Outline.Min(v => v.Z) > 5.4).Select(p => p.Id).ToList();
        Assert.Equal(2, roof.Count);
        vm.Session.History.Execute(PropertyEdits.DeleteLoadCase(d.LoadCases.Single(c => c.Name == GeneratorEdits.SheetingCase).Key));
        vm.OpenLoadCases();
        foreach (var q in new[] { "0,12", "0,18" })
        {
            vm.LoadCases!.Add(vm.LoadCases.NewCase.Single(t => t.Nature == LoadNature.Permanent));
            var key = vm.Session.Document.LoadCases[^1].Key;
            Assert.Equal(key, vm.ActiveCaseKey); // o caso novo já fica ativo
            vm.Interaction.Selection = SelectionSet.Empty with { Panels = [.. roof] };
            var field = vm.Dock.Properties.Fields.OfType<PanelLoadsField>().Single();
            Assert.Equal(key, field.Case?.Value);
            field.Magnitude = q;
            field.AddCommand.Execute(null);
            Assert.Equal("", field.Error);
        }

        d = vm.Session.Document;
        Assert.Equal([-0.12, -0.12, -0.18, -0.18], d.LoadCases.Skip(2).SelectMany(c => c.Loads.OfType<PanelLoad>()).Select(l => l.Value));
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
        // Nada "não verificado" escondido: a alma em U do usuário entra na verificação como as do catálogo.
        var rows = vm.MemberChecks!.Rows;
        Assert.DoesNotContain(rows, r => r.Result.Status == CheckStatus.NotChecked);
        Assert.Contains(rows, r => r.Section == "U 140 x 50 x 2,25" && r.Result.Status == CheckStatus.Ok);
        // Com os perfis do IBLab o gerador da tesoura (#1417) não deixa barra reprovada nem pendente.
        Assert.DoesNotContain(rows, r => r.Result.Status != CheckStatus.Ok);

        Assert.True(vm.Registry.Run("model.connections"));
        await vm.Connections!.GenerateCommand.ExecuteAsync(null);
        d = vm.Session.Document;
        Assert.NotEmpty(d.Connections);
        Assert.Equal(("", ""), (vm.Connections.Warning, vm.Connections.Error));

        Assert.True(vm.Registry.Run("model.foundations"));
        var f = vm.Foundations!;
        (f.Soil, f.FillHeight, f.SoilFriction) = ("150", "0,6", "0,4");
        f.GenerateFootingsCommand.Execute(null);
        Assert.Equal("", f.Error);
        d = vm.Session.Document;
        Assert.Equal(10, d.Foundations.Count);
        Assert.All(d.Foundations, x => Assert.Equal(((double?)0.6, (double?)0.4), (x.FillHeight, x.SoilFriction)));
    }
}
