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
public sealed record FoundationColumn(int Node, double Ap, double Bp)
{
    /// <summary>Pilar circular de diâmetro ap = bp. Não vai para o arquivo: a verificação lê da seção do pilar.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Round { get; init; }

    /// <summary>Módulo do concreto (kN/m²) e comprimento (m) do lance que nasce na fundação; nulo fora do pilar de concreto. Também não vai para o arquivo.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public (double Modulus, double Length)? Lift { get; init; }

    /// <summary>f_ck do pilar de concreto (kN/m²); nulo sem ele. Também não vai para o arquivo.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public double? Fck { get; init; }

    /// <summary>Na divisa, menor lado do pilar interno da viga alavanca (m), lido da fundação dele; nulo sem ela. Também não vai para o arquivo.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public double? LeverSupport { get; init; }

    /// <summary>
    /// Pilar em L, T ou U: lados do retângulo equivalente nas bielas e no tirante, a área da seção (m²) e as pontas do contorno em a e em b, a partir do nó (m);
    /// Ap e Bp seguem os da caixa. Também não vai para o arquivo.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public (double Ap, double Bp, double Area, (double From, double To) EndsA, (double From, double To) EndsB)? Equal { get; init; }

    /// <summary>
    /// Pilar em U com as mesas atravessadas à direção a (<c>AlongA</c>) ou b: eixos das duas mesas a partir do nó e a espessura delas (m). Nulo nas outras seções e no U
    /// girado em relação à base. Também não vai para o arquivo.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public (bool AlongA, double First, double Second, double Thickness)? Flanges { get; init; }

    /// <summary>Pontas do contorno do pilar na direção a ou b, a partir do nó (m); só no L, T ou U ficam fora do meio.</summary>
    public (double From, double To) Ends(bool alongA) => Equal is { } q ? (alongA ? q.EndsA : q.EndsB) : (alongA ? Ap : Bp) / 2 is var half ? (-half, half) : default;
}

/// <summary>Superfície do pilar e de dentro do cálice (NBR 9062:2017, 7.7.1.3).</summary>
public enum SocketInterface
{
    Smooth,

    /// <summary>Rugosidade de 3 mm a cada 3 cm em todo o embutimento, nas duas superfícies.</summary>
    Rough,

    /// <summary>Chaves de cisalhamento de 1 cm a cada 5 cm, no mínimo, nas duas superfícies.</summary>
    Keyed,
}

/// <summary>
/// Cálice com colarinho de um pilar pré-moldado (formato 70, ADR 0294), em m: embutimento, que é também a altura do colarinho, espessura da
/// parede e folga entre o pilar e ela.
/// </summary>
public sealed record FoundationSocket(double Embedment, double Wall, double Gap, SocketInterface Interface);

/// <summary>Estaca do bloco: posição em planta (m) nos eixos a e b do bloco, a partir do centro.</summary>
public sealed record FoundationPile(double X, double Y);

/// <summary>Tipo de estaca, pelo modo de execução (NBR 6122:2019, Tabela 4 e 8.6.5; formato 64, ADR 0288).</summary>
public enum PileType { ContinuousAuger, Bored, BoredWithFluid, Strauss, Franki, Root, Precast }

/// <summary>Solo de um metro da sondagem, nas quinze classes de Aoki e Velloso (1975).</summary>
public enum SoilType
{
    Sand, SiltySand, SiltyClayeySand, ClayeySand, ClayeySiltySand,
    Silt, SandySilt, SandyClayeySilt, ClayeySilt, ClayeySandySilt,
    Clay, SandyClay, SandySiltyClay, SiltyClay, SiltySandyClay,
}

/// <summary>Um metro da sondagem: N do SPT (golpes) e o solo.</summary>
public sealed record SptReading(int N, SoilType Soil);

/// <summary>
/// Estaca do bloco para a capacidade pela sondagem e a verificação do fuste: tipo, comprimento abaixo do bloco (m) e N do SPT de metro em
/// metro, o primeiro a 1 m do nível do terreno (formato 64, ADR 0288). O terreno fica na altura do aterro sobre o bloco.
/// </summary>
public sealed record PileDesign(PileType Type, double Length, IReadOnlyList<SptReading> Spt);

