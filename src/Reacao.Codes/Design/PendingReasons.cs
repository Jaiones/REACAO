namespace Reacao.Codes.Design;

/// <summary>
/// O que cada pendência (<see cref="PendingChecks.Codes"/>) pede: se a parte que faltou pode esconder uma peça que não
/// passa (contra a segurança) ou se só falta um dado ou um detalhe, e o que o usuário faz para resolver. Tela, Resumo do
/// projeto e memorial agrupam as pendências por motivo com isto, as contra a segurança primeiro.
/// </summary>
/// <remarks>Código novo em <see cref="PendingChecks.Codes"/> entra aqui também (um teste cobra). Na dúvida, contra a segurança.</remarks>
public static class PendingReasons
{
    /// <summary>Um motivo: pode ser contra a segurança e o que fazer.</summary>
    public sealed record Reason(bool Unsafe, string Action);

    private static Reason U(string action) => new(true, action);
    private static Reason D(string action) => new(false, action);

    private static readonly Dictionary<string, Reason> Known = new(StringComparer.Ordinal)
    {
        ["SEM_SERVICO"] = D("Gere as combinações de serviço (Carregamentos > Combinações) e calcule de novo."),
        [PendingChecks.ConnectionPendingNote] = U("Lance a fundação do apoio no modelo, para o cone dos chumbadores ser verificado, ou confira à mão."),
        ["SEM_ELU"] = U("Gere as combinações últimas e calcule de novo."),
        ["FLEXAO_OBLIQUA_VIGA"] = U("Confira a viga à flexão oblíqua à mão ou troque a seção; o programa só verificou a flexão no eixo principal."),
        ["NORMAL_NA_VIGA"] = U("Verifique a peça como pilar (flexo-compressão) ou reveja o modelo: a normal na viga é alta."),
        ["SEM_MK"] = U("Informe m e k do fabricante da fôrma para verificar o cisalhamento longitudinal da laje mista."),
        ["MADEIRA_APOIO_MINIMO"] = D("Informe o comprimento de apoio da peça de madeira."),
        ["MADEIRA_SECAO_MINIMA"] = D("Aumente a seção da peça de madeira até o mínimo da norma."),
        [Timber.TimberRoof.Pending] = D("Calcule de novo com os casos de carga para verificar a força de 1 kN de obra."),
        ["FLAMBAGEM_DESLIGADA"] = U("Ligue a flambagem no critério da barra, ou justifique o travamento."),
        ["TRACAO_SEM_FUROS"] = U("Informe A_n/A_g ou grave a ligação, para a tração descontar os furos."),
        ["TRACAO_CRITERIO_DIVERGE"] = U("Acerte A_n/A_g e C_t do critério com a ligação gravada no modelo."),
        ["DESLIZAMENTO"] = U("Informe o atrito da base com o solo na fundação."),
        ["ATERRO_NAO_INFORMADO"] = D("Informe a altura do aterro sobre a fundação."),
        ["COBRIMENTO_PILAR_SOLO"] = D("Confira o cobrimento de 45 mm do trecho do pilar enterrado no detalhamento."),
        ["PILAR_COMPOSTO_NA_FUNDACAO"] = U("Confira à mão a fundação entre as lâminas do pilar: a estaca sob o vazio ou a tração em cima entre as mesas do U."),
        ["TRAVAMENTO_BALDRAME"] = U("Some à viga baldrame o momento que o bloco passa a ela, escrito na nota da fundação."),
        ["VIGA_ALAVANCA"] = D("Grave a seção e as barras da viga alavanca na fundação de divisa (janela de Fundações)."),
        ["TRAVESSA_REACAO"] = U("Informe na aba Sapata corrida a fundação interna das travessas, ou confira à mão a fundação interna em que as travessas da sapata corrida se apoiam: a carga permanente dela tem que segurar a força para cima."),
        ["CORTANTE_PILAR_CIRCULAR"] = U("Confira a cortante do pilar circular à mão."),
        ["TORCAO_PILAR_NAO_VERIFICADA"] = U("Confira a torção do pilar à mão."),
        [PendingChecks.Fire] = U("Verifique a peça em situação de incêndio por outro método da NBR 15200, ou mude a seção para entrar nos limites do método."),
        [PendingChecks.CompositeSlabPunching] = U("Confira à mão a punção da carga concentrada na laje mista."),
        [PendingChecks.CompositeSlabHogging] = U("Detalhe a armadura negativa da laje mista contínua e confira a fissuração."),
        ["VIGA_MISTA_OMISSOES"] = U("Informe no critério a armadura da laje que cruza a viga mista (a ficha diz quanto precisa) e confira a fissuração à mão."),
        ["ESFORCOS_SEM_2A_ORDEM"] = U("Calcule com P-Delta (2ª ordem): a estrutura é de média ou grande deslocabilidade."),
        ["FADIGA_PONTE_NAO_VERIFICADA"] = U("Informe as chaves de fadiga da ponte rolante (Anexo H) no critério."),
        ["ENRIJECEDOR_NECESSARIO"] = D("Detalhe o par de enrijecedores indicado sob a carga."),
        ["FURO_SECAO_REMANESCENTE"] = U("Confira o furo na alma da viga de concreto (13.2.5.1) ou mude a posição."),
        ["FURO_FLECHA"] = D("Confira a flecha da viga com a abertura e, onde a nota pedir, detalhe as barras inclinadas dos cantos."),
        ["FURO_ARMADURA"] = D("Detalhe à mão as barras dos banzos, os estribos ao lado e as barras inclinadas da abertura da viga, com as áreas da nota."),
        [PendingChecks.ActiveDeflection] = U("Confira à mão a flecha depois da construção da parede ou tire o limite de flecha ativa do critério."),
        [PendingChecks.LocalForcesUnchecked] = U("Confira à mão a alma e a mesa sob a carga concentrada (NBR 8800 5.7) ou ponha enrijecedor."),
        [PendingChecks.TorsionWarpingUnchecked] = U("Confira a torção com empenamento à mão ou troque por perfil fechado."),
        [PendingChecks.ShearCenterLoad] = U("Trave a barra contra o giro e marque nos critérios, ou lance o torque da carga vezes a excentricidade."),
        [PendingChecks.ColdFormedInteriorCrippling] = U("Confira o enrugamento da alma no apoio interno da terça com a interação do momento (NBR 14762, Anexo D)."),
        ["VIGA_ESTREITA"] = U("Alargue a viga para 12 cm ou justifique a largura menor (NBR 6118 13.2.2)."),
        ["PECA_SOLTA_ESTABILIDADE"] = U("Confira as alças de içamento e o travamento da viga pré-moldada até a laje prender, ou aumente a largura (NBR 9062 6.1.6)."),
        ["INSTABILIDADE_LATERAL"] = U("Lance a laje que trava a viga ou confira a instabilidade lateral à mão (NBR 6118 15.10)."),
        [PendingChecks.UnshoredCamber] = D("Indique a contraflecha da viga mista não escorada no detalhamento."),
        [PendingChecks.DeckPropping] = D("Indique o escoramento da fôrma da laje mista na obra."),
        ["COMPOSTA_SOLDA_SEM_DADOS"] = D("Informe o trecho e a perna da solda intermitente da peça composta."),
        ["VIGA_PAREDE_DETALHAMENTO"] = D("Distribua o tirante da viga-parede em 0,15·h e ancore-o com laços horizontais."),
        ["VIGA_PAREDE_APOIO"] = U("Lance o pilar no apoio da viga-parede ou confira a tensão no apoio à mão."),
        ["VIGA_PAREDE_APOIO_INDIRETO"] = D("Confira se as vigas transversais apoiam esta viga; se apoiam, lance pilar ou trate a viga como viga-parede (22.4)."),
        ["MALHA_LAJE_GROSSA"] = U("Refine a malha da laje (0,5 m ou menos; cascas à mão, 0,25 m) e calcule de novo."),
        ["SAPATA_FACE_SUPERIOR"] = U("Sugira ou digite as posições de cima no Detalhamento da sapata e grave (ou aumente a base até ela não tracionar em cima)."),
        ["VIGA_ALAVANCA_TRACAO"] = U("Informe a largura e a altura da viga alavanca, sugira as barras e grave."),
        ["TIRANTE_DE_CIMA"] = U("Arme a face de cima da sapata com a As indicada, junto ao pilar tracionado."),
        ["FUNDACOES_COTAS"] = U("Confira o tipo de solo: afaste as sapatas ou iguale as cotas das bases."),
        ["ANCORAGEM_ESPERAS"] = U("Aumente a altura da fundação para a indicada, ou use no pilar barras mais finas ou em maior número."),
        ["BLOCO_UMA_ESTACA"] = U("Sugira ou digite a posição \"estribo horizontal\" no Detalhamento da fundação e grave."),
        ["PILAR_LANCE_MAIOR"] = D("Aumente o lance de baixo até cobrir o de cima, ou confira à mão a passagem da carga e a ancoragem das barras no nó."),
        ["ESPACAMENTO_LIVRE"] = D("Ajuste as barras do trecho (bitola, número de camadas ou posição da emenda) até a folga mínima de 18.3.2.2."),
        ["ARMADURA_SUSPENSAO"] = D("Detalhe os estribos de suspensão do apoio indireto."),
        ["LIGACAO_MESA_ALMA"] = D("Confira se as barras da laje que cruzam a viga cobrem a armadura transversal pedida na mesa; se não, acrescente."),
        ["MONTAGEM_SEM_SOBRECARGA"] = U("Informe a sobrecarga de obra da viga com capa na aba Norma do tipo de barra (0 se não houver), ou marque a viga como escorada."),
        ["MONTAGEM_ARMADURA_DE_CIMA"] = U("Acrescente na face de cima da peça pré-moldada as barras indicadas, aumente a altura dela ou escore a viga."),
        ["SOBRECARGA_SEM_ALTERNANCIA"] = U("Gere as combinações de novo: os casos da sobrecarga alternada saem com elas. Se o aviso continuar, lance a laje dividida por vão, com viga ou parede entre as partes."),
        ["VIGA_ROTULADA_NO_EIXO"] = U("Leve a rótula da viga até o ponto de apoio pela excentricidade da ponta da barra, considerada no cálculo, ou digite o momento no nó, e calcule de novo."),
        ["NO_ABRINDO"] = D("Confira o canto de cobertura que abre: as barras inclinadas da nota, ancoradas na viga e no pilar, e a barra de baixo da viga fechada em laço dentro do nó."),
        ["VIGA_PARALELA_VIGOTA"] = D("Some à viga, como carga em linha, a faixa de laje indicada na nota, ou confira que ela tem folga para isso."),
        ["COMPOSTA_PRESILHAS_DIMENSIONAMENTO"] = U("Complete a solda das presilhas e confira à mão."),
        ["COMPOSTA_FLUXO_CISALHAMENTO"] = U("Confira o fluxo de cisalhamento nas presilhas ou na solda intermitente."),
        ["MADEIRA_LIGACAO_ESPACAMENTOS"] = D("Informe espaçamentos e bordas dos pinos da ligação de madeira."),
        ["MADEIRA_AREA_LIQUIDA_PENDENTE"] = D("Informe os dados da ligação na ponta para a área líquida da madeira."),
        [PendingChecks.WebOpeningsNote] = U("Confira os furos na alma à mão; as verificações valem para a seção cheia."),
        [PendingChecks.PreliminaryBaseNote] = D("Grave as ligações (Gerar ligações) para a base fazer parte do projeto."),
    };

    /// <summary>O motivo do código; código sem registro conta como contra a segurança.</summary>
    public static Reason Of(string code) =>
        Known.TryGetValue(code, out var r) ? r : U("Leia a nota e complete a verificação à mão.");

    /// <summary>Se o código tem registro (para o teste que cobra os códigos novos).</summary>
    public static bool IsKnown(string code) => Known.ContainsKey(code);
}
