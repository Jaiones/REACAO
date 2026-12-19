using System.Text.Json;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Editor.Assistant;
using Reacao.Editor.Document;
using Reacao.Editor.Session;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Ligação de aço pelo assistente (formato 18, ADR 0242). Sem conta nova: a proposta grava as medidas que o usuário deu
/// (m, f_w em MPa vira kN/m²) e recusa nó fora das pontas das barras, material fora da lista e campo que falta.
/// </summary>
public sealed class ConnectionProposalTests
{
    private static DocumentSession Session()
    {
        var m = new StructuralModel();
        var a = m.AddNode(1, 0, 0, 0);
        var b = m.AddNode(2, 0, 0, 3);
        var c = m.AddNode(3, 5, 0, 3);
        var steel = new Material("A572", 2e8, 78.5, 7.7e7);
        m.AddMember(new Member(1, a, b, new Section("pilar", 1e-2, 1e-4, 1e-4, 1e-6), steel));
        m.AddMember(new Member(2, b, c, new Section("viga", 5e-3, 8e-5, 5e-6, 1e-7), steel));
        m.AddSupport(Support.Fixed(a));
        var s = new DocumentSession();
        s.OpenJson(ModelFile.ToJson(m));
        return s;
    }

    private static readonly ParafusosLigacao Bolts = new(0.016, "ASTM F3125 A325", 3, 1, 0.075, 0.06, 0.035, 0.035);

    [Fact]
    public void Cantoneiras_entram_e_passam_pelo_arquivo()
    {
        var s = Session();
        var op = new ConnectionOp("cantoneiras", 2, 1, 2, "mesa",
            Cantoneiras: new CantoneiraLigacao(0.076, 0.076, 0.0064, 0.215, "MR250"), Parafusos: Bolts, ParafusosApoio: Bolts with { Colunas = 1 });

        var p = Proposal.Create(s.Document, "t", "", [op]);
        Assert.Contains("barra 2 na barra 1 (mesa do pilar)", p.Changes.Single().Single().Depois);
        Assert.True(p.Apply(s.History, [0]));

        var back = ModelFile.FromJson(ModelFile.ToJson(ModelBridge.ToModel(s.Document)));
        var c = Assert.IsType<DoubleAngleConnection>(back.Connections.Single());
        Assert.Equal((1, 2, 1, 2, SupportFace.ColumnFlange), (c.Id, c.Node, c.SupportingMember, c.SupportedMember, c.Face));
        Assert.Equal(("MR250", 3), (c.Angles.Steel, c.BeamBolts.Count));

        var info = AssistantReports.Connections(s.Document, "t").Ligacoes.Single();
        Assert.Equal(("cantoneiras duplas", 2, 16.0), (info.Tipo, info.Parafusos.Count, info.Parafusos[0].Diametro));
    }

    [Fact]
    public void Chapa_de_cisalhamento_chega_pelo_json_com_fw_em_mpa()
    {
        const string json = """
            {"pedido":"propor","operacoes":[{"tipo":"acrescentar_ligacao","ligacao":"chapa_cisalhamento","no":2,"apoio":1,"apoiada":2,"face":"alma",
              "chapa":{"espessura":0.008,"largura":0.1,"altura":0.23,"aco":"ASTM A36"},
              "parafusos":{"diametro":0.019,"material":"ASTM F3125 A325","linhas":3,"colunas":1,"espacamento":0.075,"gabarito":0,"borda":0.04,"extremidade":0.04},
              "solda":{"perna":0.006,"comprimento":0.23}}]}
            """;
        var request = JsonSerializer.Deserialize<ChannelRequest>(json, AssistantChannel.Json)!;
        var s = Session();

        Assert.True(Proposal.Create(s.Document, "t", "", request.Operacoes!).Apply(s.History, [0]));

        var c = Assert.IsType<ShearPlateConnection>(s.Document.Connections.Single());
        Assert.Equal((SupportFace.ColumnWeb, 485e3, "ASTM A36"), (c.Face, c.Weld.ElectrodeStrength, c.Plate.Steel));
    }

    [Fact]
    public void Recusa_no_fora_da_ponta_material_desconhecido_campo_que_falta_e_repetida()
    {
        var s = Session();
        var plate = new ChapaLigacao(0.016, 0.2, 0.4, "MR250");
        var weld = new SoldaLigacao(0.006, 0.3);
        void Refused(ConnectionOp op, string text) =>
            Assert.Contains(text, Assert.Throws<ProposalException>(() => Proposal.Create(s.Document, "t", "", [op])).Message);

        Refused(new ConnectionOp("chapa_extremidade", 1, 1, 2, Chapa: plate, Parafusos: Bolts, SoldaMesas: weld, SoldaAlma: weld), "não termina no nó 1");
        Refused(new ConnectionOp("chapa_extremidade", 2, 1, 2, Chapa: plate, Parafusos: Bolts with { Material = "A999" }, SoldaMesas: weld, SoldaAlma: weld), "A999");
        Refused(new ConnectionOp("chapa_extremidade", 2, 1, 2, Chapa: plate, Parafusos: Bolts, SoldaMesas: weld), "soldaAlma");
        Refused(new ConnectionOp("chapa_extremidade", 2, 1, 2, "viga", Chapa: plate, Parafusos: Bolts, SoldaMesas: weld, SoldaAlma: weld), "só em pilar");

        var ok = new ConnectionOp("chapa_extremidade", 2, 1, 2, Chapa: plate, Parafusos: Bolts, SoldaMesas: weld, SoldaAlma: weld);
        Assert.True(Proposal.Create(s.Document, "t", "", [ok]).Apply(s.History, [0]));
        Refused(ok, "já tem ligação");
    }
}
