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

    private sealed record Variant(double T, double Bolt, string Concrete, double Soil);

    private static string Mixed(Variant v)
    {
        string N(double x) => x.ToString(CultureInfo.InvariantCulture);
        var s = new DocumentSession();
        Approve(s, $$"""
            [{"tipo":"perfil","designacao":"U teste","forma":"U-dobrado","cotas":{"bw":140,"bf":50,"t":{{N(v.T)}},"ri":2.25} },
             {"tipo":"acrescentar_barra","xi":0,"yi":0,"zi":0,"xf":0,"yf":0,"zf":3,"secao":"W 250 x 32,7","material":"A572-50","funcao":"pilar"},
             {"tipo":"acrescentar_barra","xi":0,"yi":0,"zi":3,"xf":5,"yf":0,"zf":3,"secao":"W 200 x 26,6","material":"A572-50","funcao":"viga"},
             {"tipo":"acrescentar_barra","xi":0,"yi":0,"zi":3,"xf":0,"yf":2,"zf":3,"secao":"U teste","material":"ASTM A36","funcao":"viga"},
             {"tipo":"acrescentar_barra","xi":0,"yi":0,"zi":3,"xf":-4,"yf":0,"zf":3,"secao":"Ret 20x40","material":"{{v.Concrete}}","funcao":"viga"},
             {"tipo":"acrescentar_barra","xi":5,"yi":0,"zi":0,"xf":5,"yf":0,"zf":3,"secao":"W 250 x 32,7","material":"A572-50","funcao":"pilar"},
             {"tipo":"definir_apoio","pontos":[[0,0,0]],"apoio":"engaste"},
             {"tipo":"definir_apoio","pontos":[[5,0,0]],"apoio":"rotula"},
             {"tipo":"acrescentar_caso","nome":"G","natureza":"permanente","pesoProprio":true}]
            """);
        var d = s.Document;
        int Node(double x, double y, double z) => d.Nodes.Values.Single(n => n.X == x && n.Y == y && n.Z == z).Id;
        int Bar(double x, double y) => d.Members.Values.Single(m => m.Start.Z == 3 && m.End.X == x && m.End.Y == y && m.End.Z == 3).Id;
        var column = d.Members.Values.Single(m => m.Start.Z != m.End.Z && m.Start.X == 0).Id;
        var b = "{" + $"\"diametro\":{N(v.Bolt)},\"material\":\"ASTM F3125 A325\",\"linhas\":2,\"colunas\":1,\"espacamento\":0.075,\"gabarito\":0.06,\"borda\":0.035,\"extremidade\":0.035" + "}";
        Approve(s, $$"""
            [{"tipo":"acrescentar_carga_nodal","nos":[{{Node(5, 0, 3)}}],"caso":"G","fx":0,"fy":0,"fz":-1},
             {"tipo":"acrescentar_carga_barra","barras":[{{Bar(5, 0)}}],"caso":"G","valor":-20},
             {"tipo":"acrescentar_carga_nodal","nos":[{{Node(0, 2, 3)}}],"caso":"G","fx":0,"fy":0,"fz":-1},
             {"tipo":"acrescentar_carga_nodal","nos":[{{Node(-4, 0, 3)}}],"caso":"G","fx":0,"fy":0,"fz":-8},
             {"tipo":"acrescentar_ligacao","ligacao":"cantoneiras","no":{{Node(0, 0, 3)}},"apoio":{{column}},"apoiada":{{Bar(5, 0)}},"face":"mesa",
              "cantoneiras":{"abaViga":0.076,"abaApoio":0.076,"espessura":0.0064,"comprimento":0.150,"aco":"MR250"},
              "parafusos":{{b}},"parafusosApoio":{{b}} },
             {"tipo":"fundacao","elemento":"sapata","pilares":[{"no":{{Node(0, 0, 0)}},"ap":0.25,"bp":0.25}],"a":1.6,"b":1.6,"altura":0.5,"fck":25,"solo":{{N(v.Soil)}}},
             {"tipo":"gerar_combinacoes"}]
            """);
        return Save(s);
    }

    [Fact]
    public void Dois_arquivos_de_aco_concreto_ligacoes_e_fundacoes_verificados_ao_mesmo_tempo_dao_cada_um_o_seu()
    {
        // Cada domínio muda de um arquivo para o outro: espessura do perfil do usuário, diâmetro dos parafusos, classe do
        // concreto e tensão admissível do solo. Em paralelo, cada leitura tem de dar o resultado da leitura sozinha.
        var paths = new[] { Mixed(new(2.25, 0.016, "C25", 150)), Mixed(new(4.75, 0.022, "C40", 400)) };
        try
        {
            string Snapshot(string p)
            {
                var checks = DesignTools.Checks(p, limite: 100).Barras.Select(x => $"{x.No}:{x.Aproveitamento:0.000000}");
                var conn = ConnectionTools.Connections(p).Ligacoes.Select(x => $"L{x.Ligacao}:{x.Aproveitamento:0.000000}");
                var found = FoundationTools.Foundations(p).Fundacoes.SelectMany(f => f.Verificacoes!.Select(v => $"F{f.Fundacao}{v.Verificacao}:{v.Aproveitamento:0.000000}"));
                return string.Join(" | ", checks.Concat(conn).Concat(found));
            }

            var alone = paths.Select(Snapshot).ToArray();
            TestContext.Current.TestOutputHelper?.WriteLine(alone[0] + "\n" + alone[1]);
            // Os dois diferem em cada domínio: perfil do usuário (barra 3), concreto (4), ligação e fundação (senão o teste não pegaria a troca).
            string[] Parts(string x) => x.Split(" | ");
            Assert.All(new[] { "3:", "4:", "L1:", "F1Tensão" }, key =>
                Assert.NotEqual(Parts(alone[0]).Where(x => x.StartsWith(key, StringComparison.Ordinal)), Parts(alone[1]).Where(x => x.StartsWith(key, StringComparison.Ordinal))));

            var wrong = 0;
            Parallel.For(0, 24, i =>
            {
                var k = i % 2;
                File.SetLastWriteTimeUtc(paths[k], DateTime.UtcNow.AddSeconds(i));
                if (Snapshot(paths[k]) != alone[k]) Interlocked.Increment(ref wrong);
            });
            Assert.Equal(0, wrong);
        }
        finally
        {
            foreach (var p in paths) File.Delete(p);
        }
    }
}
