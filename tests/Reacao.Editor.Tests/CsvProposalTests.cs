using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Editor.Assistant;
using Reacao.Editor.Document;
using Reacao.Editor.Session;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// CSV pelo assistente (roteiro 6.3): o CSV que sai do modelo volta como proposta num modelo vazio e, aprovado, escreve
/// o mesmo CSV; o canal do App devolve o mesmo texto do relatório. Sem conta nova: o teste é de ida e volta.
/// </summary>
public sealed class CsvProposalTests
{
    private static StructuralModel Beam()
    {
        var m = new StructuralModel();
        m.AddNode(1, 0, 0, 0);
        m.AddNode(2, 6, 0, 0);
        m.AddMember(new Member(1, m.GetNode(1), m.GetNode(2), new Section("W 310 x 38,7", 4.9e-3, 8.5e-5, 7.3e-6, 1.3e-7),
            new Material("A572", 2e8, 78.5, 7.7e7)));
        m.AddSupport(Support.Pinned(m.GetNode(1)));
        m.AddSupport(new Support(m.GetNode(2), [false, true, true, true, false, false]));
        var q = m.AddLoadCase(new LoadCase("Q") { Nature = LoadNature.Variable });
        q.Add(new MemberUniformLoad(m.GetMember(1), LoadDirection.GlobalZ, -10));
        return m;
    }

    [Fact]
    public void Csv_aprovado_num_modelo_vazio_escreve_o_mesmo_csv()
    {
        var csv = ModelCsv.Write(Beam());
        var s = new DocumentSession();

        var proposal = Proposal.Create(s.Document, "t", "", [new ImportCsvOp(csv)]);
        Assert.Contains(proposal.Changes.Single(), c => c.Depois == "2 nós");
        Assert.True(proposal.Apply(s.History, [0]));

        Assert.Equal(csv, ModelCsv.Write(ModelBridge.ToModel(s.Document)));
        Assert.True(s.History.UndoCommand!.Actor.IsAssistant);
    }

    [Fact]
    public void Recusa_modelo_com_nos_e_csv_com_erro()
    {
        var full = ModelBridge.FromModel(Beam());
        var csv = ModelCsv.Write(Beam());

        Assert.Throws<ProposalException>(() => Proposal.Create(full, "t", "", [new ImportCsvOp(csv)]));
        var e = Assert.Throws<ProposalException>(() => Proposal.Create(new DocumentSession().Document, "t", "",
            [new ImportCsvOp(csv.Replace("1;1;2;", "1;1;7;"))]));
        Assert.Contains("nó 7", e.Message);
    }

    [Fact]
    public void Canal_devolve_o_csv_do_modelo_aberto_e_os_resultados()
    {
        var s = new DocumentSession();
        s.OpenJson(ModelFile.ToJson(Beam()));
        var r = AssistantChannel.Handle(new ChannelRequest("csv", Resultados: true), new AssistantInbox(s), s);

        Assert.True(r.Ok, r.Erro);
        var report = System.Text.Json.JsonSerializer.Deserialize<CsvReport>(r.Json!, AssistantChannel.Json)!;
        Assert.Equal(ModelCsv.Write(Beam()), report.Modelo);
        Assert.Contains("# Deslocamentos", report.Resultados);
    }
}
