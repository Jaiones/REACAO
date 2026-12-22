using System.ComponentModel;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using Reacao.Editor.Assistant;
using Reacao.Editor.Results;
using Reacao.Editor.Scene;

namespace Reacao.Mcp.Tools;

/// <summary>
/// Propostas ao modelo aberto no aplicativo (ADR 0091). Nenhuma ferramenta daqui altera o modelo: propor só põe a
/// proposta na caixa do App, e quem aplica é o usuário, aprovando na tela.
/// </summary>
[McpServerToolType]
public sealed class ProposalTools
{
    /// <summary>Leitura dos argumentos: o "tipo" da operação pode vir fora de ordem, porque clientes MCP reordenam as chaves do JSON.</summary>
    public static System.Text.Json.JsonSerializerOptions JsonOptions { get; } = new(McpJsonUtilities.DefaultOptions) { AllowOutOfOrderMetadataProperties = true };

    [McpServerTool(Name = "reacao_propor", Destructive = false, Idempotent = false)]
    [Description("Propõe alterações ao modelo aberto no aplicativo. A proposta aparece na tela como diferença e só entra no modelo se o usuário aprovar. " +
        "Use só dados de entrada vindos do pedido do usuário (geometria, cargas, escolha de seção): nunca resultado de cálculo ou de verificação, que é do solver. " +
        "Operações (campo \"tipo\", sempre o primeiro): acrescentar_no {x,y,z} em m; mover_no {no,x,y,z}; trocar_secao {barras,secao}; " +
        "acrescentar_caso {nome, natureza: permanente|variavel|vento|temperatura|excepcional|sismo, pesoProprio (só permanente)}: caso vazio; γ e ψ ficam com a NBR 8681; " +
        "acrescentar_carga_nodal {caso,nos,fx,fy,fz,mx,my,mz} em kN e kN·m, eixos globais; " +
        "acrescentar_carga_barra {caso, barras, valor em kN/m, direcao X|Y|Z globais (padrão Z, para cima: peso é negativo) ou x|y|z locais}: carga uniforme; " +
        "armadura_laje {laje, inferiorX, inferiorY, superiorX, superiorY {diametro, espacamento em m}, nos eixos locais da placa}: malha adotada da laje de concreto; o que faltar fica automático; sem nada, volta à automática; " +
        "acrescentar_pano {contorno [[x,y,z],...] em m, vao [x,y,z] (opcional: pano numa direção), caso e valor em kN/m² (opcionais, vertical, peso negativo)}: pano de carga sem rigidez; o gerar_vento põe as pressões nos panos, então feche paredes e cobertura com panos antes; " +
        "carga_laje {caso, lajes [números], valor em kN/m² na vertical (peso negativo)}; abertura {contorno [[x,y,z],...]}: abertura na laje que contém o contorno; " +
        "gerar_combinacoes {}: combinações da NBR 8681 pelas naturezas dos casos, como o botão Gerar da tabela (troca as geradas, mantém as do usuário); " +
        "acrescentar_barra {xi,yi,zi,xf,yf,zf,secao,material, opcionais tipoBarra: portico|trelica|contraventamento|escora, funcao: generica|pilar|viga|diagonal|terca|tirante, rotacao em graus} por coordenadas; " +
        "alterar_barras {barras, e só o que muda: secao, material, tipoBarra, funcao, rotacao}; " +
        "seção composta em trocar_secao, acrescentar_barra e alterar_barras (em vez de secao, composta) e em gerar_portico (compostaPilar e compostaViga, em vez de secaoPilar e secaoViga): {perfil, disposicao (nome do catálogo ou do código, ex. \"Dupla em T\" ou DoubleTee), ligacao (ex. soldada, presilhas), dados em mm (ex. separation), segundoPerfil}; " +
        "as propriedades da composta saem do catálogo, nunca calcule; se a disposição ou o dado estiver errado, a resposta lista as opções; material: do modelo, aço do catálogo (MR250) ou concreto pela classe (C30, ou C30 pré-moldado) ou madeira pela classe da NBR 7190 com o G dado pelo engenheiro (D30 G=750 MPa; pergunte o G, nunca estime). Sem limite de operações; " +
        "definir_apoio {pontos:[[x,y,z]],apoio: engaste|rotula|livre}; gerar_portico {vaos,alturas,secaoPilar,secaoViga,material,apoio,direcao: X|Y,x,y,z}; " +
        "gerar_galpao {vao (ao longo de X), modulos (ao longo de Y), alturaPilar, alturaCumeeira, tercas (trechos por água), secaoPilar, secaoViga, secaoTerca, secaoContraventamento, material, apoio, x,y,z}: pórticos de duas águas, terças e contraventamento em X nos módulos das pontas; " +
        "gerar_trelica {modelo: pratt|howe|warren, vao, paineis (par; na warren cada painel é meio módulo), alturaApoio, alturaMeio (igual: banzos paralelos; maior: banzo curvo; alturaApoio 0: triangular), secaoBanzo, secaoDiagonal, material, direcao: X|Y, x,y,z}: barras rotuladas, rótula fixa no início e móvel no fim (num modelo espacial, a treliça e o pórtico planos ficam sem travamento fora do plano e o cálculo acusa mecanismo: trave com barras ou apoios, ou peça ao usuário um modelo plano); " +
        "gerar_portico_espacial {vaosX, vaosY, alturas, secaoPilar, secaoViga, material, apoio, x,y,z}: pilares em cada cruzamento de eixos e vigas nas duas direções em cada nível; " +
        "gerar_grelha {vaosX, vaosY, secaoViga, material, apoio (padrão rotula, em todo o contorno), x,y,z}: vigas nas duas direções no nível z; " +
        "gerar_vento {v0 (m/s; 0 para ler das isopletas com latitude e longitude em graus, do local que o usuário deu: o V0 lido aparece na diferença para ele conferir), cpi (lista, ex. [0.2, -0.3]), opcionais s1 (1), categoria I a V (II), classe A|B|C (automática), grupoS3 1 a 5 (2), direcoes em graus múltiplos de 90 ([0,90,180,270]), panos (todos), edicao (NBR6123:2023), atrito (C_f das superfícies paralelas ao vento; omitido = padrão do gerador, 0 desliga), excentricidade (true gera também os casos com a excentricidade de 6.1.4)}: grava os dados do vento e gera um caso por direção e Cpi sobre os panos de carga, pela NBR 6123; a pressão de cada pano sai do gerador, nunca calcule. Os dados (V0, S1, categoria, grupo, Cpi) são do engenheiro: pergunte o que faltar; " +
        "definir_imperfeicao {direcao +X|-X|+Y|-Y|nenhuma, razao (333 = h/333)}: imperfeição geométrica por desaprumo do cálculo; " +
        "acrescentar_caso_sismico {nome, espectro de um destes jeitos: NBR 15421 por agG (ag/g da zona, até 0.15), classeTerreno A a E, categoria de utilização 1 a 3 (1) e sistema da Tabela 6 (ex. portico-aco-usual, portico-concreto-usual, trelica-aco-usual; dele saem R e Cd); ou espectroDe (nome de outro caso sísmico do modelo); ou periodos (s) e aceleracoes (m/s²) que o usuário informar; opcionais fatorX (1), fatorY (1), fatorZ (0), direcoes srss|percent30 (srss), amortecimento (0.05)}: caso de espectro de resposta; a aceleração sai da norma, com escala I/R. Zona, classe, categoria e sistema são do engenheiro: pergunte o que faltar e nunca invente pontos do espectro; " +
        "importar_csv {csv: o texto no formato de reacao_csv, que o usuário deu}: nós, barras, apoios e cargas entram num modelo vazio (sem nós nem casos); não monte nem altere números do CSV; " +
        "acrescentar_placa {contorno [[x,y,z],...] em m, espessura (m), material, malha (0.5 m), elemento laje|parede}: laje ou parede pelo contorno que o usuário deu; a parede fica num plano vertical; " +
        "cor_caso {caso (nome), cor #RRGGBB ou nula para automática}: cor do caso de carga na tela; " +
        "acrescentar_ligacao {ligacao chapa_cisalhamento|cantoneiras|chapa_extremidade, no, apoio (barra que apoia), apoiada (barra apoiada), face mesa|alma|viga, e as peças em m: chapa {espessura, largura, altura, aco}, cantoneiras {abaViga, abaApoio, espessura, comprimento, aco}, parafusos e parafusosApoio {diametro, material (ex. ASTM F3125 A325), linhas, colunas, espacamento, gabarito, borda, extremidade, roscaNoPlano}, solda, soldaMesas e soldaAlma {perna, comprimento, fw em MPa (485)}}: ligação de aço no nó; as duas barras terminam no nó; as medidas são do usuário: pergunte o que faltar e nunca invente; " +
        "tipo_laje {laje (número da placa), sistema macica|nervurada|trelicada|vigota|vigota_protendida|alveolar|steel_deck|protendida, direcao [x,y,z] no plano da laje (tipos de uma direção), duasDirecoes, em m: entreEixo, larguraNervura, alturaTotal, capa (mesa, capa ou concreto sobre a chapa), faixa; enchimento (cubeta ou bloco do catálogo de lajes), produto (treliça, vigota, painel alveolar ou chapa do catálogo), colaborante (steel deck)}: na nervurada com cubeta, entre-eixo e nervura saem do catálogo pela altura da fôrma; no alveolar, peso e inércia do painel. Os nomes e medidas são do usuário; " +
        "agrupar_barras {nome, barras [ids]}: grupo de barras com as propriedades da primeira; mudar uma muda as outras; " +
        "unir_peca {barras [ids], nome (opcional, P1, P2...)}: barras alinhadas em cadeia viram uma peça verificada como um elemento só; " +
        "gerar_ligacoes {soldada (false = parafusada), rigida (false = articulada), nos [ids] (todos se omitido), emendas}: ligações clássicas que faltam, pelo gerador da janela de Ligações, com os valores iniciais dele; " +
        "modelo_ligacao {modelo chapa_cisalhamento|cantoneiras|chapa_extremidade|chapa_extremidade_estendida|viga_soldada|chapas_mesas|tes_mesas|cantoneira_assento|assento_enrijecido|te_assento|te|joelho, ligacao (número, para trocar a existente) ou no, apoio, apoiada e face mesa|alma|viga}: modelo pronto da biblioteca de Ligações com os valores iniciais dele; o que não serve é recusado com a lista dos que servem; " +
        "fundacao {elemento sapata|divisa|associada|bloco, pilares [{no (nó com apoio), ap, bp}], a, b, altura, cobrimento (0.05) em m, fck em MPa, solo (tensão admissível, kPa; sapatas), rotacao (graus do eixo a a partir de +X), deslocamento [x,y] do centro em relação ao primeiro pilar, noAlavanca (divisa), estacas [[x,y],...] do centro do bloco, diametroEstaca (m), cargaEstaca (kN), aco, fundacao (número, para trocar)}: grava a fundação como a janela de Fundações; " +
        "armadura {barra (de concreto), inferior e superior (viga) ou longitudinal (pilar) {quantidade, diametro em m}, estribos {diametro, espacamento em m, ramos}}: armadura adotada; o que faltar fica automático; sem nada, volta toda à automática. As medidas são do usuário: pergunte o que faltar e nunca invente; " +
        "dimensionar_aco {grupos tipo|usuario (tipo)}: troca cada grupo de barras de aço pelo perfil mais leve da família do catálogo que atende, pelo verificador do Reação, com o cálculo refeito até os grupos pararem de mudar (o botão Mais leve por grupo); a diferença traz perfil e massa antes e depois e os grupos que nenhum perfil atende; um passo só de desfazer; " +
        "criterio_madeira {barras (de madeira), carregamento 1 a 5 (permanente, longa, média, curta, instantânea), umidade 1 a 4, colada (MLC)}: critérios da NBR 7190-1 na barra; o que faltar fica como está.")]
    public static ProposalReply Propose(
        McpServer server,
        [Description("O pedido do usuário de onde vêm os valores, mostrado na tela junto da diferença")] string justificativa,
        [Description("Operações, na ordem em que serão aplicadas")] ProposalOperation[] operacoes)
    {
        var client = server.ClientInfo?.Name ?? "assistente";
        var r = Send(new ChannelRequest("propor", client, justificativa, operacoes));
        return new ProposalReply(r.Id!, r.Situacao!, r.Alteracoes ?? [],
            "A proposta está pendente: o usuário aprova ou recusa na tela. Consulte com reacao_situacao_proposta.");
    }

