namespace Reacao.Core.Model;

/// <summary>
/// Elemento de casca plano de quatro nós ou triangular de três nós (laje, parede, chapa dobrada), com rigidez de
/// membrana e de flexão.
/// Os nós são dados em sequência ao redor do elemento. Eixos locais: x na direção do nó 1 para o nó 2, z normal ao
/// elemento (sentido dado pela ordem dos nós, regra da mão direita) e y = z × x. O material precisa de E e G
/// (o coeficiente de Poisson sai de ν = E/2G − 1).
/// </summary>
public sealed class ShellElement
{
    public ShellElement(int id, Node n1, Node n2, Node n3, Node n4, double thickness, Material material)
    {
        Id = id;
        Nodes = new[] { n1, n2, n3, n4 };
        Thickness = thickness;
        Material = material;
    }

    /// <summary>Elemento triangular de três nós.</summary>
    public ShellElement(int id, Node n1, Node n2, Node n3, double thickness, Material material)
    {
        Id = id;
        Nodes = new[] { n1, n2, n3 };
        Thickness = thickness;
        Material = material;
    }

    /// <summary>Cópia com outro número (renumeração da malha das placas no modelo de análise).</summary>
    internal ShellElement WithId(int id, IReadOnlyList<Node>? nodes = null) => new(id, this, nodes ?? Nodes, Thickness, BendingThickness);

    /// <summary>Cópia com outras espessuras (regiões da laje no modelo de análise).</summary>
    internal ShellElement WithThickness(double thickness, double? bendingThickness) => new(Id, this, Nodes, thickness, bendingThickness);

    internal ShellElement WithModifiers(ShellModifiers? modifiers) => new(Id, this, Nodes, Thickness, BendingThickness) { Modifiers = modifiers };

    private ShellElement(int id, ShellElement o, IReadOnlyList<Node> nodes, double thickness, double? bendingThickness)
    {
        Id = id;
        Nodes = nodes;
        Thickness = thickness;
        Material = o.Material;
        BendingThickness = bendingThickness;
        Modifiers = o.Modifiers;
        ThinPlate = o.ThinPlate;
        FoundationModulus = o.FoundationModulus;
        FoundationContact = o.FoundationContact;
        Orthotropy = o.Orthotropy;
        MaterialDirection = o.MaterialDirection;
    }

    /// <summary>Troca nós por outros na mesma posição, só no modelo de análise (borda da laje apoiada); as cargas seguem no elemento.</summary>
    internal void Reconnect(IReadOnlyDictionary<int, Node> copies) => Nodes = Nodes.Select(n => copies.GetValueOrDefault(n.Id, n)).ToArray();

    /// <summary>Verdadeiro para o elemento triangular.</summary>
    public bool IsTriangle => Nodes.Count == 3;

    public int Id { get; }
    public IReadOnlyList<Node> Nodes { get; private set; }
    public double Thickness { get; }
    public Material Material { get; }

    /// <summary>
    /// Espessura usada na flexão e no cortante transversal, quando diferente da de membrana; nulo = a mesma
    /// <see cref="Thickness"/>. Serve para representar por rigidez equivalente uma laje nervurada ou com capa: a
    /// espessura de membrana (e de peso e massa) é a da área de concreto e a de flexão é a que dá a inércia da seção.
    /// As tensões nas faces calculadas dos esforços deixam de valer para a seção real.
    /// </summary>
    public double? BendingThickness { get; init; }

    /// <summary>Fatores de rigidez do elemento (membrana, flexão e cortante transversal); nulo = rigidez integral.</summary>
    public ShellModifiers? Modifiers { get; init; }

    /// <summary>
    /// Placa fina (teoria de Kirchhoff): despreza a deformação por cortante transversal. O padrão é considerá-la
    /// (teoria de Mindlin), o que vale para placas finas e espessas.
    /// </summary>
    public bool ThinPlate { get; init; }

    /// <summary>
    /// Base elástica de Winkler sob o elemento: rigidez por unidade de área na direção normal (força/comprimento³).
    /// Zero = sem base.
    /// </summary>
    public double FoundationModulus { get; init; }

    /// <summary>
    /// Lado em que a base elástica encosta no elemento. Padrão: age nos dois sentidos. <see cref="FoundationContact.BelowOnly"/>
    /// é a base do lado −z local (radier com z para cima): o elemento que sobe descola e a base deixa de reagir nele.
    /// </summary>
    public FoundationContact FoundationContact { get; init; } = FoundationContact.Both;

