using Reacao.App.ViewModels;
using Reacao.Catalogs;
using Reacao.Catalogs.Profiles;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Results;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.App.Tests;

// Revisão de um projeto pronto pela tela (25/12): no prédio de concreto já calculado, com vento e sapatas, mudar um vão,
// o pé-direito, a seção dos pilares e acrescentar um pavimento. Antes os panos e as lajes ficavam no contorno antigo, a
// sapata seguia com o pilar antigo e nada avisava que o vento e as sapatas tinham ficado velhos.
public sealed class ProjectRevisionTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public async Task Revised_building_keeps_slabs_panels_and_footings_with_the_frame_and_warns_what_is_stale()
    {
        var vm = _s.Vm;
        vm.Registry.Run("file.new");
        vm.Registry.Run("model.generators");
        var g = vm.Generators!;
        g.Kind = g.Kinds.Single(k => k.Key == "space");
        g.Material = g.Materials.Single(m => m.Name == "C30");
        (g.SpansText, g.SpansYText, g.HeightsText) = ("2x5", "2x4", "3x3");
        Assert.True(g.Generate());
        var d = vm.Session.Document;
        var live = d.LoadCases.First(c => c.Nature == LoadNature.Variable);
        vm.Session.History.Execute(PlateEdits.AddPlatePressure(d.Plates.Keys.ToList(), live.Key, -2));
        vm.Registry.Run("loads.wind");
        vm.Wind!.V0 = "30";
        vm.Wind.GenerateCommand.Execute(null);
        await vm.RunAnalysisAsync();
        vm.Registry.Run("model.foundations");
        vm.Foundations!.Soil = "250";
        vm.Foundations.GenerateFootingsCommand.Execute(null);
        Assert.False(WindEdits.IsStale(vm.Session.Document));

        // Vão de 5 para 6 m: os nós de x = 10 andam 1 m; lajes e panos de fachada esticam junto.
        d = vm.Session.Document;
        vm.Session.History.Execute(DrawEdits.Move(SelectionSet.Empty with { Nodes = [.. d.Nodes.Values.Where(n => n.X > 9.99).Select(n => n.Id)] }, new Vec3(1, 0, 0)));
        d = vm.Session.Document;
        Assert.All(d.Plates.Values, p => Assert.Equal(11, p.Outline.Max(v => v.X), 6));
        Assert.Equal(11, d.LoadPanels.Values.SelectMany(p => p.Outline).Max(v => v.X), 6);
        Assert.True(WindEdits.IsStale(d));

        // Pé-direito do térreo de 3 para 3,5 m: as lajes de cima sobem inteiras.
        vm.Session.History.Execute(DrawEdits.Move(SelectionSet.Empty with { Nodes = [.. d.Nodes.Values.Where(n => n.Z > 2.99).Select(n => n.Id)] }, new Vec3(0, 0, 0.5)));
        d = vm.Session.Document;
        Assert.Equal([3.5, 6.5, 9.5], d.Plates.Values.Select(p => p.Outline.Max(v => v.Z)).Order());
        Assert.All(d.Plates.Values, p => Assert.Equal(p.Outline.Min(v => v.Z), p.Outline.Max(v => v.Z)));
        Assert.Equal(9.5, d.LoadPanels.Values.SelectMany(p => p.Outline).Max(v => v.Z), 6);

        // Pilares do térreo de 20 × 40 para 25 × 50: a sapata confere as bielas com o pilar novo.
        var columns = d.Members.Values.Where(m => m.Design?.Role == MemberRole.Column && d.Supports.ContainsKey(m.Start.Id)).Select(m => m.Id).ToList();
        Assert.Equal(9, columns.Count);
        Assert.True(ConcreteSections.TryParse("Ret 25x50", out var big));
        vm.Session.History.Execute(PropertyEdits.SetMembers(columns, new MemberChanges { Section = big!.ToCoreSection() }));
        // Planta de 10 × 8 m, mais longa em X: o gerador gira os pilares (lado maior contra o vento da fachada maior, em Y).
        Assert.All(vm.Session.Document.Foundations, f => Assert.Equal((0.25, 0.5), (f.Columns[0].Ap, f.Columns[0].Bp)));

        // Pavimento a mais: copiar o último (nós, barras, laje e panos de fachada) 3 m acima.
        d = vm.Session.Document;
        var below = d.Nodes.Values.Max(n => n.Z) - 3 - 0.01;
        vm.Session.History.Execute(DrawEdits.Copy(SelectionSet.Empty with
        {
            Nodes = [.. d.Nodes.Values.Where(n => n.Z > below).Select(n => n.Id)],
            Members = [.. d.Members.Values.Where(m => Math.Min(d.Nodes[m.Start.Id].Z, d.Nodes[m.End.Id].Z) > below).Select(m => m.Id)],
            Plates = [.. d.Plates.Values.Where(p => p.Outline[0].Z > 9.4).Select(p => p.Id)],
            Panels = [.. d.LoadPanels.Values.Where(p => p.Outline.Min(v => v.Z) > below).Select(p => p.Id)],
        }, new Vec3(0, 0, 3)));
        d = vm.Session.Document;
        Assert.Equal((84, 4, 32), (d.Members.Count, d.Plates.Count, d.LoadPanels.Count));

        // Ao recalcular, a tela diz o que ficou velho: o vento (geometria nova) e as sapatas que não atendem mais.
        Assert.Contains(ModelScan.Run(d, _s.L), m => m.Code == "scan.windStale");
        await vm.RunAnalysisAsync();
        Assert.True(vm.HasResults);
        Assert.Contains(_s.L["scan.windStale"], vm.Message);
        var failing = FoundationChecks.Run(ModelBridge.ToModel(d), vm.ResultsView.Set).Count(c => c.Result.Status != Reacao.Codes.Design.CheckStatus.Ok);
        Assert.True(failing > 0);
        Assert.Contains(_s.L.Format("analysis.foundationsFail", failing), vm.Message);

        // Vento gerado de novo: o aviso some.
        vm.Registry.Run("loads.wind");
        vm.Wind.GenerateCommand.Execute(null);
        Assert.False(WindEdits.IsStale(vm.Session.Document));
        Assert.DoesNotContain(ModelScan.Run(vm.Session.Document, _s.L), m => m.Code == "scan.windStale");
    }
}
