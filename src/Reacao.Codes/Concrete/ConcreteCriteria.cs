using System.Globalization;
using Reacao.Core.Model;

namespace Reacao.Codes.Concrete;

/// <summary>
/// Critério de concreto que vale para uma barra, lido das opções do critério (formato 14, <c>options</c>) com as chaves
/// de <see cref="ConcreteCriteriaKeys"/>. Chave ausente fica com o padrão de <see cref="ConcreteCriteriaFields"/>.
/// Números com ponto decimal (cultura invariante), como no resto do arquivo.
/// </summary>
/// <param name="Exposure">Classe de agressividade ambiental.</param>
/// <param name="Cover">Cobrimento nominal em m; nulo = Tabela 7.2.</param>
/// <param name="RigorousControl">Controle rigoroso de execução (Δc = 5 mm, item 7.4.7.4).</param>
/// <param name="Humidity">Umidade média ambiente, %, para a fluência (Tabela 8.1).</param>
/// <param name="LoadingAge">Idade do concreto ao ser carregado, dias, para a fluência (Tabela 8.1).</param>
public sealed record ConcreteCriteria(ExposureClass Exposure, double? Cover, bool RigorousControl, double Humidity = 70, double LoadingAge = 30)
{
    /// <summary>Padrões: CAA II, cobrimento da tabela, sem controle rigoroso, 70 % de umidade e carga aos 30 dias.</summary>
    public static ConcreteCriteria Default { get; } = new(ExposureClass.II, null, false);

    /// <summary>Diâmetro máximo do agregado, m (brita 1: 19 mm), para o espaçamento livre das barras (18.3.2.2).</summary>
    public double Aggregate { get; init; } = 0.019;

    /// <summary>Diâmetro do estribo, m, de 5 mm a bw/10 (18.3.3.2).</summary>
    public double StirrupDiameter { get; init; } = 0.005;

    /// <summary>Bitolas longitudinais da biblioteca, m, em ordem crescente.</summary>
    public IReadOnlyList<double> BarDiameters { get; init; } = Detailing.BarChoice.Standard;

    /// <summary>
    /// Acréscimo da tensão admissível do solo com o vento como ação variável principal (fração, 0 a 0,30; NBR 6122:2019,
    /// 6.3.2): vale só nessas combinações de serviço; 0 = sem acréscimo, o padrão.
    /// </summary>
    public double WindSoilIncrease { get; init; }

    /// <summary>Biela junto à estaca do bloco com a área no nível da armadura (<see cref="ConcreteCriteriaKeys.PileStrutSpread"/>).</summary>
    public bool PileStrutSpread { get; init; }

    /// <summary>Escolhas dos blocos sobre estacas (chaves <c>concrete.pileCap.*</c>).</summary>
    public Foundations.PileCapSettings PileCap { get; init; } = Foundations.PileCapSettings.Default;

    /// <summary>Escolhas da armadura de punção (chaves <c>concrete.punching.*</c>).</summary>
    public Slabs.PunchingSettings Punching { get; init; } = Slabs.PunchingSettings.Default;

    /// <summary>Menor lado da sapata isolada, m (<see cref="ConcreteCriteriaKeys.FootingMinSide"/>); 0 = só a norma.</summary>
    public double FootingMinSide { get; init; }

    /// <summary>Menor altura da sapata isolada, m (<see cref="ConcreteCriteriaKeys.FootingMinHeight"/>); 0 = a do cálculo.</summary>
    public double FootingMinHeight { get; init; }

    /// <summary>Múltiplo dos lados da sapata isolada, m (<see cref="ConcreteCriteriaKeys.FootingSideStep"/>); 0 = sem múltiplo.</summary>
    public double FootingSideStep { get; init; }

    /// <summary>Diferença de medida em que as sapatas isoladas são igualadas, m (<see cref="ConcreteCriteriaKeys.FootingEqualSizes"/>); 0 = não iguala.</summary>
    public double FootingEqualSizes { get; init; }

    /// <summary>Bitolas das fundações, m, em ordem crescente (<see cref="ConcreteCriteriaKeys.FootingBarDiameters"/>).</summary>
    public IReadOnlyList<double> FootingBarDiameters { get; init; } = Detailing.BarChoice.Standard;

    /// <summary>TRRF em minutos (<see cref="ConcreteCriteriaKeys.FireMinutes"/>); nulo = incêndio não verificado.</summary>
    public int? FireMinutes { get; init; }

    /// <summary>Frequência crítica do piso, Hz (<see cref="ConcreteCriteriaKeys.FloorFrequency"/>); nulo = vibração não verificada.</summary>
    public double? FloorFrequency { get; init; }

    /// <summary>Bitolas das lajes, m, em ordem crescente (<see cref="ConcreteCriteriaKeys.SlabBarDiameters"/>).</summary>
    public IReadOnlyList<double> SlabBarDiameters { get; init; } = Detailing.SlabDetailing.Standard;

    /// <summary>Cobrimento das lajes, m; 0 = Tabela 7.2; nulo = o de <see cref="Cover"/>.</summary>
    public double? SlabCover { get; init; }

