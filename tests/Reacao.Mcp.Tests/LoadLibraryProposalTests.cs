using Reacao.Core.Model;
using Reacao.Editor.Assistant;
using Reacao.Editor.Catalog;
using Reacao.Editor.Session;
using Reacao.Mcp.Tools;
using Xunit;
using static Reacao.Mcp.Tests.EndToEndTests;

namespace Reacao.Mcp.Tests;

/// <summary>
/// O assistente acha o item na biblioteca de cargas da NBR 6120:2019, lança com o valor da tabela (nunca o dele) e grava o
/// item na carga, como Cargas &gt; Biblioteca; a conferência mostra o que foi lançado e o que ficou sem carga.
/// </summary>
public sealed class LoadLibraryProposalTests
{
    private static DocumentSession Floor()
    {
        var s = new DocumentSession();
        Approve(s, """
            [{"tipo":"gerar_portico","vaos":[5],"alturas":[3],"secaoPilar":"W 310 x 32,7","secaoViga":"W 310 x 32,7","material":"MR250","apoio":"engaste"},
             {"tipo":"acrescentar_placa","contorno":[[0,0,3],[5,0,3],[5,4,3],[0,4,3]],"espessura":0.1,"material":"C30"},
             {"tipo":"acrescentar_placa","contorno":[[0,4,3],[5,4,3],[5,8,3],[0,8,3]],"espessura":0.1,"material":"C30"},
             {"tipo":"acrescentar_caso","nome":"G","natureza":"permanente"}]
            """);
        return s;
    }

