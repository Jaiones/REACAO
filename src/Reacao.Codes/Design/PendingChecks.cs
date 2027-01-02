using Reacao.Core.Model;

namespace Reacao.Codes.Design;

/// <summary>
/// "Atende com pendência": a barra atende no que foi verificado, mas uma parte da verificação que a norma pede não foi
/// feita (sem combinação de serviço, flexão oblíqua de viga, normal alta em viga de concreto, flambagem desligada...). A
/// regra é uma só para a tela, o 3D, o memorial e o assistente; a nota que dá a pendência continua em
/// <see cref="MemberCheckResult.Notes"/>. Uma verificação que não existe de todo é erro (não verificada), não pendência.
/// </summary>
public static class PendingChecks
{
    /// <summary>Códigos das notas que deixam parte da verificação por fazer.</summary>
    public static readonly IReadOnlySet<string> Codes = new HashSet<string>(StringComparer.Ordinal)
    {
        "SEM_SERVICO", // flecha, solo ou estacas sem combinação de serviço
        ActiveDeflection, // flecha ativa no critério de barra de aço, alumínio ou madeira: só o concreto a verifica
        ConnectionPendingNote, // ligação: modo de falha possível que a verificação não cobre (ConnectionCheckResult.Pending)
        "SEM_ELU", // bielas e tirantes sem combinação última
        "FLEXAO_OBLIQUA_VIGA",
        "NORMAL_NA_VIGA", // viga de concreto com normal alta, sem flexo-compressão
        "SEM_MK", // laje mista sem cisalhamento longitudinal
        "MADEIRA_APOIO_MINIMO", // compressão normal às fibras sem o comprimento de apoio
        "MADEIRA_SECAO_MINIMA", // seção abaixo do mínimo de 9.2.1, que só passa com comprovação
        Timber.TimberRoof.Pending, // terça ou caibro sem a força de 1 kN de obra (NBR 7190-1, 10.2.1): fonte sem os casos de carga
        "FLAMBAGEM_DESLIGADA",
        "TRACAO_SEM_FUROS", // área líquida igual à bruta: furos das ligações não conferidos
        "TRACAO_CRITERIO_DIVERGE", // A_n/A_g ou C_t do critério diferente do da ligação do modelo
        "DESLIZAMENTO", // fundação com força horizontal sem o atrito do solo
        "ATERRO_NAO_INFORMADO", // fundação sem a altura do aterro: solo e arrancamento só com o peso do concreto
        "COBRIMENTO_PILAR_SOLO", // pilar enterrado no aterro: 45 mm de cobrimento nesse trecho, não conferido na barra do pilar
        "PILAR_COMPOSTO_NA_FUNDACAO", // pilar em L, T ou U com estaca sob o vazio dele, ou U largo sobre sapata de divisa, associada ou girada
        "TRAVAMENTO_BALDRAME", // bloco de uma estaca ou de estacas em linha: H·h vai à viga baldrame e não está no diagrama dela
        "VIGA_ALAVANCA", // sapata de divisa: a viga alavanca tem os esforços, mas a seção não está na fundação
        "TRAVESSA_REACAO", // sapata corrida de divisa: a fundação interna que segura as travessas não é verificada
        "PILAR_LANCE_MAIOR", // lance de cima que sai do contorno do de baixo: o nó não é verificado
        "CORTANTE_PILAR_CIRCULAR",
        "TORCAO_PILAR_NAO_VERIFICADA",
        Fire, // TRRF no critério e peça fora do alcance dos métodos da NBR 15200 que o programa faz
        CompositeSlabPunching, // laje mista com carga concentrada sem a força para a punção (N.3.1.4)
        CompositeSlabHogging, // laje mista contínua: armadura negativa e fissuração sobre o apoio (N.3.2.1.1)
        "VIGA_MISTA_OMISSOES", // viga mista sem o cisalhamento longitudinal da laje e sem a fissuração
        UnshoredCamber, // viga mista não escorada: atende só com contraflecha (ou escorada)
        DeckPropping, // laje mista: a fôrma sozinha não leva o concreto fresco sem escora
        "ESFORCOS_SEM_2A_ORDEM", // análise linear em estrutura de média ou grande deslocabilidade (4.10.7)
        "FADIGA_PONTE_NAO_VERIFICADA", // barra de caminho de ponte sem as chaves da fadiga (Anexo H)
        "ENRIJECEDOR_NECESSARIO", // forças localizadas (5.7): atende só com o par de enrijecedores indicado
        "FURO_SECAO_REMANESCENTE", // furo na alma de viga de concreto sem a dispensa da 13.2.5.1 e fora do alcance da conta dos banzos
        "FURO_ARMADURA", // abertura na viga de concreto verificada, com barras que não couberam: ficam para armar à mão
        "FURO_FLECHA", // abertura na viga de concreto: a flecha não a conta
        "VIGA_PAREDE_DETALHAMENTO", // viga-parede por bielas e tirantes: falta distribuir o tirante em 0,15·h e trocar o gancho em pé
        "VIGA_PAREDE_APOIO", // viga-parede sem pilar no apoio: tensão no apoio com a espessura como largura
        "VIGA_PAREDE_APOIO_INDIRETO", // trecho curto entre vigas transversais: viga-parede se elas a apoiam
        "VIGA_ESTREITA", // viga com menos de 12 cm de largura (13.2.2)
        "PECA_SOLTA_ESTABILIDADE", // viga pré-moldada esbelta demais para o saque e a montagem sem travamento
        "INSTABILIDADE_LATERAL", // viga sem laje no modelo e larga de menos para o critério aproximado da 15.10
        "MALHA_LAJE_GROSSA", // viga sob laje de triângulos acima de 0,5 m ou cascas à mão acima de 0,25 m: parte da carga desce direto no pilar
        "SAPATA_FACE_SUPERIOR", // base que descola no ELU ou entre as mesas de um pilar em U: tração em cima, sem as posições de cima gravadas
        "TIRANTE_DE_CIMA", // sapata com pilar tracionado, sem as barras de cima gravadas
        "VIGA_ALAVANCA_TRACAO", // viga alavanca com tração embaixo e sem a seção gravada: não verificada
        "FUNDACOES_COTAS", // sapatas vizinhas em cotas diferentes a menos de 60° (NBR 6122, 7.7.4): depende do solo
        "ANCORAGEM_ESPERAS", // fundação baixa para ancorar as barras do pilar: o pilar reprova, e a nota traz a altura que resolve
        "BLOCO_UMA_ESTACA", // estribos horizontais contra o fendilhamento, sem a posição gravada
        "ESPACAMENTO_LIVRE", // detalhamento automático com barras abaixo da folga de 18.3.2.2 (inclusive nas emendas)
        "ARMADURA_SUSPENSAO", // apoio indireto (18.3.6): atende só com os estribos de suspensão, em viga sem detalhamento e em bloco
        "LIGACAO_MESA_ALMA", // viga T ou L (18.3.7): a armadura transversal pedida não é comparada com a da laje
        "MONTAGEM_SEM_SOBRECARGA", // viga com capa sem escora: a sobrecarga de obra não foi informada
        "MONTAGEM_ARMADURA_DE_CIMA", // viga com capa sem escora: barras na face de cima da peça que o detalhamento não desenha
        "SOBRECARGA_SEM_ALTERNANCIA", // viga contínua com sobrecarga alta em todos os vãos ao mesmo tempo (14.6.6.3)
        "VIGA_ROTULADA_NO_EIXO", // pilar com viga rotulada no eixo: o momento da reação excêntrica não está na conta
        "NO_ABRINDO", // canto de cobertura com momento que abre o nó: faltam as barras inclinadas
        "VIGA_PARALELA_VIGOTA", // viga paralela a vigotas biapoiadas: laje fora do retângulo ou sem viga nas pontas das vigotas, em que o cálculo não leva a ela a parte da capa
        "COMPOSTA_PRESILHAS_DIMENSIONAMENTO", // coluna com presilhas: presilhas e ligações não dimensionadas
        "COMPOSTA_FLUXO_CISALHAMENTO", // composta com presilhas ou solda intermitente fletida no eixo de simetria
        "MADEIRA_LIGACAO_ESPACAMENTOS", // ligação por pinos sem espaçamentos e bordas da NBR 7190-1
        "MADEIRA_AREA_LIQUIDA_PENDENTE", // ligação de madeira na ponta sem os dados para a área líquida
        WebOpeningsNote, // barra com furo na alma que a norma da barra ainda não verifica
        LocalForcesUnchecked, // forças localizadas (5.7) fora do que a fachada verifica
        TorsionWarpingUnchecked, // torção de perfil aberto com empenamento (composta) só por Saint-Venant
        ShearCenterLoad, // U ou cartola com carga no vão fora do centro de torção, sem o torque no cálculo
        ColdFormedInteriorCrippling, // enrugamento da alma no apoio interno de terça contínua (NBR 14762, Anexo D)
        "COMPOSTA_SOLDA_SEM_DADOS", // solda intermitente sem trecho ou perna: trecho mínimo não conferido
        PreliminaryBaseNote, // base de apoio pré-dimensionada pelo programa, não gravada no modelo
    };

