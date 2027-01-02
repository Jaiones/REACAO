using System.ComponentModel;
using ModelContextProtocol.Server;
using Reacao.Editor.Assistant;

namespace Reacao.Mcp.Tools;

/// <summary>Concreto do modelo (quantitativo, lajes e punção) para o assistente. Só leitura.</summary>
[McpServerToolType]
public sealed class ConcreteTools
{
    [McpServerTool(Name = "reacao_concreto", ReadOnly = true, Idempotent = true)]
    [Description("Concreto do modelo calculado pelo Reação na NBR 6118:2023: quantitativo das vigas e pilares (volume em m³, fôrma em m², aço em kg pela lista de ferros, taxa em kg/m³ e aço por bitola), flexão das lajes maciças (momentos de Wood e Armer em kN·m/m e armaduras em cm²/m), as lajes com cabos (Protendidas: tensões no ato e em serviço, ELU por faixa e abertura de fissuras) e punção nos pilares que apoiam laje sem viga (F_Sd em kN, aproveitamento, se atende e armadura por contorno em cm²). Repita os números como vierem; não refaça contas.")]
    public static ConcreteReport Concrete([Description(ReadTools.PathHelp)] string? path = null)
    {
        var (document, source) = ReadTools.Open(path);
        return ReadTools.Report(() => AssistantReports.Concrete(document, source));
    }

    [McpServerTool(Name = "reacao_elemento_concreto", ReadOnly = true, Idempotent = true)]
    [Description("Elemento de concreto calculado à parte do modelo, com as contas do módulo Concreto do Reação (NBR 6118:2023). tipo e dados (m, kN, kN/m², kN/m³, graus, fck em MPa; sim/não como 1/0; ? = opcional): muro (altura, fuste, ponta, talao, base, peso_solo, atrito_solo em graus, atrito_base, solo_admissivel em kPa, sobrecarga?, fck); consolo (fd, hd, a até a face, b, h, d, apoio, fck, carga_indireta?, gama_n?, tipo_apoio?, cobrimento?); dente_gerber (os do consolo sem carga_indireta, mais suspensao = distância da face da viga ao eixo da armadura de suspensão); fd e hd sem γn, que a conta aplica (1,2 na falta de gama_n), e tipo_apoio dá a hd mínima da NBR 9062 (1 a seco, 2 argamassa, 3 elastômero, 4 PTFE, 5 chapa com chapa, 6 concreto com chapa; 0 só com hd calculada); calice de fundação com colarinho, NBR 9062, num plano (nd, md, vd de cálculo no topo do colarinho, h do pilar no plano do momento, b, embutimento, altura_colarinho?, espessura, folga, interface 1 lisa, 2 rugosa, 3 com chaves, fck, gama_n?, cobrimento? e, para a punção, sapata_a? no plano do momento, sapata_b?, fundo? = espessura sob o pilar e taxa? = taxa da armadura da sapata, 0,0015 na falta); furo_viga (tamanho, ate_face, ate_apoio, ate_proximo?, zona_tracionada, h, cobrimento); escada (vao, espelho, piso, h, revestimento, uso, fck, patamar_inicio?, patamar_fim?). Devolve a situação (atende, atende com pendência, não atende), as verificações com o item da norma, os valores calculados e NaoVerificado: o que a conta não cobre. Pergunte ao usuário os dados que faltarem; nunca os invente. Repita os números como vierem e sempre diga ao usuário o que ficou em NaoVerificado.")]
    public static ElementReport Element(
        [Description("muro, consolo, dente_gerber, calice, furo_viga ou escada")] string tipo,
        [Description("Dados do elemento pelo nome, como na descrição da ferramenta")] Dictionary<string, double> dados) =>
        ReadTools.Report(() => AssistantReports.ConcreteElement(tipo, dados));
}