    /// <summary>Cobrimento das lajes por cota do pavimento (<see cref="ConcreteCriteriaKeys.SlabLevelCovers"/>), m.</summary>
    public IReadOnlyList<(double Z, double Cover)>? SlabLevelCovers { get; init; }

    /// <summary>Espaçamento dos estribos (vigas e pilares): múltiplo, mínimo e máximo do escritório.</summary>
    public Detailing.SpacingRule StirrupSpacing { get; init; } = new();

    /// <summary>Espaçamento das barras das lajes.</summary>
    public Detailing.SpacingRule SlabSpacing { get; init; } = Detailing.SlabDetailing.Practice;

    /// <summary>Comprimento comercial da barra, m (<see cref="ConcreteCriteriaKeys.StockLength"/>).</summary>
    public double StockLength { get; init; } = 12;

    /// <summary>Múltiplo do comprimento das barras das vigas, m; 0 = medida exata (<see cref="ConcreteCriteriaKeys.BarLengthStep"/>).</summary>
    public double BarLengthStep { get; init; }

    /// <summary>Diferença de comprimento até a qual as barras das vigas saem iguais, m; 0 = cada uma na sua medida (<see cref="ConcreteCriteriaKeys.EqualBars"/>).</summary>
    public double EqualBars { get; init; } = 0.40;

    /// <summary>Folga a partir da qual o negativo do vão vira uma barra por apoio, m (<see cref="ConcreteCriteriaKeys.SplitNegatives"/>).</summary>
    public double SplitNegatives { get; init; } = 4.5;

    /// <summary>Relação de áreas abaixo da qual os pares de cima de vãos vizinhos se unem na bitola maior (<see cref="ConcreteCriteriaKeys.GroupAreaRatio"/>).</summary>
    public double GroupAreaRatio { get; init; } = 3;

    /// <summary>Aço a mais aceito para o vão sair com a bitola do vizinho, fração (<see cref="ConcreteCriteriaKeys.SameDiameter"/>).</summary>
    public double SameDiameter { get; init; } = 0.10;

    /// <summary>Menor φ da face com armadura de compressão, m (<see cref="ConcreteCriteriaKeys.CompressionDiameter"/>); 0 = qualquer.</summary>
    public double CompressionDiameter { get; init; }

    /// <summary>Menor comprimento de cada faixa de estribos, m (<see cref="ConcreteCriteriaKeys.StirrupMinBand"/>).</summary>
    public double StirrupMinBand { get; init; }

    /// <summary>Espaçamento de estribo, em fração de h, abaixo do qual o φ sobe (<see cref="ConcreteCriteriaKeys.StirrupHeightRatio"/>); 0 = o menor φ.</summary>
    public double StirrupHeightRatio { get; init; }

    /// <summary>Barras de baixo da viga sem corte (<see cref="ConcreteCriteriaKeys.FullBottomBars"/>).</summary>
    public bool FullBottomBars { get; init; }

    /// <summary>Alcance mínimo do negativo entre lajes, fração de lx (prática de projeto).</summary>
    public double SlabNegativeReach { get; init; } = 0.25;

    /// <summary>Alcance mínimo do negativo na borda sem continuidade, fração de lx (prática de projeto).</summary>
    public double SlabEdgeReach { get; init; } = 0.20;

    /// <summary>Gancho nas barras de baixo da laje em todo apoio de borda (<see cref="ConcreteCriteriaKeys.SlabBottomHooks"/>).</summary>
    public bool SlabBottomHooks { get; init; }

    /// <summary>Largura da viga até a qual bastam 2 ramos de estribo, m (<see cref="ConcreteCriteriaKeys.StirrupTwoLegWidth"/>); nulo = só a norma.</summary>
    public double? StirrupTwoLegWidth { get; init; }

    /// <summary>Estribos da viga com um espaçamento só no vão (<see cref="ConcreteCriteriaKeys.StirrupSingleBand"/>).</summary>
    public bool StirrupSingleBand { get; init; }

    /// <summary>Altura acima da qual a viga leva armadura de pele, m (<see cref="ConcreteCriteriaKeys.SkinHeight"/>).</summary>
    public double SkinHeight { get; init; } = 0.60;

    /// <summary>φ das barras de pele, m (<see cref="ConcreteCriteriaKeys.SkinDiameter"/>).</summary>
    public double SkinDiameter { get; init; } = 0.008;

    /// <summary>φ dos porta-estribos, m (<see cref="ConcreteCriteriaKeys.HangerDiameter"/>); nulo = 8 mm.</summary>
    public double? HangerDiameter { get; init; }

    /// <summary>Viga com menos barras em vez da menor área de aço (<see cref="ConcreteCriteriaKeys.BeamFewestBars"/>).</summary>
    public bool BeamFewestBars { get; init; }

    /// <summary>Folga para o vibrador entre as barras de cima da viga, m (<see cref="ConcreteCriteriaKeys.VibratorGap"/>); 0 = sem folga própria.</summary>
    public double VibratorGap { get; init; }

