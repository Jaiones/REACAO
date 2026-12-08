using System.Text.Json;
using Reacao.Catalogs;
using Reacao.Catalogs.Profiles;
using Reacao.Core.Model;
using Reacao.Editor.Assistant;
using Reacao.Editor.Document;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Seção composta nas propostas (pedido do consolidador, 08/12/2026). A proposta leva só perfil-base, disposição,
/// ligação e dados; as propriedades saem do catálogo. Cada teste compara com a seção montada direto pelo catálogo.
/// </summary>
public sealed class CompositeSectionProposalTests
{
    private const string I = "W 150 x 13,0", L = "L 25,40 x 3,17";

    private static Section Catalog(string profile, CompositeArrangement a, CompositeConnection c, CompositeData? data = null) =>
        new CompositeSection(ProfileCatalogs.FindAll(profile).First(), a, c, data).ToCoreSection();

    private static void SameProperties(Section expected, Section actual)
    {
        Assert.Equal(expected.Name, actual.Name);
        Assert.Equal(expected.Area, actual.Area, 12);
        Assert.Equal(expected.InertiaY, actual.InertiaY, 12);
        Assert.Equal(expected.InertiaZ, actual.InertiaZ, 12);
        Assert.Equal(expected.TorsionConstant, actual.TorsionConstant, 12);
        Assert.Equal(expected.WarpingConstant, actual.WarpingConstant, 12);
    }

    private static readonly CompositeData Plates = new() { PlateWidth = 150, PlateThickness = 8, BottomPlateWidth = 150, BottomPlateThickness = 8 };

    [Fact]
    public void Barra_nova_com_I_e_chapas_nas_mesas_tem_as_propriedades_do_catalogo()
    {
        var d = Proposal.Create(ModelDocument.Empty(), "teste", "", [
            new AddMemberOp(0, 0, 0, 6, 0, 0, null, "MR250", Composta: new CompositeSpec(I, "Com chapas nas mesas", "soldada", Plates)),
        ]).Preview;

        var section = Assert.Single(d.Members.Values).Section;
        SameProperties(Catalog(I, CompositeArrangement.FlangePlates, CompositeConnection.Welded, Plates), section);
        Assert.True(section.Area > ProfileCatalogs.FindAll(I).First().ToCoreSection().Area); // as chapas somam área
    }

    [Fact]
    public void Trocar_secao_por_dupla_cantoneira_com_presilhas_pelo_nome_do_codigo()
    {
        var start = Proposal.Create(ModelDocument.Empty(), "t", "", [new AddMemberOp(0, 0, 0, 3, 0, 0, L, "MR250")]).Preview;
        var id = start.Members.Keys.Single();
        var data = new CompositeData { Separation = 8, BattenWidth = 50, BattenHeight = 60, BattenThickness = 6, BattenSpacing = 600 };

        var p = Proposal.Create(start, "t", "", [new SetSectionOp([id], Composta: new CompositeSpec(L, "DoubleTee", "BattenPlates", data))]);

        var expected = Catalog(L, CompositeArrangement.DoubleTee, CompositeConnection.BattenPlates, data);
        Assert.Equal(expected.Name, p.Changes[0][0].Depois);
        SameProperties(expected, p.Preview.Members[id].Section);
    }

    [Fact]
    public void Ligacao_unica_pode_ser_omitida()
    {
        var data = new CompositeData { CutHeight = 75 };
        var d = Proposal.Create(ModelDocument.Empty(), "t", "", [
            new AddMemberOp(0, 0, 0, 2, 0, 0, null, "MR250", Composta: new CompositeSpec(I, "meio perfil", Dados: data)),
        ]).Preview;

        SameProperties(Catalog(I, CompositeArrangement.HalfSection, CompositeConnection.None, data), d.Members.Values.Single().Section);
    }

    [Fact]
    public void Erros_saem_com_o_motivo_e_as_opcoes()
    {
        void Refused(CompositeSpec spec, params string[] parts)
        {
            var e = Assert.Throws<ProposalException>(() => Proposal.Create(ModelDocument.Empty(), "t", "",
                [new AddMemberOp(0, 0, 0, 2, 0, 0, null, "MR250", Composta: spec)]));
            foreach (var part in parts)
                Assert.Contains(part, e.Message);
        }

        Refused(new CompositeSpec("perfil inventado", "DoubleBox"), "não está no catálogo");
        Refused(new CompositeSpec(I, "Dupla em T"), "não serve para o perfil", "Duplo em caixão (DoubleBox)");
        Refused(new CompositeSpec(I, "DoubleBox"), "Informe a ligação", "presilhas");
        Refused(new CompositeSpec(I, "DoubleBox", "colada"), "não serve para Duplo em caixão");
        Refused(new CompositeSpec(I, "meio perfil", Dados: new CompositeData { CutHeight = 75, SlabWidth = 1000 }), "não usa SlabWidth", "CutHeight");
        Refused(new CompositeSpec(I, "CapChannel", "soldada"), "pede o segundo perfil");
        Assert.Contains("não as duas", Assert.Throws<ProposalException>(() => Proposal.Create(ModelDocument.Empty(), "t", "",
            [new AddMemberOp(0, 0, 0, 2, 0, 0, I, "MR250", Composta: new CompositeSpec(I, "meio perfil", Dados: new CompositeData { CutHeight = 75 }))])).Message);
    }

