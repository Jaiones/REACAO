using System.Collections.Immutable;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Scene;

namespace Reacao.Editor.Editing;

// Mover e copiar os lances de escada, com a carga deles (a escada não tem nós: anda pelas duas pontas).
public static partial class DrawEdits
{
    private static ModelDocument MoveStairs(ModelDocument d, SelectionSet selection, Func<Vec3, Vec3> point) => d with
    {
        Stairs = d.Stairs.Select(s => selection.Stairs.Contains(s.Id) ? Transformed(s, s.Id, point) : s).ToImmutableList(),
    };

    private static ModelDocument CopyStairs(ModelDocument original, ModelDocument d, SelectionSet selection, Func<Vec3, Vec3> point)
    {
        var map = new Dictionary<int, StairRun>();
        foreach (var s in original.Stairs.Where(s => selection.Stairs.Contains(s.Id)))
            map[s.Id] = Transformed(s, StairEdits.NextId(d) + map.Count, point);
        if (map.Count == 0)
            return d;
        return d with
        {
            Stairs = d.Stairs.AddRange(map.Values),
            LoadCases = d.LoadCases.Select(c => c with
            {
                Loads = c.Loads.AddRange((original.LoadCases.FirstOrDefault(o => o.Key == c.Key)?.Loads ?? []).OfType<StairLoad>()
                    .Where(l => map.ContainsKey(l.Stair)).Select(l => l with { Stair = map[l.Stair].Id })),
            }).ToImmutableList(),
        };
    }

    /// <summary>
    /// O lance levado pela transformação: de ponta-cabeça (espelho num plano horizontal) as pontas trocam, e com outro
    /// desnível (pavimento copiado para outro pé-direito) os espelhos são refeitos com a mesma altura.
    /// </summary>
    private static StairRun Transformed(StairRun s, int id, Func<Vec3, Vec3> point)
    {
        var (a, b) = (Point(s.Start, point), Point(s.End, point));
        var next = b.Z < a.Z
            ? s with { Id = id, Start = b, End = a, StartLanding = s.EndLanding, EndLanding = s.StartLanding }
            : s with { Id = id, Start = a, End = b };
        var (old, rise) = (s.End.Z - s.Start.Z, next.End.Z - next.Start.Z);
        return next with
        {
            Risers = Math.Abs(rise - old) < 1e-6 ? s.Risers : Math.Max((int)Math.Round(rise / s.Riser), 2),
            // Só o lance que continua na cota do terreno segue apoiado nele.
            OnGround = s.OnGround && Math.Abs(next.Start.Z - s.Start.Z) < 1e-6,
        };
    }
}