    /// <summary>Limite de abertura de fissura do projeto, m (<see cref="ConcreteCriteriaKeys.CrackLimit"/>).</summary>
    public double? CrackLimit { get; init; }

    /// <summary>Limite de wk do concreto armado, m: o da Tabela 13.4 pela agressividade, ou o do projeto quando é menor.</summary>
    public double CrackWidthLimit => Math.Min(CrackLimit ?? double.MaxValue, Beams.BeamCracking.Limit(Exposure));

    /// <summary>Pilar com a menor área de aço em vez de menos barras (<see cref="ConcreteCriteriaKeys.ColumnLeastSteel"/>).</summary>
    public bool ColumnLeastSteel { get; init; }

    /// <summary>Menor número de barras do pilar automático (<see cref="ConcreteCriteriaKeys.ColumnMinBars"/>).</summary>
    public int ColumnMinBars { get; init; } = 4;

    /// <summary>Barras de fora dos cantos só nas faces maiores do pilar (<see cref="ConcreteCriteriaKeys.ColumnLongFaces"/>).</summary>
    public bool ColumnLongFaces { get; init; }

    /// <summary>Emenda comprimida do pilar reduzida pela sobra de aço (<see cref="ConcreteCriteriaKeys.ColumnReducedLap"/>).</summary>
    public bool ColumnReducedLap { get; init; }

    /// <summary>Perna de 90° na ponta de dentro dos negativos da laje (<see cref="ConcreteCriteriaKeys.SlabTopLegs"/>).</summary>
    public bool SlabTopLegs { get; init; } = true;

    /// <summary>
    /// Idade t0, em meses, da carga de longa duração na flecha diferida (17.3.2.1.2): com as parcelas em idades diferentes, a
    /// média ponderada pelas cargas, t0 = ΣPi·t0i/ΣPi. Sem o valor, a de <see cref="LoadingAge"/>.
    /// </summary>
    public double LongTermLoadingMonths { get => _longTerm ?? LoadingAge / 30.0; init => _longTerm = value; }

    private readonly double? _longTerm;

    /// <summary>αf da flecha diferida digitado no critério; nulo = o de 17.3.2.1.2 com <see cref="LongTermLoadingMonths"/>.</summary>
    public double? FixedCreep { get; init; }

    /// <summary>αf da flecha diferida: a flecha total é a imediata vezes (1 + αf).</summary>
    public double Creep => FixedCreep ?? Beams.BeamDeflection.CreepFactor(LongTermLoadingMonths);

    /// <summary>Inclinação θ da biela das vigas em graus, de 30 a 45, no modelo de cálculo II (17.4.2.3); nulo = modelo I (17.4.2.2).</summary>
    public double? StrutAngle { get; init; }

    /// <summary>Viga pré-moldada com capa moldada no local (NBR 9062:2017, 6.3); nula = viga concretada de uma vez.</summary>
    public PrecastPart? Precast { get; init; }

    /// <summary>Consolo do pilar que recebe as pontas rotuladas da viga (NBR 9062:2017, 7.3); nulo = sem consolo.</summary>
    public CorbelSeat? Corbel { get; init; }

    /// <summary>Das pontas da peça pré-moldada às alças e aos apoios de transporte, m (NBR 9062:2017, 5.3.2); nulo = a distância que menos exige dela.</summary>
    public double? LiftDistance { get; init; }

    /// <summary>f_ck da peça pré-moldada no saque, MPa (NBR 9062:2017, 8.2.2.2).</summary>
    public double EarlyFck { get; init; } = LoosePiece.LeastEarlyFck;

    /// <summary>Ângulo do cabo de içamento com a peça pré-moldada, graus, de 45 a 90 (NBR 9062:2017, 5.3.3.2).</summary>
    public double SlingAngle { get; init; } = 45;

    /// <summary>δ pedido para o momento negativo das vigas contínuas nos pilares (14.6.4.3), de 0,75 a 1; 1 = sem redistribuição.</summary>
    public double Redistribution { get; init; } = 1;

    /// <summary>Desconta da flecha total das barras a contraflecha necessária (<see cref="Beams.BeamDeflection.Camber"/>).</summary>
    public bool Camber { get; init; }

    /// <summary>Flecha das vigas pela grelha fissurada (<see cref="ConcreteCriteriaKeys.CrackedGrid"/>).</summary>
    public bool CrackedGrid { get; init; }

    /// <summary>Como <see cref="Camber"/>, nas lajes.</summary>
    public bool SlabCamber { get; init; }

    /// <summary>Denominador do limite da flecha total das lajes (Tabela 13.3).</summary>
    public double SlabDeflection { get; init; } = 250;

    /// <summary>Denominador do limite da flecha das lajes depois da parede; nulo = não verifica.</summary>
    public double? SlabWallDeflection { get; init; }

    /// <summary>Flecha das lajes com a rigidez da seção mais fissurada na laje inteira, em vez de trecho a trecho.</summary>
    public bool SlabCriticalSection { get; init; }

    /// <summary>Fração do momento de fissuração na flecha das lajes (<see cref="ConcreteCriteriaKeys.SlabCrackingMoment"/>).</summary>
    public double SlabCrackingMoment { get; init; } = 1;

