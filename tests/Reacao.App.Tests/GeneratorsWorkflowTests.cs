using Reacao.App.ViewModels.Panes;
using Reacao.Core.Model;
using Reacao.Editor.Editing;
using Xunit;

namespace Reacao.App.Tests;

/// <summary>Botão Geradores: janela do pórtico plano com GeneratorEdits, um passo do desfazer (issue #121).</summary>
public sealed class GeneratorsWorkflowTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public async Task Plane_frame_is_generated_from_the_window_as_one_undo_step()
    {
        await _s.Vm.OpenExampleAsync();
        var before = _s.Vm.Session.Document;
        _s.Vm.Registry.Run("model.generators");
        var g = _s.Vm.Generators!;
        Assert.Contains(g, _s.Vm.Dock.Views!.VisibleDockables!);

        // Padrão "3x6 8" e "4,5 3,5": 4 vãos × 2 pavimentos = 10 pilares e 8 vigas, 5 apoios.
        Assert.Equal([6.0, 6, 6, 8], g.Spans);
        Assert.Equal([4.5, 3.5], g.Heights);
        Assert.Equal("4 vão(s) × 2 pavimento(s): 18 barras, 15 nós, 5 apoios.", g.Summary);
        g.OriginY = "30"; // longe do galpão de exemplo
        g.Direction = g.Directions.Single(d => (bool)d.Value == false);
        g.Support = g.Supports.Single(s => (SupportType)s.Value == SupportType.Pinned);
        g.Material = g.Materials.First(m => m.Name == "ASTM A36");
        Assert.True(g.CanGenerate);
        Assert.True(g.Generate());

        var d = _s.Vm.Session.Document;
        Assert.Equal(before.Members.Count + 18, d.Members.Count);
        var bases = d.Nodes.Values.Where(n => n.Y == 30 && n.Z == 0).Select(n => n.Id).ToList();
        Assert.Equal(5, bases.Count);
        Assert.All(bases, id => Assert.Equal([true, true, true, false, false, false], d.Supports[id].Fixes));
        Assert.All(d.Members.Values.Where(m => m.Start.Y == 30), m => Assert.Equal("ASTM A36", m.Material.Name));
        Assert.Equal("Desfazer: gerar pórtico (18 barras)", _s.Vm.UndoDetail);
        Assert.Contains("18 barras", g.Message);

        _s.Vm.Registry.Run("edit.undo");
        Assert.Equal(before.Members.Count, _s.Vm.Session.Document.Members.Count);
        Assert.Equal(before.Nodes.Count, _s.Vm.Session.Document.Nodes.Count);
    }

    [Fact]
    public async Task Invalid_input_blocks_generate_and_says_why()
    {
        await _s.Vm.OpenExampleAsync();
        _s.Vm.Registry.Run("model.generators");
        var g = _s.Vm.Generators!;
        var count = _s.Vm.Session.Document.Members.Count;

        g.SpansText = "3x0";
        Assert.False(g.CanGenerate);
        Assert.StartsWith("Vãos (m): ", g.Summary, StringComparison.Ordinal);
        Assert.False(g.Generate());
        Assert.Equal(count, _s.Vm.Session.Document.Members.Count);

        g.SpansText = "6";
        g.OriginZ = "abc";
        Assert.Equal("Origem: digite três números.", g.Summary);

        // Sem limite de barras desde 08/12/2026 (pedido do João, ADR 0094): 401·3 pilares + 400·3 vigas.
        g.OriginZ = "0";
        g.SpansText = "400x1";
        g.HeightsText = "3x3";
        Assert.True(g.CanGenerate);
        Assert.Equal(401 * 3 + 400 * 3, g.Lines.Count);
    }
}