    /// <summary>
    /// Material ortotrópico. Quando definido, substitui E e G do material (que continua valendo para peso e massa).
    /// A direção principal 1 é o eixo x local girado de <see cref="OrthotropicMaterial.Angle"/>, ou a projeção de
    /// <see cref="MaterialDirection"/> no plano do elemento, quando informada.
    /// </summary>
    public OrthotropicMaterial? Orthotropy { get; init; }

    /// <summary>
    /// Direção principal 1 do material ortotrópico, em eixos globais (por exemplo, a direção das nervuras de uma
    /// laje). É projetada no plano de cada elemento, de modo que não depende da numeração dos nós.
    /// </summary>
    public Vector3? MaterialDirection { get; init; }

    /// <summary>Ângulo (radianos) da direção principal 1 do material, medido do eixo x local em torno de z local.</summary>
    public double MaterialAngle()
    {
        if (Orthotropy is null)
        {
            return 0.0;
        }

        if (MaterialDirection is not { } direction)
        {
            return Orthotropy.Angle;
        }

        var (x, y, _, _) = LocalAxes();
        return Math.Atan2(Vector3.Dot(direction, y), Vector3.Dot(direction, x));
    }

    /// <summary>Coeficiente de Poisson do material isotrópico.</summary>
    public double PoissonRatio => Material.ElasticModulus / (2 * Material.ShearModulus) - 1;

    /// <summary>Eixos locais (x, y, z) e centro do elemento.</summary>
    /// <summary>
    /// Quadrilátero: menor razão entre o jacobiano do mapeamento bilinear num canto e o jacobiano médio (área/4),
    /// no plano do elemento. O jacobiano bilinear tem o mínimo num canto, então razão positiva em todos os cantos
    /// garante det J &gt; 0 em todos os pontos de Gauss; zero ou negativa = canto reentrante (côncavo), degenerado ou
    /// invertido. Triângulo: 1 (jacobiano constante, coberto pela área positiva).
    /// </summary>
    public double MinimumJacobianRatio()
    {
        if (Nodes.Count != 4 || Area <= 0)
        {
            return Area > 0 ? 1 : 0;
        }

        var (_, _, z, _) = LocalAxes();
        var p = Nodes.Select(n => new Vector3(n.X, n.Y, n.Z)).ToArray();
        var worst = double.PositiveInfinity;
        for (var i = 0; i < 4; i++)
        {
            var next = p[(i + 1) % 4] - p[i];
            var previous = p[(i + 3) % 4] - p[i];
            // Canto i: det J = (lado para o próximo × lado para o anterior)·n / 4, e a média é área / 4.
            worst = Math.Min(worst, Vector3.Dot(Vector3.Cross(next, previous), z) / Area);
        }

        return worst;
    }

    public (Vector3 X, Vector3 Y, Vector3 Z, Vector3 Center) LocalAxes()
    {
        Vector3 P(int i) => new(Nodes[i].X, Nodes[i].Y, Nodes[i].Z);
        var z = IsTriangle
            ? Vector3.Cross(P(1) - P(0), P(2) - P(0)).Normalized()
            : Vector3.Cross(P(2) - P(0), P(3) - P(1)).Normalized();
        var edge = P(1) - P(0);
        var x = (edge - z * Vector3.Dot(edge, z)).Normalized();
        var y = Vector3.Cross(z, x);
        var center = IsTriangle ? (P(0) + P(1) + P(2)) * (1.0 / 3) : (P(0) + P(1) + P(2) + P(3)) * 0.25;
        return (x, y, z, center);
    }

    /// <summary>Área do elemento (projetada no seu plano médio).</summary>
    public double Area
    {
        get
        {
            Vector3 P(int i) => new(Nodes[i].X, Nodes[i].Y, Nodes[i].Z);
            return IsTriangle
                ? 0.5 * Vector3.Cross(P(1) - P(0), P(2) - P(0)).Length
                : 0.5 * Vector3.Cross(P(2) - P(0), P(3) - P(1)).Length;
        }
    }
}

/// <summary>
/// Constantes de um material ortotrópico em estado plano: módulos nas direções x e y locais, coeficiente de Poisson
/// ν12 (deformação em y por tensão em x), módulo de cisalhamento no plano e os dois transversais.
/// </summary>
public sealed record OrthotropicMaterial(double E1, double E2, double Nu12, double G12, double G13, double G23)
{
    /// <summary>Ângulo (radianos) da direção principal 1, medido do eixo x local do elemento em torno de z local.</summary>
    public double Angle { get; init; }

    /// <summary>Coeficiente de dilatação térmica na direção 1; nulo = o do material do elemento.</summary>
    public double? ThermalExpansion1 { get; init; }

    /// <summary>Coeficiente de dilatação térmica na direção 2; nulo = o do material do elemento.</summary>
    public double? ThermalExpansion2 { get; init; }
}