/// <summary>
/// Armadura adotada numa posição da fundação: <paramref name="Position"/> é livre para a tela (por exemplo "a", "b",
/// "superior", "tirante x"); diâmetro (m), quantidade de barras e espaçamento (m) quando a armadura é distribuída.
/// </summary>
public sealed record FoundationBars(string Position, double Diameter, int Count, double? Spacing = null)
{
    /// <summary>Da divisa à ponta da barra cortada (m; formato 63, ADR 0287), só em <see cref="LeverPositions.TopShort"/>; nulo = a peça inteira.</summary>
    public double? Length { get; init; }
}

/// <summary>Seção retangular da viga alavanca (sapata de divisa): largura bw e altura h (m; formato 59, ADR 0281).</summary>
public sealed record LeverSection(double Width, double Height);

/// <summary>Posições de <see cref="FoundationBars"/> da viga alavanca. Nos estribos a quantidade é a de ramos; na pele, a de barras por face.</summary>
public static class LeverPositions
{
    public const string Top = "viga superior", Bottom = "viga inferior", Skin = "viga pele";

    /// <summary>Barras de cima só junto à divisa, até <see cref="FoundationBars.Length"/>; somam-se às de <see cref="Top"/>, que vão ao pilar interno.</summary>
    public const string TopShort = "viga superior curta";

    /// <summary>Estribos no comprimento da sapata de divisa, onde a cortante é a do pilar menos a reação sob ele.</summary>
    public const string EdgeStirrups = "viga estribo sapata";

    /// <summary>Estribos da sapata de divisa ao pilar interno.</summary>
    public const string SpanStirrups = "viga estribo vão";

