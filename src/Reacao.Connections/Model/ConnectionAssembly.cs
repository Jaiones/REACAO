using Reacao.Core.Model;

namespace Reacao.Connections.Model;

/// <summary>Parafuso sem espaço para a chave dos dois lados: a ligação passa nas contas, mas o aperto fica difícil.</summary>
/// <param name="Connection">Ligação.</param>
/// <param name="Operation">Operação (grupo de parafusos).</param>
/// <param name="Row">Linha do parafuso no grupo, de 0.</param>
/// <param name="Column">Coluna do parafuso no grupo, de 0.</param>
/// <param name="Free">Maior folga livre em volta do eixo, no lado melhor (m).</param>
/// <param name="Required">Folga mínima para a chave (m).</param>
public sealed record WrenchClearance(int Connection, int Operation, int Row, int Column, double Free, double Required);

/// <summary>Parafusos de ligações diferentes no mesmo nó perto demais um do outro.</summary>
/// <param name="ConnectionA">Primeira ligação.</param>
/// <param name="ConnectionB">Segunda ligação.</param>
/// <param name="Distance">Distância entre os eixos (m).</param>
/// <param name="Required">Distância mínima, 3·d do maior (m).</param>
public sealed record BoltCrowding(int ConnectionA, int ConnectionB, double Distance, double Required);

/// <summary>
/// Avisos de montagem (não reprovam): espaço para a chave em volta de cada parafuso e parafusos de ligações vizinhas que
/// se atrapalham. Só pela geometria das peças desenhadas (<see cref="ConnectionGeometry"/>).
/// </summary>
public static class ConnectionAssembly
{
    /// <summary>
    /// Folga mínima do eixo do parafuso à parede mais próxima para apertar com chave de impacto (Tamboli, Handbook of
    /// Structural Steel Connection Design and Details, 3. ed., Tab. 1.6): 1" para 5/8", 1 1/4" para 3/4", 1 3/8" para
    /// 7/8", 1 7/16" para 1", 1 9/16" para 1 1/8" e 1 11/16" para 1 1/4". Diâmetro métrico vai à classe de cima; acima de
    /// 1 1/4", na mesma proporção (1,35·d).
    /// </summary>
    public static double Required(double diameter)
    {
        const double In = 0.0254;
        (double D, double A)[] table = [(0.625, 1), (0.75, 1.25), (0.875, 1.375), (1, 1.4375), (1.125, 1.5625), (1.25, 1.6875)];
        foreach (var (d, a) in table)
        {
            if (diameter <= d * In + 1e-4)
            {
                return a * In;
            }
        }

        return 1.35 * diameter;
    }

    /// <summary>Os parafusos da ligação que não têm a folga da chave de nenhum dos dois lados.</summary>
    public static IReadOnlyList<WrenchClearance> Wrench(StructuralModel model, SteelConnection c)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(c);
        if (Generic(model, c) is not { } g)
        {
            return [];
        }

        List<List<Vector3[]>> bodies;
        try
        {
            bodies = [.. ConnectionGeometry.Members(model, g).Concat(ConnectionGeometry.Plates(model, g)).SelectMany(s => ConnectionInterference.Bodies(s.Faces))];
        }
        catch (ArgumentException)
        {
            return [];
        }

        var convex = bodies.Select(b => new Convex(b)).ToList();
        var found = new List<WrenchClearance>();
        foreach (var (op, row, col, p, n) in Bolts(model, g))
        {
            var d = op.Layout.Diameter;
            var need = Required(d);
            // As peças atravessadas pelo fuste não contam: a chave fica além delas.
            var crossed = convex.Where(b => Enumerable.Range(-3, 7).Any(k => b.Contains(p + n * (k * d / 2)))).ToHashSet();
            var walls = convex.Where(b => !crossed.Contains(b)).ToList();
            bool Free(double r, double side) =>
                !walls.Any(b => new[] { 1.6, 2.5, 3.5 }.Any(t => Enumerable.Range(0, 16).Any(k =>
                {
                    var a = k * Math.PI / 8;
                    var (u, v) = Perpendicular(n);
                    return b.Contains(p + n * (side * t * d) + (u * Math.Cos(a) + v * Math.Sin(a)) * r);
                })));
            if (Free(need, 1) || Free(need, -1))
            {
                continue;
            }

            var free = 0.0;
            for (var r = need - 0.001; r > 0.6 * d; r -= 0.001)
            {
                if (Free(r, 1) || Free(r, -1))
                {
                    free = r;
                    break;
                }
            }

            found.Add(new WrenchClearance(c.Id, op.Id, row, col, free, need));
        }

