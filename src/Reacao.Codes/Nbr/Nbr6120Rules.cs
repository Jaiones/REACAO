namespace Reacao.Codes.Nbr;

/// <summary>Carga adicional por paredes divisórias sem posição definida em projeto (NBR 6120:2019, 6.2, Tabela 11).</summary>
/// <param name="Load">Carga uniformemente distribuída adicional, em kN/m²; nulo quando não se aplica.</param>
/// <param name="Required">Falso quando a carga adicional pode ser dispensada (carga de uso do pavimento já alta).</param>
/// <param name="AsPermanentLineLoad">
/// Verdadeiro quando a parede é pesada demais para a carga adicional: o peso dela entra como carga linear
/// permanente, na posição de projeto.
/// </param>
/// <param name="Source">Origem na norma.</param>
public sealed record PartitionAllowance(double? Load, bool Required, bool AsPermanentLineLoad, NormReference Source);

/// <summary>Força horizontal em guarda-corpos e barreiras (NBR 6120:2019, 6.3, Tabela 12), em kN/m, a 1,1 m do piso acabado.</summary>
/// <param name="Id">Identificador estável.</param>
/// <param name="Location">Localização da barreira (redação própria).</param>
/// <param name="Force">Força horizontal, em kN/m.</param>
/// <param name="ExtremeEventsApply">Verdadeiro quando a nota da tabela recomenda verificar eventos extremos (superlotação, tumulto).</param>
/// <param name="Source">Origem na norma.</param>
public sealed record BarrierForce(string Id, string Location, double Force, bool ExtremeEventsApply, NormReference Source);

/// <summary>Tipo de cobertura para a carga variável de 6.4.</summary>
public enum RoofKind
{
    /// <summary>Cobertura em geral: carga em função da inclinação.</summary>
    General,

    /// <summary>
    /// Cobertura com drenagem e rigidez que impedem o empoçamento progressivo, verificada conforme o Anexo D da norma
    /// (dispensado a partir de 5 % de inclinação).
    /// </summary>
    PondingVerified,

    /// <summary>Cobertura tensionada com elementos flexíveis (tecidos, filmes, lonas, telas).</summary>
    FlexibleMembrane,
}

/// <summary>Carga variável em cobertura acessível só para manutenção (NBR 6120:2019, 6.4).</summary>
/// <param name="Distributed">Carga uniformemente distribuída, em kN/m², em projeção horizontal.</param>
/// <param name="Concentrated">Carga concentrada em cada elemento isolado (ripa, terça, banzo), em kN, atuando sozinha.</param>
/// <param name="Source">Origem na norma.</param>
public sealed record RoofLiveLoad(double Distributed, double Concentrated, NormReference Source);

/// <summary>Grupo de cargas concentradas de veículo (eixo ou conjunto de eixos), das figuras da NBR 6120:2019, 6.6.1.</summary>
/// <param name="Figure">Figura da norma; nulo quando é uma carga isolada.</param>
/// <param name="Wheels">Número de rodas.</param>
/// <param name="WheelLoad">Carga por roda, em kN.</param>
/// <param name="Patch">Lado da área quadrada de contato de cada roda, em m.</param>
/// <param name="Track">Distância transversal entre os centros das rodas de um eixo, em m; zero para carga isolada.</param>
/// <param name="AxleSpacing">Distância entre eixos, em m; zero para eixo simples.</param>
public sealed record WheelGroup(string? Figure, int Wheels, double WheelLoad, double Patch, double Track, double AxleSpacing)
{
    /// <summary>Carga total do grupo, em kN.</summary>
    public double Total => Wheels * WheelLoad;
}

/// <summary>Categoria de garagem e área de circulação de veículos (NBR 6120:2019, 6.6.1, Tabela 13).</summary>
/// <param name="Id">Categoria: I, II, III, IV ou V.</param>
/// <param name="MinGrossWeight">PBT mínimo, em kN, quando a categoria é definida por limite inferior.</param>
/// <param name="MaxGrossWeight">PBT máximo, em kN.</param>
/// <param name="Distributed">Carga uniformemente distribuída, em kN/m², para a análise global. Não pode ser reduzida.</param>
/// <param name="MinHeight">Altura livre mínima, em m, quando a categoria é definida por limite inferior.</param>
/// <param name="MaxHeight">Altura livre máxima, em m.</param>
/// <param name="Concentrated">Cargas concentradas para verificação isolada dos elementos do pavimento (uma ou mais alternativas).</param>
/// <param name="Fx">Força de impacto em pilar paralela ao fluxo, em kN (ação excepcional).</param>
/// <param name="Fy">Força de impacto em pilar perpendicular ao fluxo, em kN (ação excepcional).</param>
/// <param name="ForceHeight">Altura de aplicação das forças de impacto, em m.</param>
/// <param name="Note">Condição de aplicação resumida; nulo quando não há.</param>
/// <param name="Source">Origem na norma.</param>
public sealed record GarageCategory(
    string Id, double? MinGrossWeight, double? MaxGrossWeight, double Distributed, double? MinHeight, double? MaxHeight,
    IReadOnlyList<WheelGroup> Concentrated, double Fx, double Fy, double ForceHeight, string? Note, NormReference Source);