    [Fact]
    public void Lanca_a_carga_da_tabela_com_o_item_e_a_conferencia_mostra()
    {
        var s = Floor();
        var office = LoadTools.Library("escritorios", "uso").Itens.First();
        var wall = LoadTools.Library("bloco ceramico", "paredes").Itens.First(i => i.Unidade == "kN/m²");
        Assert.Equal("altura (m)", wall.Fator);
        var (slab, other) = (s.Document.Plates.Keys.Min(), s.Document.Plates.Keys.Max());
        var beam = s.Document.Members.Values.First(m => Math.Abs(m.Start.Z - m.End.Z) < 1e-9).Id;

        // A sobrecarga cria o caso variável sozinha; a parede vai no caso permanente que existe, altura 2,8 m.
        Approve(s, $$"""
            [{"tipo":"carga_biblioteca","item":"{{office.Id}}","lajes":[{{slab}}]},
             {"tipo":"carga_biblioteca","item":"{{wall.Id}}","barras":[{{beam}}],"fator":2.8,"caso":"G"}]
            """);
        var q = s.Document.LoadCases.Single(c => c.Name == "Sobrecarga");
        Assert.Equal(LoadNature.Variable, q.Nature);
        var p = Assert.IsType<PlatePressure>(Assert.Single(q.Loads));
        Assert.Equal(-office.Valor, p.Value, 9);
        Assert.Equal(office.Id, p.Source!.Item);
        var w = Assert.IsType<MemberUniformLoad>(s.Document.LoadCases.Single(c => c.Name == "G").Loads.Single());
        Assert.Equal(-wall.Valor * 2.8, w.Value, 9);
        Assert.Equal(2.8, w.Source!.Factor, 9);

        // O revisor aponta a laje sem sobrecarga e a carga da biblioteca mudada à mão.
        var findings = AssistantReports.Findings(s.Document, Reacao.Editor.Document.ModelBridge.ToModel(s.Document));
        Assert.Equal([other], Assert.Single(findings, f => f.Achado.Contains("sem carga variável")).Elementos);
        Assert.DoesNotContain(findings, f => f.Achado.Contains("diferente do da tabela"));
        var g = s.Document.LoadCases.FindIndex(c => c.Name == "G");
        var edited = s.Document with { LoadCases = s.Document.LoadCases.SetItem(g, s.Document.LoadCases[g] with { Loads = [w with { Value = -1 }] }) };
        Assert.Equal([beam], Assert.Single(AssistantReports.Findings(edited, Reacao.Editor.Document.ModelBridge.ToModel(edited)),
            f => f.Achado.Contains("diferente do da tabela")).Elementos);

        var path = Path.Combine(Path.GetTempPath(), $"biblioteca-{Guid.NewGuid():N}.reacao");
        try
        {
            s.Save(path);
            var live = LoadTools.Audit(path, "variavel");
            Assert.Contains("Sobrecarga", live.Casos);
            var row = Assert.Single(live.Linhas, l => l.Tipo == "por área");
            Assert.Equal(office.Id, Assert.Single(row.Cargas).Id);
            Assert.Equal([slab], row.Lajes);
            Assert.False(row.Digitada);
            Assert.Equal([other], Assert.Single(live.Linhas, l => l.Tipo == "sem carga").Lajes);
            Assert.Contains(LoadTools.Audit(path).Linhas, l => l.Tipo == "em linha" && l.Barras.SequenceEqual([beam]) && l.Cargas[0].Max == Math.Round(wall.Valor * 2.8, 3));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData("""{"tipo":"carga_biblioteca","item":"nao-existe","lajes":[{slab}]}""", "reacao_biblioteca_cargas")]
    [InlineData("""{"tipo":"carga_biblioteca","item":"{wall}","barras":[{beam}]}""", "fator")]
    [InlineData("""{"tipo":"carga_biblioteca","item":"{wall}","barras":[{beam}],"fator":280}""", "cm")]
    [InlineData("""{"tipo":"carga_biblioteca","item":"{office}","lajes":[{slab}],"caso":"G"}""", "variável")]
    [InlineData("""{"tipo":"carga_biblioteca","item":"{office}","lajes":[{slab}],"barras":[{beam}]}""", "uma operação para cada")]
    [InlineData("""{"tipo":"carga_biblioteca","item":"{office}","barras":[{column}]}""", "vertical")]
    [InlineData("""{"tipo":"carga_biblioteca","item":"{office}"}""", "Informe barras")]
    public void Pedido_errado_e_recusado_com_o_motivo(string op, string reason)
    {
        var s = Floor();
        var members = s.Document.Members.Values.ToList();
        op = op.Replace("{slab}", s.Document.Plates.Keys.Min().ToString())
            .Replace("{beam}", members.First(m => Math.Abs(m.Start.Z - m.End.Z) < 1e-9).Id.ToString())
            .Replace("{column}", members.First(m => Math.Abs(m.Start.Z - m.End.Z) > 1).Id.ToString())
            .Replace("{office}", LoadTools.Library("escritorios", "uso").Itens[0].Id)
            .Replace("{wall}", LoadTools.Library("bloco ceramico", "paredes").Itens.First(i => i.Unidade == "kN/m²").Id);
        var e = Assert.Throws<ProposalException>(() => Proposal.Create(s.Document, "teste", "", ProposalTools.Read("[" + op + "]")));
        Assert.Contains(reason, e.Message);
    }

    /// <summary>Todo tipo de linha da conferência tem nome (o vento entrou depois, pelo PR 1930), e caso que não é de vento ou sismo é recusado.</summary>
    [Fact]
    public void Conferencia_nomeia_toda_linha_e_recusa_caso_que_nao_e_de_vento()
    {
        Assert.All(Enum.GetValues<Reacao.Editor.Editing.LoadAuditKind>(), k => Assert.True(LoadTools.Kinds.ContainsKey(k), k.ToString()));
        var path = Path.Combine(Path.GetTempPath(), $"biblioteca-{Guid.NewGuid():N}.reacao");
        try
        {
            Floor().Save(path);
            Assert.Contains("vento ou de sismo", Assert.Throws<ArgumentException>(() => LoadTools.Audit(path, caso: "G")).Message);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Busca_acha_pelo_nome_sem_acento_e_pela_familia()
    {
        Assert.All(LoadTools.Library("telha", "telhados").Itens, i => Assert.Equal("telhados", i.Familia));
        Assert.Equal(LoadLibrary.Nbr.Count, LoadTools.Library(limite: 10000).Total);
        Assert.NotNull(LibraryLoadOp.Find(LoadTools.Library("escritorios", "uso").Itens[0].Id));
    }
}
