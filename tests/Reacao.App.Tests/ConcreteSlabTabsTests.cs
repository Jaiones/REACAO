using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Reacao.App.ViewModels.Panes;
using Reacao.Core.Model;
using Reacao.Core.IO;
using Reacao.Editor.Editing;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.App.Tests;

// Abas Lajes e Punção da tela "Concreto NBR 6118" no exemplo completo (laje maciça de 12 cm em C30 apoiada nas vigas do
// mezanino). As contas são de SlabChecks (conferidas em Reacao.Editor.Tests.SlabChecksTests); aqui só se confere que a
// tela mostra a laje e, na aba própria, a parede.
public sealed class ConcreteSlabTabsTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [AvaloniaFact]
    public async Task Concrete_screen_lists_the_mezzanine_slab()
    {
        await _s.Vm.OpenExampleAsync(Reacao.App.ViewModels.MainWindowViewModel.FullExample);
        _s.Vm.RunAnalysisNow();
        Assert.True(_s.Vm.Registry.Run("design.concrete"));
        await _s.Vm.LastOperation;

        var row = Assert.Single(_s.Vm.ConcreteChecks!.SlabRows);
        Assert.Equal("Laje do mezanino", row.Slab);
        Assert.Equal("12", row.Thickness);
        Assert.Equal("atende", row.Status);
        Assert.NotEmpty(row.AsBottom);
        // A laje apoia nas vigas: nenhum pilar sem viga no nó, e a punção entre as vigas fica abaixo de metade da resistência, sem linha.
        Assert.Empty(_s.Vm.ConcreteChecks.PunchingRows);
        Assert.False(_s.Vm.ConcreteChecks.HasRibbed); // o exemplo não tem nervurada

        var wall = Assert.Single(_s.Vm.ConcreteChecks.WallRows);
        Assert.Equal("atende", wall.Status);
        Assert.StartsWith("vertical ", wall.Bars);
        var w = new Window { Width = 1300, Height = 500, Content = new Reacao.App.Views.Panes.MemberChecksView { DataContext = _s.Vm.ConcreteChecks } };
        w.Show();
        var tab = w.GetVisualDescendants().OfType<TabItem>().Single(t => Equals(t.Header, "Paredes"));
        Assert.True(tab.IsVisible);
        tab.IsSelected = true;
        w.UpdateLayout();
        if (Environment.GetEnvironmentVariable("REACAO_SCREENSHOTS") is { Length: > 0 } shots && w.CaptureRenderedFrame() is { } frame)
            frame.Save(Path.Combine(shots, "paredes.png"), new PngBitmapEncoderOptions());
        w.Close();
    }

    [AvaloniaFact]
    public async Task A_slab_becomes_a_raft_in_the_properties_and_its_soil_is_checked()
    {
        // 20 kN/m² de carga sobre o solo: tensão de 20 kN/m², com 15 admissíveis não passa e com 30 passa.
        var m = new StructuralModel();
        var c30 = new Material("C30", 26_838_405, 25, 11_182_669) { Kind = MaterialKind.CastInPlaceConcrete };
        m.SetPlate(new Plate(1, [new(0, 0, 0), new(5, 0, 0), new(5, 4, 0), new(0, 4, 0)], 0.3, c30, 0.5));
        var q = new LoadCase("Q");
        q.Add(new PlatePressure(1, -20));
        m.AddLoadCase(q);
        m.AddCombination(new LoadCombination("ELU", [(q, 1.4)]) { Kind = CombinationKind.UltimateNormal });
        m.AddCombination(new LoadCombination("ELS", [(q, 1.0)]) { Kind = CombinationKind.ServiceRare });
        var path = Path.Combine(Path.GetTempPath(), $"radier-{Guid.NewGuid():N}.reacao");
        try
        {
            ModelFile.Save(m, path);
            _s.Vm.Session.Open(path);
        }
        finally
        {
            File.Delete(path);
        }

        _s.Vm.Interaction.Selection = SelectionSet.Of(plates: [1]);
        TextField Field(string key) => _s.Vm.Dock.Properties.Fields.OfType<TextField>().Single(f => f.Label == _s.L[key]);
        void Write(string key, string text) { var f = Field(key); f.Text = text; f.Commit(); Assert.Equal("", f.Error ?? ""); }
        Write("plate.soilModulus", "20000");

        async Task<RaftSoilCheckRow> Row(string allowable)
        {
            Write("plate.soilPressure", allowable);
            _s.Vm.RunAnalysisNow();
            Assert.True(_s.Vm.Registry.Run("design.concrete"));
            await _s.Vm.LastOperation;
            return Assert.Single(_s.Vm.ConcreteChecks!.RaftRows);
        }

        Assert.Equal(("L1", "ELS", "20,0 / 15,0", "100 %", "1,0", "não atende"), await Row("15") is var r ? (r.Slab, r.Combination, r.Pressure, r.Contact, r.Settlement, r.Status) : default);
        Assert.Equal("atende", (await Row("30")).Status);
        Write("plate.soilModulus", "");
        Assert.Null(_s.Vm.Session.Document.Plates[1].SoilPressure);

        // Só com a tensão admissível, o coeficiente vem da tabela; digitado outro, o botão traz o da tabela de volta.
        Write("plate.soilPressure", "196,133");
        Assert.Equal(4 * 9806.65, _s.Vm.Session.Document.Plates[1].FoundationModulus!.Value, 1.0);
        Write("plate.soilModulus", "20000");
        _s.Vm.Dock.Properties.Fields.OfType<ActionField>().Single(f => f.Label == _s.L["plate.soilTable"]).RunCommand.Execute(null);
        Assert.Equal(4 * 9806.65, _s.Vm.Session.Document.Plates[1].FoundationModulus!.Value, 1.0);

        // Sondagem guardada num bloco sobre estacas: N médio 9 dá 180 kN/m² (L. C. C. Pires, UFMG, 2023, p. 22).
        _s.Vm.Session.History.Execute(new EditCommand("edit.setPlates", d => d with { Foundations = d.Foundations.Add(new Foundation(1, FoundationKind.PileCap, [], 1, 1, 0.6, 0.05, 25_000)
        {
            Pile = new PileDesign(PileType.Bored, 8, [.. Enumerable.Repeat(new SptReading(9, SoilType.SiltySand), 10)]),
        }) }));
        _s.Vm.Dock.Properties.Fields.OfType<ActionField>().Single(f => f.Label == _s.L["plate.soilSpt"]).RunCommand.Execute(null);
        Assert.Equal(180, _s.Vm.Session.Document.Plates[1].SoilPressure);
    }
}
