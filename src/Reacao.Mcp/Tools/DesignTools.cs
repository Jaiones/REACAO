using Reacao.Editor.Assistant;
using System.ComponentModel;
using Reacao.Codes.Design;
using Reacao.Editor.Results;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace Reacao.Mcp.Tools;

/// <summary>
/// Verificações por barra para o assistente (roteiro 4.1d): o solver calcula o modelo, e a fachada de normas
/// (<see cref="SteelMemberDesigner"/>, roteiro 4.1a) verifica cada barra com os mesmos esforços da aba de verificações
/// (<see cref="ResultDesignForces"/>). Só leitura: a IA lê o aproveitamento e a trilha, nunca os produz.
/// </summary>
[McpServerToolType]
public sealed class DesignTools
{
    [McpServerTool(Name = "reacao_verificacoes", ReadOnly = true, Idempotent = true)]
    [Description("Verificações de projeto das barras de aço (NBR 8800 e NBR 14762), de concreto (NBR 6118) e de madeira (NBR 7190-1:2022), feitas pela norma do Reação sobre as combinações últimas calculadas pelo solver: aproveitamento (atende até 1), situação (atende, atende com pendência, não atende, não verificada) e a verificação que governa, com o item da norma e a combinação. Sem barra, lista as mais solicitadas primeiro até o limite e conta todas no resumo (atendem, com pendência, não atendem, não verificadas, omitidas). Com o número de uma barra: todas as verificações dela, com a trilha de cálculo. Atende com pendência quer dizer que uma parte da verificação não foi feita: diga qual, pela nota da barra, e nunca a apresente como só \"atende\". Fora lista o que o modelo tem e estas verificações não cobrem (lajes, paredes, fundações, ligações e bases): diga isso ao usuário junto com o resumo, para que barras que atendem não pareçam o projeto inteiro atendendo. Repita os números como vierem; não calcule nem estime aproveitamento.")]
    public static ChecksReport Checks(
        [Description(ReadTools.PathHelp)] string? path = null,
        [Description("Número de uma barra para ver todas as verificações e a trilha; vazio para o resumo de todas")] int? barra = null,
        [Description("Quantas barras listar no resumo, das mais solicitadas para as menos (40)")] int limite = 40)
    {
        var (document, source) = ReadTools.Open(path);
        return ReadTools.Report(() => AssistantReports.Checks(document, source, barra, limite));
    }

    [McpServerTool(Name = "reacao_revisar_modelo", ReadOnly = true, Idempotent = true)]
    [Description("Revisão do modelo antes de entregar, pelo solver e pelas verificações do Reação: cargas sem destino (fora do modelo, de caso fora das combinações ou de pano sem barra), nós soltos e partes sem apoio, panos sem vento, verificações omitidas (o que as verificações de barra não cobrem, barras não verificadas, barras que atendem com pendência, com o que falta, e ligações e fundações não verificadas) e as demais mensagens de erro ou aviso. Limpo só quando não há nada disso. Leia tudo ao usuário, item por item; não diga que o modelo está pronto se Limpo for falso.")]
    public static ReviewReport Review([Description(ReadTools.PathHelp)] string? path = null)
    {
        var (document, source) = ReadTools.Open(path);
        return ReadTools.Report(() => AssistantReports.Review(document, source));
    }
}
