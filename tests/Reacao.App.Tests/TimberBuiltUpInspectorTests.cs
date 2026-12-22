using Reacao.App.ViewModels.Panes;
using Reacao.Core.Model;
using Reacao.Editor.Editing;
using Xunit;

namespace Reacao.App.Tests;

// Peça composta de madeira no inspetor da barra (formato 40, ADR 0264): a tela grava o registro que a verificação da
// NBR 7190-1:2022 vai ler. Sem conta aqui: os valores conferidos são os do próprio registro (Validate).
public sealed class TimberBuiltUpInspectorTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    private ChoiceField Choice(string label) => _s.Vm.Dock.Properties.Fields.OfType<ChoiceField>().Single(f => f.Label == label);

    private TextField Text(string label) => _s.Vm.Dock.Properties.Fields.OfType<TextField>().Single(f => f.Label == label);

    private static void Pick(ChoiceField f, string label) => f.Selected = f.Items.Single(i => i.Label == label);

    [Fact]
    public void Timber_member_becomes_built_up_beam_then_spaced_column_and_back()
    {
        _s.Vm.Registry.Run("file.new");
        _s.Vm.Registry.Run("model.generators");
        var g = _s.Vm.Generators!;
        g.Kind = g.Kinds.Single(k => k.Key == "truss");
        g.Material = g.Materials.First(m => m.Kind == MaterialKind.Timber);
        Assert.True(g.Generate());
        var id = _s.Vm.Session.Document.Members.Keys.Min();
        _s.Vm.Interaction.Selection = SelectionSet.Of(members: [id]);
        Assert.Equal("Não (peça única)", Choice("Peça composta").Selected!.Label);

        Pick(Choice("Peça composta"), "Viga composta (método γ, 6.7.2)");
        var b = Assert.Single(_s.Vm.Session.Document.TimberBuiltUps);
        Assert.Equal((id, TimberBuiltUpKind.Beam, 2), (b.Member, b.Kind, b.Layers.Count));

        var layers = Text("Camadas b×h, de cima para baixo");
        layers.Text = "6x5; 6x6; 6x5";
        layers.Commit();
        Assert.Equal("", layers.Error);
        Assert.Equal([new TimberLayer(0.06, 0.05), new TimberLayer(0.06, 0.06), new TimberLayer(0.06, 0.05)],
            _s.Vm.Session.Document.TimberBuiltUps[0].Layers);

        layers = Text("Camadas b×h, de cima para baixo");
        layers.Text = "6x5; 6x5; 6x5; 6x5"; // quatro camadas: a conferência do registro recusa
        layers.Commit();
        Assert.Contains("2 ou 3 camadas", layers.Error, StringComparison.Ordinal);

        Pick(Choice("Ligação entre peças"), "Cola");
        Assert.Equal(new TimberFastener(TimberFastenerType.Glued, 0, 0), _s.Vm.Session.Document.TimberBuiltUps[0].Fastener);
        Assert.DoesNotContain(_s.Vm.Dock.Properties.Fields, f => f.Label == "Diâmetro");

        Pick(Choice("Peça composta"), "Coluna de peças afastadas (6.8.2)");
        var c = Assert.Single(_s.Vm.Session.Document.TimberBuiltUps);
        Assert.Equal((TimberBuiltUpKind.SpacedColumn, 2), (c.Kind, c.Pieces));
        Pick(Choice("Número de peças"), "3");
        var spacing = Text("Distância entre espaçadores");
        spacing.Text = "40";
        spacing.Commit();
        Assert.Equal((3, 0.40), (_s.Vm.Session.Document.TimberBuiltUps[0].Pieces, _s.Vm.Session.Document.TimberBuiltUps[0].SpacerSpacing!.Value));

        Pick(Choice("Peça composta"), "Não (peça única)");
        Assert.Empty(_s.Vm.Session.Document.TimberBuiltUps);
        _s.Vm.Session.History.Undo();
        Assert.Equal(3, Assert.Single(_s.Vm.Session.Document.TimberBuiltUps).Pieces);
    
    }

    [Fact]
    public void Truss_node_gets_a_bolted_joint_then_a_notch()
    {
        _s.Vm.Registry.Run("file.new");
        _s.Vm.Registry.Run("model.generators");
        var g = _s.Vm.Generators!;
        g.Kind = g.Kinds.Single(k => k.Key == "truss");
        g.Material = g.Materials.First(m => m.Kind == MaterialKind.Timber);
        Assert.True(g.Generate());
        var d = _s.Vm.Session.Document;
        var node = d.Nodes.Keys.First(n => d.Members.Values.Count(m => m.Start.Id == n || m.End.Id == n) >= 3);
        _s.Vm.Interaction.Selection = SelectionSet.Of(nodes: [node]);

        Pick(Choice("Ligação"), "Por pinos (item 8)");
        var j = Assert.Single(_s.Vm.Session.Document.TimberJoints);
        Assert.Equal((node, TimberJointKind.Dowel, 2, 1), (j.Node, j.Kind, j.Count, j.ShearPlanes));
        Assert.True(j.Members.Count >= 3);

        Pick(Choice("Planos de corte"), "2");
        j = _s.Vm.Session.Document.TimberJoints[0];
        Assert.Equal((2, j.T1), (j.ShearPlanes, j.T2));
        var count = Text("Número de pinos");
        count.Text = "0";
        count.Commit();
        Assert.Contains("ao menos um pino", count.Error, StringComparison.Ordinal);

        Pick(Choice("Ligação"), "Por entalhe");
        j = Assert.Single(_s.Vm.Session.Document.TimberJoints);
        Assert.Equal((TimberJointKind.Notch, 0.03, 0.15), (j.Kind, j.Depth!.Value, j.Heel!.Value));
        var second = j.Members[1];
        Pick(Choice("Barra que entra"), $"Barra {second}");
        Assert.Equal(second, _s.Vm.Session.Document.TimberJoints[0].Members[0]);

        Pick(Choice("Ligação"), "Nenhuma");
        Assert.Empty(_s.Vm.Session.Document.TimberJoints);
    }
}
