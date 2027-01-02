namespace Reacao.Core.Model;

/// <summary>
/// Placa (laje, parede, radier) como entidade do modelo (formato 7, ADR 0050): contorno plano, aberturas, espessura,
/// material, tamanho da malha e eixo x local. Os elementos de casca não são gravados: o modelo de análise
/// (<c>Reacao.Core.Preprocessing.AnalysisModel</c>) gera a malha a cada cálculo e guarda a ligação da placa
/// com os elementos gerados.
/// </summary>
/// <param name="Id">Número da placa, único entre as placas.</param>
/// <param name="Outline">Vértices do contorno, em sequência, todos no mesmo plano (m).</param>
/// <param name="Thickness">Espessura (m).</param>
/// <param name="Material">Material.</param>
/// <param name="MeshSize">Tamanho máximo dos lados dos elementos da malha (m).</param>
public sealed record Plate(int Id, IReadOnlyList<Vector3> Outline, double Thickness, Material Material, double MeshSize)
{
    /// <summary>Nome livre, para a tela e o memorial.</summary>
    public string? Name { get; init; }

    /// <summary>Aberturas: contornos fechados dentro da placa, no mesmo plano.</summary>
    public IReadOnlyList<IReadOnlyList<Vector3>>? Openings { get; init; }

    /// <summary>
    /// Direção do eixo x local dos elementos (projetada no plano da placa); nula = a dos próprios elementos. O z local é
    /// a normal pelo sentido do contorno (regra da mão direita).
    /// </summary>
    public Vector3? LocalAxisX { get; init; }

    /// <summary>
    /// Eixos das armaduras e das verificações da placa: x é <see cref="LocalAxisX"/> projetado no plano ou, sem ele, o X
    /// global (não o primeiro lado do contorno, que é o x dos elementos da malha).
    /// </summary>
    public (Vector3 X, Vector3 Y, Vector3 Z) DesignAxes()
    {
        var z = PlaneGeometry.Normal(Outline);
        var guess = LocalAxisX ?? new Vector3(1, 0, 0);
        var x = guess - z * Vector3.Dot(guess, z);
        if (x.Length < 1e-6)
            x = Vector3.Cross(new Vector3(0, 1, 0), z);
        x = x.Normalized();
        return (x, Vector3.Cross(z, x), z);
    }

    /// <summary>Laje (o padrão) ou parede (formato 17, ADR 0241). A parede fica num plano vertical.</summary>
    public PlateKind Kind { get; init; }

    /// <summary>Sistema da laje (formato 19, ADR 0243); nulo = maciça. Só na laje.</summary>
    public SlabSystem? System { get; init; }

    /// <summary>Na pré-laje, as placas correm ao longo de x das armaduras (<see cref="DesignAxes"/>)? Senão, de y; nulo nas outras lajes.</summary>
    public bool? PlanksAlongX => System is { Type: SlabType.PrecastPlank, Direction: { } d } && DesignAxes() is var (x, y, _)
        ? Math.Abs(Vector3.Dot(d, x)) >= Math.Abs(Vector3.Dot(d, y)) : null;

    /// <summary>Espessura da placa pré-moldada, embaixo da capa (m); zero fora da pré-laje.</summary>
    public double PlankThickness => System is { Type: SlabType.PrecastPlank, Topping: { } capa } ? Thickness - capa : 0;

    /// <summary>Regiões dentro da laje: maciça, capitel ou ábaco e rebaixo (formato 19). Só na laje.</summary>
    public IReadOnlyList<SlabRegion>? Regions { get; init; }

    /// <summary>
    /// Fator da rigidez à flexão da casca (D), para a não linearidade física simplificada da NBR 6118 15.7.3 (formato 33,
    /// ADR 0257): entre 0 e 1, padrão 1. A rigidez de membrana não muda.
    /// </summary>
    public double StiffnessFactor { get; init; } = 1;

    /// <summary>
    /// Fator da rigidez à torção da casca da laje (o termo de Mxy), sobre o de <see cref="StiffnessFactor"/> (formato 55,
    /// ADR 0278): entre 0 e 1, padrão 1. A laje com menos torção leva mais momento às direções das barras e desce mais. Não
    /// vale na laje de nervuras em barras, e a nervurada em duas direções já tem a torção dela.
    /// </summary>
    public double TwistFactor { get; init; } = 1;

