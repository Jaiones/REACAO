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

    /// <summary>Verdadeiro para o elemento triangular.</summary>
    public bool IsTriangle => Nodes.Count == 3;

    public int Id { get; }
    public IReadOnlyList<Node> Nodes { get; }
    public double Thickness { get; }
    public Material Material { get; }

    /// <summary>
    /// Placa fina (teoria de Kirchhoff): despreza a deformação por cortante transversal. O padrão é considerá-la
    /// (teoria de Mindlin), o que vale para placas finas e espessas.
    /// </summary>
    public bool ThinPlate { get; init; }

    /// <summary>
    /// Base elástica de Winkler sob o elemento: rigidez por unidade de área na direção normal (força/comprimento³).
    /// Age nos dois sentidos. Zero = sem base.
    /// </summary>
    public double FoundationModulus { get; init; }

    /// <summary>Coeficiente de Poisson do material isotrópico.</summary>
    public double PoissonRatio => Material.ElasticModulus / (2 * Material.ShearModulus) - 1;

    /// <summary>Eixos locais (x, y, z) e centro do elemento.</summary>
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

/// <summary>Direção de uma carga distribuída por área num elemento de casca.</summary>
public enum ShellLoadDirection
{
    /// <summary>Normal ao elemento (eixo z local): pressão.</summary>
    LocalZ,
    GlobalX,
    GlobalY,
    GlobalZ,
}

/// <summary>Carga uniforme por unidade de área num elemento de casca.</summary>
public sealed record ShellPressure(ShellElement Shell, double Value, ShellLoadDirection Direction = ShellLoadDirection.LocalZ);
