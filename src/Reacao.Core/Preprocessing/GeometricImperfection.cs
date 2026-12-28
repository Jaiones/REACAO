using System.Text.Json.Nodes;
using Reacao.Core.IO;
using Reacao.Core.Model;

namespace Reacao.Core.Preprocessing;

/// <summary>
/// Imperfeição geométrica inicial (ADR 00194): cópia do modelo com os nós deslocados, para a análise de 2ª ordem.
/// O modelo do usuário não muda. Duas formas:
/// <list type="bullet">
/// <item><see cref="Sway"/>: desaprumo em que cada nó anda (z − z₀)/razão na horizontal, com z₀ a cota da base;
/// a razão 333 é o deslocamento interpavimento de h/333 da NBR 8800:2008, item 4.9.7.1;</item>
/// <item><see cref="FromShape"/>: forma dada (o modo de flambagem, por exemplo), escalada para que o maior
/// deslocamento de translação valha a amplitude.</item>
/// </list>
/// </summary>
public static class GeometricImperfection
{
    /// <summary>Razão do desaprumo da NBR 8800:2008, item 4.9.7.1 (h/333).</summary>
    public const double SteelSwayRatio = 333;

    /// <summary>
    /// Desaprumo na direção horizontal (<paramref name="directionX"/>, <paramref name="directionY"/>), que é
    /// normalizada. A base z₀ é a menor cota dos nós com apoio (ou de todos os nós, se não houver apoio).
    /// </summary>
    public static StructuralModel Sway(StructuralModel model, double directionX, double directionY, double ratio = SteelSwayRatio)
    {
        ArgumentNullException.ThrowIfNull(model);
        var norm = Math.Sqrt(directionX * directionX + directionY * directionY);
        if (norm == 0 || !(ratio > 0))
        {
            throw new ArgumentException("A direção do desaprumo precisa ser horizontal e não nula, e a razão, positiva.");
        }

        var supported = model.Supports.Select(s => s.Node.Z).ToList();
        var z0 = supported.Count > 0 ? supported.Min() : model.Nodes.Min(n => n.Z);
        var (cx, cy) = (directionX / norm / ratio, directionY / norm / ratio);
        return Moved(model, n => (cx * (n.Z - z0), cy * (n.Z - z0), 0));
    }

    /// <summary>
    /// Nós deslocados pela forma dada (número do nó → translação), escalada para que a maior translação valha
    /// <paramref name="amplitude"/>. Nós fora da forma não se movem.
    /// </summary>
    public static StructuralModel FromShape(
        StructuralModel model, IReadOnlyDictionary<int, (double X, double Y, double Z)> shape, double amplitude)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(shape);
        var largest = shape.Values.Select(d => Math.Sqrt(d.X * d.X + d.Y * d.Y + d.Z * d.Z)).DefaultIfEmpty(0).Max();
        if (largest == 0)
        {
            throw new ArgumentException("A forma da imperfeição não tem deslocamento.", nameof(shape));
        }

        var scale = amplitude / largest;
        return Moved(model, n => shape.TryGetValue(n.Id, out var d) ? (scale * d.X, scale * d.Y, scale * d.Z) : (0, 0, 0));
    }

    private static readonly string[] Positions = ["position", "startPosition", "endPosition"];

    // Cópia pelo arquivo, como no AnalysisModel: as barras, os apoios e as cargas apontam para os nós novos.
    private static StructuralModel Moved(StructuralModel model, Func<Node, (double X, double Y, double Z)> offset)
    {
        var root = JsonNode.Parse(ModelFile.ToJson(model))!;
        var shift = new Dictionary<int, Vector3>();
        foreach (var item in root["nodes"]!.AsArray())
        {
            var (dx, dy, dz) = offset(model.GetNode(item!["id"]!.GetValue<int>()));
            item["x"] = item["x"]!.GetValue<double>() + dx;
            item["y"] = item["y"]!.GetValue<double>() + dy;
            item["z"] = item["z"]!.GetValue<double>() + dz;
            shift[item["id"]!.GetValue<int>()] = new Vector3(dx, dy, dz);
        }

        // A barra inclinada muda de comprimento (frações de milímetro) e o que é medido ao longo dela acompanha: a carga que
        // ia até a ponta de uma barra que encurtou caía fora dela, e o cálculo parava com "arquivo danificado".
        foreach (var item in root["members"]!.AsArray())
        {
            Stretch(item!["stations"], item["id"]!.GetValue<int>());
            Unturn(item);
        }

        foreach (var list in root["loadCases"]!.AsArray().SelectMany(c => c!.AsObject()).Select(p => p.Value).OfType<JsonArray>())
        {
            Stretch(list, null);
        }

        // Os eixos locais de uma barra em pé são um caso à parte: inclinada em Y, a mesma barra passaria a ter y local em −X, e
        // o pilar entrava no cálculo com a seção girada 90° (em −X, 180°, com o sinal das cargas locais trocado). O giro da
        // barra desconta isso, para a seção ficar onde estava. Nas outras a diferença é da ordem do próprio desaprumo.
        void Unturn(JsonNode item)
        {
            var member = model.GetMember(item["id"]!.GetValue<int>());
            Node At(Node n) => new(n.Id, n.X + shift[n.Id].X, n.Y + shift[n.Id].Y, n.Z + shift[n.Id].Z);
            var (was, now) = (member.LocalAxes(), new Member(member.Id, At(member.Start), At(member.End), member.Section, member.Material)
            {
                RollAngle = member.RollAngle, OffsetAtStart = member.OffsetAtStart, OffsetAtEnd = member.OffsetAtEnd,
            }.LocalAxes());
            double Along(int axis) => was[1, 0] * now[axis, 0] + was[1, 1] * now[axis, 1] + was[1, 2] * now[axis, 2];
            var turn = Math.Atan2(Along(2), Along(1));
            if (Math.Abs(turn) > 0.01)
            {
                item["rollAngle"] = member.RollAngle + turn;
            }
        }

        void Stretch(JsonNode? items, int? id)
        {
            foreach (var item in items?.AsArray().OfType<JsonObject>() ?? [])
            {
                foreach (var key in Positions)
                {
                    if (item[key] is { } at && (id ?? item["member"]?.GetValue<int>()) is { } number)
                    {
                        var member = model.GetMember(number);
                        var length = (member.EndPoint - member.StartPoint + (shift[member.End.Id] - shift[member.Start.Id])).Length;
                        item[key] = at.GetValue<double>() * (length / member.Length);
                    }
                }
            }
        }

        var moved = ModelFile.FromJson(root.ToJsonString(), out _);
        moved.Connections = model.Connections; // imutáveis: as mesmas, para a tela saber se a ligação mudou depois do cálculo
        return moved;
    }
}
