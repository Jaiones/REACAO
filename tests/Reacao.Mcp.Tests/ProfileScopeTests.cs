using System.Globalization;
using Reacao.Editor.Assistant;
using Reacao.Editor.Document;
using Reacao.Editor.Session;
using Reacao.Mcp.Tools;
using Xunit;
using static Reacao.Mcp.Tests.EndToEndTests;

namespace Reacao.Mcp.Tests;

/// <summary>
/// Perfis do usuário seguem o documento: dois arquivos com um perfil de mesmo nome e espessuras diferentes, verificados
/// ao mesmo tempo (pedidos em paralelo do servidor MCP, ou outra sessão aberta durante o cálculo), dão cada um o seu
/// aproveitamento. Antes, o cadastro era único no processo e a verificação de um pegava as cotas do outro sem aviso.
/// </summary>
public sealed class ProfileScopeTests
{
    private static DocumentSession Build(double t)
    {
        var s = new DocumentSession();
        Approve(s, $$"""
            [{"tipo":"perfil","designacao":"U teste","forma":"U-dobrado","cotas":{"bw":140,"bf":50,"t":{{t.ToString(CultureInfo.InvariantCulture)}},"ri":2.25} },
             {"tipo":"acrescentar_barra","xi":0,"yi":0,"zi":0,"xf":3,"yf":0,"zf":0,"secao":"U teste","material":"ASTM A36","funcao":"viga"},
             {"tipo":"definir_apoio","pontos":[[0,0,0]],"apoio":"engaste"},
             {"tipo":"acrescentar_caso","nome":"G","natureza":"permanente","pesoProprio":true},
             {"tipo":"acrescentar_carga_nodal","nos":[2],"caso":"G","fx":0,"fy":0,"fz":-1},{"tipo":"gerar_combinacoes"}]
            """);
        return s;
    }

    [Fact]
    public void Arquivos_com_perfil_de_mesmo_nome_verificados_ao_mesmo_tempo_nao_trocam_as_cotas()
    {
        var (sa, sb) = (Build(2.25), Build(4.75));
        var (a, b) = (Save(sa), Save(sb));
        try
        {
            double? Tool(string p) => DesignTools.Checks(p).Barras.Single().Aproveitamento;
            double? Report(ModelDocument d) => AssistantReports.Checks(d, "teste").Barras.Single().Aproveitamento;
            var (ua, ub) = (Tool(a), Tool(b));
            Assert.True(ua > 1.2 * ub, $"{ua} × {ub}"); // a chapa fina reprova onde a grossa passa
            Assert.Equal((ua, ub), (Report(sa.Document), Report(sb.Document)));

            var wrong = 0;
            Parallel.For(0, 60, i =>
            {
                switch (i % 4)
                {
                    case 0: // outra sessão abrindo um projeto vazio no meio do cálculo
                        _ = new DocumentSession();
                        return;
                    case 1:
                        File.SetLastWriteTimeUtc(a, DateTime.UtcNow.AddSeconds(i)); // sem o documento guardado do pedido anterior
                        if (Tool(a) != ua) Interlocked.Increment(ref wrong);
                        return;
                    case 2:
                        File.SetLastWriteTimeUtc(b, DateTime.UtcNow.AddSeconds(i));
                        if (Tool(b) != ub) Interlocked.Increment(ref wrong);
                        return;
                    default:
                        if (Report(i % 8 == 3 ? sa.Document : sb.Document) != (i % 8 == 3 ? ua : ub)) Interlocked.Increment(ref wrong);
                        return;
                }
            });
            Assert.Equal(0, wrong);
        }
        finally
        {
            File.Delete(a);
            File.Delete(b);
        }
    }
}
