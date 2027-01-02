using System.Collections.Immutable;
using Reacao.Codes.Concrete;
using Reacao.Core.Model;
using Reacao.Editor.Document;

namespace Reacao.Editor.Editing;

/// <summary>Uma ponta de viga na linha: a posição ao longo dela (<paramref name="Along"/>) e o quanto o eixo está fora, para a esquerda (m).</summary>
public sealed record BeamLineEnd(int Member, bool AtStart, int Node, double Along, double Off);

/// <summary>Vigas quase em linha e a reta em planta que as alinha.</summary>
public sealed record BeamLine(IReadOnlyList<int> Members, Vector3 Direction, IReadOnlyList<BeamLineEnd> Ends)
{
    /// <summary>O maior deslocamento de uma ponta, m.</summary>
    public double MaxShift => Ends.Max(e => Math.Abs(e.Off));
}

/// <summary>
/// Alinha as vigas de concreto que seguem uma da outra com um desvio pequeno em planta (aviso VIGA_QUASE_ALINHADA), para as barras passarem de
/// um vão ao outro. Só o afastamento das pontas muda: os nós, os pilares e as outras vigas ficam onde estão.
/// </summary>
public static class AlignBeams
{
    /// <summary>As linhas a alinhar, cada uma com a reta que deixa mais pontas onde já estão (a menor soma dos deslocamentos).</summary>
    public static IReadOnlyList<BeamLine> Find(ModelDocument d)
    {
        ArgumentNullException.ThrowIfNull(d);
        var model = ModelBridge.ToModel(d);
        return [.. ConcreteMemberDesigner.AlmostAlignedLines(model).Select(ids => LineOf([.. ids.Select(model.GetMember)])).Where(l => l.MaxShift > 1e-3)];
    }

    /// <summary>Alinha as linhas que têm alguma das vigas dadas, num passo do desfazer.</summary>
    public static EditCommand Align(IReadOnlyCollection<int> members) => new("edit.alignBeams", d =>
    {
        var chosen = Find(d).Where(l => l.Members.Any(members.Contains)).ToList();
        if (chosen.Count == 0)
            return d;
        var changed = chosen.SelectMany(l => l.Ends.GroupBy(e => e.Member).Select(g =>
        {
            var m = d.Members[g.Key];
            Vector3 Moved(Vector3 offset, bool atStart) => offset - Left(l.Direction) * g.Single(e => e.AtStart == atStart).Off;
            return m.With(offsets: (Moved(m.OffsetAtStart, true), Moved(m.OffsetAtEnd, false)));
        })).ToDictionary(m => m.Id);
        return d with
        {
            Members = d.Members.SetItems(changed.Select(p => KeyValuePair.Create(p.Key, p.Value))),
            // A viga muda de comprimento em milímetros: a carga que ia até a ponta continua indo.
            LoadCases = [.. d.LoadCases.Select(c => c with { Loads = [.. c.Loads.Select(Scaled)] })],
        };

        object Scaled(object load)
        {
            double K(Member m) => changed.TryGetValue(m.Id, out var now) ? now.Length / d.Members[m.Id].Length : 1;
            return load switch
            {
                MemberPointLoad p when K(p.Member) is var k and not 1 => p with { Position = p.Position * k },
                MemberPointMoment p when K(p.Member) is var k and not 1 => p with { Position = p.Position * k },
                MemberDistributedLoad p when K(p.Member) is var k and not 1 => p with { StartPosition = p.StartPosition * k, EndPosition = p.EndPosition * k },
                MemberDistributedMoment p when K(p.Member) is var k and not 1 => p with { StartPosition = p.StartPosition * k, EndPosition = p.EndPosition * k },
                _ => load,
            };
        }
    }, members.Count);

    private static Vector3 Left(Vector3 direction) => new(-direction.Y, direction.X, 0);

    private static BeamLine LineOf(IReadOnlyList<Member> beams)
    {
        // O eixo de cada ponta em planta, com o ponto de inserção da seção: é o concreto que tem de ficar em linha.
        var points = beams.SelectMany(m =>
        {
            var (start, end) = m.Placement is { IsNeutral: false } p ? p.AxisOffsets(m, m.Section.Bounds) : (Vector3.Zero, Vector3.Zero);
            return new[] { (Beam: m, AtStart: true, At: m.StartPoint + start), (Beam: m, AtStart: false, At: m.EndPoint + end) };
        }).ToList();
        static Vector3 Plan(Vector3 v) => new(v.X, v.Y, 0);
        double Off(Vector3 p, (Vector3 Origin, Vector3 Direction) line) => Vector3.Dot(Plan(p - line.Origin), Left(line.Direction));
        double Sum((Vector3, Vector3) line) => points.Sum(p => Math.Abs(Off(p.At, line)));
        double Max((Vector3, Vector3) line) => points.Max(p => Math.Abs(Off(p.At, line)));
        // No empate, a reta das pontas que têm afastamento: alguém as pôs ali, em geral na face do pilar.
        (double, double, int) Rank((Vector3, Vector3) line) => (Math.Round(Sum(line), 6), Math.Round(Max(line), 6),
            points.Count(p => (Off(p.At, line), (p.AtStart ? p.Beam.OffsetAtStart : p.Beam.OffsetAtEnd).Length) is ( > 1e-3 or < -1e-3, > 1e-3)));
        // A de menor soma dos desvios passa por dois dos eixos; afastados ao menos meia linha, para a folga do pilar não virar direção.
        var length = points.Max(p => points.Max(q => Plan(p.At - q.At).Length));
        var best = points.SelectMany((p, i) => points.Skip(i + 1).Where(q => Plan(q.At - p.At).Length > length / 2)
            .Select(q => (Origin: p.At, Direction: Plan(q.At - p.At).Normalized()))).MinBy(Rank);
        var (x, y) = (best.Direction.X, best.Direction.Y);
        var axis = Math.Abs(x) >= Math.Abs(y) ? new Vector3(1, 0, 0) : new Vector3(0, 1, 0);
        // Torta por poucos centímetros num projeto em esquadro: fica paralela a X ou Y.
        var square = points.Select(p => (Origin: p.At, Direction: axis)).MinBy(Rank);
        if (Max(square) <= 2 * Max(best) + 1e-9)
            best = square;
        else if (Vector3.Dot(best.Direction, axis) < 0) // da esquerda para a direita, ou de baixo para cima
            best = (best.Origin, best.Direction * -1);
        var from = points.Min(p => Vector3.Dot(Plan(p.At), best.Direction));
        return new BeamLine([.. beams.Select(m => m.Id)], best.Direction,
            [.. points.Select(p => new BeamLineEnd(p.Beam.Id, p.AtStart, (p.AtStart ? p.Beam.Start : p.Beam.End).Id,
                Vector3.Dot(Plan(p.At), best.Direction) - from, Off(p.At, best))).OrderBy(e => e.Along)]);
    }
}