    [McpServerTool(Name = "reacao_situacao_proposta", ReadOnly = true, Idempotent = true)]
    [Description("Situação de uma proposta: Pendente, Aplicada, AplicadaEmParte (com os itens aplicados), Recusada ou Desatualizada (o modelo mudou antes da aprovação).")]
    public static ProposalStatusReply Status([Description("Identificador devolvido por reacao_propor")] string id)
    {
        var r = Send(new ChannelRequest("situacao", Id: id));
        return new ProposalStatusReply(r.Id!, r.Situacao!, r.Aplicadas ?? []);
    }

    [McpServerTool(Name = "reacao_analisar_proposta", ReadOnly = true, Idempotent = true)]
    [Description("Calcula com o solver o modelo como está e como ficaria com as operações, sem alterar nada nem criar proposta, e compara, em cada caso, combinação e envoltória, " +
        "o maior deslocamento, o maior esforço normal, cortante e momento nas barras e a maior reação de apoio. Repita os números como vieram, citando o motor. " +
        "Use antes de reacao_propor para mostrar o efeito ao usuário. As operações têm o mesmo formato de reacao_propor.")]
    public static ProposalAnalysis Analyze(
        [Description("Operações, no formato de reacao_propor")] ProposalOperation[] operacoes,
        [Description(ReadTools.PathHelp)] string? path = null)
    {
        var (document, source) = ReadTools.Open(path);
        Proposal proposal;
        try
        {
            proposal = Proposal.Create(document, "análise", "", operacoes);
        }
        catch (ProposalException e)
        {
            throw new McpException(e.Message);
        }

        var now = AnalysisRunner.Run(document, version: 0);
        var then = AnalysisRunner.Run(proposal.Preview, version: 0);
        var nowScene = SceneModel.Build(document);
        var thenScene = SceneModel.Build(proposal.Preview);
        var current = now.States.ToDictionary(ReadTools.DisplayName, s => Peaks(s, now, nowScene));
        var states = then.States.Select(s =>
        {
            var name = ReadTools.DisplayName(s);
            return new StateComparison(name, s.Kind.ToString(), current.GetValueOrDefault(name), Peaks(s, then, thenScene));
        }).ToList();
        return new ProposalAnalysis(source, then.Engine.Name, then.Engine.Version, proposal.Changes, states, ReadTools.Messages(then));
    }

