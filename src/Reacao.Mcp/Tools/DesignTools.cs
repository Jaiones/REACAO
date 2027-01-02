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
    [Description("Verificações de projeto das barras de aço (NBR 8800 e NBR 14762), de concreto (NBR 6118) e de madeira (NBR 7190-1:2022), feitas pela norma do Reação sobre as combinações últimas calculadas pelo solver: aproveitamento (atende até 1), situação (atende, atende com pendência, não atende, não verificada) e a verificação que governa, com o item da norma e a combinação. Sem barra, lista as mais solicitadas primeiro até o limite e conta todas no resumo (atendem, com pendência, não atendem, não verificadas, omitidas). Com o número de uma barra: todas as verificações dela, com a trilha de cálculo. Atende com pendência quer dizer que uma parte da verificação não foi feita: diga qual, pela nota da barra, e nunca a apresente como só \"atende\". Fora lista o que o modelo tem e estas verificações não cobrem (lajes, paredes, fundações, ligações e bases, e os nós de tubo que reprovam ou ficam pendentes): diga isso ao usuário junto com o resumo, para que barras que atendem não pareçam o projeto inteiro atendendo. Repita os números como vierem; não calcule nem estime aproveitamento.")]
    public static ChecksReport Checks(
        [Description(ReadTools.PathHelp)] string? path = null,
        [Description("Número de uma barra para ver todas as verificações e a trilha; vazio para o resumo de todas")] int? barra = null,
        [Description("Quantas barras listar no resumo, das mais solicitadas para as menos (40)")] int limite = 40,
        [Description("Só barras desta função: pilar, viga, diagonal, terca ou tirante (a genérica vertical conta como pilar, a horizontal como viga). Para \"qual o pilar mais crítico\": funcao pilar, limite 1")] string? funcao = null)
    {
        var (document, source) = ReadTools.Open(path);
        return ReadTools.Report(() => AssistantReports.Checks(document, source, barra, limite, funcao));
    }

    [McpServerTool(Name = "reacao_origem_esforco", ReadOnly = true, Idempotent = true)]
    [Description("Para \"de onde veio este momento?\": os esforços da barra numa combinação e numa seção (N, Vy, Vz em kN; T, My, Mz em kN·m, eixos locais), os mesmos da aba de verificações, e a parcela de cada caso de carga (fator da combinação × esforço do caso, do solver). " +
        "Sem combinação e posição, usa as da verificação que governa a barra e devolve essa verificação (título, item da norma, aproveitamento). " +
        "Diga ao usuário a barra, a combinação com a expressão, a posição e as parcelas que pesam, repetindo os números como vieram; leia a Nota (quando a soma não fecha, só o total é o do cálculo). Não some nem recalcule.")]
    public static ForceOriginReport ForceOrigin(
        [Description("Número da barra")] int barra,
        [Description("Nome da combinação; vazio = a da verificação que governa")] string? combinacao = null,
        [Description("Posição em m a partir do nó inicial; vazio = a da verificação que governa")] double? x = null,
        [Description(ReadTools.PathHelp)] string? path = null)
    {
        var (document, source) = ReadTools.Open(path);
        return ReadTools.Report(() => AssistantReports.ForceOrigin(document, source, barra, combinacao, x));
    }

    [McpServerTool(Name = "reacao_revisar_modelo", ReadOnly = true, Idempotent = true)]
    [Description("Revisão do modelo antes de entregar, pelo solver e pelas verificações do Reação: cargas sem destino (fora do modelo, de caso fora das combinações ou de pano sem barra), nós soltos e partes sem apoio, panos sem vento, verificações omitidas (o que as verificações de barra não cobrem, barras não verificadas, barras que atendem com pendência, com o que falta, e ligações e fundações não verificadas) e as demais mensagens de erro ou aviso. Achados: o que um revisor apontaria (modelo sem apoio, caso sem peso próprio, estrutura sem vento, sem combinações, viga de aço sem travamento lateral, valor com cara de unidade trocada), cada um com os elementos, a tela do Reação onde se confere e o que conferir. É a ferramenta de “confira o meu projeto”. Limpo só quando não há nada disso. Leia tudo ao usuário, item por item, com a tela; não diga que o modelo está pronto se Limpo for falso e não proponha correção sem o usuário pedir.")]
    public static ReviewReport Review([Description(ReadTools.PathHelp)] string? path = null)
    {
        var (document, source) = ReadTools.Open(path);
        return ReadTools.Report(() => AssistantReports.Review(document, source));
    }

    [McpServerTool(Name = "reacao_como_passar", ReadOnly = true, Idempotent = true)]
    [Description("Para \"por que esta barra não passa?\" e \"como faço passar?\": a verificação da barra com a trilha (Agora, como reacao_verificacoes com a barra) e os perfis mais leves da mesma família do catálogo que atendem, cada um conferido com o cálculo refeito com o perfil novo, com kg/m, kg a mais na barra, aproveitamento, a verificação que governa e a operação trocar_secao pronta para reacao_propor. Explique o porquê pela verificação que governa e pelo item da norma; ofereça as opções com o peso a mais e proponha só a que o usuário escolher. Aço com família no catálogo e concreto retangular (Ret b x h: mesma largura, altura subindo de 5 em 5 cm); nos outros casos o Aviso diz o que fazer. Repita os números como vierem.")]
    public static HowToPassReport HowToPass([Description("Número da barra")] int barra,
        [Description("Quantas opções (padrão 3)")] int opcoes = 3,
        [Description(ReadTools.PathHelp)] string? path = null)
    {
        var (document, source) = ReadTools.Open(path);
        if (!document.Members.ContainsKey(barra))
            throw new ModelContextProtocol.McpException($"A barra {barra} não existe no modelo.");
        return ReadTools.Report(() => AssistantReports.HowToPass(document, source, barra, Math.Clamp(opcoes, 1, 6)));
    }

    [McpServerTool(Name = "reacao_o_que_corrigir", ReadOnly = true, Idempotent = true)]
    [Description("Para \"revise o projeto e diga o que corrigir\": as barras que não atendem juntas por causa (verificação que governa, item da norma e seção de agora), com o pior aproveitamento, a menor seção que faz o grupo inteiro atender com os esforços de agora (TrocarPara) e a Proposta com uma operação trocar_secao por grupo. Mostre ao usuário grupo por grupo, com a causa e o item; envie a Proposta por reacao_propor só se ele quiser (o cartão deixa aceitar por partes) e rode reacao_analisar_proposta antes de aprovar, porque a seção nova muda os esforços. Grupo sem troca traz o Aviso do que fazer. Fundações que não atendem vêm em grupos com Elemento \"fundação\" (a sapata isolada com dimensionar_sapatas; as outras só o aviso). GruposFora conta os grupos que não couberam: diga quantos. Repita os números como vierem.")]
    public static FixesReport Fixes([Description("Quantos grupos, dos maiores para os menores (padrão 12)")] int grupos = 12,
        [Description(ReadTools.PathHelp)] string? path = null)
    {
        var (document, source) = ReadTools.Open(path);
        return ReadTools.Report(() => AssistantReports.Fixes(document, source, Math.Clamp(grupos, 1, 40)));
    }
}
