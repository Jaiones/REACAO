using Reacao.Codes.Design;
using Reacao.Core.Model;

namespace Reacao.Codes.Concrete;

/// <summary>Chaves dos campos de critério próprios do concreto. Guardá-los no arquivo é da frente Formato.</summary>
public static class ConcreteCriteriaKeys
{
    /// <summary>Classe de agressividade ambiental, de 1 (I) a 4 (IV); ver <see cref="ExposureClass"/>.</summary>
    public const string Exposure = "concrete.exposure";

    /// <summary>Cobrimento nominal em m; vazio = Tabela 7.2 pelo tipo de barra e pela agressividade.</summary>
    public const string Cover = "concrete.cover";

    /// <summary>Controle rigoroso de execução (Δc = 5 mm).</summary>
    public const string RigorousControl = "concrete.rigorousControl";

    /// <summary>Umidade média ambiente em %, para a fluência dos pilares esbeltos (Tabela 8.1).</summary>
    public const string Humidity = "concrete.humidity";

    /// <summary>Idade do concreto ao receber a carga, em dias, para a fluência (Tabela 8.1).</summary>
    public const string LoadingAge = "concrete.loadingAge";

    /// <summary>Diâmetro máximo do agregado em m (detalhamento: espaçamento livre das barras).</summary>
    public const string Aggregate = "concrete.aggregate";

    /// <summary>Comprimento comercial da barra em m, de 6 a 15: a negativa única de dois vãos não passa dele; ausente = 12.</summary>
    public const string StockLength = "concrete.stockLength";

    /// <summary>Múltiplo do comprimento das barras das vigas em m, até 0,5: a ponta livre se estende até ele; ausente = medida exata.</summary>
    public const string BarLengthStep = "concrete.beam.barLengthStep";

    /// <summary>Barras das vigas cujos comprimentos diferem até isto, em m, saem iguais, na medida da maior, de 0 a 1; ausente = 0,40.</summary>
    public const string EqualBars = "concrete.beam.equalBars";

    /// <summary>
    /// Folga em m entre as pontas dos negativos dos dois apoios de um vão até a qual uma barra só corre o vão, de 0,1 a 10; dela em
    /// diante sai uma por apoio. Ausente = 4,50.
    /// </summary>
    public const string SplitNegatives = "concrete.beam.splitNegatives";

    /// <summary>
    /// Relação entre as áreas de duas bitolas até a qual os pares de cima de vãos vizinhos viram um só, na bitola maior, de 1 a 6; ausente = 3
    /// (φ 8 com φ 12,5: 2,4). 1 = só bitolas iguais.
    /// </summary>
    public const string GroupAreaRatio = "concrete.beam.groupAreaRatio";

    /// <summary>
    /// Aço a mais, em fração, que a viga contínua aceita para um vão sair com a mesma bitola do vizinho, face a face, de 0 a 0,5; 0 = cada vão com a
    /// bitola de menor área. Ausente = 0,10.
    /// </summary>
    public const string SameDiameter = "concrete.beam.sameDiameter";

    /// <summary>Menor φ da face em que a viga pede armadura de compressão, em m, de 0,008 a 0,025; ausente = qualquer uma da biblioteca.</summary>
    public const string CompressionDiameter = "concrete.beam.compressionDiameter";

    /// <summary>"true" = todas as barras de baixo da viga vão de apoio a apoio, sem corte pelo diagrama (18.3.2.3).</summary>
    public const string FullBottomBars = "concrete.beam.fullBottomBars";

    /// <summary>Alcance mínimo do negativo entre duas lajes, em fração do maior lx, de 0,1 a 0,5; ausente = 0,25.</summary>
    public const string SlabNegativeReach = "concrete.slab.negativeReach";

    /// <summary>Alcance mínimo do negativo na borda sem continuidade, em fração de lx, de 0,1 a 0,5; ausente = 0,20.</summary>
    public const string SlabEdgeReach = "concrete.slab.edgeReach";

    /// <summary>"true" = as barras de baixo da laje maciça levam gancho em todo apoio de borda; ausente = só onde a reta não ancora.</summary>
    public const string SlabBottomHooks = "concrete.slab.bottomHooks";

    /// <summary>"false" = os negativos da laje param retos dentro dela (na borda apoiada e na livre dobram sempre); ausente = com perna.</summary>
    public const string SlabTopLegs = "concrete.slab.topLegs";

    /// <summary>Diâmetro do estribo em m (detalhamento).</summary>
    public const string StirrupDiameter = "concrete.stirrupDiameter";

    /// <summary>Bitolas longitudinais da biblioteca, em mm separadas por ponto e vírgula (por exemplo "10;12.5;16;20").</summary>
    public const string BarDiameters = "concrete.barDiameters";