    /// <summary>
    /// Maiores valores absolutos de um estado, todos do solver: deslocamento pela mesma regra de reacao_resultados;
    /// esforços pela amostragem dos diagramas da tela (seções da malha e mudanças de carga); reação como a resultante
    /// das forças em cada apoio (na envoltória, com o maior valor absoluto de cada componente).
    /// </summary>
    internal static Peaks Peaks(ResultState state, ResultSet result, SceneModel scene)
    {
        if (result.Model is null || (state.State is null && !state.IsEnvelope))
            return new Peaks(0, 0, 0, 0, 0);
        double Max(params DiagramQuantity[] quantities) => quantities
            .SelectMany(q => ResultSampler.Sample(scene, state, q))
            .SelectMany(m => m.Max.Concat(m.Min))
            .Select(Math.Abs).DefaultIfEmpty(0).Max();
        double Reaction(int node)
        {
            if (state.IsEnvelope)
            {
                var (max, min) = state.Envelope!.Reaction(node);
                double A(double a, double b) => Math.Max(Math.Abs(a), Math.Abs(b));
                return Math.Sqrt(Math.Pow(A(max.Fx, min.Fx), 2) + Math.Pow(A(max.Fy, min.Fy), 2) + Math.Pow(A(max.Fz, min.Fz), 2));
            }

            var r = state.State!.Reaction(node);
            return Math.Sqrt(r.Fx * r.Fx + r.Fy * r.Fy + r.Fz * r.Fz);
        }

        return new Peaks(ReadTools.MaxDisplacement(state, result.Model), Max(DiagramQuantity.N), Max(DiagramQuantity.Vy, DiagramQuantity.Vz),
            Max(DiagramQuantity.My, DiagramQuantity.Mz), result.Model.Supports.Select(sup => Reaction(sup.Node.Id)).DefaultIfEmpty(0).Max());
    }

