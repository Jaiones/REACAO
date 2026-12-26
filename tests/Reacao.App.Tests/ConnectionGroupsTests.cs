using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Xunit;

namespace Reacao.App.Tests;

/// <summary>
/// Janela de Ligações num projeto pronto (galpão com mezanino, ligações geradas): escolher o nó leva à ligação dele, a
/// mudança vale para as ligações iguais (como os grupos do CYPE Connect), Ctrl+Z desfaz todas de uma vez, e os grupos
/// continuam depois de gravar e reabrir. Sem conta de engenharia: só o que a tela grava.
/// </summary>
public sealed class ConnectionGroupsTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    // Uma ligação genérica com outras iguais, e uma operação dela para desligar.
    private static (GenericConnection C, IReadOnlyList<int> Alike) Grouped(ModelDocument d) =>
        d.Connections.OfType<GenericConnection>().Select(c => (c, ConnectionEdits.Alike(d, c))).First(x => x.Item2.Count > 0);

    [Fact]
    public void Mudanca_vale_para_as_iguais_cada_uma_no_seu_no_e_desfaz_junto()
    {
        var d = ModelBridge.FromModel(FileRoundTripAuditTests.Full());
        var (c, alike) = Grouped(d);
        var ops = c.Operations.Select((o, i) => i == 0 ? o with { Enabled = !o.Enabled } : o).ToList();
        var after = new GenericConnection(c.Id, c.Node, c.SupportingMember, c.SupportedMember, c.Face, ops, c.OtherMembers) { MemberModels = c.MemberModels, Template = c.Template };
        var changed = ConnectionEdits.ReplaceAlike(c, after, alike).Apply(d);

        foreach (var id in alike.Append(c.Id))
        {
            var (old, now) = (d.Connections.Single(x => x.Id == id), Assert.IsType<GenericConnection>(changed.Connections.Single(x => x.Id == id)));
            Assert.Equal(old.Node, now.Node);
            Assert.Equal(ConnectionEdits.Roles(old), ConnectionEdits.Roles(now));
            Assert.Equal(!c.Operations[0].Enabled, now.Operations[0].Enabled);
            Assert.Equal(((GenericConnection)old).Operations[0].Name, now.Operations[0].Name); // cada uma com os nomes dela
        }

        Assert.Equal(d.Connections.Count, changed.Connections.Count);
        Assert.Equal(alike.Count, ConnectionEdits.Alike(changed, changed.Connections.Single(x => x.Id == c.Id)).Count);
        Assert.Empty(EditSweepTests.Dangling(changed));
    }

    /// <summary>
    /// Formato 53: trocar a ligação na janela mantém a marca da geometria da gravada, e a ligação antiga, sem marca,
    /// continua sem ela (só gerar de novo marca; senão abrir, mexer numa medida e salvar esconderia a geometria velha).
    /// </summary>
    [Fact]
    public void Troca_na_janela_nao_marca_ligacao_antiga()
    {
        var d = ModelBridge.FromModel(FileRoundTripAuditTests.Full());
        var (c, _) = Grouped(d);
        Assert.NotNull(c.Generated);
        var after = new GenericConnection(c.Id, c.Node, c.SupportingMember, c.SupportedMember, c.Face, c.Operations.Select((o, i) => i == 0 ? o with { Enabled = !o.Enabled } : o).ToList(), c.OtherMembers) { MemberModels = c.MemberModels, Template = c.Template };
        Assert.Equal(c.Generated, ConnectionEdits.Replace(after).Apply(d).Connections.Single(x => x.Id == c.Id).Generated);

        var old = d with { Connections = d.Connections.Replace(c, c with { Generated = null }) };
        Assert.Null(ConnectionEdits.Replace(after).Apply(old).Connections.Single(x => x.Id == c.Id).Generated);
    }

    [Fact]
    public void Janela_segue_o_no_escolhido_e_aplica_as_iguais()
    {
        _s.Vm.Session.OpenJson(ModelFile.ToJson(FileRoundTripAuditTests.Full()));
        Assert.True(_s.Vm.Registry.Run("model.connections"));
        var w = _s.Vm.Connections!;
        var before = _s.Vm.Session.Document;
        var (c, alike) = Grouped(before);

        _s.Vm.Interaction.Selection = SelectionSet.Of(nodes: [c.Node]);
        Assert.Equal(c.Node, before.Connections.Single(x => x.Id == w.Selected!.Id).Node);
        w.Selected = w.Rows.Single(r => r.Id == c.Id);
        Assert.Equal(alike.Count, w.AlikeCount);
        Assert.True(w.ApplyToAlike);

        w.SelectedOperation = 0;
        var field = w.OperationFields.First(x => double.TryParse(x.Text.Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) && v > 0);
        var typed = (double.Parse(field.Text.Replace(',', '.'), System.Globalization.CultureInfo.InvariantCulture) * 1.5).ToString(_s.L.Culture);
        field.Text = typed;
        w.ApplyOperationCommand.Execute(null);
        Assert.Equal("", w.Error);
        Assert.Equal(_s.L.Format("connections.alike.done", alike.Count), w.Status);
        var now = _s.Vm.Session.Document;
        Assert.Equal(alike.Count + 1, now.Connections.Count(x => !before.Connections.Contains(x)));

        _s.Vm.Session.History.Undo();
        Assert.Same(before, _s.Vm.Session.Document);
        Assert.Equal("", w.Status); // o aviso da mudança desfeita some

        // Desmarcado: só a escolhida muda, e ela sai do grupo.
        w.ApplyToAlike = false;
        w.SelectedOperation = 0;
        w.OperationFields.First(x => x.Key == field.Key).Text = typed;
        w.ApplyOperationCommand.Execute(null);
        Assert.Single(_s.Vm.Session.Document.Connections, x => !before.Connections.Contains(x));
        Assert.Equal(0, w.AlikeCount);

        // Os grupos vêm do documento: continuam depois de gravar e reabrir.
        _s.Vm.Session.History.Undo();
        _s.Vm.Session.OpenJson(ModelFile.ToJson(ModelBridge.ToModel(_s.Vm.Session.Document)));
        w.Selected = w.Rows.Single(r => r.Id == c.Id);
        Assert.Equal(alike.Count, w.AlikeCount);
    }
}
