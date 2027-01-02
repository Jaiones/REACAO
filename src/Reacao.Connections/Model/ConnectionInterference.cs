using Reacao.Core.Model;

namespace Reacao.Connections.Model;

/// <summary>Duas chapas de ligações diferentes no mesmo nó que se interpenetram.</summary>
/// <param name="ConnectionA">Ligação da primeira chapa.</param>
/// <param name="PartA">Peça (operação) da primeira chapa.</param>
/// <param name="ConnectionB">Ligação da segunda chapa.</param>
/// <param name="PartB">Peça da segunda chapa.</param>
/// <param name="Depth">Penetração mínima entre as duas (m), no eixo que menos as separa.</param>
public sealed record Interference(int ConnectionA, int PartA, int ConnectionB, int PartB, double Depth);

/// <summary>
/// Interferência entre chapas de ligações diferentes no mesmo nó: cada chapa é o prisma da 3D da ligação, e duas chapas
/// se tocam quando nenhum eixo separa as duas (teorema do eixo separador: normais das faces e produtos das arestas).
/// </summary>
public static class ConnectionInterference
{
    /// <summary>Folga abaixo da qual o encosto não conta (chapas soldadas face a face, arredondamentos).</summary>
    public const double Tolerance = 0.001;

    /// <summary>As interferências do modelo, uma por par de chapas.</summary>
    public static IReadOnlyList<Interference> Find(StructuralModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        var found = new List<Interference>();
        foreach (var node in model.Connections.GroupBy(c => c.Node).Where(g => g.Count() > 1))
        {
            var plates = node.SelectMany(c => Plates(model, c).SelectMany(p => Bodies(p.Faces).Select(f => (Connection: c.Id, p.Part, Vertices: f.SelectMany(x => x).ToList(), Faces: f)))).ToList();
            for (var i = 0; i < plates.Count; i++)
            {
                for (var j = i + 1; j < plates.Count; j++)
                {
                    var (a, b) = (plates[i], plates[j]);
                    if (a.Connection != b.Connection && !Shared(model, node, a.Connection, a.Part, b.Connection, b.Part) && Penetration(a.Faces, a.Vertices, b.Faces, b.Vertices) is { } depth
                        && !found.Any(x => x.ConnectionA == a.Connection && x.PartA == a.Part && x.ConnectionB == b.Connection && x.PartB == b.Part))
                    {
                        found.Add(new Interference(a.Connection, a.Part, b.Connection, b.Part, depth));
                    }
                }
            }
        }

        return found;
    }

    /// <summary>
    /// Chapas da ligação que cruzam uma barra de outro nó, a menos de <paramref name="radius"/>, que não chega ao nó da
    /// ligação (achado da Revit, 26/12: a chapa estendida da V1 do galpão IBLab subia pelo banzo inferior da tesoura,
    /// 12 cm acima). A barra é o sólido de <see cref="ConnectionGeometry.Members"/> a partir do nó dela, sem corte.
    /// shortcut: só barras com ponta perto do nó; barra que passa perto sem nó vizinho fica de fora, ver quando um modelo pedir.
    /// </summary>
    public static IReadOnlyList<(int Part, int Member, double Depth)> Members(StructuralModel model, SteelConnection c, double radius = 0.6)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(c);
        if (model.Nodes.FirstOrDefault(n => n.Id == c.Node) is not { } at)
        {
            return [];
        }

        GenericConnection g;
        try
        {
            g = c as GenericConnection ?? ConnectionTemplates.ToGeneric(model, c);
        }
        catch (ArgumentException)
        {
            return [];
        }

        // Só chapas: enrijecedores ficam dentro do pilar, onde a barra sem corte do nó vizinho entraria sem estar.
        var ids = g.Operations.OfType<PlateOperation>().Where(p => p.Enabled).Select(p => p.Id).ToHashSet();
        var plates = Plates(model, g).Where(p => ids.Contains(p.Part))
            .SelectMany(p => Bodies(p.Faces).Select(f => (p.Part, Faces: f, Vertices: f.SelectMany(x => x).ToList()))).ToList();
        var found = new List<(int, int, double)>();
        if (plates.Count == 0)
        {
            return found;
        }