/// <summary>Forças de impacto em pilar adjacente a via (NBR 6120:2019, 6.6.1, Tabela 14), já reduzidas pela distância.</summary>
/// <param name="Id">Caso da tabela.</param>
/// <param name="Case">Descrição do caso.</param>
/// <param name="Fx">Força paralela à via, em kN.</param>
/// <param name="Fy">Força perpendicular à via, em kN.</param>
/// <param name="Height">Altura de aplicação, em m.</param>
/// <param name="Source">Origem na norma.</param>
public sealed record ColumnImpact(string Id, string Case, double Fx, double Fy, double Height, NormReference Source);

/// <summary>Classe de empilhadeira ou minicarregadeira (NBR 6120:2019, 6.6.2, Tabela 15).</summary>
/// <param name="Id">Classe: E1 a E6.</param>
/// <param name="Tare">Tara, em kN.</param>
/// <param name="LiftLoad">Carga de elevação, em kN.</param>
/// <param name="AxleLoad">Carga estática por eixo Qk, em kN, sem o coeficiente de impacto.</param>
/// <param name="WheelDistance">Distância entre rodas, em m.</param>
/// <param name="Width">Largura total, em m.</param>
/// <param name="Length">Comprimento total, em m.</param>
/// <param name="Source">Origem na norma.</param>
public sealed record ForkliftClass(
    string Id, double Tare, double LiftLoad, double AxleLoad, double WheelDistance, double Width, double Length, NormReference Source);

/// <summary>Categoria de helicóptero para heliponto (NBR 6120:2019, 6.7, Tabela 16).</summary>
/// <param name="Id">Categoria: 1 a 5.</param>
/// <param name="MinWeight">Peso bruto total mínimo da faixa, em kN.</param>
/// <param name="MaxWeight">Peso bruto total máximo da faixa, em kN.</param>
/// <param name="WheelDistance">Distância d entre rodas ou esquis, em m.</param>
/// <param name="Source">Origem na norma.</param>
public sealed record HelicopterCategory(string Id, double MinWeight, double MaxWeight, double WheelDistance, NormReference Source);

/// <summary>Carga mínima de piso de edificação industrial (NBR 6120:2019, 6.10, Tabela 17).</summary>
/// <param name="Id">Identificador estável.</param>
/// <param name="Use">Tipo de uso.</param>
/// <param name="Distributed">Carga uniformemente distribuída, em kN/m².</param>
/// <param name="Concentrated">Carga concentrada, em kN.</param>
/// <param name="PatchX">Dimensão da área de aplicação da carga concentrada, em m.</param>
/// <param name="PatchY">Outra dimensão da área de aplicação, em m.</param>
/// <param name="Source">Origem na norma.</param>
public sealed record IndustrialFloorLoad(string Id, string Use, double Distributed, double Concentrated, double PatchX, double PatchY, NormReference Source);

/// <summary>Carga mínima de área com porta-paletes convencionais (NBR 6120:2019, 6.10, Tabela 18).</summary>
/// <param name="Id">Tipo de área.</param>
/// <param name="Distributed">Carga uniformemente distribuída, em kN/m².</param>
/// <param name="StudyRequired">Verdadeiro acima de 10 m de altura de estoque: exige estudo específico e o valor é só o mínimo.</param>
/// <param name="Source">Origem na norma.</param>
public sealed record PalletRackLoad(string Id, double Distributed, bool StudyRequired, NormReference Source);

/// <summary>Pavimento acima do elemento, para a redução de cargas variáveis (NBR 6120:2019, 6.12).</summary>
/// <param name="Use">
/// Tipo de uso do pavimento. Pavimentos adjacentes com o mesmo valor formam um grupo; grupos de mesmo uso com áreas
/// diferentes devem receber valores diferentes (Figura 14 da norma).
/// </param>
/// <param name="Reducible">
/// Falso para pavimento inteiramente ocupado por carga não redutível (garagem, cobertura, área técnica, carga da
/// Tabela 10 marcada como não redutível): fica com 1,0, não conta na sequência e não a interrompe.
/// </param>
public sealed record FloorUse(string Use, bool Reducible)
{
    /// <summary>Pavimento com o uso de uma linha da Tabela 10: redutível quando a tabela permite.</summary>
    public static FloorUse From(UseLoad load) => new(load.Id, load.ReductionAllowed);

    /// <summary>Pavimento inteiramente ocupado por carga não redutível.</summary>
    public static FloorUse NotReducible(string use) => new(use, false);
}

