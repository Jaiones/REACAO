using Reacao.Core.Preprocessing;
using System.Text.Json;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Editor.Assistant;
using Reacao.Editor.Document;
using Reacao.Editor.Session;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Tipo de laje pelo assistente (formato 19, ADR 0132 e 0243). Sem conta nova: os números vêm do usuário ou do catálogo
/// de lajes (Atex 600 com fôrma de 150 mm: entre-eixo 600 mm e nervura média (60 + 98)/2 = 79 mm; TATU 12: 2,1 kN/m² e
/// 13 247 cm⁴/m, tabela citada em lajes.json), e a proposta recusa o que o formato 19 recusa.
/// </summary>
public sealed class SlabSystemProposalTests
{
    private static DocumentSession Session()
    {
        var m = new StructuralModel();
        m.AddNode(1, 0, 0, 0);
        var s = new DocumentSession();
        s.OpenJson(ModelFile.ToJson(m));
        Proposal.Create(s.Document, "t", "", [new PlateOp([[0, 0, 3], [6, 0, 3], [6, 5, 3], [0, 5, 3]], 0.12, "C30")]).Apply(s.History, [0]);
        Proposal.Create(s.Document, "t", "", [new PlateOp([[0, 0, 0], [6, 0, 0], [6, 0, 3], [0, 0, 3]], 0.15, "C30", 0.5, "parede")]).Apply(s.History, [0]);
        return s;
    }

    [Fact]
    public void Nervurada_com_cubeta_tira_entre_eixo_e_nervura_do_catalogo()
    {
        var s = Session();
        var p = Proposal.Create(s.Document, "t", "", [new SlabSystemOp(1, "nervurada", AlturaTotal: 0.225, Capa: 0.075, Enchimento: "atex 600")]);
        Assert.Equal("maciça", p.Changes.Single().Single().Antes);
        Assert.True(p.Apply(s.History, [0]));

        var sys = s.Document.Plates[1].System!;
        Assert.Equal((SlabType.Ribbed, "Atex 600", true), (sys.Type, sys.Filler, sys.TwoWay));
        Assert.Equal(0.6, sys.RibSpacing!.Value, 12);
        Assert.Equal(0.079, sys.RibWidth!.Value, 12);

        var back = ModelFile.FromJson(ModelFile.ToJson(ModelBridge.ToModel(s.Document)));
        Assert.Equal(SlabType.Ribbed, back.Plates.Single(x => x.Id == 1).System!.Type);
    }

    [Fact]
    public void Alveolar_pelo_json_copia_peso_e_inercia_do_catalogo()
    {
        const string json = """
            {"pedido":"propor","operacoes":[{"tipo":"tipo_laje","laje":1,"sistema":"alveolar","direcao":[1,0,0],"produto":"TATU 12","capa":0.05}]}
            """;
        var request = JsonSerializer.Deserialize<ChannelRequest>(json, AssistantChannel.Json)!;
        var s = Session();

        Assert.True(Proposal.Create(s.Document, "t", "", request.Operacoes!).Apply(s.History, [0]));

        var sys = s.Document.Plates[1].System!;
        Assert.Equal((SlabType.HollowCore, "TATU 12", 2.1), (sys.Type, sys.Product, sys.SelfWeight));
        Assert.Equal(13247e-8, sys.InertiaPerMeter!.Value, 15);
    }

    // O peso da nervura e da chapa sai do consumo de concreto do catálogo (MF-75, 150 mm: 0,1125 m³/m²); ver DeckSlabStiffnessTests.
    [Fact]
    public void Steel_deck_leva_peso_e_inercia_para_o_calculo()
    {
        var s = Session();
        Assert.True(Proposal.Create(s.Document, "t", "", [new SlabSystemOp(1, "steel_deck", [1, 0, 0], Capa: 0.075, Produto: "MF-75")]).Apply(s.History, [0]));

        var sys = s.Document.Plates[1].System!;
        Assert.InRange(sys.SelfWeight!.Value, 0.0375 * 25 + 0.08, 0.0375 * 25 + 0.1);
        Assert.InRange(sys.InertiaPerMeter!.Value, 1e-4, 0.15 * 0.15 * 0.15 / 12); // menor que a maciça de mesma altura
        var built = AnalysisModel.Build(ModelBridge.ToModel(s.Document));
        Assert.NotEmpty(built.PlateRibs[1]);
    }

    [Fact]
    public void Recusa_parede_produto_fora_do_catalogo_falta_de_direcao_e_altura_sem_forma()
    {
        var s = Session();
        void Refused(SlabSystemOp op, string text) =>
            Assert.Contains(text, Assert.Throws<ProposalException>(() => Proposal.Create(s.Document, "t", "", [op])).Message);

        Refused(new SlabSystemOp(2, "macica"), "parede");
        Refused(new SlabSystemOp(1, "trelicada", [1, 0, 0], Capa: 0.04, Produto: "TB 99"), "TB 99");
        Refused(new SlabSystemOp(1, "trelicada", Capa: 0.04, Produto: "TB 8L"), "direção");
        Refused(new SlabSystemOp(1, "nervurada", AlturaTotal: 0.3, Capa: 0.075, Enchimento: "Atex 600"), "não tem altura");
        Refused(new SlabSystemOp(1, "laje_magica"), "desconhecido");
        Assert.True(Proposal.Create(s.Document, "t", "", [new SlabSystemOp(1, "trelicada", [1, 0, 0], Capa: 0.04, Produto: "tb 8l")]).Apply(s.History, [0]));
        Assert.Equal("TB 8L", s.Document.Plates[1].System!.Product);
    }

    [Fact]
    public void Trelicada_e_vigota_nascem_biapoiadas_e_a_continua_e_pedida()
    {
        // Formato 54 (ADR 00200): a proposta sem o campo põe a vigota biapoiada; maciça e nervurada não levam o campo.
        var s = Session();
        var d = s.Document;
        Assert.True(new SlabSystemOp(1, "trelicada", [1, 0, 0], Capa: 0.04, Produto: "TB 8L").ToSystem(d).PinnedRibs);
        Assert.False(new SlabSystemOp(1, "trelicada", [1, 0, 0], Capa: 0.04, Produto: "TB 8L", Biapoiada: false).ToSystem(d).PinnedRibs);
        Assert.False(new SlabSystemOp(1, "nervurada", [1, 0, 0], EntreEixo: 0.6, LarguraNervura: 0.1, AlturaTotal: 0.3, Capa: 0.05).ToSystem(d).PinnedRibs);
        var change = Assert.Single(new SlabSystemOp(1, "trelicada", [1, 0, 0], Capa: 0.04, Produto: "TB 8L").Describe(d));
        Assert.Contains("vigota biapoiada", change.Depois);
    }
}
