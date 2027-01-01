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

    /// <summary>
    /// Pré-laje treliçada com capa (formato 67, ADR 0290): trabalha como maciça da espessura da placa, e <see cref="SlabSystem.Topping"/>
    /// é o concreto de obra sobre as placas.
    /// </summary>
    PrecastPlank,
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

    /// <summary>Entre-eixo das nervuras (nervurada) ou das treliças (pré-laje).</summary>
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

    /// <summary>
    /// Armadura negativa sobre os apoios (m²/m), na direção principal (formato 51, ADR 0275). Nula = sem armadura informada
    /// (a verificação do momento negativo fica pendente).
    /// </summary>
    public double? NegativeRebar { get; init; }

    /// <summary>Cobrimento da armadura negativa (m), medido até a face da barra (formato 51); nulo = o do critério da laje.</summary>
    public double? NegativeCover { get; init; }

    /// <summary>
    /// Armadura transversal à direção principal (m²/m), a tela da capa (formato 51); entra também na taxa ρ da punção. Nula =
    /// sem armadura informada.
    /// </summary>
    public double? TransverseRebar { get; init; }

    /// <summary>
    /// Vigota biapoiada (formato 54, ADR 00200): na treliçada e na vigota, a nervura fica articulada nas vigas de apoio e a
    /// capa em casca só com a membrana (diafragma), como o Eberick calcula a vigota. Falso = nervura engastada na viga e capa
    /// contínua sobre ela, como antes.
    /// </summary>
    public bool PinnedRibs { get; init; }

    /// <summary>Largura de faixa padrão (m), a do CYPECAD (ADR 0132).</summary>
    public const double DefaultStripWidth = 0.40;

    /// <summary>
    /// Largura (m) de cada faixa na laje deste contorno: a mais próxima da pedida que cabe um número inteiro de vezes na
    /// largura da laje, para as faixas somarem o peso e a inércia da laje inteira.
    /// </summary>
    public double StripWidthIn(IReadOnlyList<Vector3> outline)
    {
        var normal = PlaneGeometry.Normal(outline);
        var direction = Direction ?? (outline[1] - outline[0]);
        var across = Vector3.Cross(normal, (direction - normal * Vector3.Dot(direction, normal)).Normalized());
        var v = outline.Select(p => Vector3.Dot(p, across)).ToList();
        var width = v.Max() - v.Min();
        return width / Math.Max(1, Math.Round(width / (StripWidth ?? DefaultStripWidth)));
    }

    /// <summary>Verdadeiro nos tipos que trabalham numa direção só e precisam de <see cref="Direction"/>.</summary>
    public bool IsOneWay => Type switch
    {
        SlabType.Ribbed or SlabType.Lattice => !TwoWay,
        SlabType.PrecastJoist or SlabType.PrestressedJoist or SlabType.HollowCore or SlabType.SteelDeck => true,
        _ => false,
    };

    /// <summary>Seção cheia, verificada como laje maciça: a maciça e a pré-laje.</summary>
    public bool IsSolid => Type is SlabType.Solid or SlabType.PrecastPlank;

    /// <summary>Confere os campos do tipo; devolve os problemas (vazio quando está certo).</summary>
    public IReadOnlyList<string> Validate(string what)
    {
        var errors = new List<string>();
        void Positive(double? value, string name)
        {
            if (!(value > 0) || double.IsInfinity(value.Value))
                errors.Add($"{what}: informe {name} maior que zero.");
        }

        if ((IsOneWay || Type == SlabType.PrecastPlank) && (Direction is not { } d || d.Length == 0))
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
            case SlabType.PrecastPlank:
                Positive(Topping, "a capa");
                Positive(RibSpacing, "a distância entre treliças");
                break;
            case SlabType.HollowCore when Topping is { } t && !(t >= 0):
                errors.Add($"{what}: a capa não pode ser negativa.");
                break;
        }

        foreach (var (value, name) in new[] { (InertiaPerMeter, "a inércia por metro"), (SelfWeight, "o peso"), (StripWidth, "a largura da faixa"),
            (NegativeRebar, "a armadura negativa"), (TransverseRebar, "a armadura transversal") })
        {
            if (value is not null)
                Positive(value, name);
        }

        if (PinnedRibs && Type is not (SlabType.Lattice or SlabType.PrecastJoist))
            errors.Add($"{what}: a vigota biapoiada vale só na treliçada e na vigota.");

        if (NegativeCover is { } cover && !(cover >= 0 && cover < 1))
            errors.Add($"{what}: o cobrimento da armadura negativa vai de 0 a 1 m.");

        if (Type is SlabType.Lattice or SlabType.PrecastJoist or SlabType.PrestressedJoist or SlabType.HollowCore or SlabType.SteelDeck or SlabType.PrecastPlank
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

/// <summary>Grau de protensão da laje (NBR 6118, Tabela 13.4).</summary>
public enum PrestressLevel
{
    /// <summary>Protensão completa.</summary>
    Complete,

    /// <summary>Protensão limitada.</summary>
    Limited,

    /// <summary>Protensão parcial.</summary>
    Partial,
}

/// <summary>
/// Cabo de pós-tração da laje (formato 35, ADR 0259). O Motor lança no caso <paramref name="LoadCase"/> as cargas
/// equivalentes com a força depois das perdas imediatas (atrito, cravação e encurtamento elástico); o Concreto aplica as
/// perdas progressivas e confere o ato na verificação.
/// </summary>
/// <param name="Name">Nome do cabo.</param>
/// <param name="Path">Pontos do traçado em planta, no plano da placa (m), na ordem do cabo.</param>
/// <param name="Eccentricities">Excentricidade em cada ponto, em relação ao plano médio (m): positiva para o lado da normal da placa.</param>
/// <param name="JackingForce">Força no macaco (kN).</param>
/// <param name="LoadCase">Nome do caso que recebe as cargas equivalentes.</param>
public sealed record SlabTendon(string Name, IReadOnlyList<Vector3> Path, IReadOnlyList<double> Eccentricities, double JackingForce, string LoadCase)
{
    /// <summary>Coeficiente de atrito μ entre cabo e bainha (1/rad).</summary>
    public double Friction { get; init; }

    /// <summary>Coeficiente de perda por ondulação k (1/m).</summary>
    public double Wobble { get; init; }

    /// <summary>Cravação da ancoragem (m).</summary>
    public double AnchorSlip { get; init; }

    /// <summary>Perda por encurtamento elástico, fração da força (0 a 1).</summary>
    public double ElasticShortening { get; init; }

    /// <summary>Perdas progressivas (fluência, retração e relaxação), fração da força (0 a 1), usadas pelo Concreto.</summary>
    public double LongTermLosses { get; init; }

    /// <summary>Verdadeiro quando o macaco puxa pelas duas pontas.</summary>
    public bool BothEnds { get; init; }

    /// <summary>Área total do cabo (m²), já somadas todas as cordoalhas; nula = não informada.</summary>
    public double? Area { get; init; }

    /// <summary>Número de cordoalhas, só informativo (não multiplica <see cref="Area"/>).</summary>
    public int? Strands { get; init; }

    /// <summary>Resistência característica à tração do aço de protensão (kN/m²).</summary>
    public double? Fptk { get; init; }

    /// <summary>Resistência característica ao escoamento do aço de protensão (kN/m²).</summary>
    public double? Fpyk { get; init; }

    /// <summary>Módulo de elasticidade do aço de protensão (kN/m²).</summary>
    public double Ep { get; init; } = 195e6;

    /// <summary>Verdadeiro para cabo aderente; falso para cordoalha engraxada.</summary>
    public bool Bonded { get; init; }

    /// <summary>Grau de protensão.</summary>
    public PrestressLevel Prestressing { get; init; } = PrestressLevel.Partial;

    /// <summary>Idade do concreto no ato da protensão (dias); nula = não informada.</summary>
    public double? TransferAge { get; init; }

    /// <summary>Cobrimento do cabo (m); nulo = o do critério da laje.</summary>
    public double? Cover { get; init; }

    /// <summary>Erros dos valores e do traçado; vazio quando está tudo certo. A existência do caso fica com quem lança as cargas.</summary>
    public IEnumerable<string> Validate(string where)
    {
        var what = $"{where}, cabo \"{Name}\"";
        if (Path.Count < 2)
            yield return $"{what}: o traçado precisa de pelo menos 2 pontos.";
        if (Eccentricities.Count != Path.Count)
            yield return $"{what}: informe uma excentricidade por ponto do traçado.";
        if (!(JackingForce > 0) || double.IsInfinity(JackingForce))
            yield return $"{what}: a força no macaco precisa ser maior que zero.";
        if (string.IsNullOrWhiteSpace(LoadCase))
            yield return $"{what}: informe o caso que recebe as cargas.";
        if (!(Friction >= 0) || !(Wobble >= 0) || !(AnchorSlip >= 0))
            yield return $"{what}: atrito, ondulação e cravação não podem ser negativos.";
        if (!(ElasticShortening is >= 0 and < 1) || !(LongTermLosses is >= 0 and < 1))
            yield return $"{what}: as perdas são frações de 0 a 1 (exclusive).";
        if (Area is { } a && !(a > 0) || Strands is < 1 || Fptk is { } f && !(f > 0) || Fpyk is { } y && !(y > 0) || !(Ep > 0)
            || TransferAge is { } t && !(t > 0) || Cover is { } c && !(c >= 0))
            yield return $"{what}: área, cordoalhas, resistências, módulo e idade precisam ser positivos, e o cobrimento não negativo.";
    }
}