    /// <summary>
    /// Laje apoiada nas vigas e nas paredes, sem continuidade com elas nem com a laje vizinha (formato 56, ADR 0279): a borda
    /// acompanha o deslocamento do apoio e gira livre. Padrão falso, a laje contínua. Não vale na laje de nervuras em barras,
    /// que tem o <see cref="SlabSystem.PinnedRibs"/>, nem na que se apoia numa linha só (balanço).
    /// </summary>
    public bool Hinged { get; init; }

    /// <summary>
    /// Radier: coeficiente de reação vertical do solo sob a laje (kN/m³), base de Winkler que só empurra a laje (descola onde ela
    /// levanta); nulo = sem solo. Na horizontal o solo entra com metade dele (Barkan, <i>Dynamics of Bases and Foundations</i>,
    /// McGraw-Hill, 1962: Cτ ≈ 0,5·Cu).
    /// </summary>
    public double? FoundationModulus { get; init; }

    /// <summary>Radier: tensão admissível do solo em serviço (kN/m²), como na sapata; nulo = a tensão no solo fica sem verificação.</summary>
    public double? SoilPressure { get; init; }

    /// <summary>Cabos de pós-tração (formato 35, ADR 0259), só na laje; nulo = nenhum.</summary>
    public IReadOnlyList<SlabTendon>? Tendons { get; init; }

    /// <summary>
    /// Onde o plano da placa (o dos nós) fica na espessura, só para o desenho (formato 52, ADR 0276): no meio (padrão), na
    /// face de cima (a peça desce, como a laje com o topo no nível do pavimento) ou na de baixo, pelo lado da normal do
    /// contorno. O cálculo segue com a casca no plano dos nós.
    /// </summary>
    public PlateAlignment Alignment { get; init; }

    /// <summary>Deslocamento (m) do plano médio da peça em relação ao plano dos nós, no sentido da normal do contorno.</summary>
    public double MidPlaneOffset => Alignment switch
    {
        PlateAlignment.Top => -Thickness / 2,
        PlateAlignment.Bottom => Thickness / 2,
        _ => 0,
    };

    /// <summary>Limite de elementos da malha de uma placa (estimado pela área e pelo perímetro).</summary>
    public const int MaximumElements = 200_000;

    /// <summary>Confere a geometria e os valores; devolve os problemas (vazio quando a placa está certa).</summary>
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (Thickness <= 0)
        {
            errors.Add($"Placa {Id}: a espessura precisa ser maior que zero.");
        }

        if (!(StiffnessFactor > 0 && StiffnessFactor <= 1))
        {
            errors.Add($"Placa {Id}: o fator de rigidez à flexão vai de 0 (exclusive) a 1.");
        }

        if (!(TwistFactor > 0 && TwistFactor <= 1))
        {
            errors.Add($"Placa {Id}: o fator de rigidez à torção vai de 0 (exclusive) a 1.");
        }

        if (FoundationModulus is { } soil && !(soil > 0 && double.IsFinite(soil)))
        {
            errors.Add($"Placa {Id}: o coeficiente de reação do solo precisa ser maior que zero.");
        }

        if (SoilPressure is { } allowable && !(allowable > 0 && double.IsFinite(allowable)))
        {
            errors.Add($"Placa {Id}: a tensão admissível do solo precisa ser maior que zero.");
        }

        if (FoundationModulus is not null && (Kind == PlateKind.Wall || IsVertical(Outline) || Outline.Any(p => Math.Abs(p.Z - Outline[0].Z) > 1e-6) || System is { IsSolid: false }))
        {
            errors.Add($"Placa {Id}: só a laje maciça e horizontal se apoia no solo.");
        }

        if (MeshSize <= 0)
        {
            errors.Add($"Placa {Id}: o tamanho da malha precisa ser maior que zero.");
        }

        var geometry = PlaneGeometry.Check(Outline, Openings, $"Placa {Id}");
        errors.AddRange(geometry);
        if (Kind == PlateKind.Wall && geometry.Count == 0 && !IsVertical(Outline))
        {
            errors.Add($"Parede {Id}: o contorno precisa estar num plano vertical.");
        }

        if (Kind != PlateKind.Slab && (System is not null || Regions is { Count: > 0 }))
        {
            errors.Add($"Placa {Id}: tipo de laje e regiões só valem na laje.");
        }

        if (Kind != PlateKind.Slab && Tendons is { Count: > 0 })
        {
            errors.Add($"Placa {Id}: cabo de protensão só vale na laje.");
        }

        if (Hinged && (Kind != PlateKind.Slab || Tendons is { Count: > 0 }))
        {
            errors.Add($"Placa {Id}: borda apoiada sem continuidade só vale na laje sem cabos de protensão.");
        }

