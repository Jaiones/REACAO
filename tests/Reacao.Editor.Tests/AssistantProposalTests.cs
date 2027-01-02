using System.Runtime.CompilerServices;
using Reacao.Editor.Assistant;
using Reacao.Editor.Editing;
using Reacao.Editor.Session;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Propostas do assistente (ADR 0091): validação, diferença, aprovação como um passo do desfazer marcado como feito
/// pelo assistente, aprovação parcial, recusa, proposta desatualizada e o canal local com o App.
/// </summary>
public sealed class AssistantProposalTests
{
    private static string Example([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "Reacao.App", "Examples", "galpao-20x18.reacao"));

    private static DocumentSession Galpao()
    {
        var s = new DocumentSession();
        s.Open(Example());
        return s;
    }

    private static int FirstMember(DocumentSession s) => s.Document.Members.Keys.First();

    [Fact]
    public void Operacoes_invalidas_sao_recusadas_com_o_motivo()
    {
        var d = Galpao().Document;
        void Refused(ProposalOperation op, string part)
        {
            var e = Assert.Throws<ProposalException>(() => Proposal.Create(d, "teste", "", [op]));
            Assert.Contains(part, e.Message);
        }

        Refused(new SetNodeOp(9999, 0, 0, 0), "nó 9999");
        Refused(new SetSectionOp([9999], "W 360 x 32,9"), "barra 9999");
        Refused(new SetSectionOp([d.Members.Keys.First()], "perfil inventado"), "perfil inventado");
        Refused(new AddNodalLoadOp("caso inventado", [d.Nodes.Keys.First()], 0, 0, -10), "caso inventado");
        Refused(new AddNodalLoadOp("G — permanente", [d.Nodes.Keys.First()], 0, 0, 0), "nulos");
        Refused(new AddNodeOp(double.NaN, 0, 0), "finito");
        Assert.Throws<ProposalException>(() => Proposal.Create(d, "teste", "", []));
    }

    [Fact]
    public void Aprovada_entra_como_um_passo_do_desfazer_feito_pelo_assistente()
    {
        var s = Galpao();
        var before = s.Document;
        var member = FirstMember(s);
        var node = s.Document.Nodes.Keys.First();
        var p = Proposal.Create(before, "Claude", "trocar a seção e pôr uma carga", [
            new SetSectionOp([member], "W 150 x 13,0"),
            new AddNodalLoadOp("G — permanente", [node], 0, 0, -5),
        ]);

        Assert.Equal(before.Members[member].Section.Name, p.Changes[0][0].Antes);
        Assert.Equal("W 150 x 13,0", p.Changes[0][0].Depois);
        Assert.Same(before, s.Document); // propor não muda nada

        Assert.True(p.Apply(s.History, [0, 1]));
        Assert.Equal(ProposalStatus.Aplicada, p.Status);
        Assert.Equal("W 150 x 13,0", s.Document.Members[member].Section.Name);
        Assert.True(s.History.UndoCommand!.Actor.IsAssistant);
        Assert.Equal("Claude", s.History.UndoCommand.Actor.Client);
        Assert.Equal(p.Id, s.History.UndoCommand.Actor.ProposalId);

        // Um desfazer volta tudo.
        Assert.True(s.History.Undo());
        Assert.Same(before, s.Document);
        Assert.False(s.History.CanUndo);
        Assert.True(s.History.Redo());
        Assert.Equal("W 150 x 13,0", s.Document.Members[member].Section.Name);
    }

    [Fact]
    public void Mostrar_na_vista_seleciona_o_que_a_proposta_toca()
    {
        var s = Galpao();
        var d = s.Document;
        var member = FirstMember(s);
        var node = d.Nodes.Keys.Last();
        var p = Proposal.Create(d, "Claude", "trocar a seção, pôr uma carga e um nó", [
            new SetSectionOp([member], "W 150 x 13,0"),
            new AddNodalLoadOp("G — permanente", [node], 0, 0, -5),
            new AddNodeOp(100, 100, 0),
        ]);

        var before = ProposalSelection.Touched(p.Base, p.Preview, d);
        Assert.Equal([member], before.Members);
        Assert.Equal([node], before.Nodes); // o nó novo ainda não existe

        Assert.True(p.Apply(s.History, [0, 1, 2]));
        var after = ProposalSelection.Touched(p.Base, p.Preview, s.Document);
        Assert.Equal(2, after.Nodes.Count);
        Assert.True(ProposalSelection.Touched(d, d, d).IsEmpty);
    }

