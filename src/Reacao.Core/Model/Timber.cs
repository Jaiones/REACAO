namespace Reacao.Core.Model;

/// <summary>Tipo de peça composta de madeira (NBR 7190-1:2022).</summary>
public enum TimberBuiltUpKind
{
    /// <summary>Viga composta por camadas ligadas por pinos ou cola (método γ, item 6.7.2).</summary>
    Beam,

    /// <summary>Coluna de peças afastadas com espaçadores (item 6.8.2).</summary>
    SpacedColumn,
}

/// <summary>Camada da peça composta: largura e altura (m).</summary>
public sealed record TimberLayer(double B, double H);

/// <summary>Tipo de ligação entre peças de madeira.</summary>
public enum TimberFastenerType
{
    /// <summary>Prego.</summary>
    Nail,

    /// <summary>Parafuso passante.</summary>
    Bolt,

    /// <summary>Pino sem cabeça.</summary>
    Dowel,

    /// <summary>Parafuso de rosca soberba.</summary>
    Screw,

    /// <summary>Cola (sem pino: diâmetro e f_u zero).</summary>
    Glued,
}

/// <summary>Elemento de ligação: tipo, diâmetro (m) e resistência à tração do aço f_u (kN/m²).</summary>
public sealed record TimberFastener(TimberFastenerType Type, double Diameter, double Fu);

/// <summary>
/// Peça composta de madeira (formato 40, ADR 0264). E, ρ e f_c vêm do material da barra. Viga: 2 ou 3 camadas, de cima
/// para baixo (mesa, alma, mesa). Coluna: 1 camada, com <see cref="Pieces"/> peças iguais afastadas.
/// </summary>
public sealed record MemberTimberBuiltUp(int Member, TimberBuiltUpKind Kind, IReadOnlyList<TimberLayer> Layers, TimberFastener Fastener)
{
    /// <summary>Espaçamento mínimo dos pinos ao longo da barra (m).</summary>
    public double? SpacingMin { get; init; }

    /// <summary>Espaçamento máximo dos pinos ao longo da barra (m).</summary>
    public double? SpacingMax { get; init; }

    /// <summary>Número de peças da coluna (2 ou 3).</summary>
    public int? Pieces { get; init; }

    /// <summary>Folga entre as peças da coluna (m).</summary>
    public double? Gap { get; init; }

    /// <summary>Distância entre espaçadores L1 (m).</summary>
    public double? SpacerSpacing { get; init; }

    /// <summary>Espaçador interposto (verdadeiro) ou chapas laterais (falso).</summary>
    public bool Interposed { get; init; }

    public bool Equals(MemberTimberBuiltUp? other) =>
        other is not null && Member == other.Member && Kind == other.Kind && Layers.SequenceEqual(other.Layers) && Fastener == other.Fastener
        && SpacingMin == other.SpacingMin && SpacingMax == other.SpacingMax && Pieces == other.Pieces && Gap == other.Gap
        && SpacerSpacing == other.SpacerSpacing && Interposed == other.Interposed;

    public override int GetHashCode() => HashCode.Combine(Member, Kind, Layers.Count, Fastener, Pieces);

    /// <summary>Confere os valores; devolve os problemas (vazio quando está certo).</summary>
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        var what = $"Peça composta da barra {Member}";
        if (Layers is null || Layers.Any(l => !Positive(l.B) || !Positive(l.H)))
            errors.Add($"{what}: cada camada precisa de largura e altura positivas.");
        else if (Kind == TimberBuiltUpKind.Beam && Layers.Count is not (2 or 3))
            errors.Add($"{what}: a viga composta tem 2 ou 3 camadas.");
        else if (Kind == TimberBuiltUpKind.SpacedColumn && Layers.Count != 1)
            errors.Add($"{what}: a coluna de peças afastadas tem uma camada (as peças são iguais).");
        if (Kind == TimberBuiltUpKind.SpacedColumn && Pieces is not (2 or 3))
            errors.Add($"{what}: a coluna tem 2 ou 3 peças.");
        if (FastenerError(Fastener) is { } f)
            errors.Add($"{what}: {f}");
        if (!Optional(SpacingMin) || !Optional(SpacingMax) || !Optional(SpacerSpacing) || Gap is { } g && !(g >= 0 && double.IsFinite(g)))
            errors.Add($"{what}: espaçamentos e folga precisam ser positivos.");
        if (SpacingMin > SpacingMax)
            errors.Add($"{what}: o espaçamento mínimo passa do máximo.");
        return errors;
    }

    internal static bool Positive(double v) => v > 0 && double.IsFinite(v);

    internal static bool Optional(double? v) => v is null || Positive(v.Value);

    internal static string? FastenerError(TimberFastener? f) => f switch
    {
        null => "falta o elemento de ligação.",
        { Type: TimberFastenerType.Glued } when f.Diameter != 0 || f.Fu != 0 => "na colagem, diâmetro e f_u são zero.",
        { Type: not TimberFastenerType.Glued } when !Positive(f.Diameter) || !Positive(f.Fu) => "o pino precisa de diâmetro e f_u positivos.",
        _ => null,
    };
}