    /// <summary>Camadas preferidas nas vigas; nulo = 2.</summary>
    public int? MaxLayers { get; init; }

    /// <summary>Taxa máxima de armadura do projeto (fração de Ac), abaixo dos 4 % da norma; nulo = só a norma.</summary>
    public double? MaxSteelRatio { get; init; }

    /// <summary>
    /// Critério que vale para as lajes, que não têm critério próprio: o primeiro de concreto do modelo, com o cobrimento das
    /// lajes no lugar do das barras. O padrão se não houver ou estiver inválido.
    /// </summary>
    /// <param name="z">Cota da laje, m: vale o cobrimento do pavimento dela, se houver. Nula = o do projeto.</param>
    public static ConcreteCriteria ForSlabs(StructuralModel model, double? z = null)
    {
        try
        {
            var c = model.DesignCriteria.FirstOrDefault(c => c.Material is MaterialKind.CastInPlaceConcrete or MaterialKind.PrecastConcrete)?.Options is { } o
                ? FromOptions(o) : Default;
            if (z is { } at && c.SlabLevelCovers?.Where(l => Math.Abs(l.Z - at) <= 0.05).OrderBy(l => Math.Abs(l.Z - at)).FirstOrDefault() is { Cover: > 0 } own)
                return c with { Cover = own.Cover };
            return c.SlabCover is { } s ? c with { Cover = s > 0 ? s : null } : c;
        }
        catch (FormatException)
        {
            return Default;
        }
    }

    /// <summary>Critério da laje: <see cref="ForSlabs(StructuralModel, double?)"/> na cota média dela.</summary>
    public static ConcreteCriteria ForSlab(StructuralModel model, Plate plate) => ForSlabs(model, plate.Outline.Average(p => p.Z));

    /// <summary>Critério das paredes, que não têm critério próprio: o primeiro de concreto do modelo, com o cobrimento das barras.</summary>
    public static ConcreteCriteria ForWalls(StructuralModel model)
    {
        try
        {
            return model.DesignCriteria.FirstOrDefault(c => c.Material is MaterialKind.CastInPlaceConcrete or MaterialKind.PrecastConcrete)?.Options is { } o
                ? FromOptions(o) : Default;
        }
        catch (FormatException)
        {
            return Default;
        }
    }

    /// <summary>Critério efetivo da barra: o do critério com os ajustes da própria barra por cima.</summary>
    public static ConcreteCriteria For(StructuralModel model, Member member) =>
        FromOptions(model.EffectiveDesignOptions(member));