        bool Near(Node n) => n.Id != at.Id && Math.Sqrt(Math.Pow(n.X - at.X, 2) + Math.Pow(n.Y - at.Y, 2) + Math.Pow(n.Z - at.Z, 2)) < radius;
        foreach (var m in model.Members.Where(m => m.Start.Id != at.Id && m.End.Id != at.Id))
        {
            foreach (var end in new[] { m.Start, m.End }.Where(Near))
            {
                // A barra como apoiada de uma ligação vazia no nó dela (a que apoia é qualquer outra do nó).
                if (model.Members.FirstOrDefault(x => x.Id != m.Id && (x.Start.Id == end.Id || x.End.Id == end.Id)) is not { } other)
                {
                    continue;
                }

                IReadOnlyList<PartSolid> solids;
                try
                {
                    solids = [.. ConnectionGeometry.Members(model, new GenericConnection(0, end.Id, other.Id, m.Id, SupportFace.ColumnFlange, []), radius).Where(x => x.Part == -m.Id)];
                }
                catch (ArgumentException)
                {
                    continue;
                }

                foreach (var body in solids.SelectMany(s => Bodies(s.Faces)))
                {
                    var points = body.SelectMany(x => x).ToList();
                    foreach (var p in plates)
                    {
                        if (Penetration(p.Faces, p.Vertices, body, points) is { } depth && !found.Any(x => x.Item1 == p.Part && x.Item2 == m.Id))
                        {
                            found.Add((p.Part, m.Id, depth));
                        }
                    }
                }
            }
        }

