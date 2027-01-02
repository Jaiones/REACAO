using System.Text.Json;
using Reacao.Core.Model;
using Reacao.Editor.Assistant;
using Reacao.Editor.Session;
using Reacao.Mcp.Tools;
using Xunit;
using static Reacao.Mcp.Tests.EndToEndTests;

namespace Reacao.Mcp.Tests;

/// <summary>
/// Falhas do meio do caminho: modelo sem combinação, modelo que não calcula, carga vertical que domina a 1ª ordem e
/// pedido cancelado. Em todas o assistente recebe o motivo e o que fazer, e o arquivo não muda.
/// </summary>
public sealed class MidwayFailureTests
{
    private static string Frame(string support, string extra)
    {
        var s = new DocumentSession();
        Approve(s, $$"""
            [{"tipo":"gerar_portico","vaos":[5],"alturas":[3],"secaoPilar":"W 310 x 32,7","secaoViga":"W 310 x 32,7","material":"MR250","apoio":"{{support}}"},
             {"tipo":"acrescentar_caso","nome":"Q","natureza":"variavel"}{{extra}}]
            """);
        return Save(s);
    }

    private static string Error(Action call) => Assert.ThrowsAny<Exception>(call).Message;

    [Fact]
    public void Sem_combinacao_diz_como_criar_e_lista_o_que_ha()
    {
        var path = Frame("engaste", """,{"tipo":"acrescentar_carga_barra","caso":"Q","barras":[2],"valor":-10}""");
        try
        {
            Assert.Contains("gerar_combinacoes", DesignTools.Checks(path).Aviso);
            Assert.Contains("gerar_combinacoes", DesignTools.HowToPass(2, path: path).Aviso);
            Assert.Contains("Os que há: Q.", Error(() => ReadTools.Results(path, state: "ELU 1")));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Modelo_que_nao_calcula_diz_o_motivo_do_solver()
    {
        // Pórtico plano com os pés rotulados nos três giros: mecanismo.
        var path = Frame("rotula", """,{"tipo":"acrescentar_carga_barra","caso":"Q","barras":[2],"valor":-10}""");
        try
        {
            var e = Error(() => ReadTools.Results(path, state: "Q"));
            Assert.Contains("não calculou", e);
            Assert.Contains("Mecanismo", e);
            Assert.Contains(DesignTools.Checks(path).Mensagens, m => m.Codigo == "MECANISMO");
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Carga_vertical_dominando_nao_vira_nos_fixos_nem_quebra_a_resposta()
    {
        // 50.000 kN em cada topo e 10 kN horizontais: o painel de alma tem resistência nula (aproveitamento infinito) e o
        // deslocamento de 1ª ordem vai contra a força horizontal.
        var path = Frame("engaste", """
            ,{"tipo":"acrescentar_carga_nodal","caso":"Q","nos":[2,3],"fz":-50000,"fx":10},
             {"tipo":"acrescentar_combinacao","nome":"ELU 1","fatores":{"Q":1.5}}
            """);
        try
        {
            var json = JsonSerializer.Serialize(DesignTools.Checks(path), ProposalTools.JsonOptions);
            Assert.Contains("\"Infinity\"", json);
            var line = StabilityTools.Stability(path).Linhas.Single();
            Assert.Null(line.GammaZ);
            Assert.Null(line.Deslocabilidade);
            Assert.Contains(line.Notas, n => n.Contains("ΔM negativo"));
            Assert.Contains(line.Notas, n => n.Contains("contra a força horizontal"));
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>
    /// Imperfeição inicial por casos de forças nocionais (h/333, NBR 8800 4.10.7) também atende: o aviso de "sem imperfeição"
    /// só sai quando não há desaprumo na análise nem caso de imperfeição no modelo (galpão IBLab da v1.0, 26/12).
    /// </summary>
    [Fact]
    public void Casos_de_imperfeicao_tiram_o_aviso_de_sem_imperfeicao()
    {
        var path = Frame("engaste", """
            ,{"tipo":"acrescentar_carga_nodal","caso":"Q","nos":[2,3],"fz":-100,"fx":5},
             {"tipo":"acrescentar_combinacao","nome":"ELU 1","fatores":{"Q":1.5}}
            """);
        try
        {
            Assert.Contains("Sem imperfeição inicial", StabilityTools.Stability(path).Aviso);
            var model = Reacao.Core.IO.ModelFile.Load(path);
            var q = model.LoadCases.Single(c => c.Name == "Q");
            model.AddLoadCase(new LoadCase("Imperfeição X (Q)") { Imperfection = new ImperfectionLink(q, LoadDirection.GlobalX, 1 / 333.0) });
            Reacao.Core.IO.ModelFile.Save(model, path);
            Assert.DoesNotContain("Sem imperfeição inicial", StabilityTools.Stability(path).Aviso ?? string.Empty);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Pedido_cancelado_para_o_calculo_e_o_seguinte_calcula_normalmente()
    {
        var path = Frame("engaste", """
            ,{"tipo":"acrescentar_carga_barra","caso":"Q","barras":[2],"valor":-10},
             {"tipo":"acrescentar_combinacao","nome":"ELU 1","fatores":{"Q":1.5}}
            """);
        var before = File.ReadAllBytes(path);
        try
        {
            AssistantReports.Cancel.Value = new CancellationToken(canceled: true);
            Assert.ThrowsAny<OperationCanceledException>(() => DesignTools.Checks(path));
            AssistantReports.Cancel.Value = default;
            Assert.NotEmpty(DesignTools.Checks(path).Barras);
            Assert.Equal(before, File.ReadAllBytes(path));
            Assert.Contains("nada mudou", ((ModelContextProtocol.Protocol.TextContentBlock)ProposalTools.Cancelled().Content[0]).Text);
        }
        finally
        {
            AssistantReports.Cancel.Value = default;
            File.Delete(path);
        }
    }

    [Fact]
    public void Memorial_cancelado_para_mesmo_com_o_calculo_ja_guardado()
    {
        var path = Frame("engaste", """
            ,{"tipo":"acrescentar_carga_barra","caso":"Q","barras":[2],"valor":-10},
             {"tipo":"acrescentar_combinacao","nome":"ELU 1","fatores":{"Q":1.5}}
            """);
        var folder = Directory.CreateTempSubdirectory().FullName;
        try
        {
            Assert.NotEmpty(DesignTools.Checks(path).Barras); // o cálculo fica guardado: só a verificação do memorial falta
            AssistantReports.Cancel.Value = new CancellationToken(canceled: true);
            Assert.ThrowsAny<OperationCanceledException>(() => ExportTools.Export("memorial", folder, path: path));
            Assert.Empty(Directory.GetFiles(folder));
        }
        finally
        {
            AssistantReports.Cancel.Value = default;
            File.Delete(path);
            Directory.Delete(folder, true);
        }
    }
}
