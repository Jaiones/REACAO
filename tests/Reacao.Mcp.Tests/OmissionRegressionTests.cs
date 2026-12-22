using Reacao.Editor.Session;
using Reacao.Mcp.Tools;
using Xunit;
using static Reacao.Mcp.Tests.EndToEndTests;

namespace Reacao.Mcp.Tests;

/// <summary>
/// Regressão da varredura de omissões silenciosas (22/12): cada caso é um modelo em que o Reação já mostrou "atende"
/// sem ter feito a verificação que a norma pede. O caso falha se a barra voltar a sair "atende" sem a verificação (ou
/// sem a nota de pendência). A lista do que foi achado, da frente dona e do estado está em docs/validacao.md
/// ("Omissões silenciosas").
/// </summary>
public sealed class OmissionRegressionTests
{
    // Casos ligados à espera da correção da frente dona: tirar o Skip quando o PR dela entrar no main.
    private const string EsperaNormas = "Aguarda a correção da frente Normas (torção, KL/r > 200, flecha sem limite)";
    private const string EsperaConcreto = "Aguarda a correção da frente Concreto (viga tracionada)";
    private const string EsperaMotor = "Aguarda o aviso CASO_FORA_DAS_COMBINACOES da frente Motor";

    /// <summary>Balanço de 3 m no eixo X a z = 3, engastado, com G (peso próprio), Q na ponta e combinações geradas.</summary>
    private static (string Path, int Member) Cantilever(string section, string material, string tipLoad, double length = 3,
        bool vertical = false, bool selfWeight = true, string? afterCombinations = null)
    {
        var s = new DocumentSession();
        var end = vertical ? $"\"xf\":0,\"yf\":0,\"zf\":{length}" : $"\"xf\":{length},\"yf\":0,\"zf\":0";
        Approve(s, $$"""
            [{"tipo":"acrescentar_barra","xi":0,"yi":0,"zi":0,{{end}},"secao":"{{section}}","material":"{{material}}"},
             {"tipo":"definir_apoio","pontos":[[0,0,0]],"apoio":"engaste"}]
            """);
        var tip = s.Document.Nodes.Values.Single(n => n.X != 0 || n.Z != 0).Id;
        Approve(s, $$"""
            [{"tipo":"acrescentar_caso","nome":"G","natureza":"permanente","pesoProprio":{{(selfWeight ? "true" : "false")}}},
             {"tipo":"acrescentar_caso","nome":"Q","natureza":"variavel"},
             {"tipo":"acrescentar_carga_nodal","caso":"Q","nos":[{{tip}}],{{tipLoad}}},
             {"tipo":"gerar_combinacoes"}{{(afterCombinations is null ? "" : "," + afterCombinations.Replace("TIP", tip.ToString()))}}]
            """);
        return (Save(s), s.Document.Members.Keys.Single());
    }

    private static void NotSilent(string section, string material, string tipLoad, string mustMention, bool vertical = false,
        double length = 3, bool selfWeight = true)
    {
        var (path, id) = Cantilever(section, material, tipLoad, length, vertical, selfWeight);
        try
        {
            var b = DesignTools.Checks(path, barra: id).Barras.Single();
            var mentioned = (b.Verificacoes ?? []).Any(c => c.Titulo.Contains(mustMention, StringComparison.OrdinalIgnoreCase))
                || b.Notas.Any(n => n.Contains(mustMention, StringComparison.OrdinalIgnoreCase));
            Assert.True(b.Situacao != "atende" || mentioned,
                $"{section}: \"atende\" sem verificar \"{mustMention}\". Verificações: {string.Join("; ", (b.Verificacoes ?? []).Select(c => c.Titulo))}");
        }
        finally
        {
            File.Delete(path);
        }
    }

    // Torção ignorada (frente Normas): W 200 com T ≈ 5,6 kN·m saía "atende 0,06".
    [Theory(Skip = EsperaNormas)]
    [InlineData("W 200 x 26,6", "MR250")]
    [InlineData("U 152 x 12,2", "MR250")]
    [InlineData("Ue 200 x 75 x 25 x 3,00", "ZAR 250")]
    [InlineData("Ret 15x30", "D30 G=750 MPa")]
    public void Torcao(string section, string material) =>
        NotSilent(section, material, "\"fx\":0,\"fy\":0,\"fz\":-0.5,\"mx\":4,\"my\":0,\"mz\":0", "torç");

    // Formado a frio com KL/r > 200 (frente Normas): saía "atende 0,20".
    [Fact(Skip = EsperaNormas)]
    public void Esbeltez_do_formado_a_frio() =>
        NotSilent("Ue 100 x 50 x 17 x 2,00", "ZAR 250", "\"fx\":-0.3,\"fy\":0,\"fz\":0", "esbeltez", length: 10, selfWeight: false);

    // Pilar de concreto não marcado (frente Concreto): 300 kN de compressão e só flexão simples.
    [Fact]
    public void Pilar_de_concreto_nao_marcado() =>
        NotSilent("Ret 20x40", "C30", "\"fx\":0,\"fy\":0,\"fz\":-300", "compress", vertical: true);

    // Viga de concreto tracionada (frente Concreto): flexão simples sem a tração.
    [Fact(Skip = EsperaConcreto)]
    public void Viga_de_concreto_tracionada() =>
        NotSilent("Ret 20x40", "C30", "\"fx\":30,\"fy\":0,\"fz\":-10", "tração");

    // Flexão oblíqua na viga de concreto (frente Concreto): só flexão em torno de um eixo, com nota.
    [Fact]
    public void Viga_de_concreto_em_flexao_obliqua() =>
        NotSilent("Ret 20x40", "C30", "\"fx\":0,\"fy\":5,\"fz\":-10", "oblíqua");

    // Flecha sem limite nos critérios (frente Normas): aço sem verificação nem nota de flecha.
    [Fact(Skip = EsperaNormas)]
    public void Flecha_do_aco_sem_limite() =>
        NotSilent("W 200 x 26,6", "MR250", "\"fx\":0,\"fy\":0,\"fz\":-10", "flecha");

    // Caso criado depois das combinações (frente Motor): ficava fora sem aviso.
    [Fact(Skip = EsperaMotor)]
    public void Caso_fora_das_combinacoes()
    {
        var (path, _) = Cantilever("W 200 x 26,6", "MR250", "\"fx\":0,\"fy\":0,\"fz\":-0.5",
            afterCombinations: """{"tipo":"acrescentar_caso","nome":"Esquecido","natureza":"variavel"},{"tipo":"acrescentar_carga_nodal","caso":"Esquecido","nos":[TIP],"fx":0,"fy":0,"fz":-50}""");
        try
        {
            Assert.Contains(DesignTools.Checks(path).Mensagens, m => m.Codigo == "CASO_FORA_DAS_COMBINACOES");
        }
        finally
        {
            File.Delete(path);
        }
    }
}
