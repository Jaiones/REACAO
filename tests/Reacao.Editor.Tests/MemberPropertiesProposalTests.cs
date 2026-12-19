using System.Runtime.CompilerServices;
using System.Text.Json;
using Reacao.Core.Model;
using Reacao.Editor.Assistant;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Session;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Propostas sem limite de tamanho e com as propriedades da barra (pedido do João em 08/12/2026, depois do teste do
/// galpão treliçado): tipo de barra, função, rotação do perfil em graus e concreto pelo nome da classe.
/// </summary>
public sealed class MemberPropertiesProposalTests
{
    private static string Example([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "Reacao.App", "Examples", "galpao-20x18.reacao"));

    [Fact]
    public void Proposta_com_3000_barras_passa_e_aplica_num_passo_so()
    {
        // Treliça plana de 1000 painéis de 0,5 m: banzo inferior, banzo superior e diagonal = 3000 barras.
        var ops = new List<ProposalOperation>();
        for (var i = 0; i < 1000; i++)
        {
            double x0 = i * 0.5, x1 = x0 + 0.5;
            ops.Add(new AddMemberOp(x0, 0, 0, x1, 0, 0, "W 150 x 13,0", "MR250", "trelica"));
            ops.Add(new AddMemberOp(x0, 0, 1, x1, 0, 1, "W 150 x 13,0", "MR250", "trelica"));
            ops.Add(new AddMemberOp(x0, 0, 0, x1, 0, 1, "W 150 x 13,0", "MR250", "trelica"));
        }

        var s = new DocumentSession();
        var p = Proposal.Create(s.Document, "teste", "galpão treliçado", ops);
        Assert.True(p.Apply(s.History, Enumerable.Range(0, ops.Count).ToList()));

        Assert.Equal(3000, s.Document.Members.Count);
        Assert.Equal(2 * 1001, s.Document.Nodes.Count);
        Assert.True(s.History.Undo());
        Assert.Empty(s.Document.Members);
    }

    [Fact]
    public void Barra_nova_com_tipo_funcao_rotacao_e_concreto()
    {
        var d = Proposal.Create(ModelDocument.Empty(), "teste", "", [
            new AddMemberOp(0, 0, 0, 0, 0, 3, "W 150 x 13,0", "MR250", "treliça", "poste", 90),
            new AddMemberOp(0, 0, 3, 5, 0, 3, "W 150 x 13,0", "C30", Funcao: "viga"),
        ]).Preview;

        var post = d.Members.Values.Single(m => m.End.Z - m.Start.Z == 3);
        Assert.Equal(MemberKinds.Of(MemberKind.Truss), (post.Behavior, post.AxialLimit));
        Assert.Equal(MemberRole.Column, post.Design!.Role);
        Assert.Equal(Math.PI / 2, post.RollAngle, 12);

        var beam = d.Members.Values.Single(m => m.Start.Z == 3 && m.End.Z == 3);
        Assert.Equal("C30", beam.Material.Name);
        Assert.Equal(MaterialKind.CastInPlaceConcrete, beam.Material.Kind);
        Assert.Equal(MemberRole.Beam, beam.Design!.Role);
        Assert.Equal(0, beam.RollAngle);
    }

    [Fact]
    public void Alterar_barras_existentes_mostra_antes_e_depois_e_aplica()
    {
        var s = new DocumentSession();
        s.Open(Example());
        var ids = s.Document.Members.Keys.Take(2).ToList();
        var before = s.Document.Members[ids[0]];

        var p = Proposal.Create(s.Document, "teste", "", [new AlterMembersOp(ids, TipoBarra: "contraventamento", Funcao: "tirante", Rotacao: 90)]);

        Assert.Equal(3 * 2, p.Changes[0].Count);
        Assert.Contains(p.Changes[0], c => c.Alvo == $"barra {ids[0]}, rotação do perfil" && c.Antes == "0°" && c.Depois == "90°");
        Assert.Contains(p.Changes[0], c => c.Alvo == $"barra {ids[0]}, tipo" && c.Depois == "contraventamento");
        Assert.True(p.Apply(s.History, [0]));
        var after = s.Document.Members[ids[0]];
        Assert.Equal(MemberKinds.Of(MemberKind.Bracing), (after.Behavior, after.AxialLimit));
        Assert.Equal(MemberRole.Tie, after.Design!.Role);
        Assert.Equal(Math.PI / 2, after.RollAngle, 12);
        Assert.Equal(before.Section, after.Section); // o que não foi pedido não muda
    }

    [Fact]
    public void Nomes_desconhecidos_e_alteracao_vazia_sao_recusados()
    {
        var s = new DocumentSession();
        s.Open(Example());
        var id = s.Document.Members.Keys.First();
        void Refused(ProposalOperation op, string part) =>
            Assert.Contains(part, Assert.Throws<ProposalException>(() => Proposal.Create(s.Document, "t", "", [op])).Message);

        Refused(new AlterMembersOp([id]), "Diga o que alterar");
        Refused(new AlterMembersOp([id], TipoBarra: "cabo"), "Tipo de barra");
        Refused(new AlterMembersOp([id], Funcao: "laje"), "Função");
        Refused(new AlterMembersOp([id], Rotacao: double.NaN), "Rotação");
        Refused(new AlterMembersOp([9999], Funcao: "pilar"), "barra 9999");
        Refused(new AlterMembersOp([id], Material: "C0"), "Concreto");
    }

    [Fact]
    public void Campos_chegam_pelo_json_do_canal_com_o_tipo_fora_de_ordem()
    {
        // O mesmo JSON que o cliente Python e o servidor MCP mandam.
        const string json = """
            {"pedido":"propor","operacoes":[
              {"xi":0,"yi":0,"zi":0,"xf":0,"yf":0,"zf":3,"secao":"W 150 x 13,0","material":"C25","tipoBarra":"trelica","funcao":"pilar","rotacao":45,"tipo":"acrescentar_barra"},
              {"tipo":"alterar_barras","barras":[1],"funcao":"viga"}]}
            """;
        var request = JsonSerializer.Deserialize<ChannelRequest>(json, AssistantChannel.Json)!;

        var add = Assert.IsType<AddMemberOp>(request.Operacoes![0]);
        Assert.Equal(("trelica", "pilar", 45.0, "C25"), (add.TipoBarra, add.Funcao, add.Rotacao!.Value, add.Material));
        Assert.Equal("viga", Assert.IsType<AlterMembersOp>(request.Operacoes[1]).Funcao);
    }

    [Fact]
    public void Concreto_pre_moldado_pelo_nome_e_mostrado_na_diferenca()
    {
        var p = Proposal.Create(ModelDocument.Empty(), "t", "", [
            new AddMemberOp(0, 0, 0, 0, 0, 3, "W 150 x 13,0", "C30 pré-moldado"),
            new AddMemberOp(0, 0, 3, 5, 0, 3, "W 150 x 13,0", "C40 pm"),
            new AddMemberOp(5, 0, 3, 5, 0, 0, "W 150 x 13,0", "C30"),
        ]);

        Assert.Contains("C30 pré-moldado", p.Changes[0][0].Depois);
        var byKind = p.Preview.Members.Values.Select(m => (m.Material.Name, m.Material.Kind)).ToHashSet();
        Assert.Contains(("C30", MaterialKind.PrecastConcrete), byKind);
        Assert.Contains(("C40", MaterialKind.PrecastConcrete), byKind);
        Assert.Contains(("C30", MaterialKind.CastInPlaceConcrete), byKind);

        // Já no modelo, "C30 pré-moldado" acha o material em uso (mesmas propriedades), não monta outro.
        var again = Proposal.Create(p.Preview, "t", "", [new AddMemberOp(9, 0, 0, 9, 0, 3, "W 150 x 13,0", "C30 pré-moldado")]).Preview;
        Assert.Equal(2, again.MaterialsInUse.Count(m => m.Name == "C30"));
    }

    [Fact]
    public void Madeira_nova_pela_classe_da_NBR_7190_com_o_G_do_engenheiro()
    {
        // D30 da NBR 7190-1:2022 (catálogo): E0,med = 12 000 MPa e densidade 625 kg/m³; G = 750 MPa vem do engenheiro.
        var p = Proposal.Create(ModelDocument.Empty(), "t", "", [
            new AddMemberOp(0, 0, 0, 0, 0, 3, "W 150 x 13,0", "D30 G=750 MPa"),
            new AddMemberOp(0, 0, 3, 4, 0, 3, "W 150 x 13,0", "d30, g = 0,75 GPa"),
        ]);

        var wood = Assert.Single(p.Preview.MaterialsInUse);
        Assert.Equal(("D30", MaterialKind.Timber), (wood.Name, wood.Kind));
        Assert.Equal(12_000e3, wood.ElasticModulus, 6);
        Assert.Equal(750e3, wood.ShearModulus, 6);
        Assert.Equal(625 * 9.80665 / 1000, wood.UnitWeight, 9);

        // Já no modelo, "D30" sozinho acha a madeira em uso.
        Assert.Single(Proposal.Create(p.Preview, "t", "", [new AddMemberOp(4, 0, 3, 4, 0, 0, "W 150 x 13,0", "D30")]).Preview.MaterialsInUse);

        void Refused(string material, string part) => Assert.Contains(part, Assert.Throws<ProposalException>(() =>
            Proposal.Create(ModelDocument.Empty(), "t", "", [new AddMemberOp(0, 0, 0, 0, 0, 3, "W 150 x 13,0", material)])).Message);
        Refused("D30", "informe o G");
        Refused("D35 G=750", "D20, D30, D40, D50, D60");
        Refused("D30 G=0", "G");
    }
}