    /// <summary>Lê as chaves <c>concrete.*</c>; as outras são ignoradas. Valor inválido gera <see cref="FormatException"/> com a chave.</summary>
    public static ConcreteCriteria FromOptions(IReadOnlyDictionary<string, string> options)
    {
        var c = Default;
        if (options.TryGetValue(ConcreteCriteriaKeys.Exposure, out var e))
        {
            var n = Number(ConcreteCriteriaKeys.Exposure, e);
            if (n is not (1 or 2 or 3 or 4))
                throw new FormatException($"\"{ConcreteCriteriaKeys.Exposure}\" deve ser 1, 2, 3 ou 4 (classes I a IV), não \"{e}\".");
            c = c with { Exposure = (ExposureClass)((int)n - 1) };
        }
        if (options.TryGetValue(ConcreteCriteriaKeys.Cover, out var cv))
        {
            var cover = Number(ConcreteCriteriaKeys.Cover, cv);
            if (!(cover > 0))
                throw new FormatException($"\"{ConcreteCriteriaKeys.Cover}\" deve ser maior que zero, em metros.");
            c = c with { Cover = cover };
        }
        if (options.TryGetValue(ConcreteCriteriaKeys.RigorousControl, out var r))
        {
            c = c with { RigorousControl = bool.TryParse(r, out var b) ? b
                : throw new FormatException($"\"{ConcreteCriteriaKeys.RigorousControl}\" deve ser true ou false, não \"{r}\".") };
        }
        if (options.TryGetValue(ConcreteCriteriaKeys.Humidity, out var u))
        {
            var humidity = Number(ConcreteCriteriaKeys.Humidity, u);
            if (!(humidity > 0 && humidity <= 100))
                throw new FormatException($"\"{ConcreteCriteriaKeys.Humidity}\" deve ficar entre 0 e 100 %.");
            c = c with { Humidity = humidity };
        }
        if (options.TryGetValue(ConcreteCriteriaKeys.LoadingAge, out var t))
        {
            var age = Number(ConcreteCriteriaKeys.LoadingAge, t);
            if (!(age > 0))
                throw new FormatException($"\"{ConcreteCriteriaKeys.LoadingAge}\" deve ser maior que zero, em dias.");
            c = c with { LoadingAge = age };
        }
        if (options.TryGetValue(ConcreteCriteriaKeys.Aggregate, out var g))
        {
            var aggregate = Number(ConcreteCriteriaKeys.Aggregate, g);
            if (!(aggregate > 0 && aggregate < 0.1))
                throw new FormatException($"\"{ConcreteCriteriaKeys.Aggregate}\" deve ficar entre 0 e 0,1 m.");
            c = c with { Aggregate = aggregate };
        }
        if (options.TryGetValue(ConcreteCriteriaKeys.StirrupDiameter, out var st))
        {
            var stirrup = Number(ConcreteCriteriaKeys.StirrupDiameter, st);
            if (!(stirrup >= 0.005 && stirrup <= 0.025))
                throw new FormatException($"\"{ConcreteCriteriaKeys.StirrupDiameter}\" deve ficar entre 0,005 e 0,025 m.");
            c = c with { StirrupDiameter = stirrup };
        }
        if (options.TryGetValue(ConcreteCriteriaKeys.BarDiameters, out var list))
        {
            c = c with { BarDiameters = Diameters(ConcreteCriteriaKeys.BarDiameters, list) };
        }
        if (options.TryGetValue(ConcreteCriteriaKeys.SlabBarDiameters, out var slabList))
            c = c with { SlabBarDiameters = Diameters(ConcreteCriteriaKeys.SlabBarDiameters, slabList) };
        if (options.TryGetValue(ConcreteCriteriaKeys.FootingBarDiameters, out var footingList))
            c = c with { FootingBarDiameters = Diameters(ConcreteCriteriaKeys.FootingBarDiameters, footingList) };
        if (options.TryGetValue(ConcreteCriteriaKeys.SlabCover, out var sc))
        {
            var cover = Number(ConcreteCriteriaKeys.SlabCover, sc);
            if (!(cover >= 0))
                throw new FormatException($"\"{ConcreteCriteriaKeys.SlabCover}\" deve ser maior que zero, em metros, ou 0 para a Tabela 7.2.");
            c = c with { SlabCover = cover };
        }
        if (options.TryGetValue(ConcreteCriteriaKeys.SlabLevelCovers, out var lc))
            c = c with
            {
                SlabLevelCovers = [.. lc.Split(';', StringSplitOptions.RemoveEmptyEntries).Select(entry => entry.Split(':') is [var z, var v]
                    && Number(ConcreteCriteriaKeys.SlabLevelCovers, v) is > 0 and < 1 and var cover ? (Number(ConcreteCriteriaKeys.SlabLevelCovers, z), cover)
                    : throw new FormatException($"\"{ConcreteCriteriaKeys.SlabLevelCovers}\" deve ser \"cota:cobrimento\" em metros, separados por \";\"."))],
            };
        if (options.TryGetValue(ConcreteCriteriaKeys.PileStrutSpread, out var ps))
            c = c with { PileStrutSpread = ps == "true" };
        if (options.TryGetValue(ConcreteCriteriaKeys.FloorFrequency, out var floor))
            c = c with
            {
                FloorFrequency = Number(ConcreteCriteriaKeys.FloorFrequency, floor) is >= 1 and <= 20 and var hz ? hz
                    : throw new FormatException($"\"{ConcreteCriteriaKeys.FloorFrequency}\" deve ficar entre 1 e 20 Hz (NBR 6118, Tabela 23.1: de 3,5 a 8)."),
            };
        if (options.TryGetValue(ConcreteCriteriaKeys.FireMinutes, out var fire))
            c = c with
            {
                FireMinutes = Fire.FireDesign.Times.Cast<int?>().FirstOrDefault(t => t == Number(ConcreteCriteriaKeys.FireMinutes, fire))
                    ?? throw new FormatException($"\"{ConcreteCriteriaKeys.FireMinutes}\" deve ser 30, 60, 90, 120 ou 180 minutos (NBR 15200)."),
            };
        if (options.TryGetValue(ConcreteCriteriaKeys.WindSoilIncrease, out var w))
        {
            var percent = Number(ConcreteCriteriaKeys.WindSoilIncrease, w);
            if (!(percent >= 0 && percent <= 30 + 1e-9))
                throw new FormatException($"\"{ConcreteCriteriaKeys.WindSoilIncrease}\" deve ficar entre 0 e 30 % (NBR 6122:2019, 6.3.2).");
            c = c with { WindSoilIncrease = percent / 100 };
        }
        c = c with
        {
            StirrupSpacing = Spacing(options, c.StirrupSpacing, ConcreteCriteriaKeys.StirrupSpacingStep, ConcreteCriteriaKeys.StirrupMinSpacing, ConcreteCriteriaKeys.StirrupMaxSpacing),
            SlabSpacing = Spacing(options, c.SlabSpacing, ConcreteCriteriaKeys.SlabSpacingStep, ConcreteCriteriaKeys.SlabMinSpacing, ConcreteCriteriaKeys.SlabMaxSpacing),
        };
        if (options.TryGetValue(ConcreteCriteriaKeys.LongTermLoadingMonths, out var months))
            c = c with
            {
                LongTermLoadingMonths = Number(ConcreteCriteriaKeys.LongTermLoadingMonths, months) is > 0 and <= 70 and var t0 ? t0
                    : throw new FormatException($"\"{ConcreteCriteriaKeys.LongTermLoadingMonths}\" deve ir de 0 a 70 meses."),
            };
        if (options.TryGetValue(ConcreteCriteriaKeys.FixedCreep, out var fixedCreep))
            c = c with
            {
                FixedCreep = Number(ConcreteCriteriaKeys.FixedCreep, fixedCreep) is >= 0 and <= 5 and var af ? af
                    : throw new FormatException($"\"{ConcreteCriteriaKeys.FixedCreep}\" deve ir de 0 a 5."),
            };
        if (options.TryGetValue(ConcreteCriteriaKeys.StrutAngle, out var angle))
            c = c with
            {
                StrutAngle = Number(ConcreteCriteriaKeys.StrutAngle, angle) is >= 30 and <= 45 and var theta ? theta
                    : throw new FormatException($"\"{ConcreteCriteriaKeys.StrutAngle}\" deve ir de 30 a 45 graus (17.4.2.3)."),
            };
        if (options.TryGetValue(ConcreteCriteriaKeys.Redistribution, out var redistribution))
            c = c with
            {
                Redistribution = Number(ConcreteCriteriaKeys.Redistribution, redistribution) is >= 0.75 and <= 1 and var delta ? delta
                    : throw new FormatException($"\"{ConcreteCriteriaKeys.Redistribution}\" deve ir de 0,75 a 1 (14.6.4.3)."),
            };
        if (options.TryGetValue(ConcreteCriteriaKeys.SlabCrackingMoment, out var cracking))
            c = c with
            {
                SlabCrackingMoment = Number(ConcreteCriteriaKeys.SlabCrackingMoment, cracking) is >= 0.4 and <= 1 and var fraction ? fraction
                    : throw new FormatException($"\"{ConcreteCriteriaKeys.SlabCrackingMoment}\" deve ir de 0,4 a 1."),
            };
        double Within(string key, double low, double high, double fallback) => !options.TryGetValue(key, out var text) ? fallback
            : Number(key, text) is var v && v >= low && v <= high ? v
            : throw new FormatException(FormattableString.Invariant($"\"{key}\" deve ir de {low} a {high}."));
        c = c with
        {
            Precast = options.ContainsKey(ConcreteCriteriaKeys.PrecastHeight)
                ? new(Within(ConcreteCriteriaKeys.PrecastHeight, 0.10, 3, 0), options.TryGetValue(ConcreteCriteriaKeys.PrecastShored, out var shored) && shored == "true",
                    options.ContainsKey(ConcreteCriteriaKeys.ConstructionLoad) ? Within(ConcreteCriteriaKeys.ConstructionLoad, 0, 200, 0) : null,
                    options.ContainsKey(ConcreteCriteriaKeys.InterfaceWidth) ? Within(ConcreteCriteriaKeys.InterfaceWidth, 0.05, 3, 0) : null)
                : null,
            Corbel = options.ContainsKey(ConcreteCriteriaKeys.CorbelHeight)
                ? new(Within(ConcreteCriteriaKeys.CorbelHeight, 0.15, 2, 0), Within(ConcreteCriteriaKeys.CorbelDistance, 0.05, 1, CorbelSeat.UsualDistance),
                    Within(ConcreteCriteriaKeys.CorbelBearing, 0.05, 0.5, 0.10), (Corbels.CorbelSupport)((int)Within(ConcreteCriteriaKeys.CorbelSupport, 1, 6, 3) - 1))
                : null,
            LiftDistance = options.ContainsKey(ConcreteCriteriaKeys.LiftDistance) ? Within(ConcreteCriteriaKeys.LiftDistance, 0, 20, 0) : null,
            EarlyFck = Within(ConcreteCriteriaKeys.EarlyFck, LoosePiece.LeastEarlyFck, 90, c.EarlyFck),
            SlingAngle = Within(ConcreteCriteriaKeys.SlingAngle, 45, 90, c.SlingAngle),
            StockLength = Within(ConcreteCriteriaKeys.StockLength, 6, 15, c.StockLength),
            StirrupTwoLegWidth = options.ContainsKey(ConcreteCriteriaKeys.StirrupTwoLegWidth) ? Within(ConcreteCriteriaKeys.StirrupTwoLegWidth, 0.15, 2, 0) : null,
            PileCap = new()
            {
                MinAngle = Within(ConcreteCriteriaKeys.PileCapMinAngle, 30, 55, 0),
                MaxAngle = Within(ConcreteCriteriaKeys.PileCapMaxAngle, 45, 63.4, 0),
                MinSpacing = Within(ConcreteCriteriaKeys.PileCapMinSpacing, 2, 6, 0),
                UpliftRatio = Within(ConcreteCriteriaKeys.PileCapUplift, 0, 1, 0),
                EdgeDistance = Within(ConcreteCriteriaKeys.PileCapEdge, 0.10, 0.50, c.PileCap.EdgeDistance),
                SideDiameter = Within(ConcreteCriteriaKeys.PileCapSideDiameter, 0.006, 0.016, c.PileCap.SideDiameter),
                SideSpacing = Within(ConcreteCriteriaKeys.PileCapSideSpacing, 0.08, 0.20, c.PileCap.SideSpacing),
                TopDiameter = Within(ConcreteCriteriaKeys.PileCapTopDiameter, 0.0063, 0.025, c.PileCap.TopDiameter),
                TopRatio = Within(ConcreteCriteriaKeys.PileCapTopRatio, 0.1, 1, c.PileCap.TopRatio),
            },
            Punching = new(Within(ConcreteCriteriaKeys.PunchingFirst, 0.25, 0.5, c.Punching.FirstRatio),
                Within(ConcreteCriteriaKeys.PunchingSpacing, 0.3, 0.75, c.Punching.SpacingRatio),
                Within(ConcreteCriteriaKeys.PunchingDiameter, 0.005, 0.025, c.Punching.Diameter),
                options.TryGetValue(ConcreteCriteriaKeys.PunchingGlobal, out var global) && global == "true"),
            FootingMinSide = Within(ConcreteCriteriaKeys.FootingMinSide, 0.6, 3, 0),
            FootingMinHeight = Within(ConcreteCriteriaKeys.FootingMinHeight, 0.2, 2, 0),
            FootingSideStep = Within(ConcreteCriteriaKeys.FootingSideStep, 0, 0.5, 0),
            FootingEqualSizes = Within(ConcreteCriteriaKeys.FootingEqualSizes, 0, 0.5, 0),
            BarLengthStep = Within(ConcreteCriteriaKeys.BarLengthStep, 0, 0.5, 0),
            EqualBars = Within(ConcreteCriteriaKeys.EqualBars, 0, 1, c.EqualBars),
            SplitNegatives = Within(ConcreteCriteriaKeys.SplitNegatives, 0.1, 10, c.SplitNegatives),
            GroupAreaRatio = Within(ConcreteCriteriaKeys.GroupAreaRatio, 1, 6, c.GroupAreaRatio),
            SameDiameter = Within(ConcreteCriteriaKeys.SameDiameter, 0, 0.5, c.SameDiameter),
            CompressionDiameter = Within(ConcreteCriteriaKeys.CompressionDiameter, 0.008, 0.025, 0),
            StirrupMinBand = Within(ConcreteCriteriaKeys.StirrupMinBand, 0, 5, 0),
            StirrupHeightRatio = Within(ConcreteCriteriaKeys.StirrupHeightRatio, 0.1, 0.6, 0),
            StirrupSingleBand = options.TryGetValue(ConcreteCriteriaKeys.StirrupSingleBand, out var one) && one == "true",
            SkinHeight = Within(ConcreteCriteriaKeys.SkinHeight, 0.3, 0.6, c.SkinHeight),
            SkinDiameter = Within(ConcreteCriteriaKeys.SkinDiameter, 0.005, 0.0125, c.SkinDiameter),
            HangerDiameter = options.ContainsKey(ConcreteCriteriaKeys.HangerDiameter) ? Within(ConcreteCriteriaKeys.HangerDiameter, 0.005, 0.016, 0) : null,
            BeamFewestBars = options.TryGetValue(ConcreteCriteriaKeys.BeamFewestBars, out var few) && few == "true",
            VibratorGap = options.ContainsKey(ConcreteCriteriaKeys.VibratorGap) ? Within(ConcreteCriteriaKeys.VibratorGap, 0.03, 0.15, 0) : 0,
            CrackLimit = options.ContainsKey(ConcreteCriteriaKeys.CrackLimit) ? Within(ConcreteCriteriaKeys.CrackLimit, 0.05, 0.4, 0) / 1000 : null,
            ColumnLeastSteel = options.TryGetValue(ConcreteCriteriaKeys.ColumnLeastSteel, out var ls) && ls == "true",
            // Em incêndio, mais de 4 barras dão 12 min a mais (FireDesign.Column). Ímpar sobe para o par seguinte: as barras vão aos pares nas faces opostas.
            ColumnMinBars = 2 * (int)Math.Ceiling(Within(ConcreteCriteriaKeys.ColumnMinBars, 4, 40, c.FireMinutes is null ? c.ColumnMinBars : 6) / 2),
            ColumnLongFaces = options.TryGetValue(ConcreteCriteriaKeys.ColumnLongFaces, out var lf) && lf == "true",
            ColumnReducedLap = options.TryGetValue(ConcreteCriteriaKeys.ColumnReducedLap, out var rl) && rl == "true",
            FullBottomBars = options.TryGetValue(ConcreteCriteriaKeys.FullBottomBars, out var fb) && fb == "true",
            SlabNegativeReach = Within(ConcreteCriteriaKeys.SlabNegativeReach, 0.1, 0.5, c.SlabNegativeReach),
            SlabEdgeReach = Within(ConcreteCriteriaKeys.SlabEdgeReach, 0.1, 0.5, c.SlabEdgeReach),
            SlabBottomHooks = options.TryGetValue(ConcreteCriteriaKeys.SlabBottomHooks, out var hooks) && hooks == "true",
            SlabTopLegs = !options.TryGetValue(ConcreteCriteriaKeys.SlabTopLegs, out var legs) || legs != "false",
        };
        double? Ratio(string key) => !options.TryGetValue(key, out var text) ? null
            : Number(key, text) is >= 100 and <= 5000 and var ratio ? ratio
            : throw new FormatException($"\"{key}\" deve ser o denominador do limite da flecha, de 100 a 5000.");
        c = c with
        {
            SlabDeflection = Ratio(ConcreteCriteriaKeys.SlabDeflection) ?? c.SlabDeflection,
            SlabWallDeflection = Ratio(ConcreteCriteriaKeys.SlabWallDeflection),
            SlabCriticalSection = options.TryGetValue(ConcreteCriteriaKeys.SlabCriticalSection, out var cs) && cs == "true",
            Camber = options.TryGetValue(ConcreteCriteriaKeys.Camber, out var bc) && bc == "true",
            CrackedGrid = options.TryGetValue(ConcreteCriteriaKeys.CrackedGrid, out var cg) && cg == "true",
            SlabCamber = options.TryGetValue(ConcreteCriteriaKeys.SlabCamber, out var sbc) && sbc == "true",
        };
        if (options.TryGetValue(ConcreteCriteriaKeys.MaxLayers, out var ly))
        {
            c = c with { MaxLayers = Number(ConcreteCriteriaKeys.MaxLayers, ly) is var n and (1 or 2 or 3 or 4) ? (int)n
                : throw new FormatException($"\"{ConcreteCriteriaKeys.MaxLayers}\" deve ser um inteiro de 1 a 4.") };
        }
        if (options.TryGetValue(ConcreteCriteriaKeys.MaxSteelRatio, out var ms))
        {
            c = c with { MaxSteelRatio = Number(ConcreteCriteriaKeys.MaxSteelRatio, ms) is var n and >= 0.5 and <= 4 ? n / 100
                : throw new FormatException($"\"{ConcreteCriteriaKeys.MaxSteelRatio}\" deve ficar entre 0,5 e 4 %.") };
        }
        return c;
    }

