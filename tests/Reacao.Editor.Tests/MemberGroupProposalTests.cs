using System.Text.Json;
using Reacao.Catalogs;
using Reacao.Catalogs.Profiles;
using Reacao.Catalogs.Materials;
using Reacao.Connections.Design;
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
        Assert.Equal(expected, s.Document.Connections);

        Assert.Throws<ProposalException>(() => new GenerateConnectionsOp().Describe(s.Document)); // nada mais a gerar
        Assert.Throws<ProposalException>(() => new GenerateConnectionsOp(Nos: [99]).Describe(s.Document));
    }
}