    /// <summary>Incêndio pedido no critério e não verificado na barra (NBR 15200).</summary>
    public const string Fire = "INCENDIO_NAO_VERIFICADO";

    /// <summary>Forças localizadas na alma e na mesa (5.7) não verificadas na barra.</summary>
    public const string LocalForcesUnchecked = "FORCAS_LOCALIZADAS_NAO_VERIFICADAS";

    /// <summary>Torção de perfil aberto em que o empenamento conta, verificada só por Saint-Venant (5.5.2).</summary>
    public const string TorsionWarpingUnchecked = "TORCAO_SAINT_VENANT";

    /// <summary>Carga no vão de U, U enrijecido ou cartola fora do centro de torção: o empenamento do torque não entra.</summary>
    public const string ShearCenterLoad = "CARGA_FORA_DO_CENTRO_DE_TORCAO";

    /// <summary>Enrugamento da alma no apoio interno de barra formada a frio contínua (NBR 14762, Anexo D).</summary>
    public const string ColdFormedInteriorCrippling = "NBR14762_ENRUGAMENTO_APOIO_INTERNO";

    /// <summary>Laje mista contínua (Anexo N): momento negativo sem a armadura negativa e a fissuração verificadas.</summary>
    public const string CompositeSlabHogging = "LAJE_MISTA_MOMENTO_NEGATIVO";