    private static Detailing.SpacingRule Spacing(IReadOnlyDictionary<string, string> options, Detailing.SpacingRule rule, string step, string min, string max)
    {
        double? Read(string key, double low, double high) => !options.TryGetValue(key, out var text) ? null
            : Number(key, text) is var v && v >= low - 1e-9 && v <= high + 1e-9 ? v
            : throw new FormatException($"\"{key}\" deve ficar entre {low * 100:0.#} e {high * 100:0.#} cm.");
        rule = new(Read(step, 0.005, 0.10) ?? rule.Step, Read(min, 0.05, 0.30) ?? rule.Min, Read(max, 0.05, 0.33) ?? rule.Max);
        return rule.Max < rule.Min - 1e-9 ? throw new FormatException($"\"{max}\" não pode ser menor que \"{min}\".") : rule;
    }

    /// <summary>Cobrimento nominal em m: o informado ou o da Tabela 7.2, nunca menor que a barra (item 7.4.7.5).</summary>
    public double NominalCover(ConcreteKind kind, CoverElement element, double barDiameterMm = 0) =>
        Cover is { } given
            ? Math.Max(given, barDiameterMm / 1000)
            : Nbr6118.NominalCover(kind, element, Exposure, RigorousControl, barDiameterMm);

    // Lista em mm separada por ponto e vírgula, como "10;12.5;16".
    private static List<double> Diameters(string key, string list)
    {
        var bars = list.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(x => Number(key, x) / 1000).Distinct().Order().ToList();
        if (bars.Count == 0 || bars.Any(x => !(x >= 0.005 && x <= 0.040)))
            throw new FormatException($"\"{key}\" deve listar bitolas de 5 a 40 mm separadas por ponto e vírgula.");
        return bars;
    }