    private static ChannelResponse Send(ChannelRequest request)
    {
        var r = AssistantChannel.SendAsync(request, ReadTools.PipeName).GetAwaiter().GetResult()
            ?? throw new McpException("O aplicativo Reação não está aberto: propostas só valem para o modelo aberto, e a aprovação é na tela.");
        return r.Ok ? r : throw new McpException(r.Erro ?? "O aplicativo recusou o pedido.");
    }
}

/// <summary>Resposta de <c>reacao_propor</c>: identificador, situação e a diferença de cada operação.</summary>
public sealed record ProposalReply(string Id, string Situacao, IReadOnlyList<IReadOnlyList<ProposalChange>> Alteracoes, string Aviso);

/// <summary>Resposta de <c>reacao_situacao_proposta</c>.</summary>
public sealed record ProposalStatusReply(string Id, string Situacao, IReadOnlyList<int> Aplicadas);

/// <summary>Maiores valores de um estado no modelo atual e no proposto; o atual é nulo se o estado não existe hoje.</summary>
public sealed record StateComparison(string Nome, string Tipo, Peaks? Atual, Peaks Proposto);

/// <summary>
/// Maiores valores absolutos de um estado: deslocamento (m), esforço normal e cortante (kN), momento fletor (kN·m) nas
/// barras e reação resultante num apoio (kN). Do solver; a IA só repete.
/// </summary>
public sealed record Peaks(double Deslocamento, double Normal, double Cortante, double Momento, double Reacao);

/// <summary>Resposta de <c>reacao_analisar_proposta</c>: a diferença das operações e a comparação feita pelo solver.</summary>
public sealed record ProposalAnalysis(string Arquivo, string Motor, string Versao, IReadOnlyList<IReadOnlyList<ProposalChange>> Alteracoes,
    IReadOnlyList<StateComparison> Estados, IReadOnlyList<MessageInfo> Mensagens);
