using Reacao.Core.Model;

namespace Reacao.Core.Meshing;

/// <summary>Tipo de elemento gerado pela malha de sólidos.</summary>
public enum SolidMeshType
{
    /// <summary>Hexaedros de 8 nós.</summary>
    Hexahedra,

    /// <summary>Tetraedros de 10 nós (cada célula dividida em seis).</summary>
    QuadraticTetrahedra,

    /// <summary>Tetraedros de 4 nós (cada célula dividida em seis); rígidos na flexão, só para conferência.</summary>
    LinearTetrahedra,
}

/// <summary>Malha de um bloco: nós dos cantos das células [i, j, k] e os sólidos criados.</summary>
public sealed record SolidMesh(Node[,,] Grid, IReadOnlyList<SolidElement> Solids)
{
    /// <summary>Nós de canto num plano da grade: eixo 0, 1 ou 2 e índice do plano.</summary>
    public IReadOnlyList<Node> Plane(int axis, int index)
    {
        var result = new List<Node>();
        for (var i = 0; i < Grid.GetLength(0); i++)
        {
            for (var j = 0; j < Grid.GetLength(1); j++)
            {
                for (var k = 0; k < Grid.GetLength(2); k++)
                {
                    if ((axis == 0 ? i : axis == 1 ? j : k) == index)
                    {
                        result.Add(Grid[i, j, k]);
                    }
                }
            }
        }

        return result;
    }
}

/// <summary>Malha de uma extrusão: nós de canto de cada camada (camada 0 no contorno dado) e os tetraedros criados.</summary>
public sealed record ExtrusionMesh(IReadOnlyList<IReadOnlyList<Node>> Layers, IReadOnlyList<SolidElement> Solids);

/// <summary>
/// Geração de malha de sólidos: blocos de seis faces (bloco de fundação, consolo, trecho de viga-parede) e extrusões de
/// contorno qualquer em tetraedros.
/// </summary>
public static class SolidMesher
{
    /// <summary>
    /// Malha mapeada de um bloco definido pelos oito cantos (na ordem dos nós do hexaedro: quatro de uma face e os
    /// quatro da face oposta). Nós que coincidem com nós existentes são reaproveitados.
    /// </summary>
    public static SolidMesh Block(
        StructuralModel model, IReadOnlyList<Vector3> corners, int n1, int n2, int n3, Material material,
        SolidMeshType type = SolidMeshType.Hexahedra, double tolerance = 1e-6)
    {
        if (corners.Count != 8 || n1 < 1 || n2 < 1 || n3 < 1)
        {
            throw new ArgumentException("O bloco precisa de oito cantos e de pelo menos um elemento em cada direção.");
        }

        var existing = new Dictionary<(long, long, long), Node>();
        (long, long, long) Key(Vector3 p) =>
            ((long)Math.Round(p.X / tolerance), (long)Math.Round(p.Y / tolerance), (long)Math.Round(p.Z / tolerance));
        foreach (var n in model.Nodes)
        {
            existing[Key(new Vector3(n.X, n.Y, n.Z))] = n;
        }

        var nextNode = model.Nodes.Count == 0 ? 1 : model.Nodes.Max(n => n.Id) + 1;
        Node NodeAt(Vector3 p)
        {
            if (!existing.TryGetValue(Key(p), out var node))
            {
                node = model.AddNode(nextNode++, p.X, p.Y, p.Z);
                existing[Key(p)] = node;
            }

            return node;
        }

        Vector3 Point(double r, double s, double t) =>
            corners[0] * ((1 - r) * (1 - s) * (1 - t)) + corners[1] * (r * (1 - s) * (1 - t))
            + corners[2] * (r * s * (1 - t)) + corners[3] * ((1 - r) * s * (1 - t))
            + corners[4] * ((1 - r) * (1 - s) * t) + corners[5] * (r * (1 - s) * t)
            + corners[6] * (r * s * t) + corners[7] * ((1 - r) * s * t);

        var grid = new Node[n1 + 1, n2 + 1, n3 + 1];
        for (var i = 0; i <= n1; i++)
        {
            for (var j = 0; j <= n2; j++)
            {
                for (var k = 0; k <= n3; k++)
                {
                    grid[i, j, k] = NodeAt(Point((double)i / n1, (double)j / n2, (double)k / n3));
                }
            }
        }

        var nextSolid = model.Solids.Count == 0 ? 1 : model.Solids.Max(s => s.Id) + 1;
        var solids = new List<SolidElement>();
        Node Middle(Node a, Node b) => NodeAt(new Vector3((a.X + b.X) / 2, (a.Y + b.Y) / 2, (a.Z + b.Z) / 2));
        for (var i = 0; i < n1; i++)
        {
            for (var j = 0; j < n2; j++)
            {
                for (var k = 0; k < n3; k++)
                {
                    var c = new[]
                    {
                        grid[i, j, k], grid[i + 1, j, k], grid[i + 1, j + 1, k], grid[i, j + 1, k],
                        grid[i, j, k + 1], grid[i + 1, j, k + 1], grid[i + 1, j + 1, k + 1], grid[i, j + 1, k + 1],
                    };
                    if (type == SolidMeshType.Hexahedra)
                    {
                        solids.Add(model.AddSolid(new SolidElement(nextSolid++, c, material)));
                        continue;
                    }

                    // Seis tetraedros em torno da diagonal 1-7 (a mesma em todas as células: faces compatíveis).
                    foreach (var (a, b) in new[] { (1, 2), (2, 3), (3, 7), (7, 4), (4, 5), (5, 1) })
                    {
                        var t = new[] { c[0], c[a], c[b], c[6] };
                        if (type == SolidMeshType.LinearTetrahedra)
                        {
                            solids.Add(model.AddSolid(new SolidElement(nextSolid++, t, material)));
                        }
                        else
                        {
                            var nodes = new List<Node>(t)
                            {
                                Middle(t[0], t[1]), Middle(t[1], t[2]), Middle(t[2], t[0]),
                                Middle(t[0], t[3]), Middle(t[1], t[3]), Middle(t[2], t[3]),
                            };
                            solids.Add(model.AddSolid(new SolidElement(nextSolid++, nodes, material)));
                        }
                    }
                }
            }
        }

        return new SolidMesh(grid, solids);
    }

