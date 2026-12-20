using Reacao.Core.Model;

namespace Reacao.Connections.Design;

/// <summary>Tipo pronto que a geração usa em todos os nós.</summary>
public enum ConnectionKind
{
    /// <summary>Chapa de cisalhamento.</summary>
    ShearPlate,

    /// <summary>Duas cantoneiras de alma.</summary>
    DoubleAngle,

    /// <summary>Chapa de extremidade.</summary>
    EndPlate,
}

/// <summary>Ligações geradas e os grupos de ligações iguais.</summary>
/// <param name="Connections">As ligações novas, com números depois dos que o modelo já usa.</param>
/// <param name="Groups">Números das ligações de cada grupo: mesmos perfis, mesma face e mesmo tipo.</param>
public sealed record GeneratedConnections(IReadOnlyList<SteelConnection> Connections, IReadOnlyList<IReadOnlyList<int>> Groups);

/// <summary>
/// Geração automática das ligações (roteiro 8.7b, ADR 0161): em cada nó, cada viga que termina nele ganha uma ligação
/// no pilar (na mesa ou na alma, pela direção da viga) ou, sem pilar, na viga principal que passa pelo nó. Vigas que já
/// têm ligação no nó ficam como estão.
/// <para>
/// Pilar é a barra quase vertical (eixo a menos de 25° da vertical); viga, a quase horizontal. Viga principal é o par
/// de vigas alinhadas que se encontram no nó.
/// </para>
/// </summary>
public static class ConnectionGenerator
{
    /// <summary>
    /// Gera as ligações que faltam no modelo, todas do tipo <paramref name="kind"/>; a chapa de extremidade, que só vai
    /// em pilar, vira chapa de cisalhamento na viga principal.
    /// </summary>
    public static GeneratedConnections Generate(StructuralModel model, ConnectionKind kind = ConnectionKind.ShearPlate)
    {
        ArgumentNullException.ThrowIfNull(model);
        var next = model.Connections.Select(c => c.Id).DefaultIfEmpty(0).Max() + 1;
        var existing = model.Connections.Select(c => (c.Node, c.SupportedMember)).ToHashSet();
        var created = new List<SteelConnection>();
        var keys = new Dictionary<int, string>();
        foreach (var node in model.Nodes.OrderBy(n => n.Id))
        {
            var here = model.Members.Where(m => m.Start.Id == node.Id || m.End.Id == node.Id).OrderBy(m => m.Id).ToList();
            var columns = here.Where(m => Math.Abs(Direction(m, node.Id).Z) >= Math.Cos(25 * Math.PI / 180)).ToList();
            var beams = here.Where(m => Math.Abs(Direction(m, node.Id).Z) <= Math.Sin(25 * Math.PI / 180)).ToList();
            foreach (var beam in beams)
            {
                if (existing.Contains((node.Id, beam.Id)))
                {
                    continue;
                }

                var d = Direction(beam, node.Id);
                Member? support;
                SupportFace face;
                if (columns.Count > 0)
                {
                    support = columns[0];
                    face = Face(support, d);
                }
                else
                {
                    // Viga principal: as duas vigas alinhadas no nó (direções opostas), que não incluem esta viga.
                    support = beams.FirstOrDefault(a => a != beam && beams.Any(b => b != a && b != beam
                        && Dot(Direction(a, node.Id), Direction(b, node.Id)) < -0.99) && Math.Abs(Dot(Direction(a, node.Id), d)) < 0.99);
                    face = SupportFace.GirderWeb;
                }

                if (support is null)
                {
                    continue;
                }

                SteelConnection c = kind switch
                {
                    ConnectionKind.DoubleAngle => ConnectionDefaults.DoubleAngle(model, next, node.Id, support.Id, beam.Id, face),
                    ConnectionKind.EndPlate when face != SupportFace.GirderWeb => ConnectionDefaults.EndPlate(model, next, node.Id, support.Id, beam.Id, face),
                    _ => ConnectionDefaults.ShearPlate(model, next, node.Id, support.Id, beam.Id, face),
                };
                created.Add(c);
                keys[next] = $"{beam.Section.Name}|{support.Section.Name}|{face}|{c.GetType().Name}";
                next++;
            }
        }

        var groups = created.GroupBy(c => keys[c.Id]).Select(g => (IReadOnlyList<int>)g.Select(c => c.Id).ToList()).ToList();
        return new GeneratedConnections(created, groups);
    }

    /// <summary>A viga na direção <paramref name="beam"/> chega à mesa do pilar quando fica no plano da alma (x–z local do perfil em pé).</summary>
    private static SupportFace Face(Member column, (double X, double Y, double Z) beam)
    {
        var r = column.LocalAxes();
        var y = Math.Abs(beam.X * r[1, 0] + beam.Y * r[1, 1] + beam.Z * r[1, 2]);
        var z = Math.Abs(beam.X * r[2, 0] + beam.Y * r[2, 1] + beam.Z * r[2, 2]);
        var inWebPlane = column.Section.AxisOnLocalY == SectionAxis.Y ? y >= z : z >= y;
        return inWebPlane ? SupportFace.ColumnFlange : SupportFace.ColumnWeb;
    }

    /// <summary>Direção unitária da barra, do nó para dentro dela.</summary>
    private static (double X, double Y, double Z) Direction(Member m, int node)
    {
        var (from, to) = m.Start.Id == node ? (m.Start, m.End) : (m.End, m.Start);
        var (x, y, z) = (to.X - from.X, to.Y - from.Y, to.Z - from.Z);
        var l = Math.Sqrt(x * x + y * y + z * z);
        return (x / l, y / l, z / l);
    }

    private static double Dot((double X, double Y, double Z) a, (double X, double Y, double Z) b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
}