/// <summary>Direção de uma carga distribuída por área num elemento de casca.</summary>
public enum ShellLoadDirection
{
    /// <summary>Normal ao elemento (eixo z local): pressão.</summary>
    LocalZ,
    GlobalX,
    GlobalY,
    GlobalZ,
}

/// <summary>
/// Variação de temperatura num elemento de casca: <paramref name="Uniform"/> é a variação média (positiva = aquece)
/// e <paramref name="Gradient"/> é a variação por unidade de espessura (positiva = face +z mais quente).
/// Exige o coeficiente de dilatação térmica no material.
/// </summary>
public sealed record ShellTemperature(ShellElement Shell, double Uniform, double Gradient = 0.0);

/// <summary>
/// Carga por unidade de área num elemento de casca. Uniforme, de valor <paramref name="Value"/>, ou variando
/// linearmente entre os nós quando <see cref="NodeValues"/> é informado (empuxo de água ou de solo, vento com perfil).
/// </summary>
public sealed record ShellPressure(ShellElement Shell, double Value, ShellLoadDirection Direction = ShellLoadDirection.LocalZ)
{
    /// <summary>Intensidade em cada nó do elemento, na ordem dos nós; nulo = carga uniforme <see cref="Value"/>.</summary>
    public IReadOnlyList<double>? NodeValues { get; init; }

    /// <summary>
    /// Pressão seguidora: na análise de grandes deslocamentos continua normal à superfície deformada e proporcional à
    /// área deformada (pressão de fluido, insuflamento). Só na direção normal (uniforme ou variável entre os nós). Nas análises de
    /// pequenos deslocamentos só faz diferença na flambagem, onde entra com a rigidez de carga (anel e arco sob
    /// pressão de fluido).
    /// </summary>
    public bool Follower { get; init; }
}

/// <summary>
/// Força concentrada num ponto do interior de um elemento de casca (eixos globais). O ponto é projetado no plano do
/// elemento e a força vai aos nós pelas funções de forma.
/// </summary>
public sealed record ShellPointLoad(ShellElement Shell, Vector3 Point, Vector3 Force);

/// <summary>
/// Carga por unidade de comprimento num lado de um elemento de casca (parede sobre a laje, carga de borda), em eixos
/// globais. O lado <paramref name="Edge"/> vai do nó de índice Edge ao seguinte na ordem do elemento. Uniforme, ou
/// variando linearmente até <see cref="ForceAtEnd"/>.
/// </summary>
public sealed record ShellEdgeLoad(ShellElement Shell, int Edge, Vector3 Force)
{
    /// <summary>Valor no fim do lado; nulo = carga uniforme.</summary>
    public Vector3? ForceAtEnd { get; init; }
}

/// <summary>
/// Fatores que multiplicam as rigidezes de uma casca (1 = sem mudança): laje fissurada na análise global, parede
/// com rigidez reduzida fora do plano. Não mudam o peso nem a massa.
/// </summary>
public sealed record ShellModifiers(double Membrane = 1.0, double Bending = 1.0, double Shear = 1.0)
{
    /// <summary>
    /// Fator só da rigidez à torção da placa (o termo de Mxy da flexão), sobre o de <see cref="Bending"/>: a casca
    /// equivalente da laje nervurada, que torce bem menos que a maciça. Só do modelo de análise; não vai ao arquivo.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public double Twist { get; init; } = 1.0;

    /// <summary>
    /// Nervuras em duas direções: cada uma flete sozinha, então a placa não tem o termo cruzado de Poisson, D₁ = 0 e
    /// D_x = E·h_eq³/12 (Timoshenko e Woinowsky-Krieger, Theory of Plates and Shells, 2ª ed., art. 86). Com o Poisson da
    /// maciça a flecha saía uns 15% menor que a da grelha. Só do modelo de análise; não vai ao arquivo.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Ribbed { get; init; }

    /// <summary>
    /// Direção em que valem <see cref="Twist"/> e <see cref="Ribbed"/> (a das nervuras, ou a das barras da laje), em eixos globais,
    /// projetada no plano do elemento; nulo = o eixo x local dele. Só do modelo de análise; não vai ao arquivo.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public Vector3? Direction { get; init; }

    /// <summary>
    /// Capa sobre nervuras ou faixas: a flexão verdadeira está nas barras, e a <see cref="Bending"/> daqui só prende os nós
    /// soltos. Na 2ª ordem e na flambagem, a força no plano não muda a rigidez normal ao plano: com a flexão reduzida, a capa
    /// "flambava" com uma fração da carga real. Só do modelo de análise; não vai ao arquivo.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Topping { get; init; }
}
