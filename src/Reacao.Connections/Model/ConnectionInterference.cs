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
    /// Enrijecedores de duas ligações no mesmo pilar e na mesma altura (chapa estendida dos dois lados do pilar) são a mesma
    /// chapa de continuidade, como os elementos finitos já contam (<c>ConnectionChecks.SharedStiffeners</c>): não é
    /// interferência. Antes a proposta de pórtico com vigas dos dois lados saía toda reprovada por isso (galeria, 26/12).
    /// </summary>
    private static bool Shared(StructuralModel model, IEnumerable<SteelConnection> node, int ca, int pa, int cb, int pb)
    {
        static double Extended(GenericConnection c) => c.Operations.OfType<ExtendOperation>().Where(e => e.Member == c.SupportingMember).Sum(e => e.Distance);
        if (node.FirstOrDefault(c => c.Id == ca) is not GenericConnection ga || node.FirstOrDefault(c => c.Id == cb) is not GenericConnection gb
            || ga.Operations.OfType<StiffenerOperation>().FirstOrDefault(o => o.Id == pa) is not { } sa
            || gb.Operations.OfType<StiffenerOperation>().FirstOrDefault(o => o.Id == pb) is not { } sb)
        {
            return false;
        }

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
            return ConnectionGeometry.Plates(model, c as GenericConnection ?? ConnectionTemplates.ToGeneric(model, c));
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