    [Fact]
    public void Mostrar_na_vista_seleciona_o_no_do_apoio_mudado()
    {
        var s = Galpao();
        var d = s.Document;
        var node = d.Nodes.Values.First(n => !d.Supports.ContainsKey(n.Id));
        var p = Proposal.Create(d, "Claude", "apoio no nó", [new SetSupportOp([[node.X, node.Y, node.Z]], "rotula")]);
        Assert.Equal([node.Id], ProposalSelection.Touched(p.Base, p.Preview, d).Nodes);
    }

    [Fact]
    public void Edicao_do_usuario_continua_marcada_como_do_usuario()
    {
        var s = Galpao();
        s.History.Execute(ModelEdits.AddNode(1, 2, 3));
        Assert.False(s.History.UndoCommand!.Actor.IsAssistant);
    }

    [Fact]
    public void Aprovacao_parcial_aplica_so_os_itens_escolhidos()
    {
        var s = Galpao();
        var node = s.Document.Nodes.Keys.First();
        var n = s.Document.Nodes[node];
        var p = Proposal.Create(s.Document, "Claude", "", [
            new SetNodeOp(node, n.X, n.Y, n.Z + 1),
            new SetSectionOp([FirstMember(s)], "W 150 x 13,0"),
        ]);

        Assert.True(p.Apply(s.History, [0]));
        Assert.Equal(ProposalStatus.AplicadaEmParte, p.Status);
        Assert.Equal([0], p.Applied);
        Assert.Equal(n.Z + 1, s.Document.Nodes[node].Z);
        Assert.NotEqual("W 150 x 13,0", s.Document.Members[FirstMember(s)].Section.Name);
    }

    [Fact]
    public void Proposta_que_usa_o_no_criado_pela_operacao_anterior()
    {
        var s = Galpao();
        var id = s.Document.NextNodeId;
        var p = Proposal.Create(s.Document, "Claude", "", [new AddNodeOp(1, 1, 1), new SetNodeOp(id, 2, 2, 2)]);

        Assert.True(p.Apply(s.History, [0, 1]));
        Assert.Equal(2, s.Document.Nodes[id].X);
    }

    [Fact]
    public void Modelo_mudado_depois_da_proposta_deixa_a_proposta_desatualizada()
    {
        var s = Galpao();
        var member = FirstMember(s);
        var p = Proposal.Create(s.Document, "Claude", "", [new SetSectionOp([member], "W 150 x 13,0")]);

        // O usuário troca a seção antes de aprovar: a diferença que ele viu não vale mais.
        s.History.Execute(ModelEdits.SetSection([member], s.Document.SectionsInUse.First(x => x.Name == "W 410 x 46,1")));
        var after = s.Document;

        Assert.False(p.Apply(s.History, [0]));
        Assert.Equal(ProposalStatus.Desatualizada, p.Status);
        Assert.Same(after, s.Document);
        Assert.False(s.History.UndoCommand!.Actor.IsAssistant);
    }

    [Fact]
    public void Recusada_nao_muda_nada_e_nao_pode_mais_ser_aplicada()
    {
        var s = Galpao();
        var before = s.Document;
        var p = Proposal.Create(before, "Claude", "", [new AddNodeOp(0, 0, 9)]);

        p.Reject();

        Assert.Equal(ProposalStatus.Recusada, p.Status);
        Assert.Same(before, s.Document);
        Assert.False(s.History.CanUndo);
        Assert.Throws<InvalidOperationException>(() => p.Apply(s.History, [0]));
    }