/// <summary>
/// Regras e tabelas de cargas variáveis da seção 6 da ABNT NBR 6120:2019 além das cargas de uso: divisórias sem
/// posição definida, guarda-corpos, coberturas, garagens, impacto em pilares, empilhadeiras, helipontos, pisos
/// industriais, porta-paletes e redução de cargas variáveis. Os números vêm do arquivo de dados, cada um com item e
/// tabela; aqui ficam só as regras de aplicação.
/// </summary>
public sealed class Nbr6120Rules
{
    private readonly Nbr6120.Section6Data _data;
    private readonly Func<string, string?, NormReference> _ref;

    internal Nbr6120Rules(Nbr6120.Section6Data data, Func<string, string?, NormReference> reference)
    {
        _data = data;
        _ref = reference;
        BarrierForces = data.GuardaCorpos.Itens
            .Select(i => new BarrierForce(i.Id, i.Local, i.Forca, i.EventosExtremos, Ref(data.GuardaCorpos))).ToList();
        GarageCategories = data.Garagens.Categorias.Select(c => new GarageCategory(
            c.Id, c.PbtMinimo, c.PbtMaximo, c.Carga, c.AlturaMinima, c.AlturaMaxima,
            c.Concentradas.Select(w => new WheelGroup(w.Figura, w.Rodas, w.CargaPorRoda, w.Lado, w.Bitola, w.DistanciaEntreEixos)).ToList(),
            c.Fx, c.Fy, c.AlturaForcas, c.Observacao, Ref(data.Garagens))).ToList();
        ForkliftClasses = data.Empilhadeiras.Classes.Select(c => new ForkliftClass(
            c.Id, c.Tara, c.CargaDeElevacao, c.CargaPorEixo, c.DistanciaEntreRodas, c.Largura, c.Comprimento, Ref(data.Empilhadeiras))).ToList();
        HelicopterCategories = data.Helipontos.Categorias
            .Select(c => new HelicopterCategory(c.Id, c.PesoMinimo, c.PesoMaximo, c.Distancia, Ref(data.Helipontos))).ToList();
        Annexes = new Nbr6120Annexes(data.PontesRolantes, data.Empocamento, reference);
        IndustrialFloors = data.PisosIndustriais.Itens
            .Select(i => new IndustrialFloorLoad(i.Id, i.Uso, i.Carga, i.Concentrada, i.LadoX, i.LadoY, Ref(data.PisosIndustriais))).ToList();
    }

    /// <summary>Regras dos anexos normativos: pontes rolantes (Anexo C) e empoçamento progressivo (Anexo D).</summary>
    public Nbr6120Annexes Annexes { get; }

    /// <summary>Altura de aplicação das forças em guarda-corpos acima do piso acabado, em m (6.3).</summary>
    public double BarrierForceHeight => _data.GuardaCorpos.AlturaDeAplicacao;

    /// <summary>Força horizontal mínima recomendada para barreiras sujeitas a eventos extremos, em kN/m (6.3, nota da Tabela 12).</summary>
    public double ExtremeEventBarrierForce => _data.GuardaCorpos.ForcaEventosExtremos;

    /// <summary>Força de cálculo Fd em cada ponto de ancoragem de balancim ou cabo de segurança, em kN, em qualquer direção (6.3).</summary>
    public double AnchorDesignForce => _data.GuardaCorpos.ForcaDeCalculoAncoragem;

    /// <summary>Forças em guarda-corpos e barreiras (Tabela 12).</summary>
    public IReadOnlyList<BarrierForce> BarrierForces { get; }

    /// <summary>Categorias de garagem (Tabela 13).</summary>
    public IReadOnlyList<GarageCategory> GarageCategories { get; }

    /// <summary>Força horizontal em parede ou guarda-corpo de pavimento com acesso de veículos, em kN, a 0,5 m do piso (6.6.1). Pode ser excepcional.</summary>
    public double VehicleBarrierForce => _data.Garagens.ForcaGuardaCorpoVeiculo;

    /// <summary>Altura de aplicação da força em parede ou guarda-corpo de garagem, em m (6.6.1).</summary>
    public double VehicleBarrierForceHeight => _data.Garagens.AlturaForcaGuardaCorpoVeiculo;

    /// <summary>Fator das forças de impacto em pilares próximos a descidas de rampas (6.6.1, Figura 8).</summary>
    public double RampColumnFactor => _data.Garagens.FatorPilarProximoARampa;

    /// <summary>Classes de empilhadeiras e minicarregadeiras (Tabela 15).</summary>
    public IReadOnlyList<ForkliftClass> ForkliftClasses { get; }

    /// <summary>Coeficiente de impacto vertical da carga por eixo: rodas pneumáticas ou rígidas (6.6.2).</summary>
    public double ForkliftDynamicFactor(bool pneumaticTires) =>
        pneumaticTires ? _data.Empilhadeiras.ImpactoRodasPneumaticas : _data.Empilhadeiras.ImpactoRodasRigidas;

