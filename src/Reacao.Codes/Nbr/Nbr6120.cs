using System.Globalization;
using System.Text;

namespace Reacao.Codes.Nbr;

/// <summary>Carga variável de uso e ocupação de um local, da ABNT NBR 6120.</summary>
/// <param name="Id">Identificador estável do registro.</param>
/// <param name="Group">Tipo de edificação ou de área.</param>
/// <param name="Place">Local dentro da edificação.</param>
/// <param name="Distributed">Carga uniformemente distribuída, em kN/m².</param>
/// <param name="Concentrated">Carga concentrada, em kN; nulo quando a tabela não indica valor numérico.</param>
/// <param name="Note">Condição de aplicação resumida (redação própria); nulo quando não há. As notas completas estão na norma.</param>
/// <param name="ReductionAllowed">Falso quando a tabela não permite a redução de cargas variáveis para o local.</param>
/// <param name="Source">Tabela de origem.</param>
public sealed record UseLoad(
    string Id, string Group, string Place, double Distributed, double? Concentrated, string? Note, bool ReductionAllowed, NormReference Source);

/// <summary>Peso específico aparente de um material de construção, da ABNT NBR 6120.</summary>
/// <param name="Id">Identificador estável do registro.</param>
/// <param name="Group">Grupo de materiais.</param>
/// <param name="Material">Material.</param>
/// <param name="Weight">Peso específico adotado, em kN/m³.</param>
/// <param name="Minimum">Limite inferior da faixa da tabela, quando há.</param>
/// <param name="Maximum">Limite superior da faixa da tabela, quando há.</param>
/// <param name="Source">Tabela de origem.</param>
public sealed record MaterialWeight(string Id, string Group, string Material, double Weight, double? Minimum, double? Maximum, NormReference Source);

/// <summary>Peso específico aparente médio de material de armazenagem (NBR 6120:2019, Anexo A, Tabela A.1).</summary>
/// <param name="Id">Identificador estável do registro.</param>
/// <param name="Class">Classe da tabela (materiais de construção, combustíveis sólidos, produtos agrícolas…).</param>
/// <param name="Subgroup">Subgrupo dentro da classe; nulo quando não há.</param>
/// <param name="Material">Material.</param>
/// <param name="Weight">Peso específico aparente adotado, em kN/m³ (o valor médio quando a tabela dá faixa).</param>
/// <param name="Minimum">Limite inferior da faixa, quando há.</param>
/// <param name="Maximum">Limite superior da faixa, quando há.</param>
/// <param name="FrictionAngle">Ângulo de atrito interno, em graus; nulo quando a tabela não indica.</param>
/// <param name="FrictionAngleMinimum">Limite inferior da faixa do ângulo de atrito, quando há.</param>
/// <param name="FrictionAngleMaximum">Limite superior da faixa do ângulo de atrito, quando há.</param>
/// <param name="Source">Tabela de origem.</param>
public sealed record StoredMaterial(
    string Id, string Class, string? Subgroup, string Material, double Weight, double? Minimum, double? Maximum,
    double? FrictionAngle, double? FrictionAngleMinimum, double? FrictionAngleMaximum, NormReference Source);

/// <summary>
/// Peso de um componente construtivo (alvenaria, divisória, revestimento, telha, telhado, enchimento, forro, tubo),
/// da ABNT NBR 6120. A unidade varia com a tabela: por área, por volume ou por comprimento.
/// </summary>
/// <param name="Id">Identificador estável do registro.</param>
/// <param name="Group">Família do componente (alvenaria estrutural, telhas, forros…).</param>
/// <param name="Component">Componente.</param>
/// <param name="Variant">Variação dentro do componente (espessura, revestimento, schedule); nulo quando há uma só.</param>
/// <param name="Weight">Peso, na unidade de <paramref name="Unit"/>.</param>
/// <param name="Unit">Unidade do peso: <c>kN/m²</c>, <c>kN/m³</c> ou <c>kN/m</c>.</param>
/// <param name="Thickness">Espessura nominal do elemento, em cm, quando a tabela a indica como número.</param>
/// <param name="CoatingPerFace">Espessura de revestimento por face, em cm (alvenarias); nulo nas demais tabelas.</param>
/// <param name="Minimum">Limite inferior da faixa da tabela, quando há.</param>
/// <param name="Maximum">Limite superior da faixa da tabela, quando há.</param>
/// <param name="Note">Condição de aplicação resumida (redação própria); nulo quando não há.</param>
/// <param name="Source">Tabela de origem.</param>
public sealed record ComponentWeight(
    string Id, string Group, string Component, string? Variant, double Weight, string Unit, double? Thickness, double? CoatingPerFace,
    double? Minimum, double? Maximum, string? Note, NormReference Source);