        return found;
    }

    /// <summary>Pares de parafusos de ligações diferentes no mesmo nó que atravessam a mesma barra a menos de 3·d (e não no mesmo furo).</summary>
    public static IReadOnlyList<BoltCrowding> Crowding(StructuralModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        var found = new List<BoltCrowding>();
        foreach (var node in model.Connections.GroupBy(c => c.Node).Where(x => x.Count() > 1))
        {
            // Só os parafusos que atravessam uma barra (parte −id): é a peça que as ligações vizinhas dividem.
            var bolts = node.SelectMany(c => Generic(model, c) is { } g
                ? Bolts(model, g).Select(b => (c.Id, b.Op.Layout.Diameter, b.P, b.N, Members: b.Op.Parts.Where(x => x < 0).ToHashSet()))
                : []).ToList();
            for (var i = 0; i < bolts.Count; i++)
            {
                for (var j = i + 1; j < bolts.Count; j++)
                {
                    var (a, b) = (bolts[i], bolts[j]);
                    if (a.Id == b.Id || Math.Abs(Vector3.Dot(a.N, b.N)) < 0.99 || !a.Members.Overlaps(b.Members))
                    {
                        continue;
                    }

                    // Distância entre os eixos paralelos; parafuso comum às duas ligações (mesmo furo) não conta.
                    var w = b.P - a.P;
                    var lateral = w - a.N * Vector3.Dot(w, a.N);
                    var need = 3 * Math.Max(a.Diameter, b.Diameter);
                    if (lateral.Length > 0.001 && lateral.Length < need && Math.Abs(Vector3.Dot(w, a.N)) < 0.2
                        && !found.Any(f => f.ConnectionA == a.Id && f.ConnectionB == b.Id))
                    {
                        found.Add(new BoltCrowding(a.Id, b.Id, lateral.Length, need));
                    }
                }
            }
        }

        return found;
    }

    private static GenericConnection? Generic(StructuralModel model, SteelConnection c)
    {
        try
        {
            return ConnectionOperations.Prepared(model, c as GenericConnection ?? ConnectionTemplates.ToGeneric(model, c));
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private static IEnumerable<(BoltOperation Op, int Row, int Column, Vector3 P, Vector3 N)> Bolts(StructuralModel model, GenericConnection c)
    {
        foreach (var op in c.Operations.Where(o => o.Enabled).OfType<BoltOperation>())
        {
            (Vector3 Origin, Vector3 U, Vector3 V, Vector3 N) f;
            try
            {
                f = ConnectionGeometry.Frame(model, c.Node, op.At);
            }
            catch (ArgumentException)
            {
                continue;
            }

            var g = op.Layout;
            for (var i = 0; i < g.Rows; i++)
            {
                for (var j = 0; j < g.Columns; j++)
                {
                    var (u, v) = ((j - (g.Columns - 1) / 2.0) * g.Gauge, (i - (g.Rows - 1) / 2.0) * g.Pitch);
                    yield return (op, i, j, f.Origin + f.U * u + f.V * v, f.N);
                }
            }
        }
    }

    private static (Vector3 U, Vector3 V) Perpendicular(Vector3 n)
    {
        var helper = Math.Abs(n.X) < 0.9 ? new Vector3(1, 0, 0) : new Vector3(0, 1, 0);
        var u = Vector3.Cross(n, helper);
        u *= 1 / u.Length;
        return (u, Vector3.Cross(n, u));
    }

    /// <summary>Prisma convexo: um ponto está dentro se fica do lado do centro em todas as faces.</summary>
    private sealed class Convex
    {
        private readonly (Vector3 Point, Vector3 Normal, double Center)[] planes;

        public Convex(List<Vector3[]> faces)
        {
            var points = faces.SelectMany(f => f).ToList();
            var center = points.Aggregate(new Vector3(0, 0, 0), (s, x) => s + x) * (1.0 / points.Count);
            planes = [.. faces.Where(f => f.Length >= 3)
                .Select(f => (Point: f[0], Normal: Vector3.Cross(f[1] - f[0], f[2] - f[0])))
                .Where(x => x.Normal.Length > 1e-12)
                .Select(x => (x.Point, x.Normal * (1 / x.Normal.Length), Vector3.Dot(center - x.Point, x.Normal * (1 / x.Normal.Length))))];
        }

        public bool Contains(Vector3 p) =>
            planes.All(x => Vector3.Dot(p - x.Point, x.Normal) * Math.Sign(x.Center) > 1e-4);
    }
}
