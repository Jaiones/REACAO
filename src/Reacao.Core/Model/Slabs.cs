namespace Reacao.Core.Model;

/// <summary>Tipo de laje (ADR 0132; no arquivo desde o formato 19, ADR 0243).</summary>
public enum SlabType
{
    /// <summary>Maciça.</summary>
    Solid,

    /// <summary>Nervurada, com cubeta ou bloco, uni ou bidirecional.</summary>
    Ribbed,

    /// <summary>Treliçada 1D ou 2D.</summary>
    Lattice,

    /// <summary>Vigota de concreto armado (trilho).</summary>
    PrecastJoist,

    /// <summary>Vigota protendida.</summary>
    PrestressedJoist,

    /// <summary>Alveolar.</summary>
    HollowCore,

    /// <summary>Mista com fôrma de aço (steel deck).</summary>
    SteelDeck,

    /// <summary>Protendida com cordoalha (pós-tração).</summary>
    PostTensioned,
}

/// <summary>
/// Sistema da laje (ADR 0132): tipo, direção principal e parâmetros, só números (m) e nomes de catálogo. O que cada
/// tipo usa está em <see cref="Validate"/>; os demais campos ficam nulos.
/// </summary>
/// <param name="Type">Tipo de laje.</param>
public sealed record SlabSystem(SlabType Type)
{
    /// <summary>Direção principal (nervuras, vigotas, painéis, nervuras da chapa), no plano da placa. Só nos unidirecionais.</summary>
    public Vector3? Direction { get; init; }

    /// <summary>Nervurada ou treliçada em duas direções.</summary>
    public bool TwoWay { get; init; }

    /// <summary>Entre-eixo das nervuras (nervurada).</summary>
    public double? RibSpacing { get; init; }

    /// <summary>Largura da nervura, b_w (nervurada).</summary>
    public double? RibWidth { get; init; }

    /// <summary>Altura total, nervura mais mesa (nervurada).</summary>
    public double? TotalHeight { get; init; }

    /// <summary>Mesa (nervurada), capa (treliçada, vigotas, alveolar) ou espessura de concreto sobre a chapa (steel deck).</summary>
    public double? Topping { get; init; }

    /// <summary>Nome do enchimento no catálogo (cubeta, bloco de EPS ou cerâmico).</summary>
    public string? Filler { get; init; }

    /// <summary>Nome no catálogo da treliça, da vigota, do painel alveolar ou da chapa de steel deck.</summary>
    public string? Product { get; init; }

    /// <summary>Steel deck colaborante (verdadeiro) ou só fôrma perdida (falso).</summary>
    public bool Composite { get; init; }

    /// <summary>Inércia por metro (m⁴/m) do painel alveolar ou da chapa com o concreto, copiada do catálogo (formato 21).</summary>
    public double? InertiaPerMeter { get; init; }

    /// <summary>Peso (kN/m²) do painel ou da chapa com o concreto, sem a capa, copiado do catálogo (formato 21).</summary>
    public double? SelfWeight { get; init; }

    /// <summary>Largura da faixa de cálculo (m) da alveolar e do steel deck; nula = <see cref="DefaultStripWidth"/>.</summary>
    public double? StripWidth { get; init; }

    /// <summary>Largura de faixa padrão (m), a do CYPECAD (ADR 0132).</summary>
    public const double DefaultStripWidth = 0.40;

    /// <summary>Verdadeiro nos tipos que trabalham numa direção só e precisam de <see cref="Direction"/>.</summary>
    public bool IsOneWay => Type switch
    {
        SlabType.Ribbed or SlabType.Lattice => !TwoWay,
        SlabType.PrecastJoist or SlabType.PrestressedJoist or SlabType.HollowCore or SlabType.SteelDeck => true,
        _ => false,
    };

    /// <summary>Confere os campos do tipo; devolve os problemas (vazio quando está certo).</summary>
    public IReadOnlyList<string> Validate(string what)
    {
        var errors = new List<string>();
        void Positive(double? value, string name)
        {
            if (!(value > 0) || double.IsInfinity(value.Value))
                errors.Add($"{what}: informe {name} maior que zero.");
        }

        if (IsOneWay && (Direction is not { } d || d.Length == 0))
            errors.Add($"{what}: informe a direção principal da laje.");
        if (TwoWay && Type is not (SlabType.Ribbed or SlabType.Lattice))
            errors.Add($"{what}: só a nervurada e a treliçada trabalham em duas direções.");

        switch (Type)
        {
            case SlabType.Ribbed:
                Positive(RibSpacing, "o entre-eixo");
                Positive(RibWidth, "a largura da nervura");
                Positive(TotalHeight, "a altura total");
                Positive(Topping, "a mesa");
                if (RibWidth >= RibSpacing)
                    errors.Add($"{what}: a nervura precisa ser mais estreita que o entre-eixo.");
                if (Topping >= TotalHeight)
                    errors.Add($"{what}: a mesa precisa ser mais fina que a altura total.");
                break;
            case SlabType.Lattice or SlabType.PrecastJoist or SlabType.PrestressedJoist or SlabType.SteelDeck:
                Positive(Topping, Type == SlabType.SteelDeck ? "a espessura de concreto" : "a capa");
                break;
            case SlabType.HollowCore when Topping is { } t && !(t >= 0):
                errors.Add($"{what}: a capa não pode ser negativa.");
                break;
        }

        foreach (var (value, name) in new[] { (InertiaPerMeter, "a inércia por metro"), (SelfWeight, "o peso"), (StripWidth, "a largura da faixa") })
        {
            if (value is not null)
                Positive(value, name);
        }

        if (Type is SlabType.Lattice or SlabType.PrecastJoist or SlabType.PrestressedJoist or SlabType.HollowCore or SlabType.SteelDeck
            && string.IsNullOrWhiteSpace(Product))
            errors.Add($"{what}: falta o nome da treliça, vigota, painel ou chapa no catálogo.");
        return errors;
    }
}

/// <summary>Papel da região dentro da laje (ADR 0132).</summary>
public enum SlabRegionKind
{
    /// <summary>Região maciça numa laje aliviada.</summary>
    Solid,

    /// <summary>Capitel ou ábaco: espessura maior em torno do pilar.</summary>
    Drop,

    /// <summary>Rebaixo: plano da laje deslocado.</summary>
    Recess,
}

/// <summary>
/// Região dentro da laje (formato 19, ADR 0243): contorno no plano da placa e a espessura (região maciça, capitel ou
/// ábaco) ou o deslocamento do plano, na normal da placa (rebaixo, negativo para baixo numa laje de normal +Z).
/// </summary>
public sealed record SlabRegion(SlabRegionKind Kind, IReadOnlyList<Vector3> Outline)
{
    /// <summary>Espessura da região (m), na região maciça e no capitel ou ábaco.</summary>
    public double? Thickness { get; init; }

    /// <summary>Deslocamento do plano (m), no rebaixo.</summary>
    public double? Offset { get; init; }
}
