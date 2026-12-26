using Reacao.Catalogs;
using Reacao.Editor.Session;
using Reacao.Mcp.Tools;
using Xunit;
using static Reacao.Mcp.Tests.EndToEndTests;

namespace Reacao.Mcp.Tests;

/// <summary>
/// Revisão do modelo (reacao_revisar_modelo): cada coisa que o cálculo deixa passar sem parar entra na lista, e o
/// modelo só sai "limpo" sem nenhuma delas. Os casos são os da varredura de omissões (OmissionRegressionTests).
/// </summary>
public sealed class ReviewToolsTests
{
    /// <summary>Viga de concreto Ret 20x40 C30 em balanço de 3 m, Q na ponta com carga lateral (flexão oblíqua).</summary>
    private static DocumentSession Cantilever()
    {
        var s = new DocumentSession();
        Approve(s, """
            [{"tipo":"acrescentar_barra","xi":0,"yi":0,"zi":3,"xf":3,"yf":0,"zf":3,"secao":"Ret 20x40","material":"C30"},
             {"tipo":"definir_apoio","pontos":[[0,0,3]],"apoio":"engaste"}]
            """);
        var tip = s.Document.Nodes.Values.Single(n => n.X == 3).Id;
        Approve(s, $$"""
            [{"tipo":"acrescentar_caso","nome":"G","natureza":"permanente","pesoProprio":true},
             {"tipo":"acrescentar_caso","nome":"Q","natureza":"variavel"},
             {"tipo":"acrescentar_carga_nodal","caso":"Q","nos":[{{tip}}],"fx":0,"fy":5,"fz":-10},
             {"tipo":"gerar_combinacoes"}]
            """);
        return s;
    }

