namespace Reacao.Core.Model;

/// <summary>Tipo de fundação do módulo Fundações (ADR 0131; no arquivo desde o formato 24, ADR 0248).</summary>
public enum FoundationKind
{
    /// <summary>Sapata isolada, um pilar.</summary>
    Footing,

    /// <summary>Sapata de divisa com viga alavanca até o pilar de <see cref="Foundation.LeverNode"/>.</summary>
    EdgeFooting,

    /// <summary>Sapata associada de dois pilares.</summary>
    CombinedFooting,

    /// <summary>Bloco sobre estacas.</summary>
    PileCap,
}

/// <summary>Pilar que nasce na fundação: nó de apoio e dimensões ap (na direção a) e bp (m).</summary>
public sealed record FoundationColumn(int Node, double Ap, double Bp);

/// <summary>Estaca do bloco: posição em planta (m) nos eixos a e b do bloco, a partir do centro.</summary>
public sealed record FoundationPile(double X, double Y);

/// <summary>
/// Armadura adotada numa posição da fundação: <paramref name="Position"/> é livre para a tela (por exemplo "a", "b",
/// "superior", "tirante x"); diâmetro (m), quantidade de barras e espaçamento (m) quando a armadura é distribuída.
/// </summary>
public sealed record FoundationBars(string Position, double Diameter, int Count, double? Spacing = null);

/// <summary>
/// Fundação gravada no modelo (formato 24, ADR 0248): tipo, pilares, dimensões, materiais, solo ou estacas e as
/// armaduras adotadas. Só números (m, kN, kN/m²) e nomes; o cálculo fica em <c>Reacao.Codes.Concrete.Foundations</c>.
/// </summary>
/// <param name="Id">Número da fundação.</param>
/// <param name="Kind">Tipo.</param>
/// <param name="Columns">Pilares: um, ou dois na sapata associada.</param>
/// <param name="A">Dimensão a (m).</param>
/// <param name="B">Dimensão b (m).</param>
/// <param name="H">Altura (m).</param>
/// <param name="Cover">Cobrimento nominal da armadura de baixo (m).</param>
/// <param name="Fck">f_ck (kN/m²).</param>
public sealed record Foundation(int Id, FoundationKind Kind, IReadOnlyList<FoundationColumn> Columns, double A, double B, double H, double Cover, double Fck)
{
    /// <summary>Giro do eixo a em relação a +X (rad).</summary>
    public double Rotation { get; init; }

    /// <summary>Centro da fundação em planta, deslocado do primeiro pilar (m); zero = centrada. Na de divisa é a excentricidade.</summary>
    public double OffsetX { get; init; }

    /// <summary>Ver <see cref="OffsetX"/>.</summary>
    public double OffsetY { get; init; }

    /// <summary>Tensão admissível do solo (kN/m², serviço). Obrigatória nas sapatas.</summary>
    public double? SoilPressure { get; init; }

    /// <summary>Altura do aterro sobre a fundação, a partir do topo da sapata ou do bloco (m; formato 38, ADR 0262). Nula = sem aterro.</summary>
    public double? FillHeight { get; init; }

    /// <summary>Peso específico do solo do aterro (kN/m³); nulo com altura informada = o padrão de quem calcula (18).</summary>
    public double? FillUnitWeight { get; init; }

    /// <summary>Coeficiente de atrito base–solo μ = tg δ (formato 42, ADR 0266); nulo = não informado.</summary>
    public double? SoilFriction { get; init; }

    /// <summary>Nó do pilar interno que recebe a viga alavanca (sapata de divisa).</summary>
    public int? LeverNode { get; init; }

    /// <summary>Estacas (bloco).</summary>
    public IReadOnlyList<FoundationPile>? Piles { get; init; }

    /// <summary>Diâmetro da estaca (m, bloco).</summary>
    public double? PileDiameter { get; init; }

    /// <summary>Carga admissível de uma estaca (kN, serviço; bloco).</summary>
    public double? PileCapacity { get; init; }

    /// <summary>Nome do aço das armaduras (por exemplo "CA-50"); nulo = o padrão da tela.</summary>
    public string? Steel { get; init; }

    /// <summary>Armaduras adotadas.</summary>
    public IReadOnlyList<FoundationBars>? Bars { get; init; }

    /// <summary>Nós de apoio a que a fundação se refere.</summary>
    public IEnumerable<int> Nodes => Columns.Select(c => c.Node).Concat(LeverNode is { } n ? [n] : []);

    /// <summary>Confere os valores do tipo; devolve os problemas (vazio quando está certo).</summary>
    public IReadOnlyList<string> Validate()
    {
        var what = $"Fundação {Id}";
        var errors = new List<string>();
        void Positive(double? value, string name)
        {
            if (!(value > 0) || double.IsInfinity(value.Value))
                errors.Add($"{what}: informe {name} maior que zero.");
        }

        Positive(A, "a");
        Positive(B, "b");
        Positive(H, "a altura");
        Positive(Cover, "o cobrimento");
        Positive(Fck, "o f_ck");
        if (Cover >= H) errors.Add($"{what}: o cobrimento precisa ser menor que a altura.");
        if (!double.IsFinite(Rotation) || !double.IsFinite(OffsetX) || !double.IsFinite(OffsetY)) errors.Add($"{what}: posição inválida.");
        if (FillHeight is { } fh && !(fh >= 0 && double.IsFinite(fh)) || FillUnitWeight is { } fw && !(fw > 0 && double.IsFinite(fw)))
            errors.Add($"{what}: a altura do aterro não pode ser negativa e o peso específico do aterro precisa ser maior que zero.");
        if (SoilFriction is { } mu && !(mu > 0 && mu <= 1))
            errors.Add($"{what}: o coeficiente de atrito base–solo vai de 0 (exclusive) a 1.");
        if (Columns.Count != (Kind == FoundationKind.CombinedFooting ? 2 : 1))
            errors.Add($"{what}: {(Kind == FoundationKind.CombinedFooting ? "a sapata associada tem dois pilares" : "um pilar só")}.");
        if (Columns.Select(c => c.Node).Distinct().Count() != Columns.Count) errors.Add($"{what}: pilar repetido.");
        foreach (var c in Columns)
        {
            Positive(c.Ap, $"o lado ap do pilar do nó {c.Node}");
            Positive(c.Bp, $"o lado bp do pilar do nó {c.Node}");
        }

        if (Kind == FoundationKind.PileCap)
        {
            if (Piles is not { Count: >= 1 }) errors.Add($"{what}: o bloco precisa de estacas.");
            if (Piles?.Any(p => !double.IsFinite(p.X) || !double.IsFinite(p.Y)) == true) errors.Add($"{what}: posição de estaca inválida.");
            Positive(PileDiameter, "o diâmetro da estaca");
            Positive(PileCapacity, "a carga admissível da estaca");
        }
        else
        {
            Positive(SoilPressure, "a tensão admissível do solo");
            if (Piles is { Count: > 0 }) errors.Add($"{what}: só o bloco tem estacas.");
        }

        if (Kind == FoundationKind.EdgeFooting ? LeverNode is null || Columns.Any(c => c.Node == LeverNode) : LeverNode is not null)
            errors.Add($"{what}: a viga alavanca vai da sapata de divisa a outro pilar, e só nela.");
        foreach (var b in Bars ?? [])
        {
            if (string.IsNullOrWhiteSpace(b.Position) || !(b.Diameter > 0) || b.Count < 1 || b.Spacing is <= 0)
                errors.Add($"{what}: armadura \"{b.Position}\" sem posição, diâmetro, quantidade ou espaçamento válido.");
        }

        return errors;
    }
}
