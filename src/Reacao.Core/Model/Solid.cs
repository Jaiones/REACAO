namespace Reacao.Core.Model;

/// <summary>
/// Elemento sólido (volume): hexaedro de 8 nós, tetraedro de 4 nós ou tetraedro de 10 nós, com três translações por
/// nó. Material isotrópico (E e G; ν = E/2G − 1).
/// <para>Hexaedro: nós 1 a 4 numa face, em sequência, e 5 a 8 na face oposta, na mesma ordem (5 sobre 1), com a
/// face 1-2-3-4 vista de fora no sentido horário (ou seja, o produto (2−1)×(4−1) aponta para a face 5-6-7-8).</para>
/// <para>Tetraedro: nós 1 a 3 numa face, em sentido anti-horário visto do nó 4; no de 10 nós, seguem os nós do
/// meio das arestas 1-2, 2-3, 3-1, 1-4, 2-4 e 3-4.</para>
/// </summary>
public sealed class SolidElement
{
    public SolidElement(int id, IReadOnlyList<Node> nodes, Material material)
    {
        if (nodes.Count is not (4 or 8 or 10))
        {
            throw new ArgumentException("O sólido precisa de 8 nós (hexaedro), 4 ou 10 nós (tetraedro).", nameof(nodes));
        }

        Id = id;
        Nodes = nodes.ToArray();
        Material = material;
    }

    public int Id { get; }
    public IReadOnlyList<Node> Nodes { get; }
    public Material Material { get; }

    public bool IsHexahedron => Nodes.Count == 8;

    /// <summary>Coeficiente de Poisson do material.</summary>
    public double PoissonRatio => Material.ElasticModulus / (2 * Material.ShearModulus) - 1;

    /// <summary>Nós (índices locais) de cada face, com a normal para fora.</summary>
    public IReadOnlyList<int[]> Faces => IsHexahedron
        ? new[]
        {
            new[] { 0, 3, 2, 1 }, new[] { 4, 5, 6, 7 }, new[] { 0, 1, 5, 4 }, new[] { 1, 2, 6, 5 }, new[] { 2, 3, 7, 6 }, new[] { 3, 0, 4, 7 },
        }
        : Nodes.Count == 4
            ? new[] { new[] { 0, 2, 1 }, new[] { 0, 1, 3 }, new[] { 1, 2, 3 }, new[] { 2, 0, 3 } }
            : new[]
            {
                new[] { 0, 2, 1, 6, 5, 4 }, new[] { 0, 1, 3, 4, 8, 7 }, new[] { 1, 2, 3, 5, 9, 8 }, new[] { 2, 0, 3, 6, 7, 9 },
            };

    /// <summary>
    /// Menor razão det J / det J_ideal entre os nós e os pontos de integração (Gauss 2 × 2 × 2 no hexaedro e 4 pontos
    /// no tetraedro de 10 nós), com det J_ideal = volume / volume natural (8 no hexaedro, 1/6 no tetraedro). Vale 1 no
    /// elemento sem distorção; zero ou negativa quer dizer mapeamento degenerado ou invertido em algum ponto, mesmo
    /// com volume total positivo. No tetraedro de 4 nós o jacobiano é constante e a razão é 1 ou o sinal do volume.
    /// </summary>
    public double MinimumJacobianRatio()
    {
        var volume = Volume;
        if (Nodes.Count == 4)
        {
            return volume > 0 ? 1 : volume < 0 ? -1 : 0;
        }

        var points = new List<double[]>();
        var reference = 0.0;
        if (IsHexahedron)
        {
            double[] hx = { -1, 1, 1, -1, -1, 1, 1, -1 }, hy = { -1, -1, 1, 1, -1, -1, 1, 1 }, hz = { -1, -1, -1, -1, 1, 1, 1, 1 };
            var g = 1 / Math.Sqrt(3);
            for (var i = 0; i < 8; i++)
            {
                points.Add(new[] { hx[i], hy[i], hz[i] });
                points.Add(new[] { g * hx[i], g * hy[i], g * hz[i] });
            }

            points.Add(new[] { 0.0, 0, 0 });
            reference = Math.Abs(volume) / 8;
        }
        else
        {
            points.AddRange(new[]
            {
                new[] { 0.0, 0, 0 }, new[] { 1.0, 0, 0 }, new[] { 0.0, 1, 0 }, new[] { 0.0, 0, 1 },
                new[] { 0.5, 0, 0 }, new[] { 0.5, 0.5, 0 }, new[] { 0, 0.5, 0 }, new[] { 0, 0, 0.5 }, new[] { 0.5, 0, 0.5 }, new[] { 0, 0.5, 0.5 },
            });
            const double a = 0.5854101966249685, b = 0.1381966011250105;
            points.AddRange(new[] { new[] { b, b, b }, new[] { a, b, b }, new[] { b, a, b }, new[] { b, b, a } });
            reference = Math.Abs(volume) * 6;
        }

        if (reference == 0)
        {
            return 0;
        }

        return points.Min(p => JacobianDeterminant(p)) / reference;
    }

