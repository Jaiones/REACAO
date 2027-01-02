using Reacao.Core.Model;

namespace Reacao.Editor.Results;

// Canto reentrante (laje em L) sem viga, parede nem pilar: no canto o momento elástico é infinito, e o da casca cresce com o refino
// (com malha de 1 m, 40 % abaixo da média do primeiro metro; com 0,125 m, mais que o dobro dela).
public static partial class SlabChecks
{
    private readonly record struct CornerPart(int Shell, double Width, Vector3 ToLine);

    // Faixa de projeto no prolongamento de um lado do canto: as cascas de cada lado da linha, com pesos de soma 1.
    private sealed record CornerStrip(IReadOnlyList<List<CornerPart>> Sides)
    {
        public double Average(Func<int, Vector3, double> value) => Sides.Max(s => s.Sum(p => p.Width * value(p.Shell, p.ToLine)));
    }

    // Faixas de canto de cada casca: X para o momento na direção X da armadura, Y para a outra. 1 m a partir do canto, até um
    // terço da linha; o momento é o levado do centro da casca à linha pela cortante dela.
    // shortcut: só cantos com os lados na direção da armadura; nos outros vale o momento da casca.
    private static Dictionary<int, (List<CornerStrip> X, List<CornerStrip> Y)> CornerStrips(Plate plate, IReadOnlyList<ShellElement> shells,
        IReadOnlyList<SlabColumn> columns, IReadOnlyDictionary<int, List<Vector3>> toFace)
    {
        var result = new Dictionary<int, (List<CornerStrip> X, List<CornerStrip> Y)>();
        var (ax, ay, _) = plate.DesignAxes();
        var normal = PlaneGeometry.Normal(plate.Outline);
        var side = 1.5 * plate.Thickness;
        for (var i = 0; i < plate.Outline.Count; i++)
        {
            var corner = plate.Outline[i];
            var (before, after) = ((corner - plate.Outline[(i + plate.Outline.Count - 1) % plate.Outline.Count]).Normalized(),
                (plate.Outline[(i + 1) % plate.Outline.Count] - corner).Normalized());
            if (Vector3.Dot(Vector3.Cross(before, after), normal) > -0.1
                || columns.Any(c => Math.Abs(Vector3.Dot(corner - c.Center, ax)) < c.Hx + side && Math.Abs(Vector3.Dot(corner - c.Center, ay)) < c.Hy + side))
                continue;
            foreach (var line in new[] { before, after * -1 })
            {
                var n = Vector3.Cross(normal, line);
                var alongX = Math.Abs(Vector3.Dot(n, ax)) > 0.999;
                if (!alongX && Math.Abs(Vector3.Dot(n, ay)) < 0.999)
                    continue;
                var all = shells.Select(s => (s.Id, At: s.LocalAxes().Center - corner,
                    Points: s.Nodes.Select(p => new Vector3(p.X, p.Y, p.Z) - corner).Select(p => (Along: Vector3.Dot(p, n), Across: Vector3.Dot(p, line))).ToList())).ToList();
                // Meio milímetro para cada lado: a linha costuma coincidir com a da malha.
                List<(int Id, Vector3 At, List<(double Along, double Across)> Points)> Touching(double cut) =>
                    [.. all.Where(s => s.Points.Min(p => p.Along) < cut && s.Points.Max(p => p.Along) > cut && s.Points.Max(p => p.Across) > 1e-3)];
                var length = Touching(5e-4).Select(s => s.Points.Max(p => p.Across)).DefaultIfEmpty(0).Max();
                var half = Math.Min(1, length / 3) / 2;
                var sides = new List<List<CornerPart>>();
                foreach (var cut in new[] { 5e-4, -5e-4 })
                {
                    var row = Touching(cut).Select(s => new CornerPart(s.Id, Chord([.. s.Points.Select(p => (p.Along, p.Across - half))], cut, half), n * -Vector3.Dot(s.At, n)))
                        .Where(p => p.Width > 1e-6).ToList();
                    var total = row.Sum(p => p.Width);
                    // Viga, parede ou apoio na linha: vale o momento na face dele.
                    if (row.Count > 0 && !row.Any(p => toFace.GetValueOrDefault(p.Shell)?.Any(v => Vector3.Dot(v.Normalized(), p.ToLine.Normalized()) > 0.99) == true))
                        sides.Add([.. row.Select(p => p with { Width = p.Width / total })]);
                }

                if (sides.Count < 2)
                    continue;
                var strip = new CornerStrip(sides);
                var within = all.Where(s => Math.Abs(Vector3.Dot(s.At, n)) < 2 * half && Math.Abs(Vector3.Dot(s.At, line)) < 2 * half).Select(s => s.Id);
                foreach (var id in within.Concat(sides.SelectMany(s => s).Select(p => p.Shell)).Distinct())
                {
                    if (!result.TryGetValue(id, out var strips))
                        result[id] = strips = ([], []);
                    (alongX ? strips.X : strips.Y).Add(strip);
                }
            }
        }

        return result;
    }
}