        // Contorno ou malha na unidade errada: sem este limite, o cálculo fica sem memória em vez de avisar.
        if (geometry.Count == 0 && MeshSize > 0)
        {
            var perimeter = Outline.Select((p, i) => (Outline[(i + 1) % Outline.Count] - p).Length).Sum();
            if (!(Math.Max(PlaneGeometry.Area(Outline) / MeshSize, perimeter) / MeshSize <= MaximumElements))
            {
                errors.Add($"Placa {Id}: a malha de {MeshSize:G4} m daria elementos demais (mais de {MaximumElements}). Aumente a malha ou confira a unidade do contorno.");
                return errors;
            }
        }

        if (geometry.Count == 0)
        {
            errors.AddRange(SlabErrors());
        }

        return errors;
    }

    private IEnumerable<string> SlabErrors()
    {
        var normal = PlaneGeometry.Normal(Outline);
        var size = Outline.Max(p => (p - Outline[0]).Length);
        bool InPlane(Vector3 p) => Math.Abs(Vector3.Dot(p - Outline[0], normal)) <= 1e-6 * Math.Max(size, 1);

        if (System is { } system)
        {
            foreach (var e in system.Validate($"Laje {Id}"))
                yield return e;
            if (system.Direction is { } d && d.Length > 0 && Math.Abs(Vector3.Dot(d.Normalized(), normal)) > 1e-3)
                yield return $"Laje {Id}: a direção principal precisa estar no plano da laje.";
            if (system.Type == SlabType.PrecastPlank)
            {
                if (system.Topping >= Thickness)
                    yield return $"Laje {Id}: na pré-laje a capa precisa ser mais fina que a laje (a placa é a diferença).";
                if (Tendons is { Count: > 0 })
                    yield return $"Laje {Id}: cabo de protensão não vale na pré-laje.";
                if (system.Direction is { Length: > 0 } p && DesignAxes() is var (x, y, _)
                    && Math.Max(Math.Abs(Vector3.Dot(p.Normalized(), x)), Math.Abs(Vector3.Dot(p.Normalized(), y))) < 0.999)
                    yield return $"Laje {Id}: as placas da pré-laje correm ao longo de um dos eixos das armaduras; gire o eixo local da laje.";
            }
        }

        // Ponto dentro do contorno (borda inclusive), no plano projetado tirando o eixo mais perto da normal.
        bool Inside(Vector3 p)
        {
            var drop = Math.Abs(normal.X) >= Math.Abs(normal.Y) && Math.Abs(normal.X) >= Math.Abs(normal.Z) ? 0 : Math.Abs(normal.Y) >= Math.Abs(normal.Z) ? 1 : 2;
            (double U, double V) Flat(Vector3 q) => drop switch { 0 => (q.Y, q.Z), 1 => (q.X, q.Z), _ => (q.X, q.Y) };
            var (u, v) = Flat(p);
            var inside = false;
            var tol = 1e-6 * Math.Max(size, 1);
            for (int i = 0, j = Outline.Count - 1; i < Outline.Count; j = i++)
            {
                var (ui, vi) = Flat(Outline[i]);
                var (uj, vj) = Flat(Outline[j]);
                var (du, dv) = (uj - ui, vj - vi);
                var len2 = du * du + dv * dv;
                var t = len2 == 0 ? 0 : Math.Clamp(((u - ui) * du + (v - vi) * dv) / len2, 0, 1);
                if (Math.Abs(u - (ui + t * du)) + Math.Abs(v - (vi + t * dv)) <= tol)
                    return true;
                if ((vi > v) != (vj > v) && u < (uj - ui) * (v - vi) / (vj - vi) + ui)
                    inside = !inside;
            }

            return inside;
        }

        foreach (var tendon in Tendons ?? Array.Empty<SlabTendon>())
        {
            foreach (var e in tendon.Validate($"Laje {Id}"))
                yield return e;
            if (tendon.Path.Any(p => !InPlane(p) || !Inside(p)))
                yield return $"Laje {Id}, cabo \"{tendon.Name}\": os pontos do traçado precisam estar no plano e dentro do contorno da laje.";
        }

        // shortcut: não confere se a região cabe dentro do contorno da laje; conferir quando a tela desenhar regiões.
        var i = 0;
        foreach (var r in Regions ?? Array.Empty<SlabRegion>())
        {
            var what = $"Laje {Id}, região {++i}";
            foreach (var e in PlaneGeometry.Check(r.Outline, null, what))
                yield return e;
            if (!r.Outline.All(InPlane))
                yield return $"{what}: o contorno precisa estar no plano da laje.";
            if (r.Kind == SlabRegionKind.Recess ? r.Offset is not { } o || o == 0 || !double.IsFinite(o) : !(r.Thickness > 0) || double.IsInfinity(r.Thickness!.Value))
                yield return r.Kind == SlabRegionKind.Recess ? $"{what}: informe o deslocamento do rebaixo." : $"{what}: informe a espessura maior que zero.";
        }
    }

    /// <summary>Verdadeiro quando o plano do contorno é vertical (normal sem componente Z, tolerância de 0,1%).</summary>
    public static bool IsVertical(IReadOnlyList<Vector3> outline) => Math.Abs(PlaneGeometry.Normal(outline).Z) < 1e-3;
}

