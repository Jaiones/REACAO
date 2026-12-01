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

/// <summary>Geração de malha de sólidos para blocos de seis faces (bloco de fundação, consolo, trecho de viga-parede).</summary>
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
