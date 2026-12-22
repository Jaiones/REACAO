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
    [Description("Verificações de projeto das barras de aço (NBR 8800 e NBR 14762) e de madeira (NBR 7190-1:2022), feitas pela norma do Reação sobre as combinações últimas calculadas pelo solver: aproveitamento (atende até 1), situação e a verificação que governa, com o item da norma e a combinação. Sem barra, lista as mais solicitadas primeiro até o limite e conta todas no resumo (atendem, não atendem, não verificadas, omitidas). Com o número de uma barra: todas as verificações dela, com a trilha de cálculo. Fora lista o que o modelo tem e estas verificações não cobrem (lajes, paredes, fundações, ligações e bases): diga isso ao usuário junto com o resumo, para que barras que atendem não pareçam o projeto inteiro atendendo. Repita os números como vierem; não calcule nem estime aproveitamento.")]
    public static ChecksReport Checks(
        [Description(ReadTools.PathHelp)] string? path = null,
        [Description("Número de uma barra para ver todas as verificações e a trilha; vazio para o resumo de todas")] int? barra = null,
        [Description("Quantas barras listar no resumo, das mais solicitadas para as menos (40)")] int limite = 40)
    {
        var (document, source) = ReadTools.Open(path);
        return ReadTools.Report(() => AssistantReports.Checks(document, source, barra, limite));
    }
}
