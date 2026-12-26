using Reacao.Editor.Session;
using Reacao.Mcp.Tools;
using Xunit;
using static Reacao.Mcp.Tests.EndToEndTests;

namespace Reacao.Mcp.Tests;

/// <summary>
/// "Confira o meu projeto": o revisor aponta, cada item com a tela, os descuidos de um pórtico montado às pressas, e
/// não muda nada no arquivo.
/// </summary>
public sealed class ReviewFindingsTests
{
    [Fact]
    public void Revisao_aponta_o_que_um_revisor_apontaria_com_a_tela_e_sem_mudar_o_modelo()
    {
        // Pórtico de aço de 8 m de vão e 6 m de altura; só o caso Q, sem peso próprio, sem vento e sem combinação;
        // 500 kgf/m lançados como 500 kN/m na viga.
        var s = new DocumentSession();
        Approve(s, """
            [{"tipo":"gerar_portico","vaos":[8],"alturas":[6],"secaoPilar":"W 310 x 32,7","secaoViga":"W 310 x 32,7","material":"MR250","apoio":"engaste"},
             {"tipo":"acrescentar_caso","nome":"Q","natureza":"variavel"}]
            """);
        var beam = s.Document.Members.Values.Single(m => m.Start.Z == 6 && m.End.Z == 6).Id;
        Approve(s, $$"""[{"tipo":"acrescentar_carga_barra","caso":"Q","barras":[{{beam}}],"valor":-500}]""");
        var path = Save(s);
        try
        {
            var before = File.ReadAllBytes(path);
            var r = DesignTools.Review(path);
            var text = string.Join("\n", r.Achados.Select(f => $"{f.Achado} [{string.Join(",", f.Elementos)}] {f.Tela}"));

            Assert.False(r.Limpo);
            Assert.Contains(r.Achados, f => f.Achado.Contains("peso próprio") && f.Tela.StartsWith("Cargas > Casos de carga"));
            Assert.Contains(r.Achados, f => f.Achado.Contains("vento") && f.Tela.StartsWith("Cargas > Vento NBR 6123"));
            Assert.Contains(r.Achados, f => f.Achado.Contains("combinações") && f.Tela == "Cargas > Combinações");
            Assert.Contains(r.Achados, f => f.Achado.Contains("sem travamento") && f.Elementos.SequenceEqual([beam]) && f.Tela.Contains("Flambagem lateral"));
            Assert.Contains(r.Achados, f => f.Achado.Contains("200 kN/m") && f.Elementos.SequenceEqual([beam]) && f.Tela == "Cargas > Na barra");
            Assert.DoesNotContain(r.Achados, f => f.Achado.Contains("apoio"));
            Assert.Equal(before, File.ReadAllBytes(path));
            TestContext.Current.SendDiagnosticMessage(text);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Modelo_sem_apoio_aponta_a_tela_do_apoio()
    {
        var s = new DocumentSession();
        Approve(s, """
            [{"tipo":"acrescentar_barra","xi":0,"yi":0,"zi":0,"xf":0,"yf":0,"zf":3,"secao":"W 310 x 32,7","material":"MR250"},
             {"tipo":"acrescentar_barra","xi":0,"yi":0,"zi":3,"xf":300,"yf":0,"zf":3,"secao":"W 310 x 32,7","material":"MR250"}]
            """);
        var path = Save(s);
        try
        {
            var r = DesignTools.Review(path);
            Assert.Contains(r.Achados, f => f.Achado.Contains("nenhum apoio") && f.Tela == "Modelo > Apoio");
            Assert.Contains(r.Achados, f => f.Achado.Contains("100 m") && f.Tela == "Modelo > Barra" && f.Elementos.Count == 1);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
