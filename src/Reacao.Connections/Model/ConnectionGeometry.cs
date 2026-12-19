using Reacao.Core.Model;

namespace Reacao.Connections.Model;

/// <summary>Uma peça como faces planas em coordenadas globais (m), para a vista 3D da janela de ligações.</summary>
/// <param name="Part">Número da operação que criou a peça.</param>
/// <param name="Faces">Contornos das faces, cada um em ordem.</param>
public sealed record PartSolid(int Part, IReadOnlyList<Vector3[]> Faces);

/// <summary>Geometria 3D das peças da ligação genérica (8.5), a partir dos eixos locais das barras do modelo.</summary>
public static class ConnectionGeometry
{
    /// <summary>
    /// As chapas como prismas: face de baixo, face de cima e uma face lateral por lado do contorno, todas com a ordem dos
    /// vértices dando a normal para fora quando o contorno é anti-horário em (u, v).
    /// </summary>
    public static IReadOnlyList<PartSolid> Plates(StructuralModel model, GenericConnection c)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(c);
        var solids = new List<PartSolid>();
        foreach (var p in c.Operations.OfType<PlateOperation>())
        {
            var (origin, u, v, n) = Frame(model, c.Node, p.At);
            Vector3 At(double a, double b, double h) => origin + u * a + v * b + n * h;
            var bottom = p.Outline.Select(q => At(q.U, q.V, 0)).ToArray();
            var top = p.Outline.Select(q => At(q.U, q.V, p.Thickness)).ToArray();
            var faces = new List<Vector3[]> { bottom.Reverse().ToArray(), top };
            for (var i = 0; i < p.Outline.Count; i++)
            {
                var a = p.Outline[i];
                var b = p.Outline[(i + 1) % p.Outline.Count];
                faces.Add(new[] { At(a.U, a.V, 0), At(b.U, b.V, 0), At(b.U, b.V, p.Thickness), At(a.U, a.V, p.Thickness) });
            }

            solids.Add(new PartSolid(p.Id, faces));
        }

        return solids;
    }

    /// <summary>
    /// Origem e eixos (u, v, normal) da peça: x local da barra apontando do nó para dentro dela, y e z locais.
    /// </summary>
    internal static (Vector3 Origin, Vector3 U, Vector3 V, Vector3 N) Frame(StructuralModel model, int nodeId, PartPlacement at)
    {
        var member = model.Members.FirstOrDefault(m => m.Id == at.Member)
            ?? throw new ArgumentException($"Barra {at.Member} fora do modelo.");
        var r = member.LocalAxes();
        var sign = member.Start.Id == nodeId ? 1.0 : member.End.Id == nodeId ? -1.0
            : throw new ArgumentException($"A barra {member.Id} não chega ao nó {nodeId}.");
        var x = new Vector3(r[0, 0], r[0, 1], r[0, 2]) * sign;
        var y = new Vector3(r[1, 0], r[1, 1], r[1, 2]);
        var z = new Vector3(r[2, 0], r[2, 1], r[2, 2]);
        var node = model.Nodes.First(n => n.Id == nodeId);
        var origin = new Vector3(node.X, node.Y, node.Z) + x * at.X + y * at.Y + z * at.Z;
        var (u, v, normal) = at.Plane switch
        {
            PartPlane.XY => (x, y, z),
            PartPlane.XZ => (x, z, y * -1),
            _ => (y, z, x),
        };
        var (cos, sin) = (Math.Cos(at.Rotation), Math.Sin(at.Rotation));
        return (origin, u * cos + v * sin, v * cos - u * sin, normal);
    }
}