        return found;
    }

    /// <summary>
    /// Chapas de uma ligação que cruzam uma barra de outra ligação do mesmo nó, com os cortes que essa outra dá à barra
    /// (achado de 27/12: no galpão da v1.0, a cartela da mão-francesa no vão do banzo U atravessava as pontas das barras da
    /// treliça encaixadas ali, e a verificação passava). Só as barras que a outra ligação corta; barras das duas ficam de
    /// fora, porque cada uma desenha as suas sem os cortes da outra. shortcut: parafusos e barra contra barra não entram; a profundidade é a do eixo que menos
    /// separa, e numa chapa que atravessa a barra para em meia espessura, ver quando um modelo pedir o volume.
    /// </summary>
    public static IReadOnlyList<(int Connection, int Part, int Other, int Member, double Depth)> NeighborMembers(StructuralModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        static HashSet<int> Bars(GenericConnection c) => [c.SupportingMember, c.SupportedMember, .. c.OtherMembers ?? []];
        var found = new List<(int, int, int, int, double)>();
        foreach (var node in model.Connections.OfType<GenericConnection>().GroupBy(c => c.Node).Where(g => g.Count() > 1))
        {
            // shortcut: terça na chapa de apoio fica de fora, porque o sólido a desenha no eixo do nó e não assentada sobre o
            // apoio (a conferência pelo sólido dos testes a sobe); medir quando a geometria a assentar. A viga de rolamento
            // no consolo também: no modelo os dois eixos estão no mesmo nível, e ela pareceria cruzar os enrijecedores dele.
            var each = node.Select(c =>
            {
                IReadOnlyList<PartSolid> members;
                try
                {
                    members = ConnectionGeometry.Members(model, ConnectionOperations.Prepared(model, c));
                }
                catch (ArgumentException)
                {
                    members = [];
                }

                return (Connection: c, Plates: Plates(model, c).SelectMany(p => Bodies(p.Faces).Select(f => (p.Part, Faces: f, Points: f.SelectMany(x => x).ToList()))).ToList(),
                    // Só as barras que essa ligação corta: a ponta delas é a dela. Apoio e barra que segue pelo nó têm a ponta
                    // em outra ligação, que pode nem existir (a viga sem ligação no pilar entra até o eixo do nó).
                    Members: c.Template is nameof(PurlinTemplates.Cleat) or nameof(PurlinTemplates.Lap) or nameof(PurlinTemplates.FlangePurlin) or nameof(PurlinTemplates.FlangeSeat) or nameof(PurlinTemplates.FlangeInfill) or nameof(ClassicTemplates.RunwaySeat) ? [] : members.Where(m => m.Part < 0 && c.Operations.Any(o => o is CutOperation cut && cut.Member == -m.Part)).SelectMany(m => Bodies(m.Faces).Select(f => (Member: -m.Part, Faces: f, Points: f.SelectMany(x => x).ToList()))).ToList());
            }).ToList();
            foreach (var a in each)
            {
                foreach (var b in each.Where(x => x.Connection.Id != a.Connection.Id))
                {
                    var mine = Bars(a.Connection);
                    foreach (var m in b.Members.Where(m => !mine.Contains(m.Member)))
                    {
                        foreach (var p in a.Plates)
                        {
                            if (Penetration(p.Faces, p.Points, m.Faces, m.Points) is { } depth
                                && !found.Any(x => x.Item1 == a.Connection.Id && x.Item2 == p.Part && x.Item4 == m.Member))
                            {
                                found.Add((a.Connection.Id, p.Part, b.Connection.Id, m.Member, depth));
                            }
                        }
                    }
                }
            }
        }

        return found;
    }

    /// <summary>
    /// Enrijecedores de duas ligações no mesmo pilar e na mesma altura (chapa estendida dos dois lados do pilar) são a mesma
    /// chapa de continuidade, como os elementos finitos já contam (<c>ConnectionChecks.SharedStiffeners</c>): não é
    /// interferência. Antes a proposta de pórtico com vigas dos dois lados saía toda reprovada por isso (galeria, 26/12).
    /// </summary>
    private static bool Shared(StructuralModel model, IEnumerable<SteelConnection> node, int ca, int pa, int cb, int pb)
    {
        if (node.FirstOrDefault(c => c.Id == ca) is not GenericConnection ga || node.FirstOrDefault(c => c.Id == cb) is not GenericConnection gb
            || ga.Operations.OfType<StiffenerOperation>().FirstOrDefault(o => o.Id == pa) is not { } sa
            || gb.Operations.OfType<StiffenerOperation>().FirstOrDefault(o => o.Id == pb) is not { } sb)
        {
            return false;
        }

        return Same(ga, sa, gb, sb);
    }

    /// <summary>Enrijecedores de duas ligações do mesmo nó que são a mesma chapa: na mesma barra e na mesma altura.</summary>
    internal static bool Same(GenericConnection ga, StiffenerOperation sa, GenericConnection gb, StiffenerOperation sb)
    {
        static double Extended(GenericConnection c) => c.Operations.OfType<ExtendOperation>().Where(e => e.Member == c.SupportingMember).Sum(e => e.Distance);
        return sa.Member == sb.Member && Math.Abs(sa.Position - Extended(ga) - (sb.Position - Extended(gb))) < (sa.Thickness + sb.Thickness) / 2;
    }

    /// <summary>
    /// Os prismas convexos de uma peça (enrijecedor dos dois lados da alma = dois prismas): faces ligadas por vértice comum.
    /// </summary>
    internal static List<List<Vector3[]>> Bodies(IReadOnlyList<Vector3[]> faces)
    {
        var bodies = new List<(HashSet<Vector3> Points, List<Vector3[]> Faces)>();
        foreach (var f in faces)
        {
            var touching = bodies.Where(b => f.Any(b.Points.Contains)).ToList();
            if (touching.Count == 1)
            {
                // O caso comum: cresce no lugar. Copiar os pontos a cada face era quadrático nas barras de muitas faces.
                touching[0].Points.UnionWith(f);
                touching[0].Faces.Add(f);
                bodies.Remove(touching[0]);
                bodies.Add(touching[0]);
                continue;
            }

            var body = (Points: new HashSet<Vector3>(f), Faces: new List<Vector3[]> { f });
            foreach (var b in touching)
            {
                body.Points.UnionWith(b.Points);
                body.Faces.InsertRange(0, b.Faces);
                bodies.Remove(b);
            }

            bodies.Add(body);
        }

        return [.. bodies.Select(b => b.Faces)];
    }

    internal static IReadOnlyList<PartSolid> Plates(StructuralModel model, SteelConnection c)
    {
        try
        {
            return ConnectionGeometry.ConvexPlates(model, c as GenericConnection ?? ConnectionTemplates.ToGeneric(model, c));
        }
        catch (ArgumentException)
        {
            return [];
        }
    }

    /// <summary>A menor sobreposição nos eixos candidatos, ou nulo se algum eixo separa os dois prismas convexos.</summary>
    internal static double? Penetration(IReadOnlyList<Vector3[]> facesA, IReadOnlyList<Vector3> a, IReadOnlyList<Vector3[]> facesB, IReadOnlyList<Vector3> b)
    {
        static IEnumerable<Vector3> Edges(IReadOnlyList<Vector3[]> faces) =>
            faces.Where(f => f.Length >= 3).SelectMany(f => f.Select((p, k) => f[(k + 1) % f.Length] - p)).Where(e => e.Length > 1e-9);
        var normals = facesA.Concat(facesB).Where(f => f.Length >= 3).Select(f => Vector3.Cross(f[1] - f[0], f[2] - f[0]));
        var edgesB = Edges(facesB).ToList();
        var axes = normals.Concat(Edges(facesA).SelectMany(e => edgesB.Select(g => Vector3.Cross(e, g))));
        var depth = double.MaxValue;
        foreach (var axis in axes.Where(x => x.Length > 1e-12).Select(x => x * (1 / x.Length)))
        {
            var (minA, maxA) = (a.Min(p => Vector3.Dot(p, axis)), a.Max(p => Vector3.Dot(p, axis)));
            var (minB, maxB) = (b.Min(p => Vector3.Dot(p, axis)), b.Max(p => Vector3.Dot(p, axis)));
            var overlap = Math.Min(maxA, maxB) - Math.Max(minA, minB);
            if (overlap < Tolerance)
            {
                return null;
            }

            depth = Math.Min(depth, overlap);
        }

        return depth;
    }
}