    [Fact]
    public void Composta_chega_pelo_json_do_canal()
    {
        const string json = """
            {"pedido":"propor","operacoes":[
              {"tipo":"trocar_secao","barras":[1],"composta":{"perfil":"L 25,40 x 3,17","disposicao":"Dupla em T","ligacao":"soldada","dados":{"separation":8,"swapLegs":true}}},
              {"xi":0,"yi":0,"zi":0,"xf":1,"yf":0,"zf":0,"material":"MR250","composta":{"perfil":"W 150 x 13,0","disposicao":"CapChannel","ligacao":"Welded","segundoPerfil":"U 152 x 12,2"},"tipo":"acrescentar_barra"}]}
            """;
        var request = JsonSerializer.Deserialize<ChannelRequest>(json, AssistantChannel.Json)!;

        var set = Assert.IsType<SetSectionOp>(request.Operacoes![0]);
        Assert.Equal((8.0, true), (set.Composta!.Dados!.Separation, set.Composta.Dados.SwapLegs));
        Assert.Null(set.Secao);
        var add = Assert.IsType<AddMemberOp>(request.Operacoes[1]);
        Assert.Equal("U 152 x 12,2", add.Composta!.SegundoPerfil);
    }

    [Fact]
    public void Alterar_barras_troca_por_composta_junto_com_a_funcao()
    {
        var start = Proposal.Create(ModelDocument.Empty(), "t", "", [new AddMemberOp(0, 0, 0, 0, 0, 3, I, "MR250")]).Preview;
        var id = start.Members.Keys.Single();
        var data = new CompositeData(); // caixão soldado: mesas encostadas, separação zero (o catálogo exige)

        var p = Proposal.Create(start, "t", "", [new AlterMembersOp([id], Funcao: "pilar", Composta: new CompositeSpec(I, "Duplo em caixão", "soldada", data))]);

        var expected = Catalog(I, CompositeArrangement.DoubleBox, CompositeConnection.Welded, data);
        Assert.Contains(p.Changes[0], c => c.Alvo == $"barra {id}, seção" && c.Antes == I && c.Depois == expected.Name);
        SameProperties(expected, p.Preview.Members[id].Section);
        Assert.Equal(MemberRole.Column, p.Preview.Members[id].Design!.Role);
        Assert.Contains("não as duas", Assert.Throws<ProposalException>(() => Proposal.Create(start, "t", "",
            [new AlterMembersOp([id], Secao: I, Composta: new CompositeSpec(I, "Duplo em caixão", "soldada", data))])).Message);
    }

    [Fact]
    public void Portico_com_pilar_composto_e_viga_simples()
    {
        var data = new CompositeData();
        var d = Proposal.Create(ModelDocument.Empty(), "t", "", [new PlaneFrameOp([6], [3], null, I, "MR250",
            CompostaPilar: new CompositeSpec(I, "DoubleBox", "Welded", data))]).Preview;

        var expected = Catalog(I, CompositeArrangement.DoubleBox, CompositeConnection.Welded, data);
        var columns = d.Members.Values.Where(m => m.Design?.Role == MemberRole.Column).ToList();
        Assert.Equal(2, columns.Count);
        Assert.All(columns, m => SameProperties(expected, m.Section));
        Assert.Equal(I, d.Members.Values.Single(m => m.Design?.Role == MemberRole.Beam).Section.Name);
    }

    [Fact]
    public void Composta_do_portico_e_do_alterar_chegam_pelo_json()
    {
        const string json = """
            {"pedido":"propor","operacoes":[
              {"tipo":"gerar_portico","vaos":[6],"alturas":[3],"secaoViga":"W 150 x 13,0","material":"MR250","compostaPilar":{"perfil":"W 150 x 13,0","disposicao":"DoubleBox","ligacao":"Welded"}},
              {"tipo":"alterar_barras","barras":[1],"composta":{"perfil":"W 150 x 13,0","disposicao":"meio perfil","dados":{"cutHeight":75}}}]}
            """;
        var request = JsonSerializer.Deserialize<ChannelRequest>(json, AssistantChannel.Json)!;

        Assert.Equal("DoubleBox", Assert.IsType<PlaneFrameOp>(request.Operacoes![0]).CompostaPilar!.Disposicao);
        Assert.Equal(75, Assert.IsType<AlterMembersOp>(request.Operacoes[1]).Composta!.Dados!.CutHeight);
    }
}