    /// <summary>
    /// Cobrimento nominal das lajes em m; 0 = Tabela 7.2. Ausente = o de <see cref="Cover"/> (arquivos anteriores à
    /// separação por tipo de peça). As lajes não têm critério próprio: a chave vai em todos os critérios de concreto.
    /// </summary>
    public const string SlabCover = "concrete.slab.cover";

    /// <summary>
    /// Cobrimento das lajes por pavimento, "cota:cobrimento" em m separados por ";" ("3:0.03;6:0.025"), no lugar de
    /// <see cref="SlabCover"/> nas lajes com a cota média até 5 cm da escrita. Gravada pela tela de pavimentos.
    /// </summary>
    public const string SlabLevelCovers = "concrete.slab.levelCovers";

    /// <summary>Bitolas das lajes, no formato de <see cref="BarDiameters"/>; ausente = a série de lajes (φ5 a φ16).</summary>
    public const string SlabBarDiameters = "concrete.slab.barDiameters";

    /// <summary>Múltiplo do espaçamento dos estribos em m; ausente = 1 cm.</summary>
    public const string StirrupSpacingStep = "concrete.stirrup.spacingStep";

    /// <summary>Menor espaçamento dos estribos em m: abaixo dele a viga sobe a bitola do estribo; ausente = 5 cm.</summary>
    public const string StirrupMinSpacing = "concrete.stirrup.minSpacing";

    /// <summary>
    /// Largura da viga em m, de 0,15 a 2, até a qual bastam 2 ramos de estribo: as mais largas saem com 4 ou mais. Ausente = só
    /// o que o espaçamento transversal da norma pede (18.3.3.2).
    /// </summary>
    public const string StirrupTwoLegWidth = "concrete.stirrup.twoLegWidth";

    /// <summary>"true" = estribos da viga com um espaçamento só no vão, o das pontas; ausente = mais afastados no meio, onde o cortante deixa.</summary>
    public const string StirrupSingleBand = "concrete.stirrup.singleBand";

    /// <summary>Menor comprimento da faixa de estribos junto ao apoio e do meio do vão em m, de 0 a 5; ausente = só onde o cortante pede.</summary>
    public const string StirrupMinBand = "concrete.stirrup.minBand";

    /// <summary>
    /// Espaçamento dos estribos da viga, em fração de h, abaixo do qual o φ do estribo sobe, de 0,1 a 0,6; ausente = o menor φ que respeita
    /// <see cref="StirrupMinSpacing"/>.
    /// </summary>
    public const string StirrupHeightRatio = "concrete.stirrup.heightRatio";

    /// <summary>Altura da viga a partir da qual entra a armadura de pele, em m, de 0,3 a 0,6; ausente = acima de 0,6 (NBR 6118:2023, 17.3.5.2.3).</summary>
    public const string SkinHeight = "concrete.beam.skinHeight";

    /// <summary>φ das barras de pele em m, de 0,005 a 0,0125; ausente = 0,008. Com torção, o cálculo escolhe o φ que ancora.</summary>
    public const string SkinDiameter = "concrete.beam.skinDiameter";

    /// <summary>φ dos dois porta-estribos da viga sem momento negativo em m, de 0,005 a 0,016; ausente = 0,008.</summary>
    public const string HangerDiameter = "concrete.beam.hangerDiameter";

    /// <summary>Folga livre para o vibrador entre as barras de cima da viga em m, de 0,03 a 0,15; ausente = só o espaçamento de 18.3.2.2.</summary>
    public const string VibratorGap = "concrete.beam.vibratorGap";

    /// <summary>Limite de abertura de fissura em mm, de 0,05 a 0,4; vale o menor entre ele e o da Tabela 13.4; ausente = o da tabela.</summary>
    public const string CrackLimit = "concrete.crackLimit";

    /// <summary>"true" = barras automáticas da viga em menor número, mais grossas; ausente = a menor área de aço. As camadas do critério vêm antes.</summary>
    public const string BeamFewestBars = "concrete.beam.fewestBars";

    /// <summary>"true": o pilar automático sai com a menor área de aço que atende; ausente = o menor número de barras até 10 % acima dela.</summary>
    public const string ColumnLeastSteel = "concrete.column.leastSteel";

    /// <summary>Menor número de barras do pilar automático, par de 4 a 40 (o circular leva ao menos 6, 18.4.2.2); ausente = 4, ou 6 com o TRRF definido.</summary>
    public const string ColumnMinBars = "concrete.column.minBars";