    /// <summary>Força horizontal de aceleração ou frenagem da empilhadeira, em kN: fração da carga por eixo sem impacto (6.6.2).</summary>
    public double ForkliftHorizontalForce(ForkliftClass forklift) => _data.Empilhadeiras.FracaoHorizontal * forklift.AxleLoad;

    /// <summary>Faixa ao redor da empilhadeira em que a carga distribuída pode ser desconsiderada, em m (6.6.2, Figura 10).</summary>
    public double ForkliftClearZone => _data.Empilhadeiras.FaixaLivre;

    /// <summary>Categorias de helicóptero (Tabela 16).</summary>
    public IReadOnlyList<HelicopterCategory> HelicopterCategories { get; }

    /// <summary>Pisos industriais (Tabela 17).</summary>
    public IReadOnlyList<IndustrialFloorLoad> IndustrialFloors { get; }

    /// <summary>
    /// Carga adicional para paredes divisórias sem posição definida (6.2, Tabela 11).
    /// </summary>
    /// <param name="wallWeight">Peso próprio da parede acabada, em kN/m.</param>
    /// <param name="floorUseLoad">Carga variável de uso do pavimento, em kN/m².</param>
    public PartitionAllowance PartitionAllowance(double wallWeight, double floorUseLoad)
    {
        if (!(wallWeight >= 0) || !double.IsFinite(wallWeight))
        {
            throw new ArgumentOutOfRangeException(nameof(wallWeight), "O peso da parede precisa ser um número não negativo.");
        }

        var data = _data.Divisorias;
        var source = Ref(data);
        var range = data.Faixas.OrderBy(f => f.PesoParedeAte).FirstOrDefault(f => wallWeight <= f.PesoParedeAte);
        if (range is null)
        {
            return new PartitionAllowance(null, true, true, source);
        }

        var required = floorUseLoad < data.DispensaComCargaDeUsoAPartirDe;
        return new PartitionAllowance(range.Carga, required, false, source);
    }

    /// <summary>
    /// Carga variável em cobertura acessível só para manutenção (6.4). Lajes de cobertura de concreto, mistas ou de
    /// alvenaria estrutural usam a Tabela 10; coberturas com uso usam a Tabela 10 com este valor como mínimo.
    /// </summary>
    /// <param name="slopePercent">Inclinação entre a cumeeira e a extremidade mais baixa, em %.</param>
    /// <param name="kind">Tipo de cobertura.</param>
    public RoofLiveLoad RoofLiveLoad(double slopePercent, RoofKind kind = RoofKind.General)
    {
        var data = _data.Coberturas;
        if (!(slopePercent >= data.InclinacaoMinima))
        {
            throw new ArgumentOutOfRangeException(nameof(slopePercent),
                $"A norma exige inclinação mínima de {data.InclinacaoMinima.ToString(System.Globalization.CultureInfo.GetCultureInfo("pt-BR"))} % nas coberturas.");
        }

        double q;
        if (kind == RoofKind.FlexibleMembrane)
        {
            q = data.CargaMembranaFlexivel;
        }
        else if (kind == RoofKind.PondingVerified)
        {
            q = data.CargaMinima;
        }
        else
        {
            var alpha = slopePercent <= 2.0 ? 1.0 : slopePercent < 3.0 ? 2.0 - 0.5 * slopePercent : 0.5;
            q = Math.Clamp(data.CargaMaxima * alpha, data.CargaMinima, data.CargaMaxima);
        }

        return new RoofLiveLoad(q, data.CargaConcentrada, Ref(data));
    }

    /// <summary>
    /// Inclinação a partir da qual a cobertura dispensa a verificação de empoçamento do Anexo D, em % (6.4).
    /// </summary>
    public double PondingCheckExemptSlope => _data.Coberturas.InclinacaoSemEmpocamento;

    /// <summary>
    /// Categoria de garagem pela altura livre do acesso de veículos (6.6.1). Categoria V (viaturas de bombeiros) não
    /// sai por altura: escolha-a explicitamente quando houver acesso de viatura.
    /// </summary>
    public GarageCategory GarageCategoryForHeight(double clearHeight)
    {
        if (!(clearHeight > 0))
        {
            throw new ArgumentOutOfRangeException(nameof(clearHeight), "A altura livre precisa ser positiva.");
        }

        var byHeight = GarageCategories.Where(c => c.Id != "V").ToList();
        return byHeight.Where(c => c.MaxHeight is { } max && clearHeight <= max).OrderBy(c => c.MaxHeight).FirstOrDefault()
            ?? byHeight.Single(c => c.MaxHeight is null);
    }

