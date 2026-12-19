using Reacao.Codes.Nbr;

namespace Reacao.Codes.Concrete;

/// <summary>Classe de agressividade ambiental (ABNT NBR 6118:2023, item 6.4.2, Tabela 6.1).</summary>
public enum ExposureClass { I, II, III, IV }

/// <summary>Concreto armado ou protendido: muda as Tabelas 7.1 e 7.2.</summary>
public enum ConcreteKind { Reinforced, Prestressed }

/// <summary>Elemento da Tabela 7.2 (cobrimento nominal).</summary>
public enum CoverElement { Slab, BeamOrColumn, SoilContact }

/// <summary>Combinação para os coeficientes de ponderação das resistências (Tabela 12.1 e item 12.4.2).</summary>
public enum DesignSituation { Normal, SpecialOrConstruction, Exceptional, Service }

/// <summary>
/// Critérios de durabilidade e ponderação da ABNT NBR 6118:2023: classe mínima e relação água/cimento (Tabela 7.1),
/// cobrimento nominal (Tabela 7.2) e γc e γs (Tabela 12.1). Valores no arquivo <c>nbr6118-2023.json</c>, com item e
/// tabela de origem (ADR 0041). Situação dos dados em <see cref="DataStatus"/>; enquanto for <c>pendente</c>, quem
/// usa deve levar o aviso <c>DADOS_A_CONFERIR</c>.
/// </summary>
public static class Nbr6118
{
    public const string Id = "NBR6118:2023";

    private static readonly Lazy<Data> Table = new(() => EmbeddedData.Read<Data>("nbr6118-2023.json"));

    /// <summary><c>pendente</c> ou <c>conferida</c> (ADR 0041, decisão 5).</summary>
    public static string DataStatus => Table.Value.Conferencia;

    /// <summary>O que foi conferido e contra o quê.</summary>
    public static string DataSource => Table.Value.Fonte;

    /// <summary>Classe mínima do concreto, como fck em MPa (Tabela 7.1).</summary>
    public static double MinFckMPa(ConcreteKind kind, ExposureClass exposure) => Quality(kind).FckMin[(int)exposure];

    /// <summary>Relação água/cimento máxima, em massa (Tabela 7.1).</summary>
    public static double MaxWaterCementRatio(ConcreteKind kind, ExposureClass exposure) => Quality(kind).AcMax[(int)exposure];

    /// <summary>
    /// Cobrimento nominal em metros (Tabela 7.2, que já soma Δc = 10 mm). Com controle rigoroso de execução
    /// (item 7.4.7.4) usa-se Δc = 5 mm. O resultado nunca fica abaixo do diâmetro da barra nem do diâmetro
    /// equivalente do feixe (item 7.4.7.5).
    /// </summary>
    /// <param name="barDiameterMm">Maior diâmetro de barra ou feixe, em mm (0 para ignorar).</param>
    public static double NominalCover(ConcreteKind kind, CoverElement element, ExposureClass exposure,
        bool rigorousControl = false, double barDiameterMm = 0)
    {
        var cover = Table.Value.Cobrimento;
        var key = element switch
        {
            CoverElement.Slab => "laje",
            CoverElement.BeamOrColumn => "viga-pilar",
            _ => "contato-solo",
        };
        var row = cover.Linhas.FirstOrDefault(l => l.Tipo == KindKey(kind) && l.Elemento == key)
            ?? throw new ArgumentException($"A Tabela 7.2 não tem a linha \"{key}\" para concreto {KindKey(kind)}.", nameof(element));
        var mm = row.Mm[(int)exposure] - (rigorousControl ? cover.DeltaC - cover.DeltaCControleRigoroso : 0);
        return Math.Max(mm, barDiameterMm) / 1000;
    }

    /// <summary>Dimensão máxima do agregado graúdo, em metros: até 1,2 vez o cobrimento nominal (item 7.4.7.6).</summary>
    public static double MaxAggregateSize(double nominalCover) => 1.2 * nominalCover;

    /// <summary>γc da combinação (Tabela 12.1; 1,0 no serviço, item 12.4.2).</summary>
    public static double GammaC(DesignSituation situation) => Factors(situation).GammaC;

    /// <summary>γs da combinação (Tabela 12.1; 1,0 no serviço, item 12.4.2).</summary>
    public static double GammaS(DesignSituation situation) => Factors(situation).GammaS;

    /// <summary>Resistência de cálculo do aço fyd = fyk/γs (item 12.3.1), nas unidades de <paramref name="fyk"/>.</summary>
    public static double Fyd(double fyk, DesignSituation situation = DesignSituation.Normal) => fyk / GammaS(situation);

    private static string KindKey(ConcreteKind kind) => kind == ConcreteKind.Reinforced ? "armado" : "protendido";

    private static QualityRow Quality(ConcreteKind kind) => Table.Value.Qualidade.First(q => q.Tipo == KindKey(kind));

    private static FactorRow Factors(DesignSituation situation)
    {
        var key = situation switch
        {
            DesignSituation.Normal => "normal",
            DesignSituation.SpecialOrConstruction => "especial-ou-construcao",
            DesignSituation.Exceptional => "excepcional",
            _ => "servico",
        };
        return Table.Value.Ponderacao.First(p => p.Combinacao == key);
    }

    private sealed record Data(string Conferencia, string Fonte, List<QualityRow> Qualidade, CoverData Cobrimento, List<FactorRow> Ponderacao);
    private sealed record QualityRow(string Tipo, double[] AcMax, double[] FckMin);
    private sealed record CoverData(double DeltaC, double DeltaCControleRigoroso, List<CoverRow> Linhas);
    private sealed record CoverRow(string Tipo, string Elemento, double[] Mm);
    private sealed record FactorRow(string Combinacao, double GammaC, double GammaS);
}
