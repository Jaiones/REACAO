using Reacao.Editor.Assistant;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Scene;
using Reacao.Editor.Session;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Gerador de pórtico e operações por coordenadas (ADR 0094). Contagens pela conta fechada: n vãos e p pavimentos
/// dão (n + 1)·p pilares, n·p vigas, (n + 1)·(p + 1) nós e n + 1 apoios.
/// </summary>
public sealed class GeneratorProposalTests
{
    private static ModelDocument Empty() => ModelDocument.Empty();

    private static PlaneFrameOp Frame(string apoio = "engaste", string direcao = "X") =>
        new([5, 4], [3, 2.8], "W 150 x 13,0", "W 150 x 13,0", "MR250", apoio, direcao, X: 1, Y: 2, Z: 0);

    [Fact]
    public void Portico_tem_as_contagens_da_conta_fechada_e_as_cotas_certas()
    {
        var d = Proposal.Create(Empty(), "teste", "", [Frame()]).Preview;

        Assert.Equal(3 * 2 + 2 * 2, d.Members.Count);
        Assert.Equal(3 * 3, d.Nodes.Count);
        Assert.Equal(3, d.Supports.Count);
        Assert.All(d.Supports.Values, s => Assert.All(s.Fixes, Assert.True));
        Assert.All(d.Nodes.Values, n => Assert.Equal(2, n.Y));
        Assert.Equal([1.0, 6.0, 10.0], d.Nodes.Values.Select(n => n.X).Distinct().Order());
        Assert.Equal([0.0, 3.0, 5.8], d.Nodes.Values.Select(n => n.Z).Distinct().Order().Select(z => Math.Round(z, 9)));
        Assert.All(d.Supports.Keys, id => Assert.Equal(0, d.Nodes[id].Z));
    }

    [Fact]
    public void Portico_marca_pilares_e_vigas_e_nao_tem_limite_de_barras()
    {
        // 40 vãos e 20 pavimentos: 41·20 pilares + 40·20 vigas = 1620 barras (antes passava do limite de 1000).
        var d = Proposal.Create(Empty(), "teste", "", [new PlaneFrameOp(Enumerable.Repeat(1.0, 40).ToList(),
            Enumerable.Repeat(1.0, 20).ToList(), "W 150 x 13,0", "W 150 x 13,0", "MR250")]).Preview;

        Assert.Equal(41 * 20 + 40 * 20, d.Members.Count);
        Assert.Equal(41 * 20, d.Members.Values.Count(m => m.Design?.Role == Core.Model.MemberRole.Column));
        Assert.Equal(40 * 20, d.Members.Values.Count(m => m.Design?.Role == Core.Model.MemberRole.Beam));
    }

    [Fact]
    public void Portico_ao_longo_de_Y_com_rotula()
    {
        var d = Proposal.Create(Empty(), "teste", "", [Frame("rotula", "Y")]).Preview;

        Assert.All(d.Nodes.Values, n => Assert.Equal(1, n.X));
        Assert.All(d.Supports.Values, s => Assert.Equal([true, true, true, false, false, false], s.Fixes));
    }

    [Fact]
    public void Portico_aprovado_e_um_passo_so_do_desfazer()
    {
        var s = new DocumentSession();
        var p = Proposal.Create(s.Document, "script", "pórtico de dois vãos", [Frame()]);

        Assert.True(p.Apply(s.History, [0]));
        Assert.Equal(10, s.Document.Members.Count);
        Assert.True(s.History.Undo());
        Assert.Empty(s.Document.Members);
    }

    [Fact]
    public void Barra_e_apoio_por_coordenadas_usam_os_nos_existentes()
    {
        var d = Proposal.Create(Empty(), "teste", "", [
            new AddMemberOp(0, 0, 0, 0, 0, 3, "W 150 x 13,0", "MR250"),
            new AddMemberOp(0, 0, 3, 4, 0, 3, "W 150 x 13,0", "MR250"),
            new SetSupportOp([[0, 0, 0]], "rotula"),
        ]).Preview;

        Assert.Equal(2, d.Members.Count);
        Assert.Equal(3, d.Nodes.Count);
        var support = Assert.Single(d.Supports.Values);
        Assert.Equal(0, support.Node.Z);
    }

    [Fact]
    public void Diferenca_do_apoio_mostra_antes_e_depois()
    {
        var d = Proposal.Create(Empty(), "teste", "", [Frame()]).Preview;
        var p = Proposal.Create(d, "teste", "", [new SetSupportOp([[1, 2, 0]], "livre")]);

        var change = Assert.Single(p.Changes[0]);
        Assert.Equal("engaste", change.Antes);
        Assert.Equal("livre", change.Depois);
    }

    [Fact]
    public void Entradas_invalidas_sao_recusadas_com_o_motivo()
    {
        var withFrame = Proposal.Create(Empty(), "teste", "", [Frame()]).Preview;
        void Refused(ModelDocument d, ProposalOperation op, string part) =>
            Assert.Contains(part, Assert.Throws<ProposalException>(() => Proposal.Create(d, "teste", "", [op])).Message);

        Refused(Empty(), new PlaneFrameOp([5, -1], [3], "W 150 x 13,0", "W 150 x 13,0", "MR250"), "positivos");
        Refused(Empty(), new PlaneFrameOp([5], [3], "W 150 x 13,0", "W 150 x 13,0", "MR250", Direcao: "Z"), "Direção");
        Refused(Empty(), new PlaneFrameOp([5], [3], "W 150 x 13,0", "W 150 x 13,0", "MR250", Apoio: "solto"), "apoio");
        Refused(Empty(), new AddMemberOp(0, 0, 0, 0, 0, 3, "W 150 x 13,0", "aço inventado"), "aço inventado");
        Refused(Empty(), new AddMemberOp(1, 1, 1, 1, 1, 1, "W 150 x 13,0", "MR250"), "mesmo ponto");
        Refused(withFrame, new AddMemberOp(1, 2, 0, 1, 2, 3, "W 150 x 13,0", "MR250"), "Já existe");
        Refused(Empty(), new SetSupportOp([[9, 9, 9]], "engaste"), "Não há nó");
    }

    [Fact]
    public void Gerador_direto_pelo_editor_sem_proposta()
    {
        // Caminho do script em C#: o gerador entra no histórico como edição do usuário.
        var s = new DocumentSession();
        var section = Proposal.Create(Empty(), "t", "", [Frame()]).Preview.SectionsInUse.First();
        var material = Proposal.Create(Empty(), "t", "", [Frame()]).Preview.MaterialsInUse.First();

        s.History.Execute(GeneratorEdits.PlaneFrame(new Vec3(0, 0, 0), [6], [3], false, section, section, material, SupportType.Fixed));

        Assert.Equal(3, s.Document.Members.Count);
        Assert.False(s.History.UndoCommand!.Actor.IsAssistant);
    }
}