    /// <summary>
    /// Forças de impacto em pilar adjacente a via (6.6.1, Tabela 14), decrescendo linearmente com a distância à via
    /// até zero a 10 m. As forças são ações excepcionais e atuam uma de cada vez.
    /// </summary>
    /// <param name="caseId">Caso da tabela: <c>sem-protecao</c>, <c>guia-ate-15</c> ou <c>guia-15-a-50</c>.</param>
    /// <param name="distance">Distância do pilar à via, em m.</param>
    public ColumnImpact ColumnImpact(string caseId, double distance)
    {
        var data = _data.ImpactoEmPilares;
        var item = data.Itens.FirstOrDefault(i => i.Id == caseId)
            ?? throw new ArgumentException($"Caso \"{caseId}\" não existe na Tabela 14.", nameof(caseId));
        if (!(distance >= 0))
        {
            throw new ArgumentOutOfRangeException(nameof(distance), "A distância precisa ser não negativa.");
        }

        var factor = Math.Max(0.0, 1.0 - distance / data.DistanciaAnulacao);
        return new ColumnImpact(item.Id, item.Caso, item.Fx * factor, item.Fy * factor, item.Altura, Ref(data));
    }

    /// <summary>
    /// Categoria de helicóptero pelo peso bruto total (6.7, Tabela 16): a menor categoria que cobre o peso, nunca abaixo
    /// da categoria 1. Peso acima da maior categoria lança exceção.
    /// </summary>
    public HelicopterCategory HelicopterCategoryFor(double grossWeight)
    {
        if (!(grossWeight > 0))
        {
            throw new ArgumentOutOfRangeException(nameof(grossWeight), "O peso bruto precisa ser positivo.");
        }

        return HelicopterCategories.OrderBy(c => c.MaxWeight).FirstOrDefault(c => grossWeight <= c.MaxWeight)
            ?? throw new ArgumentOutOfRangeException(nameof(grossWeight), "Peso bruto acima das categorias da Tabela 16.");
    }

    /// <summary>Carga distribuída do caso 1 de heliponto, em kN/m² (6.7).</summary>
    public double HelipadDistributedLoad => _data.Helipontos.CargaDistribuida;

    /// <summary>Carga distribuída que acompanha as concentradas no caso 2 de heliponto, em kN/m² (6.7).</summary>
    public double HelipadDistributedWithWheels => _data.Helipontos.CargaDistribuidaComConcentradas;

    /// <summary>
    /// Par de cargas concentradas do caso 2 de heliponto (6.7, Figura 11): cada roda ou esqui com 0,75·Qk na área de
    /// pouso, ou 0,5·Qk nas áreas de taxiamento e estacionamento.
    /// </summary>
    /// <param name="grossWeight">Peso bruto total do helicóptero de projeto, em kN.</param>
    /// <param name="taxiing">Verdadeiro para área de taxiamento ou estacionamento.</param>
    public WheelGroup HelipadWheels(double grossWeight, bool taxiing = false)
    {
        var data = _data.Helipontos;
        var category = HelicopterCategoryFor(grossWeight);
        var load = (taxiing ? data.FracaoTaxiamento : data.FracaoPorRoda) * grossWeight;
        return new WheelGroup("Figura 11", 2, load, data.Lado, category.WheelDistance, 0);
    }

    /// <summary>Força horizontal no heliponto e nos suportes, em kN, em qualquer direção, não simultânea com o vento (6.7).</summary>
    public double HelipadHorizontalForce(double grossWeight) => _data.Helipontos.FracaoHorizontal * grossWeight;

    /// <summary>Carga mínima na rede ou grade de proteção do heliponto, em kN/m²: privado ou de hospital, ou público, militar e heliporto (6.7).</summary>
    public double HelipadNetLoad(bool publicUse) => publicUse ? _data.Helipontos.RedePublica : _data.Helipontos.RedePrivada;

    /// <summary>
    /// Carga mínima em área com porta-paletes convencionais (6.10, Tabela 18): 20 kN/m² até 3 m de altura de estoque
    /// mais o acréscimo por metro excedente. Acima de 10 m, devolve o valor de 10 m e marca que é preciso estudo.
    /// </summary>
    /// <param name="areaId"><c>salao-de-vendas</c>, <c>depositos</c> ou <c>centros-de-distribuicao</c>.</param>
    /// <param name="storageHeight">Altura de estoque (pé-direito máximo disponível para empilhamento), em m.</param>
    public PalletRackLoad PalletRackLoad(string areaId, double storageHeight)
    {
        var data = _data.PortaPaletes;
        var item = data.Itens.FirstOrDefault(i => i.Id == areaId)
            ?? throw new ArgumentException($"Área \"{areaId}\" não existe na Tabela 18.", nameof(areaId));
        if (!(storageHeight >= 0))
        {
            throw new ArgumentOutOfRangeException(nameof(storageHeight), "A altura de estoque precisa ser não negativa.");
        }

        var height = Math.Min(storageHeight, data.AlturaMaxima);
        var load = data.CargaBase + item.AcrescimoPorMetro * Math.Max(0.0, height - data.AlturaBase);
        return new PalletRackLoad(item.Id, load, storageHeight > data.AlturaMaxima, Ref(data));
    }

    /// <summary>
    /// Multiplicador αn da Tabela 19 para o n-ésimo piso redutível de um grupo, contado de cima para baixo (6.12).
    /// </summary>
    public double ReductionMultiplier(int floorFromTop)
    {
        if (floorFromTop < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(floorFromTop), "A contagem de pisos começa em 1.");
        }