    [Fact]
    public void Revisao_junta_carga_perdida_pano_sem_vento_e_barra_nao_verificada()
    {
        var s = Cantilever();
        var tip = s.Document.Nodes.Values.Single(n => n.X == 3).Id;
        Approve(s, $$"""
            [{"tipo":"acrescentar_caso","nome":"Esquecido","natureza":"variavel"},
             {"tipo":"acrescentar_carga_nodal","caso":"Esquecido","nos":[{{tip}}],"fx":0,"fy":0,"fz":-50},
             {"tipo":"acrescentar_pano","contorno":[[0,-1,3],[3,-1,3],[3,1,3],[0,1,3]]}]
            """);
        var path = Save(s);
        try
        {
            var r = DesignTools.Review(path);

            Assert.False(r.Limpo);
            Assert.Contains(r.CargasSemDestino, m => m.Codigo == "CASO_FORA_DAS_COMBINACOES");
            Assert.Contains(r.PanosSemVento, w => w.Contains("nenhum caso de vento"));
            Assert.DoesNotContain(1, r.VerificacoesOmitidas.BarrasNaoVerificadas); // a flexão oblíqua da viga retangular de concreto é verificada (17.2.5)
            Assert.Contains(r.VerificacoesOmitidas.Fora, f => f.Contains("sem fundação"));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Sem_combinacao_ultima_a_revisao_diz_que_as_verificacoes_nao_rodaram()
    {
        var s = new DocumentSession();
        Approve(s, """
            [{"tipo":"acrescentar_barra","xi":0,"yi":0,"zi":3,"xf":3,"yf":0,"zf":3,"secao":"Ret 20x40","material":"C30"},
             {"tipo":"definir_apoio","pontos":[[0,0,3]],"apoio":"engaste"},
             {"tipo":"acrescentar_caso","nome":"G","natureza":"permanente","pesoProprio":true}]
            """);
        var path = Save(s);
        try
        {
            var r = DesignTools.Review(path);
            Assert.False(r.Limpo);
            Assert.NotNull(r.VerificacoesOmitidas.Aviso);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void No_solto_entra_na_revisao_e_as_verificacoes_dizem_por_que_nao_rodaram()
    {
        var s = Cantilever();
        Approve(s, """[{"tipo":"acrescentar_no","x":10,"y":10,"z":0}]""");
        var path = Save(s);
        try
        {
            var r = DesignTools.Review(path);
            Assert.Contains(r.NosSoltos, m => m.Codigo == "NO_SOLTO");
            Assert.NotNull(r.VerificacoesOmitidas.Aviso);
            Assert.Contains(r.OutrasMensagens, m => m.Codigo == "MECANISMO");
        }
        finally
        {
            File.Delete(path);
        }
    }
}

public sealed class PendingChecksToolTests
{
    /// <summary>
    /// Tirante W 460 × 52 de 6 m tracionado com 200 kN (13% do escoamento; abaixo de 5% fica só a nota), sem ligação gravada: a tração usa a área bruta, com a nota
    /// TRACAO_SEM_FUROS (NBR 8800, 5.2), e a barra atende com pendência, como na tela (PendingChecks), nunca só "atende".
    /// </summary>
    [Fact]
    public void Tracao_sem_furos_atende_com_pendencia()
    {
        Reacao.Core.Model.Section Of(string d) =>
            (Reacao.Catalogs.Profiles.ProfileCatalogs.Gerdau.TryFind(d, out var p) ? p : throw new InvalidOperationException()).ToCoreSection();
        var m = new Reacao.Core.Model.StructuralModel();
        var a = m.AddNode(1, 0, 0, 3);
        var b = m.AddNode(2, 6, 0, 3);
        m.AddMember(new Reacao.Core.Model.Member(1, a, b, Of("W 460 x 52,0"), Reacao.Catalogs.Materials.SteelGrades.A572Grade50.ToCoreMaterial()));
        m.AddSupport(new Reacao.Core.Model.Support(a, [true, true, true, true, false, false]));
        m.AddSupport(new Reacao.Core.Model.Support(b, [false, true, true, false, false, false]));
        var q = m.AddLoadCase(new Reacao.Core.Model.LoadCase("Q"));
        q.Add(new Reacao.Core.Model.NodalLoad(b, 200, 0, 0, 0, 0, 0));
        m.AddCombination("ELU", (q, 1.4));
        var path = Path.Combine(Path.GetTempPath(), "reacao-pendencia-" + Guid.NewGuid().ToString("N") + ".reacao");
        Reacao.Core.IO.ModelFile.Save(m, path);
        try
        {
            var r = DesignTools.Checks(path);
            var row = r.Barras.Single();
            Assert.Equal("atende com pendência", row.Situacao);
            Assert.Equal((0, 1), (r.Resumo!.Atendem, r.Resumo.ComPendencia));
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>
    /// A mesma pendência em várias barras vira uma linha só, com as barras dela: barra a barra, a revisão da árvore de
    /// Natal de teste (1.723 barras) passava de 150 kB.
    /// </summary>
    [Fact]
    public void Pendencia_repetida_vem_numa_linha_com_as_barras()
    {
        // Dois tirantes iguais aos do teste acima: TRACAO_SEM_FUROS nos dois.
        Reacao.Core.Model.Section Of(string d) =>
            (Reacao.Catalogs.Profiles.ProfileCatalogs.Gerdau.TryFind(d, out var p) ? p : throw new InvalidOperationException()).ToCoreSection();
        var m = new Reacao.Core.Model.StructuralModel();
        var q = m.AddLoadCase(new Reacao.Core.Model.LoadCase("Q"));
        foreach (var y in new[] { 0.0, 3.0 })
        {
            var a = m.AddNode(m.Nodes.Count + 1, 0, y, 3);
            var b = m.AddNode(m.Nodes.Count + 1, 6, y, 3);
            m.AddMember(new Reacao.Core.Model.Member(m.Members.Count + 1, a, b, Of("W 460 x 52,0"), Reacao.Catalogs.Materials.SteelGrades.A572Grade50.ToCoreMaterial()));
            m.AddSupport(new Reacao.Core.Model.Support(a, [true, true, true, true, false, false]));
            m.AddSupport(new Reacao.Core.Model.Support(b, [false, true, true, false, false, false]));
            q.Add(new Reacao.Core.Model.NodalLoad(b, 200, 0, 0, 0, 0, 0));
        }

        m.AddCombination("ELU", (q, 1.4));
        var path = DesignToolsTests.Save(m);
        try
        {
            var pending = DesignTools.Review(path).VerificacoesOmitidas.BarrasComPendencia;
            Assert.StartsWith("barras 1, 2: ", Assert.Single(pending));
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(path)!, true);
        }
    }
}