/// <summary>Posição do plano da placa na espessura, só para o desenho (formato 52, ADR 0276).</summary>
public enum PlateAlignment
{
    /// <summary>Plano dos nós no meio da espessura.</summary>
    Middle,

    /// <summary>Plano dos nós na face de cima (lado da normal): a peça fica abaixo dele.</summary>
    Top,

    /// <summary>Plano dos nós na face de baixo: a peça fica acima dele.</summary>
    Bottom,
}

/// <summary>Papel da placa no modelo (formato 17, ADR 0241). O cálculo trata as duas igualmente, como casca.</summary>
public enum PlateKind
{
    /// <summary>Laje, radier ou placa qualquer.</summary>
    Slab,

    /// <summary>Parede: placa num plano vertical.</summary>
    Wall,
}

/// <summary>
/// Carga por unidade de área numa placa (kN/m²), aplicada a todos os elementos gerados para ela. Direção como na
/// <see cref="ShellPressure"/>. A placa é referida pelo número, porque é um registro trocado a cada edição.
/// </summary>
public sealed record PlatePressure(int Plate, double Value, ShellLoadDirection Direction = ShellLoadDirection.LocalZ)
{
    /// <summary>
    /// Quanto a carga cresce por metro abaixo da cota <see cref="Surface"/>, kN/m³, somado a <see cref="Value"/> (empuxo de terra ou de
    /// água, formato 62, ADR 0286); nulo na carga uniforme.
    /// </summary>
    public double? Gradient { get; init; }

    /// <summary>Cota Z do nível da terra ou da água, m; sem <see cref="Gradient"/> não conta.</summary>
    public double? Surface { get; init; }

    /// <summary>Item da biblioteca de cargas que deu a carga (formato 74, ADR 0297); nulo = digitada.</summary>
    public LoadSource? Source { get; init; }

    /// <summary>Carga na cota <paramref name="z"/>, kN/m².</summary>
    public double At(double z) => Value + (Gradient is { } g ? g * Math.Max(0, (Surface ?? 0) - z) : 0);

    /// <summary>A mesma carga vezes <paramref name="factor"/>.</summary>
    public PlatePressure Times(double factor) => this with { Value = factor * Value, Gradient = factor * Gradient };
}

/// <summary>
/// Carga em linha numa placa (kN/m, na vertical global: negativa para baixo), como a parede sobre a laje sem viga (formato 60,
/// ADR 0282). A malha não precisa passar pela linha: no modelo de análise ela vira cargas pontuais iguais ao longo dela.
/// </summary>
public sealed record PlateLineLoad(int Plate, Vector3 Start, Vector3 End, double Value)
{
    /// <summary>Comprimento da linha (m).</summary>
    public double Length => (End - Start).Length;

    /// <summary>Item da biblioteca de cargas que deu a carga (formato 74, ADR 0297); nulo = digitada.</summary>
    public LoadSource? Source { get; init; }
}

/// <summary>Como o pano de carga leva a carga às barras.</summary>
public enum PanelDistribution
{
    /// <summary>Em duas direções: cada ponto vai para a barra mais próxima (áreas de influência pelas bissetrizes).</summary>
    TwoWay,

    /// <summary>Numa direção: cada ponto vai, ao longo de <see cref="LoadPanel.SpanDirection"/>, para a barra mais próxima.</summary>
    OneWay,
}