        return _data.Reducao.Multiplicadores.First(m => m.PisoAte is null || floorFromTop <= m.PisoAte).Alfa;
    }

    /// <summary>
    /// Multiplicadores αn da redução de cargas variáveis para os pavimentos acima de um pilar ou fundação (6.12,
    /// Tabela 19 e Figuras 12 a 14). Cada grupo de pavimentos adjacentes de mesmo uso é contado a partir do seu piso
    /// mais alto; pavimentos não redutíveis ficam com 1,0, não avançam a contagem e não interrompem o grupo; um
    /// pavimento redutível de outro uso começa um grupo novo.
    /// <para>
    /// Vale só para os esforços em pilares e fundações. Em pavimentos com regiões não redutíveis, aplique o
    /// multiplicador só às cargas redutíveis. As reduções adotadas precisam constar nos documentos do projeto.
    /// </para>
    /// </summary>
    /// <param name="floorsTopDown">Pavimentos acima do elemento, do mais alto para o mais baixo.</param>
    /// <returns>Um multiplicador por pavimento, na mesma ordem.</returns>
    public IReadOnlyList<double> ReductionMultipliers(IReadOnlyList<FloorUse> floorsTopDown)
    {
        ArgumentNullException.ThrowIfNull(floorsTopDown);
        var result = new double[floorsTopDown.Count];
        string? group = null;
        var count = 0;
        for (var i = 0; i < floorsTopDown.Count; i++)
        {
            var floor = floorsTopDown[i];
            if (!floor.Reducible)
            {
                result[i] = 1.0;
                continue;
            }

            if (!string.Equals(floor.Use, group, StringComparison.Ordinal))
            {
                group = floor.Use;
                count = 0;
            }

            count++;
            result[i] = ReductionMultiplier(count);
        }

        return result;
    }

    /// <summary>Origem das regras de redução (6.12, Tabela 19).</summary>
    public NormReference ReductionSource => Ref(_data.Reducao);

    private NormReference Ref(Nbr6120.RuleRef rule) => _ref(rule.Item, rule.Tabela);
}

/// <summary>Modo de operação de ponte rolante, para o coeficiente de impacto vertical (NBR 6120:2019, C.1).</summary>
public enum CraneOperation
{
    /// <summary>Ponte monoviga motorizada.</summary>
    SingleGirder,

    /// <summary>Ponte comandada de uma cabine, motorizada.</summary>
    Cab,

    /// <summary>Ponte comandada por controle pendente ou remoto, motorizada.</summary>
    PendantOrRemote,

    /// <summary>Ponte operada manualmente, sem motores.</summary>
    Manual,
}

/// <summary>Força transversal de ponte rolante num lado do caminho de rolamento (NBR 6120:2019, C.2, Tabela C.1).</summary>
/// <param name="Force">Força transversal por lado, em kN: o maior valor dentre os casos aplicáveis.</param>
/// <param name="GoverningCase">Caso que governou (1, 2 ou 3 da Tabela C.1).</param>
/// <param name="Cases">Valor de cada caso aplicável, em kN, na ordem da tabela.</param>
/// <param name="Source">Origem na norma.</param>
public sealed record CraneTransverseForce(double Force, int GoverningCase, IReadOnlyList<double> Cases, NormReference Source);

/// <summary>Fatores de uma situação de atuação de pontes rolantes (NBR 6120:2019, C.3 e C.4, Tabela C.2).</summary>
/// <param name="WithVerticalImpact">Verdadeiro quando as cargas das rodas entram majoradas pelo impacto vertical.</param>
/// <param name="HorizontalFraction">
/// Fração das forças horizontais de todas as pontes da situação. Para duplas e trios, a norma aceita também 100 %
/// das forças de uma ponte só (normalmente a de maior capacidade): verifique as duas alternativas.
/// </param>
/// <param name="Source">Origem na norma.</param>
public sealed record CraneActionFactors(bool WithVerticalImpact, double HorizontalFraction, NormReference Source);

/// <summary>Resultado da verificação de empoçamento progressivo de um elemento de cobertura (NBR 6120:2019, Anexo D).</summary>
/// <param name="EffectiveSlopeDead">Inclinação efetiva sob as cargas permanentes, em % (equação 1); precisa ser de pelo menos 1 %.</param>
/// <param name="EffectiveSlopeDeadAndRain">Inclinação efetiva sob as permanentes e a chuva, em % (equação 2); precisa ser maior que zero.</param>
/// <param name="Passes">Verdadeiro quando as duas condições são atendidas.</param>
/// <param name="Source">Origem na norma.</param>
public sealed record PondingCheck(double EffectiveSlopeDead, double EffectiveSlopeDeadAndRain, bool Passes, NormReference Source);