/// <summary>
/// ABNT NBR 6120 — Ações para o cálculo de estruturas de edificações: cargas de uso, pesos específicos e pesos de
/// componentes construtivos como dados consultáveis (ADR 0041). Valores em kN e m, cada um com a tabela de origem. A consulta não lança cargas no
/// modelo: a interface mostra a lista, o usuário escolhe e o valor vai para a carga que ele cria.
/// </summary>
public sealed class Nbr6120
{
    private static readonly Lazy<Nbr6120> Lazy2019 = new(() => new Nbr6120(EmbeddedData.Read<Data>("nbr6120-2019.json")));

    private Nbr6120(Data data)
    {
        Id = data.Id;
        Designation = data.Norma;
        Edition = data.Edicao;
        Title = data.Titulo;
        DataSource = data.Fonte;
        Status = data.Conferencia == "conferida" ? DataStatus.Reviewed : DataStatus.PendingReview;
        NormReference Ref(string item, string? table) => new(data.Norma, data.Edicao, item, table);
        UseLoads = data.CargasDeUso.Select(r => new UseLoad(r.Id, r.Grupo, r.Local, r.Q, r.QConcentrada, r.Observacao, r.ReducaoPermitida, Ref(r.Item, r.Tabela))).ToList();
        MaterialWeights = data.PesosEspecificos
            .Select(r => new MaterialWeight(r.Id, r.Grupo, r.Material, r.Peso, r.Min, r.Max, Ref(r.Item, r.Tabela))).ToList();
        Components = data.Componentes
            .Select(r => new ComponentWeight(
                r.Id, r.Grupo, r.Componente, r.Variante, r.Peso, r.Unidade, r.Espessura, r.Revestimento, r.Min, r.Max, r.Observacao, Ref(r.Item, r.Tabela)))
            .ToList();
        StoredMaterials = data.MateriaisDeArmazenagem
            .Select(r => new StoredMaterial(
                r.Id, r.Classe, r.Subgrupo, r.Material, r.Peso, r.Min, r.Max, r.Atrito, r.AtritoMin, r.AtritoMax, Ref(r.Item, r.Tabela)))
            .ToList();
        Rules = new Nbr6120Rules(data.Secao6, Ref);
    }

    /// <summary>Edição de 2019 da norma.</summary>
    public static Nbr6120 Edition2019 => Lazy2019.Value;

    /// <summary>Identificador estável (por exemplo <c>NBR6120:2019</c>).</summary>
    public string Id { get; }

    public string Designation { get; }

    public string Edition { get; }

    public string Title { get; }

    /// <summary>Situação dos dados cadastrados.</summary>
    public DataStatus Status { get; }

    /// <summary>De onde vieram os dados e o que falta cadastrar ou conferir.</summary>
    public string DataSource { get; }

    /// <summary>Cargas de uso cadastradas.</summary>
    public IReadOnlyList<UseLoad> UseLoads { get; }

    /// <summary>Pesos específicos cadastrados.</summary>
    public IReadOnlyList<MaterialWeight> MaterialWeights { get; }

    /// <summary>
    /// Regras e tabelas de cargas variáveis da seção 6 além das cargas de uso (Tabelas 11 a 19): divisórias,
    /// guarda-corpos, coberturas, garagens, empilhadeiras, helipontos, pisos industriais, porta-paletes e redução.
    /// </summary>
    public Nbr6120Rules Rules { get; }

    /// <summary>
    /// Pesos específicos de materiais de armazenagem (Anexo A, Tabela A.1), para usar na falta de determinação
    /// experimental. Para silos e funis, a norma recomenda consultar normas específicas.
    /// </summary>
    public IReadOnlyList<StoredMaterial> StoredMaterials { get; }

    /// <summary>Materiais de armazenagem cuja classe, subgrupo ou nome contém todas as palavras do texto.</summary>
    public IReadOnlyList<StoredMaterial> SearchStoredMaterials(string text) =>
        StoredMaterials.Where(m => Matches(text, m.Class, m.Subgroup ?? string.Empty, m.Material)).ToList();