    [Fact]
    public async Task Canal_le_o_modelo_aberto_recebe_a_proposta_e_informa_a_situacao()
    {
        var s = Galpao();
        var inbox = new AssistantInbox(s);
        var pipe = "reacao-teste-" + Guid.NewGuid().ToString("N")[..8];
        await using var host = new AssistantChannelHost(inbox, s, pipe);

        var window = await AssistantChannel.SendAsync(new ChannelRequest("janela"), pipe, 5000, TestContext.Current.CancellationToken);
        Assert.Equal(s.FilePath, window!.Arquivo); // o galpão aberto do disco: a outra janela diz qual é
        Assert.Null(window.Json); // leve: não manda o modelo

        var doc = await AssistantChannel.SendAsync(new ChannelRequest("documento"), pipe, 5000, TestContext.Current.CancellationToken);
        Assert.True(doc!.Ok);
        Assert.Equal(s.Document.Nodes.Count, Core.IO.ModelFile.FromJson(doc.Json!).Nodes.Count);

        var proposed = await AssistantChannel.SendAsync(
            new ChannelRequest("propor", "Claude", "subir o nó", [new AddNodeOp(0, 0, 9)]), pipe, 5000, TestContext.Current.CancellationToken);
        Assert.True(proposed!.Ok);
        Assert.Single(inbox.Pending);
        Assert.False(s.History.CanUndo); // chegou, mas nada entrou no modelo

        Assert.True(inbox.Approve(proposed.Id!, [0]));
        var status = await AssistantChannel.SendAsync(new ChannelRequest("situacao", Id: proposed.Id), pipe, 5000, TestContext.Current.CancellationToken);
        Assert.Equal(nameof(ProposalStatus.Aplicada), status!.Situacao);
        Assert.True(s.History.UndoCommand!.Actor.IsAssistant);

        var bad = await AssistantChannel.SendAsync(new ChannelRequest("propor", "Claude", "", [new SetNodeOp(9999, 0, 0, 0)]), pipe, 5000, TestContext.Current.CancellationToken);
        Assert.False(bad!.Ok);
        Assert.Contains("9999", bad.Erro);
        Assert.Single(inbox.Proposals); // a recusada na validação não entra na caixa
    }

    /// <summary>
    /// Um pedido que demora (modelo grande, proposta pesada, ou duas ferramentas chamadas juntas) ocupava o canal, e o
    /// pedido seguinte desistia em 1,5 s dizendo que o aplicativo não estava aberto (1/1/2027). Agora cada conexão é
    /// atendida à parte, e uma segunda janela continua sem canal.
    /// </summary>
    [Fact]
    public async Task Pedido_demorado_nao_tira_o_canal_de_quem_chega_depois()
    {
        var ct = TestContext.Current.CancellationToken;
        var s = Galpao();
        var inbox = new AssistantInbox(s);
        var pipe = "reacao-teste-" + Guid.NewGuid().ToString("N")[..8];
        await using var host = new AssistantChannelHost(inbox, s, pipe);
        Assert.Null(host.Error);

        // Um cliente conectado que ainda não terminou o pedido.
        await using var slow = new System.IO.Pipes.NamedPipeClientStream(".", pipe, System.IO.Pipes.PipeDirection.InOut,
            System.IO.Pipes.PipeOptions.Asynchronous | System.IO.Pipes.PipeOptions.CurrentUserOnly);
        await slow.ConnectAsync(5000, ct);
        var window = await AssistantChannel.SendAsync(new ChannelRequest("janela"), pipe, 1500, ct).WaitAsync(TimeSpan.FromSeconds(10), ct);
        Assert.NotNull(window);
        Assert.True(window.Ok);

        await using var other = new AssistantChannelHost(new AssistantInbox(s), s, pipe);
        Assert.NotNull(other.Error);
    }

    [Fact]
    public async Task Sem_app_aberto_o_cliente_recebe_nulo()
    {
        Assert.Null(await AssistantChannel.SendAsync(new ChannelRequest("documento"), "reacao-ninguem-" + Guid.NewGuid().ToString("N")[..8], 300, TestContext.Current.CancellationToken));
    }
}