/// <summary>Regras de pontes rolantes (Anexo C) e de empoçamento progressivo (Anexo D) da ABNT NBR 6120:2019.</summary>
public sealed class Nbr6120Annexes
{
    private readonly Nbr6120.CraneData _crane;
    private readonly Nbr6120.PondingData _ponding;
    private readonly Func<string, string?, NormReference> _ref;

    internal Nbr6120Annexes(Nbr6120.CraneData crane, Nbr6120.PondingData ponding, Func<string, string?, NormReference> reference)
    {
        _crane = crane;
        _ponding = ponding;
        _ref = reference;
    }

    /// <summary>Inclinação efetiva mínima, em %, que a equação 1 do Anexo D exige com a carga permanente.</summary>
    public double PondingMinimumSlope => _ponding.InclinacaoMinima;

    /// <summary>
    /// Estimativa do peso próprio da ponte rolante, com o trole e os dispositivos de içamento (C.1), na unidade da
    /// norma: toneladas. Só para estimativas; o valor de projeto vem do fabricante.
    /// </summary>
    /// <param name="span">Vão da ponte, em m.</param>
    /// <param name="capacity">Carga máxima de içamento, em t.</param>
    public double EstimatedCraneSelfWeight(double span, double capacity)
    {
        if (!(span > 0) || !(capacity > 0))
        {
            throw new ArgumentOutOfRangeException(nameof(span), "O vão e a capacidade precisam ser positivos.");
        }

        return (_crane.PesoProprio.Constante + _crane.PesoProprio.FatorVao * span) * capacity;
    }

    /// <summary>
    /// Coeficiente de impacto vertical das cargas das rodas (C.1), como acréscimo: 0,25 quer dizer 25 %. Vale para os
    /// trilhos, as vigas de rolamento e as ligações deles; pilares e fundações não levam impacto vertical.
    /// </summary>
    public double CraneVerticalImpact(CraneOperation operation) => _crane.ImpactoVertical.Single(r => r.Id == operation switch
    {
        CraneOperation.SingleGirder => "monoviga",
        CraneOperation.Cab => "cabine",
        CraneOperation.PendantOrRemote => "pendente-ou-remoto",
        _ => "manual",
    }).Fator;

    /// <summary>
    /// Força horizontal longitudinal (C.2), em kN: fração da soma das cargas máximas das rodas, sem o impacto
    /// vertical, aplicada no topo de cada trilho, integralmente de cada lado e em cada sentido.
    /// </summary>
    public double CraneLongitudinalForce(double sumOfMaxWheelLoads) => _crane.Longitudinal.Fracao * sumOfMaxWheelLoads;

    /// <summary>Finalidades da Tabela C.1 para o caso 3 das pontes comandadas de cabine (chave e descrição).</summary>
    public IReadOnlyList<(string Id, string Purpose, double Fraction)> CraneTransversePurposes =>
        _crane.Transversal.Parcelas.Select(p => (p.Id, p.Finalidade, p.Fracao)).ToList();

    /// <summary>
    /// Força horizontal transversal por lado do caminho de rolamento (C.2, Tabela C.1), para pontes com trole
    /// motorizado. Controle pendente ou remoto: só o caso 1. Cabine: o maior dos casos 1, 2 e 3. A soma dos dois
    /// lados é o dobro deste valor, repartida pela rigidez de cada lado quando forem diferentes.
    /// </summary>
    /// <param name="operation">Modo de operação (só <see cref="CraneOperation.Cab"/> e <see cref="CraneOperation.PendantOrRemote"/>).</param>
    /// <param name="liftedLoad">Carga içada, em kN.</param>
    /// <param name="trolleyAndHoistWeight">Peso do trole e dos dispositivos de içamento, em kN.</param>
    /// <param name="totalCraneWeight">Peso total da ponte, com trole e dispositivos, em kN (caso 2).</param>
    /// <param name="purposeId">Finalidade da edificação para o caso 3 (ver <see cref="CraneTransversePurposes"/>).</param>
    /// <param name="ingotAndMoldWeight">Peso do lingote e da lingoteira, em kN, só para pontes de estripador.</param>
    public CraneTransverseForce CraneTransverseForce(
        CraneOperation operation, double liftedLoad, double trolleyAndHoistWeight, double totalCraneWeight = 0,
        string purposeId = "geral", double ingotAndMoldWeight = 0)
    {
        if (operation is not (CraneOperation.Cab or CraneOperation.PendantOrRemote))
        {
            throw new ArgumentException("A Tabela C.1 trata só de pontes comandadas de cabine ou por controle pendente ou remoto.", nameof(operation));
        }

        var t = _crane.Transversal;
        var cases = new List<double> { t.FracaoCargaMaisTrole * (liftedLoad + trolleyAndHoistWeight) };
        if (operation == CraneOperation.Cab)
        {
            var share = t.Parcelas.FirstOrDefault(p => p.Id == purposeId)
                ?? throw new ArgumentException($"Finalidade \"{purposeId}\" não existe na Tabela C.1.", nameof(purposeId));
            cases.Add(t.FracaoCargaMaisPonte * (liftedLoad + totalCraneWeight));
            cases.Add(share.Fracao * (purposeId == "estripador" ? ingotAndMoldWeight : liftedLoad));
        }

        var max = cases.Max();
        return new CraneTransverseForce(max, cases.IndexOf(max) + 1, cases, _ref(t.Item, t.Tabela));
    }