    /// <summary>Laje mista com carga concentrada cuja punção não pôde ser calculada.</summary>
    public const string CompositeSlabPunching = "LAJE_MISTA_PUNCAO_PENDENTE";

    /// <summary>Flecha ativa pedida no critério de barra em que só a flecha total é verificada (aço, alumínio e madeira).</summary>
    public const string ActiveDeflection = "FLECHA_ATIVA_NAO_VERIFICADA";

    internal static IEnumerable<CriteriaIssue> ActiveDeflectionNote(StructuralModel model, Member m) =>
        (model.EffectiveDesign(m).Deflection?.Active ?? model.DeflectionGroupOf(m.Id)?.Limits.Active) is null ? []
            : [new CriteriaIssue(CriteriaIssueKind.Note, ActiveDeflection, "O critério tem limite de flecha ativa (depois da construção da parede), mas nesta barra só a flecha total é verificada: confira a flecha ativa à parte.")];

    /// <summary>Viga mista não escorada cuja flecha, com a parcela do concreto fresco no perfil sozinho, pede contraflecha.</summary>
    public const string UnshoredCamber = "VIGA_MISTA_CONTRAFLECHA";

    /// <summary>Laje mista cuja fôrma, biapoiada e sem escora, não passa na fase inicial (N.2).</summary>
    public const string DeckPropping = "LAJE_MISTA_ESCORAMENTO";

    /// <summary>Base de pilar sem ligação gravada, verificada com a base que o gerador faria (pré-dimensionamento).</summary>

    public const string PreliminaryBaseNote = "BASE_PRE_DIMENSIONADA";

    /// <summary>Nota da ligação com um modo de falha que a verificação não cobre (o cone dos chumbadores sem a fundação, por exemplo).</summary>
    public const string ConnectionPendingNote = "LIGACAO_PENDENCIA";

    /// <summary>Nota de pendência da barra com furo na alma (formato 47) sem verificação do furo.</summary>
    public const string WebOpeningsNote = "FURO_NA_ALMA_NAO_VERIFICADO";

    /// <summary>Prefixo do código da verificação do furo: a fachada que verifica o furo dá a ela um código com ele.</summary>
    public const string WebOpeningCheckPrefix = "FURO";

    /// <summary>
    /// A barra com furo na alma não sai "atende" em silêncio: sem verificação com código que comece por
    /// <see cref="WebOpeningCheckPrefix"/>, o resultado ganha a nota de pendência. Cada fachada a tira ao verificar o furo.
    /// </summary>
    internal static MemberCheckResult WithWebOpenings(Member member, MemberCheckResult result) =>
        member.WebOpenings.Count == 0 || result.Checks.Any(c => c.Id.StartsWith(WebOpeningCheckPrefix, StringComparison.Ordinal)) || result.Notes.Any(n => n.Id == WebOpeningsNote)
            ? result
            : result with
            {
                Notes = [.. result.Notes, new(CriteriaIssueKind.Note, WebOpeningsNote,
                    $"{member.WebOpenings.Count} furo(s) na alma não verificado(s): as demais verificações valem para a seção cheia.")],
            };

    /// <summary>
    /// Viga de aço sob laje de malha grossa (triângulos acima de 0,5 m, quadriláteros acima de 1 m ou cascas à mão acima de 0,25 m):
    /// a mesma pendência MALHA_LAJE_GROSSA da viga de concreto, porque parte da carga da laje desce direto no pilar e o
    /// momento e a cortante da viga saem abaixo do real (até 43% na cortante com 1 m).
    /// </summary>
    internal static MemberCheckResult WithCoarseSlab(StructuralModel model, Member member, MemberCheckResult result) =>
        member.Material.Kind != MaterialKind.Steel || (model.Plates.Count == 0 && model.Shells.Count == 0)
        || result.Notes.Any(n => n.Id == "MALHA_LAJE_GROSSA")
            ? result
            : Concrete.ConcreteMemberDesigner.CoarseSlabMesh(model, member).ToList() is { Count: > 0 } coarse
                ? result with { Notes = [.. result.Notes, .. coarse] }
                : result;

    public static bool IsPending(CriteriaIssue note) => note.Kind == CriteriaIssueKind.Note && Codes.Contains(note.Id);

    /// <summary>Notas de pendência de um resultado que atende; vazio quando não atende ou não foi verificado.</summary>
    public static IReadOnlyList<CriteriaIssue> Pending(this MemberCheckResult result) =>
        result.Status == CheckStatus.Ok ? result.Notes.Where(IsPending).ToList() : [];
}
