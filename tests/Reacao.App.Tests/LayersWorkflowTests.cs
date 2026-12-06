using Reacao.App.ViewModels.Panes;
using Reacao.Core.Model;
using Reacao.Editor.Editing;
using Xunit;

namespace Reacao.App.Tests;

/// <summary>Camadas na interface (ADR 0026): gerenciador, painel Projeto, inspetor, esconder e cor nas vistas, arquivo.</summary>
public sealed class LayersWorkflowTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    private LayersViewModel Layers => _s.Vm.Layers!;

    [Fact]
    public async Task Selection_goes_to_a_new_layer_that_hides_colours_undoes_and_is_saved()
    {
        await _s.Vm.OpenExampleAsync();
        var d = _s.Vm.Session.Document;
        var columns = d.Members.Values.Where(m => Math.Abs(m.Start.X - m.End.X) < 1e-9 && Math.Abs(m.Start.Y - m.End.Y) < 1e-9)
            .Select(m => m.Id).ToList();
        Assert.NotEmpty(columns);

        _s.Vm.Registry.Run("model.layers");
        Assert.NotNull(_s.Vm.Layers);
        Assert.True(Layers.HasNoLayers);

        // Selecionar os pilares e criar a camada: a seleção já vai para ela.
        _s.Vm.Interaction.Selection = SelectionSet.Of(members: columns);
        Layers.NewName = "Pilares";
        Layers.AddCommand.Execute(null);
        Assert.Single(Layers.Rows);
        Assert.Equal("Pilares", Layers.Rows[0].Name);
        Assert.Equal(columns.Count, LayerEdits.Count(_s.Vm.Session.Document, "Pilares").Members);
        Assert.Equal($"{columns.Count} barras", Layers.Rows[0].Count);

        // Inspetor: campo Camada, em primeiro, com a camada comum.
        var field = Assert.IsType<ChoiceField>(_s.Vm.Dock.Properties.Fields.First());
        Assert.Equal("Camada", field.Label);
        Assert.Equal("Pilares", field.Selected!.Value);

        // Painel Projeto: linha da camada com a cor; o clique seleciona os objetos.
        _s.Vm.Interaction.Selection = SelectionSet.Empty;
        _s.Vm.Dock.Project.Toggle(_s.Vm.Dock.Project.Sections.SelectMany(x => x.Items).First(i => i.Group == "layers"));
        var row = _s.Vm.Dock.Project.Sections.SelectMany(x => x.Items).First(i => i.Key == "select:layer:Pilares");
        Assert.Equal(_s.Vm.Session.Document.Layers[0].Color, row.Swatch);
        _s.Vm.ActivateProjectItem(row.Key);
        Assert.Equal(columns.Order(), _s.Vm.Interaction.Selection.Members.ToList());

        // Vista: barras com a cor da camada; o botão da barra de status desliga.
        var v = _s.Vm.ActiveView!;
        var f = v.BuildFrame(1000, 700);
        Assert.All(columns, id => Assert.Equal(LayerEdits.Argb(Layers.Rows[0].Color), f.MemberColors[id]));
        _s.Vm.StatusBar.Toggle("status.layerColors");
        Assert.Empty(v.BuildFrame(1000, 700).MemberColors);
        _s.Vm.StatusBar.Toggle("status.layerColors");

        // Cor nova pela paleta.
        Layers.Rows[0].PickCommand.Execute(Layers.Palette[2]);
        Assert.Equal(Layers.Palette[2].Hex, _s.Vm.Session.Document.Layers[0].Color);

        // Esconder: os pilares saem da vista (nem são apontados); desfazer volta.
        Layers.Rows[0].Visible = false;
        Assert.DoesNotContain(v.BuildFrame(1000, 700).MemberAxes, a => columns.Contains(a.Id));
        _s.Vm.Registry.Run("edit.undo");
        Assert.True(Layers.Rows[0].Visible);
        Assert.Contains(v.BuildFrame(1000, 700).MemberAxes, a => columns.Contains(a.Id));

        // Renomear pela caixa e confirmar; nome repetido não passa.
        Layers.Rows[0].Name = "Colunas";
        Layers.Rows[0].CommitNameCommand.Execute(null);
        Assert.Equal("Colunas", _s.Vm.Session.Document.Layers[0].Name);
        Layers.NewName = "colunas";
        Layers.AddCommand.Execute(null);
        Assert.Equal("Já existe uma camada chamada \"colunas\".", Layers.Error);

        // Gravar e reabrir: as camadas vêm do arquivo (formato 6).
        Layers.Rows[0].Visible = false;
        var path = Path.Combine(Path.GetDirectoryName(_s.Store.Path)!, "camadas.reacao");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        _s.Vm.Session.Save(path);
        _s.Vm.Session.New();
        Assert.Empty(Layers.Rows);
        _s.Vm.Session.Open(path);
        var layer = Assert.Single(_s.Vm.Session.Document.Layers);
        Assert.Equal(new Layer("Colunas", Layers.Palette[2].Hex, false), layer);
        Assert.False(Layers.Rows[0].Visible);
        Assert.Equal(columns.Count, LayerEdits.Count(_s.Vm.Session.Document, "Colunas").Members);

        // Apagar a camada: as barras continuam, sem camada.
        Layers.Rows[0].DeleteCommand.Execute(null);
        Assert.Empty(_s.Vm.Session.Document.Layers);
        Assert.All(columns, id => Assert.True(_s.Vm.Session.Document.Members.ContainsKey(id)));
    }
}