    private double JacobianDeterminant(double[] p)
    {
        var d = new double[Nodes.Count, 3];
        if (IsHexahedron)
        {
            double[] hx = { -1, 1, 1, -1, -1, 1, 1, -1 }, hy = { -1, -1, 1, 1, -1, -1, 1, 1 }, hz = { -1, -1, -1, -1, 1, 1, 1, 1 };
            for (var i = 0; i < 8; i++)
            {
                double a = 1 + hx[i] * p[0], b = 1 + hy[i] * p[1], c = 1 + hz[i] * p[2];
                d[i, 0] = hx[i] * b * c / 8;
                d[i, 1] = hy[i] * a * c / 8;
                d[i, 2] = hz[i] * a * b / 8;
            }
        }
        else
        {
            double[] l = { 1 - p[0] - p[1] - p[2], p[0], p[1], p[2] };
            double[,] dl = { { -1, -1, -1 }, { 1, 0, 0 }, { 0, 1, 0 }, { 0, 0, 1 } };
            (int A, int B)[] edges = { (0, 1), (1, 2), (2, 0), (0, 3), (1, 3), (2, 3) };
            for (var i = 0; i < 4; i++)
            {
                for (var c = 0; c < 3; c++)
                {
                    d[i, c] = (4 * l[i] - 1) * dl[i, c];
                }
            }

            for (var e = 0; e < 6; e++)
            {
                var (a, b) = edges[e];
                for (var c = 0; c < 3; c++)
                {
                    d[4 + e, c] = 4 * (dl[a, c] * l[b] + l[a] * dl[b, c]);
                }
            }
        }

        var j = new double[3, 3];
        for (var i = 0; i < Nodes.Count; i++)
        {
            double[] x = { Nodes[i].X, Nodes[i].Y, Nodes[i].Z };
            for (var a = 0; a < 3; a++)
            {
                for (var b = 0; b < 3; b++)
                {
                    j[a, b] += d[i, a] * x[b];
                }
            }
        }

        return j[0, 0] * (j[1, 1] * j[2, 2] - j[1, 2] * j[2, 1])
            - j[0, 1] * (j[1, 0] * j[2, 2] - j[1, 2] * j[2, 0])
            + j[0, 2] * (j[1, 0] * j[2, 1] - j[1, 1] * j[2, 0]);
    }

    /// <summary>Volume (pelos cantos; exato para faces planas).</summary>
    public double Volume
    {
        get
        {
            Vector3 P(int i) => new(Nodes[i].X, Nodes[i].Y, Nodes[i].Z);
            static double Tet(Vector3 a, Vector3 b, Vector3 c, Vector3 d) => Vector3.Dot(Vector3.Cross(b - a, c - a), d - a) / 6;
            if (!IsHexahedron)
            {
                return Tet(P(0), P(1), P(2), P(3));
            }

            // Hexaedro em seis tetraedros em torno da diagonal 1-7.
            return Tet(P(0), P(1), P(2), P(6)) + Tet(P(0), P(2), P(3), P(6)) + Tet(P(0), P(3), P(7), P(6))
                + Tet(P(0), P(7), P(4), P(6)) + Tet(P(0), P(4), P(5), P(6)) + Tet(P(0), P(5), P(1), P(6));
        }
    }
}

/// <summary>Força por unidade de área (eixos globais) numa face de um sólido (índice da face em <see cref="SolidElement.Faces"/>).</summary>
public sealed record SolidFaceLoad(SolidElement Solid, int Face, Vector3 Traction);

/// <summary>
/// Variação uniforme de temperatura num sólido (positiva = aquece). Exige o coeficiente de dilatação térmica no
/// material.
/// </summary>
public sealed record SolidTemperature(SolidElement Solid, double Uniform);

/// <summary>
/// Pressão numa face de um sólido: positiva comprime (age contra a normal de fora). Com <see cref="Follower"/>, na
/// análise de grandes deslocamentos a pressão acompanha a normal e a área da face deformada.
/// </summary>
public sealed record SolidPressure(SolidElement Solid, int Face, double Value)
{
    public bool Follower { get; init; }
}