    /// <summary>"true": as barras de fora dos cantos vão só nas duas faces maiores do pilar retangular; ausente = divididas pelos lados.</summary>
    public const string ColumnLongFaces = "concrete.column.longFaces";

    /// <summary>"true": a emenda comprimida do pilar diminui com a sobra de aço (NBR 6118:2023, 9.5.2.3); ausente = inteira, com ℓb.</summary>
    public const string ColumnReducedLap = "concrete.column.reducedLap";

    /// <summary>Maior espaçamento dos estribos em m; ausente = o da norma (18.3.3.2 e 18.4.3).</summary>
    public const string StirrupMaxSpacing = "concrete.stirrup.maxSpacing";

    /// <summary>Múltiplo do espaçamento das barras das lajes em m; ausente = 1 cm.</summary>
    public const string SlabSpacingStep = "concrete.slab.spacingStep";

    /// <summary>Menor espaçamento das barras das lajes em m; ausente = 10 cm.</summary>
    public const string SlabMinSpacing = "concrete.slab.minSpacing";

    /// <summary>Maior espaçamento das barras das lajes em m; ausente = o da norma (20.1).</summary>
    public const string SlabMaxSpacing = "concrete.slab.maxSpacing";

    /// <summary>Idade média da carga de longa duração, em meses (t0 de 17.3.2.1.2), na flecha de vigas e lajes; ausente = <see cref="LoadingAge"/>.</summary>
    public const string LongTermLoadingMonths = "concrete.longTermLoadingMonths";

    /// <summary>Denominador do limite da flecha total das lajes (Tabela 13.3); ausente = 250.</summary>
    public const string SlabDeflection = "concrete.slab.deflection";

    /// <summary>Denominador do limite da flecha das lajes depois da parede (Tabela 13.3); ausente = não verifica.</summary>
    public const string SlabWallDeflection = "concrete.slab.wallDeflection";

    /// <summary>"true" = a seção mais fissurada dá a rigidez da laje inteira na flecha; ausente = trecho a trecho.</summary>
    public const string SlabCriticalSection = "concrete.slab.criticalSection";

    /// <summary>
    /// Fração do momento de fissuração Mr na flecha das lajes, de 0,4 a 1: a laje fissura antes por retração impedida e pelas
    /// cargas de obra (o ACI 318-19, 24.2.3.5, usa 2/3). Vazio = 1, a conta da NBR 6118:2023, 17.3.1.
    /// </summary>
    public const string SlabCrackingMoment = "concrete.slab.crackingMoment";

    /// <summary>αf da flecha diferida de vigas e lajes, de 0 a 5; ausente = 17.3.2.1.2 pela idade da carga.</summary>
    public const string FixedCreep = "concrete.fixedCreep";

    /// <summary>Inclinação da biela das vigas, de 30 a 45 graus: cortante e torção pelo modelo II (17.4.2.3); ausente = modelo I.</summary>
    public const string StrutAngle = "concrete.strutAngle";

    /// <summary>Altura da parte pré-moldada da viga que recebe capa no local, em m, de 0,10 a 3; ausente = concretada de uma vez.</summary>
    public const string PrecastHeight = "concrete.beam.precastHeight";

    /// <summary>"true" = a viga pré-moldada fica escorada até a capa endurecer; ausente = leva sozinha o peso próprio e a obra.</summary>
    public const string PrecastShored = "concrete.beam.precastShored";

    /// <summary>Sobrecarga de obra na viga pré-moldada sem escora, em kN/m, de 0 a 200; ausente = não somada, com pendência.</summary>
    public const string ConstructionLoad = "concrete.beam.constructionLoad";

    /// <summary>Largura do contato entre a viga pré-moldada e a capa, em m, de 0,05 a 3; ausente = a largura da alma.</summary>
    public const string InterfaceWidth = "concrete.beam.interfaceWidth";

    /// <summary>Das pontas da peça pré-moldada às alças de içamento, em m, de 0 a 20; ausente = a distância que menos exige da peça.</summary>
    public const string LiftDistance = "concrete.precast.liftDistance";

    /// <summary>f_ck da peça pré-moldada no saque, em MPa, de 15 a 90; ausente = 15.</summary>
    public const string EarlyFck = "concrete.precast.earlyFck";

    /// <summary>Ângulo do cabo de içamento com a peça pré-moldada, em graus, de 45 a 90; ausente = 45.</summary>
    public const string SlingAngle = "concrete.precast.slingAngle";

    /// <summary>Altura do consolo do pilar que recebe a ponta rotulada da viga, em m, de 0,15 a 2; ausente = sem consolo.</summary>
    public const string CorbelHeight = "concrete.beam.corbelHeight";