    /// <summary>Pesos de componentes construtivos cadastrados (Tabelas 2 a 9).</summary>
    public IReadOnlyList<ComponentWeight> Components { get; }

    /// <summary>Componente construtivo pelo identificador, ou nulo.</summary>
    public ComponentWeight? FindComponent(string id) => Components.FirstOrDefault(c => c.Id == id);

    /// <summary>Componentes cujo grupo, nome ou variação contém todas as palavras do texto.</summary>
    public IReadOnlyList<ComponentWeight> SearchComponents(string text) =>
        Components.Where(c => Matches(text, c.Group, c.Component, c.Variant ?? string.Empty)).ToList();

    /// <summary>Carga de uso pelo identificador, ou nulo.</summary>
    public UseLoad? FindUseLoad(string id) => UseLoads.FirstOrDefault(u => u.Id == id);

    /// <summary>Peso específico pelo identificador, ou nulo.</summary>
    public MaterialWeight? FindMaterialWeight(string id) => MaterialWeights.FirstOrDefault(m => m.Id == id);

    /// <summary>Cargas de uso cujo grupo ou local contém todas as palavras do texto (sem diferenciar maiúsculas nem acentos).</summary>
    public IReadOnlyList<UseLoad> SearchUseLoads(string text) => UseLoads.Where(u => Matches(text, u.Group, u.Place)).ToList();

    /// <summary>Pesos específicos cujo grupo ou material contém todas as palavras do texto.</summary>
    public IReadOnlyList<MaterialWeight> SearchMaterialWeights(string text) =>
        MaterialWeights.Where(m => Matches(text, m.Group, m.Material)).ToList();

    private static bool Matches(string text, params string[] fields)
    {
        var haystack = Fold(string.Join(" ", fields));
        return Fold(text).Split(' ', StringSplitOptions.RemoveEmptyEntries).All(word => haystack.Contains(word, StringComparison.Ordinal));
    }

    private static string Fold(string text)
    {
        var builder = new StringBuilder();
        foreach (var c in text.ToLowerInvariant().Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
            {
                builder.Append(c);
            }
        }

        return builder.ToString();
    }

    internal sealed class Data
    {
        public string Id { get; set; } = string.Empty;
        public string Norma { get; set; } = string.Empty;
        public string Edicao { get; set; } = string.Empty;
        public string Titulo { get; set; } = string.Empty;
        public string Conferencia { get; set; } = string.Empty;
        public string Fonte { get; set; } = string.Empty;
        public List<UseRow> CargasDeUso { get; set; } = new();
        public List<WeightRow> PesosEspecificos { get; set; } = new();
        public List<ComponentRow> Componentes { get; set; } = new();
        public List<StoredRow> MateriaisDeArmazenagem { get; set; } = new();
        public Section6Data Secao6 { get; set; } = new();
    }

    internal sealed class StoredRow
    {
        public string Id { get; set; } = string.Empty;
        public string Classe { get; set; } = string.Empty;
        public string? Subgrupo { get; set; }
        public string Material { get; set; } = string.Empty;
        public double Peso { get; set; }
        public double? Min { get; set; }
        public double? Max { get; set; }
        public double? Atrito { get; set; }
        public double? AtritoMin { get; set; }
        public double? AtritoMax { get; set; }
        public string Item { get; set; } = string.Empty;
        public string Tabela { get; set; } = string.Empty;
    }

    internal class RuleRef
    {
        public string Item { get; set; } = string.Empty;
        public string? Tabela { get; set; }
    }

    internal sealed class Section6Data
    {
        public PartitionData Divisorias { get; set; } = new();
        public BarrierData GuardaCorpos { get; set; } = new();
        public RoofData Coberturas { get; set; } = new();
        public GarageData Garagens { get; set; } = new();
        public ImpactData ImpactoEmPilares { get; set; } = new();
        public ForkliftData Empilhadeiras { get; set; } = new();
        public HelipadData Helipontos { get; set; } = new();
        public IndustrialData PisosIndustriais { get; set; } = new();
        public PalletData PortaPaletes { get; set; } = new();
        public ReductionData Reducao { get; set; } = new();
        public CraneData PontesRolantes { get; set; } = new();
        public PondingData Empocamento { get; set; } = new();
    }