/// <summary>
/// Pano de distribuição de carga (formato 7, ADR 0050): região plana sem rigidez que leva cargas por área às barras do
/// seu plano, em uma ou duas direções. As cargas do pano ficam em cada caso (<see cref="PanelLoad"/>) e viram cargas
/// distribuídas nas barras no modelo de análise.
/// </summary>
/// <param name="Id">Número do pano, único entre os panos.</param>
/// <param name="Outline">Vértices do contorno, em sequência, no mesmo plano (m).</param>
/// <param name="Distribution">Uma ou duas direções.</param>
public sealed record LoadPanel(int Id, IReadOnlyList<Vector3> Outline, PanelDistribution Distribution = PanelDistribution.TwoWay)
{
    /// <summary>Nome livre.</summary>
    public string? Name { get; init; }

    /// <summary>Direção em que a carga caminha até as barras (pano numa direção), projetada no plano do pano.</summary>
    public Vector3? SpanDirection { get; init; }

    /// <summary>Barras que recebem a carga, pelo número; nulo = todas as barras do plano do pano que o tocam.</summary>
    public IReadOnlyList<int>? Members { get; init; }

    /// <summary>Confere a geometria e a direção; devolve os problemas (vazio quando o pano está certo).</summary>
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>(PlaneGeometry.Check(Outline, null, $"Pano {Id}"));
        if (Distribution == PanelDistribution.OneWay)
        {
            if (SpanDirection is not { } d || d.Length == 0)
            {
                errors.Add($"Pano {Id}: o pano numa direção precisa da direção do vão.");
            }
            else if (errors.Count == 0 && Math.Abs(Vector3.Dot(d.Normalized(), PlaneGeometry.Normal(Outline))) > 1 - 1e-6)
            {
                errors.Add($"Pano {Id}: a direção do vão não pode ser perpendicular ao pano.");
            }
        }

        return errors;
    }
}

/// <summary>
/// Carga por unidade de área do pano (kN/m², sobre a área do pano), numa direção global ou na normal do pano
/// (<see cref="LoadDirection.LocalZ"/>: a normal do contorno pela regra da mão direita, <see cref="PlaneGeometry.Normal"/>),
/// que serve ao pano inclinado (vento no telhado). Sinal como nas cargas de barra: gravidade é negativa em Z.
/// </summary>
public sealed record PanelLoad(int Panel, double Value, LoadDirection Direction = LoadDirection.GlobalZ)
{
    /// <summary>
    /// Faixas da carga no pano (formato 65, ADR 0122): a pressão muda em degraus ao longo de um eixo, como as zonas das
    /// Tabelas 6 e 7 da NBR 6123. <see cref="Value"/> continua sendo a média no pano. Nula = carga uniforme.
    /// </summary>
    public PanelLoadBands? Bands { get; init; }

    /// <summary>Item da biblioteca de cargas que deu a carga (formato 74, ADR 0297); nulo = digitada.</summary>
    public LoadSource? Source { get; init; }

    /// <summary>Pressão no ponto <paramref name="position"/> (coordenada ao longo do eixo das faixas), na escala de <see cref="Value"/>.</summary>
    public double At(double position) => Bands is { } b ? b.At(position) * Value / b.Reference : Value;

    public bool Equals(PanelLoad? other) =>
        other is not null && Panel == other.Panel && Value.Equals(other.Value) && Direction == other.Direction && Equals(Bands, other.Bands)
        && Equals(Source, other.Source);

    public override int GetHashCode() => HashCode.Combine(Panel, Value, Direction);
}

/// <summary>
/// Degraus da carga do pano ao longo de <see cref="Axis"/> (vetor unitário global). Cada faixa vale de <c>From</c> (coordenada
/// p·Axis, m) até o <c>From</c> da próxima; antes da primeira vale a primeira. <see cref="Reference"/> é o valor médio do pano
/// quando as faixas foram calculadas: a carga escalada (combinações, edição do valor) escala as faixas junto.
/// </summary>
public sealed record PanelLoadBands(
    [property: System.Text.Json.Serialization.JsonConverter(typeof(Reacao.Core.IO.Vector3ArrayConverter))] Vector3 Axis,
    IReadOnlyList<PanelLoadBand> Steps, double Reference)
{
    public double At(double position)
    {
        var value = Steps[0].Value;
        foreach (var s in Steps)
        {
            if (position < s.From) break;
            value = s.Value;
        }
        return value;
    }

    public bool Equals(PanelLoadBands? other) =>
        other is not null && Axis == other.Axis && Reference.Equals(other.Reference) && Steps.SequenceEqual(other.Steps);

    public override int GetHashCode() => HashCode.Combine(Axis, Reference, Steps.Count);

    /// <summary>Problemas nos valores (vazio quando estão certos).</summary>
    public string? Error() =>
        Steps.Count == 0 ? "faixas sem degrau"
        : Math.Abs(Axis.Length - 1) > 1e-6 ? "eixo das faixas não é unitário"
        : !(Reference != 0 && double.IsFinite(Reference)) ? "valor de referência das faixas nulo"
        : Steps.Any(s => !double.IsFinite(s.From) || !double.IsFinite(s.Value)) ? "faixa com número inválido"
        : Steps.Zip(Steps.Skip(1)).Any(p => p.Second.From <= p.First.From) ? "faixas fora de ordem"
        : null;
}

