using System.Text.Json;
using Reacao.Catalogs;
using Reacao.Catalogs.Profiles;
using Reacao.Catalogs.Materials;
using Reacao.Connections.Design;
using Reacao.Connections.Model;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Editor.Assistant;
using Reacao.Editor.Document;
using Reacao.Editor.Session;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Grupos, peças (formato 29, ADR 0253) e ligações clássicas geradas (ADR 0164) pelo assistente. Sem conta nova: as
/// propostas usam as mesmas edições e o mesmo gerador da tela, e recusam o que a tela recusa.
/// </summary>
public sealed class MemberGroupProposalTests
{
    // Pilares de 0 a 6 m passando pelos nós 1 e 2 (z = 3) e viga entre eles: dois pilares em duas barras alinhadas cada.
    private static DocumentSession Session()
    {
        var m = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        Section Profile(string designation) =>
            new(designation, 0.006, 1e-4, 1e-5, 1e-7) { Profile = new CatalogReference(ProfileCatalogs.Nbr5884.Name, designation) };
        var n1 = m.AddNode(1, 0, 0, 3);
        var n2 = m.AddNode(2, 6, 0, 3);
        var n3 = m.AddNode(3, 0, 0, 0);
        var n4 = m.AddNode(4, 6, 0, 0);
        var n5 = m.AddNode(5, 0, 0, 6);
        var n6 = m.AddNode(6, 6, 0, 6);
        m.AddMember(new Member(1, n3, n1, Profile("CS 300 x 62"), steel));
        m.AddMember(new Member(2, n1, n2, Profile("VS 450 x 51"), steel));
        m.AddMember(new Member(3, n4, n2, Profile("CS 300 x 62"), steel));
        m.AddMember(new Member(4, n1, n5, Profile("CS 300 x 62"), steel));
        m.AddMember(new Member(5, n2, n6, Profile("CS 250 x 52"), steel));
        var s = new DocumentSession();
        s.OpenJson(ModelFile.ToJson(m));
        return s;
    }

    [Fact]
    public void Grupo_copia_as_propriedades_da_primeira_barra()
    {
        var s = Session();
        var p = Proposal.Create(s.Document, "t", "", [new MemberGroupOp("pilares", [3, 5])]);
        Assert.Equal(("grupo pilares", "—"), (p.Changes.Single().Single().Alvo, p.Changes.Single().Single().Antes));
        Assert.True(p.Apply(s.History, [0]));
        Assert.Equal([3, 5], s.Document.MemberGroups.Single().Members);
        Assert.Equal("CS 300 x 62", s.Document.Members[5].Section.Name);

        Assert.Throws<ProposalException>(() => new MemberGroupOp("x", [3]).Describe(s.Document));
        Assert.Throws<ProposalException>(() => new MemberGroupOp("x", [3, 99]).Describe(s.Document));
    }

    [Fact]
    public void Peca_pela_cadeia_e_recusa_barras_fora_de_linha()
    {
        var s = Session();
        var p = Proposal.Create(s.Document, "t", "", JsonSerializer.Deserialize<ProposalOperation[]>("""[{"tipo":"unir_peca","barras":[4,1]}]""",
            JsonSerializerOptions.Web)!);
        Assert.Equal("peça P1", p.Changes.Single().Single().Alvo);
        Assert.True(p.Apply(s.History, [0]));
        Assert.Equal(("P1", 2), (s.Document.Pieces.Single().Name, s.Document.Pieces.Single().Members.Count));

        Assert.Throws<ProposalException>(() => new PieceOp([1, 2]).Describe(s.Document)); // pilar e viga não se alinham
    }

    [Fact]
    public void Ligacoes_geradas_sao_as_do_gerador_da_janela()
    {
        var s = Session();
        var expected = ConnectionGenerator.GeneratePreferred(ModelBridge.ToModel(s.Document), new ConnectionPreference()).Connections;
        Assert.NotEmpty(expected);

        var p = Proposal.Create(s.Document, "t", "", [new GenerateConnectionsOp()]);
        Assert.Equal(expected.Count, p.Changes.Single().Count);
        Assert.True(p.Apply(s.History, [0]));
        // Pontas contínuas saem rígidas, genéricas com lista de operações: compara pelo nó, barra e modelo pronto.
        static string Shape(SteelConnection x) => $"{x.Node}:{x.SupportedMember}:{(x as GenericConnection)?.Template}";
        Assert.Equal(expected.Select(Shape), s.Document.Connections.Select(Shape));

        Assert.Throws<ProposalException>(() => new GenerateConnectionsOp().Describe(s.Document)); // nada mais a gerar
        Assert.Throws<ProposalException>(() => new GenerateConnectionsOp(Nos: [99]).Describe(s.Document));
    }

    [Fact]
    public void Modelo_pronto_pelo_nome_e_o_mesmo_da_lista_da_janela()
    {
        var s = Session();
        // Viga 2 na mesa do pilar 1 (nó 1): a chapa estendida é a de ClassicTemplates.Options, com os valores iniciais.
        var expected = ClassicTemplates.Options(ModelBridge.ToModel(s.Document), 1, 1, 1, 2, SupportFace.ColumnFlange)
            .Single(o => o.Kind == ClassicKind.ExtendedEndPlate).Connection;
        var p = Proposal.Create(s.Document, "t", "", [new ConnectionTemplateOp("chapa_extremidade_estendida", No: 1, Apoio: 1, Apoiada: 2)]);
        Assert.True(p.Apply(s.History, [0]));
        var made = Assert.IsType<GenericConnection>(s.Document.Connections.Single());
        // Operações com listas dentro: compara pelo texto do registro.
        Assert.Equal(((GenericConnection)expected).Operations.Select(o => o.ToString()), made.Operations.Select(o => o.ToString()));

        // Trocar pela cantoneira de assento: mesma ligação, outro modelo.
        p = Proposal.Create(s.Document, "t", "", [new ConnectionTemplateOp("cantoneira assento", Ligacao: 1)]);
        Assert.StartsWith("genérica com " + ((GenericConnection)expected).Operations.Count + " operações", p.Changes.Single().Single().Antes);
        Assert.True(p.Apply(s.History, [0]));
        Assert.NotEqual(((GenericConnection)expected).Operations.Select(o => o.ToString()),
            Assert.IsType<GenericConnection>(Assert.Single(s.Document.Connections)).Operations.Select(o => o.ToString()));

        var e = Assert.Throws<ProposalException>(() => new ConnectionTemplateOp("joelho", Ligacao: 7).Describe(s.Document));
        Assert.Contains("não existe", e.Message);
        // A viga na alma da outra viga não leva modelo rígido de pilar.
        Assert.Throws<ProposalException>(() => new ConnectionTemplateOp("viga_soldada", No: 2, Apoio: 3, Apoiada: 2, Face: "viga").Describe(s.Document));
    }
}