    internal sealed class CraneData : RuleRef
    {
        public CraneSelfWeightData PesoProprio { get; set; } = new();
        public List<CraneImpactRow> ImpactoVertical { get; set; } = new();
        public CraneFractionData Longitudinal { get; set; } = new();
        public CraneTransverseData Transversal { get; set; } = new();
        public CraneJointData AtuacaoConjunta { get; set; } = new();
        public CraneFatigueData Fadiga { get; set; } = new();
    }

    internal sealed class CraneSelfWeightData : RuleRef
    {
        public double Constante { get; set; }
        public double FatorVao { get; set; }
    }

    internal sealed class CraneImpactRow
    {
        public string Id { get; set; } = string.Empty;
        public string Operacao { get; set; } = string.Empty;
        public double Fator { get; set; }
    }

    internal sealed class CraneFractionData : RuleRef
    {
        public double Fracao { get; set; }
    }

    internal sealed class CraneTransverseData : RuleRef
    {
        public double FracaoCargaMaisTrole { get; set; }
        public double FracaoCargaMaisPonte { get; set; }
        public List<CraneShareRow> Parcelas { get; set; } = new();
    }

    internal sealed class CraneShareRow
    {
        public string Id { get; set; } = string.Empty;
        public string Finalidade { get; set; } = string.Empty;
        public double Fracao { get; set; }
    }

    internal sealed class CraneJointData : RuleRef
    {
        public double FracaoHorizontalDupla { get; set; }
    }

    internal sealed class CraneFatigueData : RuleRef
    {
        public double FracaoHorizontal { get; set; }
    }

    internal sealed class PondingData : RuleRef
    {
        public double InclinacaoMinima { get; set; }
        public double FatorContraflecha { get; set; }
        public double FatorChuva { get; set; }
        public double FatorTrelica { get; set; }
    }

    internal sealed class PartitionData : RuleRef
    {
        public double DispensaComCargaDeUsoAPartirDe { get; set; }
        public List<PartitionRange> Faixas { get; set; } = new();
    }

    internal sealed class PartitionRange
    {
        public double PesoParedeAte { get; set; }
        public double Carga { get; set; }
    }

    internal sealed class BarrierData : RuleRef
    {
        public double AlturaDeAplicacao { get; set; }
        public double ForcaEventosExtremos { get; set; }
        public double ForcaDeCalculoAncoragem { get; set; }
        public List<BarrierRow> Itens { get; set; } = new();
    }

    internal sealed class BarrierRow
    {
        public string Id { get; set; } = string.Empty;
        public string Local { get; set; } = string.Empty;
        public double Forca { get; set; }
        public bool EventosExtremos { get; set; }
    }

    internal sealed class RoofData : RuleRef
    {
        public double InclinacaoMinima { get; set; }
        public double CargaMaxima { get; set; }
        public double CargaMinima { get; set; }
        public double CargaMembranaFlexivel { get; set; }
        public double CargaConcentrada { get; set; }
        public double InclinacaoSemEmpocamento { get; set; }
    }

    internal sealed class GarageData : RuleRef
    {
        public double ForcaGuardaCorpoVeiculo { get; set; }
        public double AlturaForcaGuardaCorpoVeiculo { get; set; }
        public double FatorPilarProximoARampa { get; set; }
        public List<GarageRow> Categorias { get; set; } = new();
    }

    internal sealed class GarageRow
    {
        public string Id { get; set; } = string.Empty;
        public double? PbtMinimo { get; set; }
        public double? PbtMaximo { get; set; }
        public double Carga { get; set; }
        public double? AlturaMinima { get; set; }
        public double? AlturaMaxima { get; set; }
        public List<WheelRow> Concentradas { get; set; } = new();
        public double Fx { get; set; }
        public double Fy { get; set; }
        public double AlturaForcas { get; set; }
        public string? Observacao { get; set; }
    }

    internal sealed class WheelRow
    {
        public string? Figura { get; set; }
        public int Rodas { get; set; }
        public double CargaPorRoda { get; set; }
        public double Lado { get; set; }
        public double Bitola { get; set; }
        public double DistanciaEntreEixos { get; set; }
    }

    internal sealed class ImpactData : RuleRef
    {
        public double DistanciaAnulacao { get; set; }
        public List<ImpactRow> Itens { get; set; } = new();
    }