/// <summary>Uma faixa: começa em <paramref name="From"/> (m ao longo do eixo) e vale <paramref name="Value"/> (kN/m², sinal do pano).</summary>
public sealed record PanelLoadBand(double From, double Value);

/// <summary>Contas de geometria plana usadas por placas e panos.</summary>
public static class PlaneGeometry
{
    /// <summary>Normal unitária do polígono pelo método de Newell (sentido pela regra da mão direita).</summary>
    public static Vector3 Normal(IReadOnlyList<Vector3> polygon)
    {
        double x = 0, y = 0, z = 0;
        for (var i = 0; i < polygon.Count; i++)
        {
            var a = polygon[i];
            var b = polygon[(i + 1) % polygon.Count];
            x += (a.Y - b.Y) * (a.Z + b.Z);
            y += (a.Z - b.Z) * (a.X + b.X);
            z += (a.X - b.X) * (a.Y + b.Y);
        }

        var n = new Vector3(x, y, z);
        return n.Length == 0 ? n : n.Normalized();
    }

    /// <summary>Ponto no polígono, projetado no plano mais aberto da normal.</summary>
    public static bool Contains(IReadOnlyList<Vector3> outline, Vector3 p, Vector3 normal)
    {
        var (ax, ay, az) = (Math.Abs(normal.X), Math.Abs(normal.Y), Math.Abs(normal.Z));
        Func<Vector3, (double, double)> uv = az >= ax && az >= ay ? v => (v.X, v.Y) : ax >= ay ? v => (v.Y, v.Z) : v => (v.X, v.Z);
        var (px, py) = uv(p);
        var inside = false;
        for (int i = 0, j = outline.Count - 1; i < outline.Count; j = i++)
        {
            var (xi, yi) = uv(outline[i]);
            var (xj, yj) = uv(outline[j]);
            if ((yi > py) != (yj > py) && px < (xj - xi) * (py - yi) / (yj - yi) + xi)
                inside = !inside;
        }

        return inside;
    }

    /// <summary>Área do polígono plano (m²).</summary>
    public static double Area(IReadOnlyList<Vector3> polygon)
    {
        var sum = Vector3.Zero;
        for (var i = 0; i < polygon.Count; i++)
        {
            sum += Vector3.Cross(polygon[i], polygon[(i + 1) % polygon.Count]);
        }

        return 0.5 * Math.Abs(Vector3.Dot(sum, Normal(polygon)));
    }

    /// <summary>Confere contorno (três vértices ou mais, área, planicidade) e aberturas no mesmo plano.</summary>
    public static IReadOnlyList<string> Check(
        IReadOnlyList<Vector3>? outline, IReadOnlyList<IReadOnlyList<Vector3>>? openings, string label, double tolerance = 1e-6)
    {
        var errors = new List<string>();
        if (outline is null || outline.Count < 3)
        {
            errors.Add($"{label}: o contorno precisa de pelo menos três vértices.");
            return errors;
        }

        var normal = Normal(outline);
        if (normal.Length == 0 || Area(outline) <= tolerance * tolerance)
        {
            errors.Add($"{label}: o contorno não tem área.");
            return errors;
        }

        var size = outline.Max(p => (p - outline[0]).Length);
        bool OnPlane(Vector3 p) => Math.Abs(Vector3.Dot(p - outline[0], normal)) <= Math.Max(tolerance, 1e-9 * size);
        if (!outline.All(OnPlane))
        {
            errors.Add($"{label}: os vértices do contorno não estão no mesmo plano.");
        }

        foreach (var opening in openings ?? Array.Empty<IReadOnlyList<Vector3>>())
        {
            if (opening.Count < 3 || !opening.All(OnPlane))
            {
                errors.Add($"{label}: cada abertura precisa de três vértices ou mais, no plano do contorno.");
            }
        }

        return errors;
    }
}