/// <summary>Tipo de ligação de madeira no nó.</summary>
public enum TimberJointKind
{
    /// <summary>Por pinos (pregos, parafusos, pinos), item 8 da NBR 7190-1:2022.</summary>
    Dowel,

    /// <summary>Por entalhe (sambladura/dente).</summary>
    Notch,
}

/// <summary>
/// Ligação de madeira no nó (formato 40, ADR 0264). Pinos: <see cref="Fastener"/>, <see cref="Count"/>,
/// <see cref="ShearPlanes"/>, <see cref="T1"/> e, no corte duplo, <see cref="T2"/> (peça central), em m. Entalhe:
/// <see cref="Depth"/> (e) e <see cref="Heel"/> (f), com a barra que entra em <c>Members[0]</c>; o ângulo sai da geometria.
/// </summary>
public sealed record TimberJoint(int Id, int Node, IReadOnlyList<int> Members, TimberJointKind Kind)
{
    /// <summary>Elemento de ligação (pinos).</summary>
    public TimberFastener? Fastener { get; init; }

    /// <summary>Número de pinos.</summary>
    public int Count { get; init; }

    /// <summary>Planos de corte (1 ou 2).</summary>
    public int ShearPlanes { get; init; } = 1;

    /// <summary>Furação prévia.</summary>
    public bool Predrilled { get; init; }

    /// <summary>Espessura da peça lateral t1 (m).</summary>
    public double? T1 { get; init; }

    /// <summary>Espessura da peça central t2 no corte duplo (m).</summary>
    public double? T2 { get; init; }

    /// <summary>Profundidade do entalhe e (m).</summary>
    public double? Depth { get; init; }

    /// <summary>Comprimento do dente f (m).</summary>
    public double? Heel { get; init; }

    public bool Equals(TimberJoint? other) =>
        other is not null && Id == other.Id && Node == other.Node && Members.SequenceEqual(other.Members) && Kind == other.Kind
        && Fastener == other.Fastener && Count == other.Count && ShearPlanes == other.ShearPlanes && Predrilled == other.Predrilled
        && T1 == other.T1 && T2 == other.T2 && Depth == other.Depth && Heel == other.Heel;

    public override int GetHashCode() => HashCode.Combine(Id, Node, Members.Count, Kind, Count);

    /// <summary>Confere os valores; devolve os problemas (vazio quando está certo).</summary>
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        var what = $"Ligação de madeira {Id}";
        if (Members is null || Members.Count < 2 || Members.Distinct().Count() != Members.Count)
            errors.Add($"{what}: precisa de ao menos duas barras diferentes.");
        if (Kind == TimberJointKind.Dowel)
        {
            if (MemberTimberBuiltUp.FastenerError(Fastener) is { } f)
                errors.Add($"{what}: {f}");
            if (Count < 1)
                errors.Add($"{what}: precisa de ao menos um pino.");
            if (ShearPlanes is not (1 or 2))
                errors.Add($"{what}: 1 ou 2 planos de corte.");
            if (T1 is not { } t1 || !MemberTimberBuiltUp.Positive(t1) || ShearPlanes == 2 && (T2 is not { } t2 || !MemberTimberBuiltUp.Positive(t2)))
                errors.Add($"{what}: faltam as espessuras t1{(ShearPlanes == 2 ? " e t2" : "")}.");
        }
        else if (Depth is not { } e || !MemberTimberBuiltUp.Positive(e) || Heel is not { } h || !MemberTimberBuiltUp.Positive(h))
        {
            errors.Add($"{what}: o entalhe precisa de profundidade e comprimento do dente positivos.");
        }

        return errors;
    }
}