    public static bool IsLever(FoundationBars bar)
    {
        ArgumentNullException.ThrowIfNull(bar);
        return bar.Position.Trim().StartsWith("viga ", StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>Posições de <see cref="FoundationBars"/> da sapata associada, além das malhas "a" e "b". Nos estribos a quantidade é a de ramos.</summary>
public static class CombinedPositions
{
    public const string Top = "superior", Stirrups = "estribo";

    public static bool IsCombined(FoundationBars bar)
    {
        ArgumentNullException.ThrowIfNull(bar);
        return bar.Position.Trim() is var p && (p.Equals(Top, StringComparison.OrdinalIgnoreCase) || p.Equals(Stirrups, StringComparison.OrdinalIgnoreCase));
    }
}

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

    /// <summary>
    /// Altura h0 na borda da sapata piramidal (m; formato 43, ADR 0267); <see cref="H"/> é a altura h1 junto ao pilar.
    /// Nula = altura constante. Só na sapata isolada, com cobrimento &lt; h0 ≤ H e o topo (pilar mais <see cref="TopMargin"/>) dentro da base.
    /// </summary>
    public double? EdgeHeight { get; init; }

    /// <summary>Folga em planta entre a face do pilar e o início da rampa (m, sapata piramidal); nula = o padrão de quem calcula ou desenha.</summary>
    public double? TopMargin { get; init; }

    /// <summary>Sapata piramidal: altura na borda menor que a junto ao pilar.</summary>
    public bool IsSloped => EdgeHeight is { } h0 && h0 < H;

    // O topo é o retângulo do pilar mais a folga nos quatro lados, nos eixos a e b; o deslocamento é em X e Y.
    private bool TopFits()
    {
        var (c, margin) = (Columns[0], TopMargin ?? 0);
        var (cos, sin) = (Math.Cos(Rotation), Math.Sin(Rotation));
        var (oa, ob) = (OffsetX * cos + OffsetY * sin, -OffsetX * sin + OffsetY * cos);
        const double tol = 1e-9;
        return Math.Abs(oa) + c.Ap / 2 + margin <= A / 2 + tol && Math.Abs(ob) + c.Bp / 2 + margin <= B / 2 + tol;
    }

    /// <summary>Nó do pilar interno que recebe a viga alavanca (sapata de divisa).</summary>
    public int? LeverNode { get; init; }

    /// <summary>Seção da viga alavanca (sapata de divisa); nula = ainda sem seção, e a viga fica como pendência.</summary>
    public LeverSection? LeverBeam { get; init; }

    /// <summary>Estacas (bloco).</summary>
    public IReadOnlyList<FoundationPile>? Piles { get; init; }

    /// <summary>Diâmetro da estaca (m, bloco).</summary>
    public double? PileDiameter { get; init; }

    /// <summary>Carga admissível de uma estaca (kN, serviço; bloco).</summary>
    public double? PileCapacity { get; init; }

    /// <summary>Tipo, comprimento e sondagem da estaca (bloco); nulo = só a carga admissível digitada.</summary>
    public PileDesign? Pile { get; init; }

    /// <summary>Nome do aço das armaduras (por exemplo "CA-50"); nulo = o padrão da tela.</summary>
    public string? Steel { get; init; }

    /// <summary>Armaduras adotadas.</summary>
    public IReadOnlyList<FoundationBars>? Bars { get; init; }

    /// <summary>
    /// Cálice do pilar pré-moldado (sapata isolada e bloco): o nó fica no topo do colarinho, e <see cref="H"/> é a espessura sob o pilar. Nulo = sem ele.
    /// </summary>
    public FoundationSocket? Socket { get; init; }

    /// <summary>Concreto do colarinho e do enchimento do cálice (m³), sem o trecho embutido do pilar; zero sem cálice.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public double SocketVolume => Socket is { } s && Columns is [var c, ..] && Outline(c) is var o ? (o.Ap * o.Bp - c.Ap * c.Bp) * s.Embedment : 0;

    /// <summary>O pilar que a fundação recebe: com cálice, o contorno de fora do colarinho.</summary>
    public FoundationColumn Outline(FoundationColumn column)
    {
        ArgumentNullException.ThrowIfNull(column);
        return Socket is { } s ? column with { Ap = column.Ap + 2 * (s.Wall + s.Gap), Bp = column.Bp + 2 * (s.Wall + s.Gap), Equal = null } : column;
    }

    /// <summary>
    /// Pilarete sob pilar de aço: com aterro e o pilar ap × bp maior que o perfil (5 cm de folga de cada lado), o ap × bp
    /// é o pilarete de concreto até a placa de base, com a altura do aterro, e o nó do pilar fica no topo dele. Com ap × bp
    /// do tamanho do perfil não há pilarete e a placa fica enterrada (<c>PlateBuried</c>). Com cálice, a altura do colarinho. Zero e falso nos demais casos.
    /// </summary>
    public (double Height, bool PlateBuried) Pedestal(StructuralModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        if (Socket is { } socket)
            return (socket.Embedment, false);
        if (FillHeight is not > 0 || Columns.Count != 1)
            return (0, false);
        var c = Columns[0];
        var steel = model.Members.FirstOrDefault(m => m.Material.Kind == MaterialKind.Steel
            && ((m.Start.Id == c.Node && m.End.Z > m.Start.Z + 1e-6) || (m.End.Id == c.Node && m.Start.Z > m.End.Z + 1e-6)));
        if (steel is null)
            return (0, false);
        var bounds = steel.Section.Bounds;
        var (d1, d2) = bounds is null ? (0.0, 0.0) : (bounds.ZMax - bounds.ZMin, bounds.YMax - bounds.YMin);
        const double margin = 2 * 0.05 - 1e-9;
        var fits = Math.Max(c.Ap, c.Bp) >= Math.Max(d1, d2) + margin && Math.Min(c.Ap, c.Bp) >= Math.Min(d1, d2) + margin;
        return fits ? (FillHeight.Value, false) : (0, true);
    }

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
        if (EdgeHeight is { } h0 && (Kind != FoundationKind.Footing || !(h0 > Cover && h0 <= H)))
            errors.Add($"{what}: a altura na borda (h0) é só da sapata isolada e fica entre o cobrimento e a altura junto ao pilar.");
        if (TopMargin is { } margin && (EdgeHeight is null || !(margin >= 0 && double.IsFinite(margin))))
            errors.Add($"{what}: a folga do topo é da sapata piramidal (com altura na borda) e não pode ser negativa.");
        if (EdgeHeight is not null && Kind == FoundationKind.Footing && Columns.Count == 1 && !TopFits())
            errors.Add($"{what}: o topo da sapata piramidal (pilar mais a folga) não cabe na base.");
        if (Columns.Count != (Kind == FoundationKind.CombinedFooting ? 2 : 1))
            errors.Add($"{what}: {(Kind == FoundationKind.CombinedFooting ? "a sapata associada tem dois pilares" : "um pilar só")}.");
        if (Columns.Select(c => c.Node).Distinct().Count() != Columns.Count) errors.Add($"{what}: pilar repetido.");
        foreach (var c in Columns)
        {
            Positive(c.Ap, $"o lado ap do pilar do nó {c.Node}");
            Positive(c.Bp, $"o lado bp do pilar do nó {c.Node}");
        }

        if (Socket is { } socket)
        {
            if (Kind is not (FoundationKind.Footing or FoundationKind.PileCap) || EdgeHeight is not null)
                errors.Add($"{what}: o cálice é da sapata isolada de altura constante e do bloco.");
            if (!(socket.Embedment >= 0.40 - 1e-9 && double.IsFinite(socket.Embedment)) || !(socket.Wall >= 0.15 - 1e-9 && double.IsFinite(socket.Wall)) || !(socket.Gap >= 0 && double.IsFinite(socket.Gap))
                || !Enum.IsDefined(socket.Interface))
                errors.Add($"{what}: o cálice pede embutimento de 40 cm ou mais, parede de 15 cm ou mais e folga que não seja negativa (NBR 9062, 7.7.2.4 e 7.7.5.1).");
            if (H < 0.20 - 1e-9)
                errors.Add($"{what}: a fundação precisa de 20 cm ou mais sob o pilar no cálice (NBR 9062, 7.7.5.1).");
            if (Columns.Any(c => Outline(c) is var o && (o.Ap > A + 1e-9 || o.Bp > B + 1e-9)))
                errors.Add($"{what}: o colarinho do cálice não cabe na fundação.");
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

        if (Pile is { } pile)
        {
            if (Kind != FoundationKind.PileCap) errors.Add($"{what}: só o bloco tem estacas.");
            Positive(pile.Length, "o comprimento da estaca");
            if (pile.Spt is not { Count: > 0 } || pile.Spt.Any(r => r is null || r.N < 0) || !Enum.IsDefined(pile.Type) || pile.Spt.Any(r => !Enum.IsDefined(r.Soil)))
                errors.Add($"{what}: a sondagem precisa do N (zero ou mais) e do solo de cada metro.");
        }

        if (LeverBeam is { } beam && (Kind != FoundationKind.EdgeFooting || !(beam.Width > 0 && double.IsFinite(beam.Width) && beam.Height > Cover && double.IsFinite(beam.Height))))
            errors.Add($"{what}: a viga alavanca é da sapata de divisa, com largura maior que zero e altura maior que o cobrimento.");
        if (Kind == FoundationKind.EdgeFooting ? LeverNode is null || Columns.Any(c => c.Node == LeverNode) : LeverNode is not null)
            errors.Add($"{what}: a viga alavanca vai da sapata de divisa a outro pilar, e só nela.");
        foreach (var b in Bars ?? [])
        {
            if (string.IsNullOrWhiteSpace(b.Position) || !(b.Diameter > 0) || b.Count < 1 || b.Spacing is <= 0)
                errors.Add($"{what}: armadura \"{b.Position}\" sem posição, diâmetro, quantidade ou espaçamento válido.");
            var isShort = b.Position.Trim().Equals(LeverPositions.TopShort, StringComparison.OrdinalIgnoreCase);
            if (isShort ? !(b.Length > Cover && double.IsFinite(b.Length.Value)) : b.Length is not null)
                errors.Add($"{what}: o comprimento é o das barras \"{LeverPositions.TopShort}\" da viga alavanca, maior que o cobrimento, e só delas.");
        }

        return errors;
    }
}