    private static double Number(string key, string text) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var v)
            ? v
            : throw new FormatException($"\"{key}\" deve ser um número, não \"{text}\".");
}

/// <summary>Parte pré-moldada da viga com capa.</summary>
/// <param name="Height">Altura da parte pré-moldada, m.</param>
/// <param name="Shored">Escorada até a capa endurecer.</param>
/// <param name="ConstructionLoad">Sobrecarga de obra, kN/m; nula = não informada.</param>
/// <param name="InterfaceWidth">Largura do contato com a capa, m; nula = a da alma.</param>
public sealed record PrecastPart(double Height, bool Shored, double? ConstructionLoad, double? InterfaceWidth);

/// <summary>Consolo do pilar que recebe a viga, com a largura dela.</summary>
/// <param name="Height">Altura na face do pilar, m.</param>
/// <param name="Distance">Da face do pilar ao eixo do aparelho de apoio, m.</param>
/// <param name="Bearing">Comprimento do aparelho na direção da viga, m.</param>
/// <param name="Support">Tipo de apoio, para a força horizontal mínima.</param>
public sealed record CorbelSeat(double Height, double Distance, double Bearing, Corbels.CorbelSupport Support)
{
    /// <summary>Distância usual do apoio à face do pilar (Elliott, Precast Concrete Structures, 2002, 6.2.3).</summary>
    public const double UsualDistance = 0.10;
}