    internal sealed class ImpactRow
    {
        public string Id { get; set; } = string.Empty;
        public string Caso { get; set; } = string.Empty;
        public double Fx { get; set; }
        public double Fy { get; set; }
        public double Altura { get; set; }
    }

    internal sealed class ForkliftData : RuleRef
    {
        public double ImpactoRodasPneumaticas { get; set; }
        public double ImpactoRodasRigidas { get; set; }
        public double FracaoHorizontal { get; set; }
        public double FaixaLivre { get; set; }
        public double TaraMaxima { get; set; }
        public List<ForkliftRow> Classes { get; set; } = new();
    }

    internal sealed class ForkliftRow
    {
        public string Id { get; set; } = string.Empty;
        public double Tara { get; set; }
        public double CargaDeElevacao { get; set; }
        public double CargaPorEixo { get; set; }
        public double DistanciaEntreRodas { get; set; }
        public double Largura { get; set; }
        public double Comprimento { get; set; }
    }

    internal sealed class HelipadData : RuleRef
    {
        public double CargaDistribuida { get; set; }
        public double CargaDistribuidaComConcentradas { get; set; }
        public double FracaoPorRoda { get; set; }
        public double FracaoTaxiamento { get; set; }
        public double FracaoHorizontal { get; set; }
        public double Lado { get; set; }
        public double RedePrivada { get; set; }
        public double RedePublica { get; set; }
        public List<HelicopterRow> Categorias { get; set; } = new();
    }

    internal sealed class HelicopterRow
    {
        public string Id { get; set; } = string.Empty;
        public double PesoMinimo { get; set; }
        public double PesoMaximo { get; set; }
        public double Distancia { get; set; }
    }

    internal sealed class IndustrialData : RuleRef
    {
        public List<IndustrialRow> Itens { get; set; } = new();
    }

    internal sealed class IndustrialRow
    {
        public string Id { get; set; } = string.Empty;
        public string Uso { get; set; } = string.Empty;
        public double Carga { get; set; }
        public double Concentrada { get; set; }
        public double LadoX { get; set; }
        public double LadoY { get; set; }
    }

    internal sealed class PalletData : RuleRef
    {
        public double CargaBase { get; set; }
        public double AlturaBase { get; set; }
        public double AlturaMaxima { get; set; }
        public List<PalletRow> Itens { get; set; } = new();
    }

    internal sealed class PalletRow
    {
        public string Id { get; set; } = string.Empty;
        public string Area { get; set; } = string.Empty;
        public double AcrescimoPorMetro { get; set; }
    }

    internal sealed class ReductionData : RuleRef
    {
        public List<ReductionRow> Multiplicadores { get; set; } = new();
    }

    internal sealed class ReductionRow
    {
        public int? PisoAte { get; set; }
        public double Alfa { get; set; }
    }

    internal sealed class ComponentRow
    {
        public string Id { get; set; } = string.Empty;
        public string Grupo { get; set; } = string.Empty;
        public string Componente { get; set; } = string.Empty;
        public string? Variante { get; set; }
        public double Peso { get; set; }
        public string Unidade { get; set; } = string.Empty;
        public double? Espessura { get; set; }
        public double? Revestimento { get; set; }
        public double? Min { get; set; }
        public double? Max { get; set; }
        public string? Observacao { get; set; }
        public string Item { get; set; } = string.Empty;
        public string Tabela { get; set; } = string.Empty;
    }

    internal sealed class UseRow
    {
        public string Id { get; set; } = string.Empty;
        public string Grupo { get; set; } = string.Empty;
        public string Local { get; set; } = string.Empty;
        public double Q { get; set; }
        public double? QConcentrada { get; set; }
        public string? Observacao { get; set; }
        public bool ReducaoPermitida { get; set; } = true;
        public string Item { get; set; } = string.Empty;
        public string Tabela { get; set; } = string.Empty;
    }

    internal sealed class WeightRow
    {
        public string Id { get; set; } = string.Empty;
        public string Grupo { get; set; } = string.Empty;
        public string Material { get; set; } = string.Empty;
        public double Peso { get; set; }
        public double? Min { get; set; }
        public double? Max { get; set; }
        public string Item { get; set; } = string.Empty;
        public string Tabela { get; set; } = string.Empty;
    }
}