    /// <summary>
    /// Fatores da atuação de pontes rolantes (C.3, Tabela C.2): uma ponte sozinha leva impacto vertical e 100 % das
    /// forças horizontais; duplas e trios entram sem impacto e com 50 % das forças horizontais de todas (ou 100 % das
    /// de uma ponte). Pátios de placas e casos de operação mais rigorosa pedem o impacto na ponte de maior capacidade.
    /// </summary>
    /// <param name="cranes">Número de pontes atuando juntas na situação (1, 2 ou 3).</param>
    public CraneActionFactors CraneJointAction(int cranes)
    {
        if (cranes is < 1 or > 3)
        {
            throw new ArgumentOutOfRangeException(nameof(cranes), "A Tabela C.2 trata de uma, duas ou três pontes atuando juntas.");
        }

        var data = _crane.AtuacaoConjunta;
        return cranes == 1
            ? new CraneActionFactors(true, 1.0, _ref(data.Item, data.Tabela))
            : new CraneActionFactors(false, data.FracaoHorizontalDupla, _ref(data.Item, data.Tabela));
    }

    /// <summary>Fatores para a fadiga (C.4): em cada caminho, só a ponte de maior capacidade, com impacto e 50 % das forças horizontais.</summary>
    public CraneActionFactors CraneFatigue => new(true, _crane.Fadiga.FracaoHorizontal, _ref(_crane.Fadiga.Item, null));

    /// <summary>
    /// Verificação de empoçamento progressivo de um elemento da cobertura perpendicular às bordas (Anexo D,
    /// equações 1 e 2), com a correção da equação 3 quando há elemento secundário paralelo à borda.
    /// <para>
    /// O último termo das equações (g·L³/24EI, a rotação no apoio de viga biapoiada com carga uniforme) sai em
    /// radianos; o Reação o converte para % (× 100) para somá-lo às inclinações em %, como pedem as unidades da
    /// própria norma. O termo da contraflecha é usado como impresso (0,24·cf/L, com cf em mm e L em m, já em %).
    /// </para>
    /// </summary>
    /// <param name="designSlope">Inclinação de projeto id, em %.</param>
    /// <param name="camber">Contraflecha cf, em mm (zero quando não há).</param>
    /// <param name="span">Vão L do elemento, em m.</param>
    /// <param name="deadLoad">Carga permanente g, com o peso próprio, em kN/m².</param>
    /// <param name="rainIntensity">Intensidade pluviométrica p, em mm/h (período de retorno de 100 anos e duração de 15 min).</param>
    /// <param name="elasticModulus">Módulo de elasticidade E, em kN/m².</param>
    /// <param name="inertiaPerWidth">Momento de inércia efetivo I por metro de largura tributária, em m⁴/m.</param>
    /// <param name="truss">Verdadeiro para treliça: a norma manda usar 0,85·I.</param>
    /// <param name="secondaryDeflection">Deslocamento máximo a do elemento secundário paralelo à borda, em m (equação 3); zero quando não há.</param>
    /// <param name="secondaryDistance">Distância e entre o elemento secundário e a borda, em m (equação 3).</param>
    public PondingCheck PondingCheck(
        double designSlope, double camber, double span, double deadLoad, double rainIntensity, double elasticModulus,
        double inertiaPerWidth, bool truss = false, double secondaryDeflection = 0, double secondaryDistance = 0)
    {
        if (!(span > 0) || !(elasticModulus > 0) || !(inertiaPerWidth > 0))
        {
            throw new ArgumentOutOfRangeException(nameof(span), "Vão, módulo de elasticidade e inércia precisam ser positivos.");
        }

        if (secondaryDeflection > 0 && !(secondaryDistance > 0))
        {
            throw new ArgumentOutOfRangeException(nameof(secondaryDistance), "Informe a distância do elemento secundário à borda.");
        }

        var p = _ponding;
        var stiffness = 24 * elasticModulus * inertiaPerWidth * (truss ? p.FatorTrelica : 1.0);
        var slope = designSlope - (secondaryDeflection > 0 ? secondaryDeflection * 100 / secondaryDistance : 0);
        var basis = slope + p.FatorContraflecha * camber / span;
        var dead = basis - 100 * deadLoad * Math.Pow(span, 3) / stiffness;
        var rain = basis - 100 * (deadLoad + p.FatorChuva * rainIntensity) * Math.Pow(span, 3) / stiffness;
        return new PondingCheck(dead, rain, dead >= p.InclinacaoMinima && rain > 0, _ref(p.Item, null));
    }
}