    /// <summary>
    /// Malha de tetraedros de um sólido de contorno qualquer extrudado: o contorno plano (com aberturas) é triangulado
    /// por <see cref="PanelMesher.Polygon"/> com lados de até <paramref name="maxSize"/>, repetido em
    /// <paramref name="layers"/> camadas ao longo de <paramref name="extrusion"/>, e cada prisma triangular é dividido
    /// em três tetraedros. A divisão segue a numeração dos nós do contorno: em cada face lateral a diagonal liga o nó de
    /// número maior embaixo ao de número menor em cima, a mesma regra dos dois prismas vizinhos, e as faces conferem
    /// (Dompierre et al., 1999, "How to subdivide pyramids, prisms and hexahedra into tetrahedra"). Serve a blocos sobre
    /// estacas, consolos e sapatas de planta qualquer, pilares e paredes com aberturas. Nós que coincidem com nós
    /// existentes são reaproveitados. Gerador próprio: o TetGen é AGPL e, embutido, travaria a licença comercial que o
    /// termo de contribuição reserva (ADR 00193).
    /// </summary>
    public static ExtrusionMesh Extrusion(
        StructuralModel model, IReadOnlyList<Vector3> outline, Vector3 extrusion, int layers, double maxSize, Material material,
        SolidMeshType type = SolidMeshType.QuadraticTetrahedra, IReadOnlyList<IReadOnlyList<Vector3>>? openings = null, double tolerance = 1e-6)
    {
        if (type == SolidMeshType.Hexahedra)
        {
            throw new ArgumentException("A extrusão gera tetraedros (de 4 ou de 10 nós).", nameof(type));
        }

        if (layers < 1)
        {
            throw new ArgumentException("A extrusão precisa de pelo menos uma camada.", nameof(layers));
        }

        // Triangulação da base num modelo à parte: só a geometria dos triângulos é usada.
        var plane = new StructuralModel();
        var flat = PanelMesher.Polygon(plane, outline, maxSize, new PanelProperties(1, material), openings, tolerance: tolerance);
        var normal = Vector3.Zero;
        for (var i = 0; i < outline.Count; i++)
        {
            normal += Vector3.Cross(outline[i], outline[(i + 1) % outline.Count]);
        }

        if (Math.Abs(Vector3.Dot(normal.Normalized(), extrusion)) < 1e-9 * extrusion.Length)
        {
            throw new ArgumentException("A direção da extrusão não pode estar no plano do contorno.", nameof(extrusion));
        }

        var existing = new Dictionary<(long, long, long), Node>();
        (long, long, long) Key(Vector3 p) =>
            ((long)Math.Round(p.X / tolerance), (long)Math.Round(p.Y / tolerance), (long)Math.Round(p.Z / tolerance));
        foreach (var n in model.Nodes)
        {
            existing[Key(new Vector3(n.X, n.Y, n.Z))] = n;
        }

        var nextNode = model.Nodes.Count == 0 ? 1 : model.Nodes.Max(n => n.Id) + 1;
        Node NodeAt(Vector3 p)
        {
            if (!existing.TryGetValue(Key(p), out var node))
            {
                node = model.AddNode(nextNode++, p.X, p.Y, p.Z);
                existing[Key(p)] = node;
            }

            return node;
        }

        var index = flat.Nodes.Select((n, i) => (n.Id, i)).ToDictionary(x => x.Id, x => x.i);
        var grid = new Node[layers + 1][];
        for (var k = 0; k <= layers; k++)
        {
            var offset = extrusion * ((double)k / layers);
            grid[k] = flat.Nodes.Select(n => NodeAt(new Vector3(n.X, n.Y, n.Z) + offset)).ToArray();
        }

        static Vector3 P(Node n) => new(n.X, n.Y, n.Z);
        Node Middle(Node a, Node b) => NodeAt((P(a) + P(b)) * 0.5);
        var nextSolid = model.Solids.Count == 0 ? 1 : model.Solids.Max(s => s.Id) + 1;
        var solids = new List<SolidElement>();
        foreach (var shell in flat.Shells)
        {
            // Cantos do triângulo em ordem crescente de número: a < b < c.
            var t = shell.Nodes.Select(n => index[n.Id]).Distinct().OrderBy(i => i).ToArray();
            for (var k = 0; k < layers; k++)
            {
                Node B(int i) => grid[k][t[i]];
                Node T(int i) => grid[k + 1][t[i]];
                foreach (var tet in new[] { new[] { B(0), B(1), B(2), T(0) }, new[] { B(1), B(2), T(0), T(1) }, new[] { B(2), T(0), T(1), T(2) } })
                {
                    if (Vector3.Dot(Vector3.Cross(P(tet[1]) - P(tet[0]), P(tet[2]) - P(tet[0])), P(tet[3]) - P(tet[0])) < 0)
                    {
                        (tet[1], tet[2]) = (tet[2], tet[1]);
                    }

                    var nodes = type == SolidMeshType.LinearTetrahedra
                        ? tet
                        : new[]
                        {
                            tet[0], tet[1], tet[2], tet[3],
                            Middle(tet[0], tet[1]), Middle(tet[1], tet[2]), Middle(tet[2], tet[0]),
                            Middle(tet[0], tet[3]), Middle(tet[1], tet[3]), Middle(tet[2], tet[3]),
                        };
                    solids.Add(model.AddSolid(new SolidElement(nextSolid++, nodes, material)));
                }
            }
        }

        return new ExtrusionMesh(grid, solids);
    }

    /// <summary>Bloco reto alinhado aos eixos globais.</summary>
    public static SolidMesh Box(
        StructuralModel model, Vector3 origin, Vector3 size, int nx, int ny, int nz, Material material,
        SolidMeshType type = SolidMeshType.Hexahedra)
    {
        Vector3 P(double x, double y, double z) => new(origin.X + x * size.X, origin.Y + y * size.Y, origin.Z + z * size.Z);
        return Block(
            model,
            new[] { P(0, 0, 0), P(1, 0, 0), P(1, 1, 0), P(0, 1, 0), P(0, 0, 1), P(1, 0, 1), P(1, 1, 1), P(0, 1, 1) },
            nx, ny, nz, material, type);
    }
}