    /// <summary>Da face do pilar ao eixo do aparelho de apoio no consolo, em m, de 0,05 a 1; ausente = 0,10.</summary>
    public const string CorbelDistance = "concrete.beam.corbelDistance";

    /// <summary>Comprimento do aparelho de apoio na direção da viga, em m, de 0,05 a 0,5; ausente = 0,10.</summary>
    public const string CorbelBearing = "concrete.beam.corbelBearing";

    /// <summary>Tipo de apoio sobre o consolo, de 1 a 6, na ordem de <see cref="Corbels.CorbelSupport"/>; ausente = 3, elastômero.</summary>
    public const string CorbelSupport = "concrete.beam.corbelSupport";

    /// <summary>δ do momento negativo das vigas nos pilares internos, de 0,75 a 1 (14.6.4.3); ausente = 1, sem redistribuição.</summary>
    public const string Redistribution = "concrete.redistribution";

    /// <summary>"true" = a flecha total das vigas desconta a contraflecha necessária, até ℓ/350 (Tabela 13.3).</summary>
    public const string Camber = "concrete.camber";

    /// <summary>
    /// "true" = a flecha das vigas sai da grelha inteira recalculada com a rigidez fissurada de cada viga (Branson, 17.3.2.1.1),
    /// até convergir, em vez de corrigir a flecha elástica viga a viga; ausente = viga a viga.
    /// </summary>
    public const string CrackedGrid = "concrete.crackedGrid";

    /// <summary>"true" = a flecha total das lajes desconta a contraflecha necessária, até ℓ/350 (Tabela 13.3).</summary>
    public const string SlabCamber = "concrete.slab.camber";

    /// <summary>Camadas preferidas das barras das vigas, de 1 a 4; ausente = 2.</summary>
    public const string MaxLayers = "concrete.maxLayers";

    /// <summary>Taxa máxima de armadura do projeto, em % de Ac, de 0,5 a 4; ausente = só o limite da norma.</summary>
    public const string MaxSteelRatio = "concrete.maxSteelRatio";

    /// <summary>
    /// Acréscimo da tensão admissível do solo nas combinações de serviço com o vento como ação variável principal, em
    /// porcentagem (0 a 30): NBR 6122:2019, 6.3.2. Ausente ou 0 = sem acréscimo. Quem fez o laudo diz se cabe.
    /// </summary>
    public const string WindSoilIncrease = "concrete.windSoilIncrease";

    /// <summary>"true" = biela junto à estaca do bloco com a área alargada a 45° até a armadura; ausente = a da cabeça da estaca.</summary>
    public const string PileStrutSpread = "concrete.pileStrutSpread";

    /// <summary>Menor ângulo da biela do bloco em graus, de 30 a 55; ausente = o da norma (22.3.1).</summary>
    public const string PileCapMinAngle = "concrete.pileCap.minAngle";

    /// <summary>Maior ângulo da biela do bloco em graus, de 45 a 63,4; ausente = o da norma (22.3.1).</summary>
    public const string PileCapMaxAngle = "concrete.pileCap.maxAngle";

    /// <summary>Menor distância entre eixos de estacas em diâmetros, de 2 a 6; ausente = sem conferir.</summary>
    public const string PileCapMinSpacing = "concrete.pileCap.minSpacing";

    /// <summary>Carga admissível da estaca à tração sobre a de compressão, de 0 a 1; ausente = sem tração em serviço.</summary>
    public const string PileCapUplift = "concrete.pileCap.uplift";

    /// <summary>Da face da estaca à do bloco em m, de 0,10 a 0,50; ausente = 0,15.</summary>
    public const string PileCapEdge = "concrete.pileCap.edge";

    /// <summary>Bitola da armadura lateral do bloco com estacas em linha em m; ausente = 8 mm.</summary>
    public const string PileCapSideDiameter = "concrete.pileCap.sideDiameter";

    /// <summary>Espaçamento da armadura lateral do bloco com estacas em linha em m, de 0,08 a 0,20; ausente = 0,20.</summary>
    public const string PileCapSideSpacing = "concrete.pileCap.sideSpacing";

    /// <summary>Bitola da armadura superior do bloco com estacas em linha em m; ausente = 10 mm.</summary>
    public const string PileCapTopDiameter = "concrete.pileCap.topDiameter";

    /// <summary>Área da armadura superior do bloco com estacas em linha sobre a do tirante, de 0,1 a 1; ausente = 0,2.</summary>
    public const string PileCapTopRatio = "concrete.pileCap.topRatio";

    /// <summary>s0/d da armadura de punção, de 0,25 a 0,5 (NBR 6118, 20.4); ausente = 0,5.</summary>
    public const string PunchingFirst = "concrete.punching.first";

    /// <summary>sr/d da armadura de punção, de 0,3 a 0,75 (19.5.3.3 e 20.4); ausente = 0,75.</summary>
    public const string PunchingSpacing = "concrete.punching.spacing";

    /// <summary>Bitola do conector de punção em m; ausente = 10 mm.</summary>
    public const string PunchingDiameter = "concrete.punching.diameter";

    /// <summary>"true" = a estabilidade global depende da laje: armadura de punção para 50 % de FSd (19.5.3.5).</summary>
    public const string PunchingGlobal = "concrete.punching.global";

    /// <summary>Menor lado da sapata isolada no dimensionamento em m, de 0,6 (NBR 6122:2019, 7.7.1) a 3; ausente = 0,6.</summary>
    public const string FootingMinSide = "concrete.footing.minSide";

    /// <summary>Menor altura da sapata isolada no dimensionamento em m, de 0,2 a 2; ausente = a que o cálculo pede.</summary>
    public const string FootingMinHeight = "concrete.footing.minHeight";

    /// <summary>Múltiplo dos lados da sapata isolada no dimensionamento em m, até 0,5; ausente = passos de 5 cm a partir do pilar.</summary>
    public const string FootingSideStep = "concrete.footing.sideStep";

    /// <summary>Diferença de medida em m, até 0,5, em que "Otimizar as sapatas" iguala as isoladas pela maior; ausente = não iguala.</summary>
    public const string FootingEqualSizes = "concrete.footing.equalSizes";

    /// <summary>Bitolas das fundações, no formato de <see cref="BarDiameters"/>; ausente = a série de φ8 a φ25.</summary>
    public const string FootingBarDiameters = "concrete.footing.barDiameters";

    /// <summary>
    /// Tempo requerido de resistência ao fogo (TRRF), em minutos: 30, 60, 90, 120 ou 180. Vigas, pilares e lajes são verificados
    /// pela NBR 15200; ausente = sem verificação de incêndio.
    /// </summary>
    public const string FireMinutes = "concrete.fireMinutes";

    /// <summary>
    /// Frequência crítica do uso do piso, em Hz (NBR 6118, Tabela 23.1). A frequência natural de cada laje, com as vigas, tem de
    /// passar de 1,2 vez ela (23.3); ausente = sem verificação de vibração.
    /// </summary>
    public const string FloorFrequency = "concrete.floorFrequency";
}

/// <summary>
/// Campos do critério de concreto armado (NBR 6118:2023) por tipo de barra, no mesmo contrato do
/// <see cref="CriteriaFields"/> de aço (roteiro 4.2b; etapa C1, parte 2). Pilar e viga têm campos próprios; os outros
/// tipos ficam com o conjunto genérico.
/// </summary>
public static class ConcreteCriteriaFields
{
    private const string Code = "ABNT NBR 6118";
    private const string Edition = "2023";

    /// <summary>Campos do critério para o tipo de barra, na ordem da tela.</summary>
    public static IReadOnlyList<CriteriaField> For(MemberRole role)
    {
        var exposure = new CriteriaField(
            ConcreteCriteriaKeys.Exposure,
            new("Classe de agressividade (1 a 4)", "Exposure class (1 to 4)", null),
            CriteriaFieldKind.Number,
            string.Empty,
            2.0,
            new("Classe de agressividade ambiental: 1 rural ou submersa, 2 urbana, 3 marinha ou industrial, 4 industrial agressiva ou respingos de maré. Define a classe mínima do concreto e o cobrimento.",
                "Environmental exposure class: 1 rural or submerged, 2 urban, 3 marine or industrial, 4 aggressive industrial or tidal splash. Sets the minimum concrete class and the cover.",
                new(Code, Edition, "6.4.2", "Tabela 6.1")));
        var cover = new CriteriaField(
            ConcreteCriteriaKeys.Cover,
            new("Cobrimento nominal", "Nominal cover", null),
            CriteriaFieldKind.Number,
            "m",
            null,
            new("Vazio: o da Tabela 7.2 para o tipo de barra e a agressividade, nunca menor que o diâmetro da barra.",
                "Empty: Table 7.2 value for the member type and exposure, never less than the bar diameter.",
                new(Code, Edition, "7.4.7.2", "Tabela 7.2")));
        var rigorous = new CriteriaField(
            ConcreteCriteriaKeys.RigorousControl,
            new("Controle rigoroso de execução", "Strict execution control", null),
            CriteriaFieldKind.Boolean,
            string.Empty,
            false,
            new("Só para estruturas projetadas pela ABNT NBR 9062 (pré-moldadas), com controle rigoroso das medidas explicitado nos desenhos: a tolerância Δc cai de 10 mm para 5 mm.",
                "Only for structures designed to ABNT NBR 9062 (precast), with strict dimensional control stated on the drawings: the tolerance Δc drops from 10 mm to 5 mm.",
                new(Code, Edition, "7.4.7.4")));
        CriteriaField Length(string key, string axis) => new(
            key,
            new($"Comprimento equivalente em {axis}: fator sobre L", $"Effective length about {axis}: factor on L", null),
            CriteriaFieldKind.Number,
            string.Empty,
            1.0,
            new($"Fator sobre o comprimento da barra para o comprimento equivalente ℓe em {axis}, usado na esbeltez e nos efeitos locais de 2ª ordem.",
                $"Factor on the member length giving the effective length ℓe about {axis}, used for slenderness and local second-order effects.",
                new(Code, Edition, "15.6")));
        CriteriaField Deflection(string key, double? ratio, bool active) => new(
            key,
            active ? new("Flecha após a construção da parede: L/", "Deflection after the wall is built: L/", null)
                   : new("Flecha total: L/", "Total deflection: L/", null),
            CriteriaFieldKind.Number,
            string.Empty,
            ratio,
            new(active
                    ? "Denominador do limite da parcela que ocorre depois da construção da parede ou divisória. Vazio: não verifica."
                    : "Denominador do limite de aceitabilidade sensorial (visual) da flecha total. Vazio: não verifica.",
                active
                    ? "Denominator of the limit for the deflection after the wall or partition is built. Empty: not checked."
                    : "Denominator of the visual acceptability limit for the total deflection. Empty: not checked.",
                new(Code, Edition, "13.3", "Tabela 13.3")));
        var humidity = new CriteriaField(
            ConcreteCriteriaKeys.Humidity,
            new("Umidade média ambiente", "Mean ambient humidity", null),
            CriteriaFieldKind.Number,
            "%",
            70.0,
            new("Entra no coeficiente de fluência dos pilares com λ > 90. Padrão 70 %, ao ar livre em geral (Tabela A.1).",
                "Used in the creep coefficient of columns with λ > 90. Default 70 %, outdoors in general (Table A.1).",
                new(Code, Edition, "8.2.11 e 15.8.4", "Tabela 8.1")));
        var loadingAge = new CriteriaField(
            ConcreteCriteriaKeys.LoadingAge,
            new("Idade do concreto ao receber a carga", "Concrete age at loading", null),
            CriteriaFieldKind.Number,
            "dias",
            30.0,
            new("Idade t0 em dias, de 5 a 60, para o coeficiente de fluência dos pilares com λ > 90.",
                "Age t0 in days, 5 to 60, for the creep coefficient of columns with λ > 90.",
                new(Code, Edition, "8.2.11", "Tabela 8.1")));
        var checkOnly = new CriteriaField(
            CriteriaKeys.CheckOnly,
            new("Só verificar", "Check only", null),
            CriteriaFieldKind.Boolean,
            string.Empty,
            false,
            new("Verifica a seção sem trocá-la por outra no dimensionamento.",
                "Checks the section without replacing it during design.", null));

        CriteriaField Precast(string key, string pt, string en, string unit, string helpPt, string helpEn, string item, string? table = null) => new(
            key, new(pt, en, null), unit.Length > 0 ? CriteriaFieldKind.Number : CriteriaFieldKind.Boolean, unit, unit.Length > 0 ? null : false,
            new(helpPt, helpEn, new("ABNT NBR 9062", "2017", item, table)));
        CriteriaField[] loose =
        [
            Precast(ConcreteCriteriaKeys.LiftDistance, "Peça pré-moldada: da ponta à alça", "Precast part: end to lifting point", "m",
                "Distância das pontas da peça aos dois pontos de içamento e de apoio no transporte. Verifica a peça solta com o peso próprio e a amplificação dinâmica. Vazio: o programa usa a que menos exige da peça e a informa no resultado.",
                "Distance from the part ends to the two lifting and transport support points. Checks the loose part under its own weight with the dynamic amplification. Empty: the program uses the one that demands least of the part and reports it.", "5.3.2"),
            Precast(ConcreteCriteriaKeys.EarlyFck, "Peça pré-moldada: f_ck no saque", "Precast part: f_ck when stripped", "MPa",
                "Resistência do concreto quando a peça sai da fôrma e é movida. Vazio: 15 MPa, a menor que a norma aceita no concreto armado.",
                "Concrete strength when the part is stripped and moved. Empty: 15 MPa, the least the code accepts for reinforced concrete.", "8.2.2.2"),
            Precast(ConcreteCriteriaKeys.SlingAngle, "Peça pré-moldada: ângulo do cabo", "Precast part: sling angle", "°",
                "Ângulo do cabo de içamento com a peça, de 45° a 90°. Dimensiona a alça. Vazio: 45°, o menor que a norma aceita, com a maior força na alça.",
                "Angle between the lifting sling and the part, from 45° to 90°. Sizes the lifting loop. Empty: 45°, the least the code accepts, with the largest force in the loop.", "5.3.3.2"),
        ];
        CriteriaField[] precast =
        [
            Precast(ConcreteCriteriaKeys.PrecastHeight, "Viga com capa: altura pré-moldada", "Composite beam: precast height", "m",
                "Altura da parte que chega pronta; o resto da seção é concretado no local. Verifica a peça sozinha na montagem, o deslizamento entre os dois concretos, e soma a flecha da montagem. Use no material o concreto mais fraco dos dois. Vazio: viga concretada de uma vez.",
                "Height of the part that arrives ready; the rest of the section is cast on site. Checks the part alone during erection, the slip between the two concretes, and adds the erection deflection. Use the weaker of the two concretes as the material. Empty: beam cast in one go.", "6.3"),
            Precast(ConcreteCriteriaKeys.PrecastShored, "Viga com capa: escorada na obra", "Composite beam: shored on site", "",
                "A peça fica escorada até a capa endurecer, e todas as cargas ficam para a seção completa.",
                "The part stays shored until the topping hardens, and the full section carries every load.", "6.3.1"),
            Precast(ConcreteCriteriaKeys.ConstructionLoad, "Viga com capa: sobrecarga de obra", "Composite beam: construction load", "kN/m",
                "Pessoas e equipamento na concretagem, na faixa de laje que a viga recebe: 1,5 kN/m² vezes a largura da faixa é o usual. Só entra na peça sem escora.",
                "Workers and equipment during casting, over the slab strip the beam carries: 1.5 kN/m² times the strip width is usual. Only for the unshored part.", "6.3.2"),
            Precast(ConcreteCriteriaKeys.InterfaceWidth, "Viga com capa: largura do contato", "Composite beam: contact width", "m",
                "Largura em que a capa encosta na peça pré-moldada. Menor que a da viga quando as lajes prontas se apoiam em cima dela. Vazio: a largura da alma.",
                "Width over which the topping touches the precast part. Less than the beam width when precast slabs sit on it. Empty: the web width.", "6.3.3", "Tabela 10"),
            Precast(ConcreteCriteriaKeys.CorbelHeight, "Consolo: altura na face do pilar", "Corbel: height at the column face", "m",
                "Altura do consolo do pilar em que a viga se apoia, com a largura da viga. Verifica o consolo com a reação da ponta rotulada da viga e escolhe as barras dele. Vazio: sem consolo.",
                "Height of the column corbel the beam sits on, as wide as the beam. Checks the corbel with the reaction of the hinged beam end and picks its bars. Empty: no corbel.", "7.3"),
            Precast(ConcreteCriteriaKeys.CorbelDistance, "Consolo: da face do pilar ao eixo do apoio", "Corbel: column face to bearing axis", "m",
                "Distância da carga à face do pilar. \"Apoiar em consolo\", na janela Liberações, leva a rótula da viga até ela, para a reação dar momento no pilar. Vazio: 0,10 m.",
                "Distance from the load to the column face. \"Seat on corbel\", in the Releases window, moves the beam hinge there, so the reaction bends the column. Empty: 0.10 m.", "7.3.2"),
            Precast(ConcreteCriteriaKeys.CorbelBearing, "Consolo: comprimento do aparelho de apoio", "Corbel: bearing length", "m",
                "Comprimento do aparelho na direção da viga, para a pressão no consolo e o comprimento dele. Vazio: 0,10 m.",
                "Bearing length along the beam, for the pressure on the corbel and its length. Empty: 0.10 m.", "7.3.3"),
            Precast(ConcreteCriteriaKeys.CorbelSupport, "Consolo: tipo de apoio (1 a 6)", "Corbel: support type (1 to 6)", "tipo",
                "1 junta a seco, 2 argamassa, 3 elastômero, 4 PTFE, 5 chapa com chapa, 6 concreto com chapa. Dá a força horizontal mínima no consolo. Vazio: 3.",
                "1 dry joint, 2 mortar, 3 elastomer, 4 PTFE, 5 steel on steel, 6 concrete on steel. Sets the least horizontal force on the corbel. Empty: 3.", "7.3.9"),
        ];

        var windSoil = new CriteriaField(
            ConcreteCriteriaKeys.WindSoilIncrease,
            new("Acréscimo da tensão do solo com vento principal", "Soil pressure increase with leading wind", null),
            CriteriaFieldKind.Number,
            "%",
            0.0,
            new("Na tensão admissível do solo e na carga admissível das estacas, só nas combinações de serviço com o vento como ação variável principal; as demais seguem com a tensão admissível. Até 15 % em geral e até 30 % só nas estruturas que a norma lista (galpões, torres, silos e outras), mantido o fator de segurança global de pelo menos 1,6. 0 = sem acréscimo. Vale para todo o projeto e é lido do primeiro critério de concreto.",
                "On the allowable soil pressure and pile load, only in service combinations with wind as the leading variable action; the others keep the allowable pressure. Up to 15 % in general and up to 30 % only for the structures the code lists (sheds, towers, silos and others), keeping a global safety factor of at least 1.6. 0 = no increase. Project-wide, read from the first concrete criterion.",
                new("ABNT NBR 6122", "2019", "6.3.2")));
        var pileStrut = new CriteriaField(
            ConcreteCriteriaKeys.PileStrutSpread,
            new("Bloco: alargar a biela da estaca até a armadura", "Pile cap: widen the strut at the pile up to the reinforcement", null),
            CriteriaFieldKind.Boolean,
            string.Empty,
            false,
            new("Mede a tensão da biela junto à estaca no nível da armadura do bloco, com a área da estaca alargada a 45° (até 4 vezes) e braço de 0,85·d, como em Araújo (2021). Desligado: na cabeça da estaca, com a área dela. O limite da tensão é o mesmo da norma. Vale para todo o projeto e é lido do primeiro critério de concreto.",
                "Measures the strut stress at the pile at the level of the cap reinforcement, with the pile area widened at 45° (up to 4 times) and a lever arm of 0.85·d, as in Araújo (2021). Off: at the pile head, with its own area. The stress limit is the code's in both cases. Project-wide, read from the first concrete criterion.",
                new(Code, Edition, "22.3.2")));
        var fire = new CriteriaField(
            ConcreteCriteriaKeys.FireMinutes,
            new("Tempo exigido de resistência ao fogo (TRRF)", "Required fire resistance time", null),
            CriteriaFieldKind.Number,
            "min",
            null,
            new("30, 60, 90, 120 ou 180 minutos, conforme a NBR 14432 ou o corpo de bombeiros. Vazio: não verifica. Vigas e lajes pelas dimensões mínimas do método tabular; pilares pelo tempo de resistência do método analítico ou pelas tabelas da norma, com todas as faces expostas.",
                "30, 60, 90, 120 or 180 minutes, from NBR 14432 or the fire authority. Empty: not checked. Beams and slabs by the minimum dimensions of the tabular method; columns by the resistance time of the analytical method or by the code tables, all faces exposed.",
                new("ABNT NBR 15200", "2024", "8.2, 8.3 e Anexo E")));
        var floor = new CriteriaField(
            ConcreteCriteriaKeys.FloorFrequency,
            new("Vibração do piso: frequência crítica", "Floor vibration: critical frequency", null),
            CriteriaFieldKind.Number,
            "Hz",
            null,
            new("Pelo uso do piso: academia e ginásio 8; dança ou concerto sem cadeiras fixas 7; passarela 4,5; escritório 4; concerto com cadeiras fixas 3,5. A frequência natural de cada laje deve passar de 1,2 vez esse valor. Vazio: não verifica. Vale para todas as lajes de concreto do projeto.",
                "From the floor use: gym 8; dance or concert hall without fixed seats 7; footbridge 4.5; office 4; concert hall with fixed seats 3.5. The natural frequency of each slab must exceed 1.2 times this value. Empty: not checked. Applies to every concrete slab in the project.",
                new("ABNT NBR 6118", "2023", "23.3 e Tabela 23.1")));
        var common = new[] { exposure, cover, rigorous, windSoil, pileStrut, fire, floor };
        return role switch
        {
            MemberRole.Column => [.. common, Length(CriteriaKeys.BucklingY, "y"), Length(CriteriaKeys.BucklingZ, "z"), humidity, loadingAge, .. loose, checkOnly],
            MemberRole.Beam => [.. common, Deflection(CriteriaKeys.DeflectionTotal, 250, false), Deflection(CriteriaKeys.DeflectionActive, null, true), .. precast, .. loose, checkOnly],
            _ => [.. common, Length(CriteriaKeys.BucklingY, "y"), Length(CriteriaKeys.BucklingZ, "z"), humidity, loadingAge,
                  Deflection(CriteriaKeys.DeflectionTotal, null, false), Deflection(CriteriaKeys.DeflectionActive, null, true), checkOnly],
        };
    }
}
