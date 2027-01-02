using Reacao.Core.Model;

namespace Reacao.Editor.Results;

// Canto reentrante (laje em L) sem viga, parede nem pilar: no canto o momento elástico é infinito, e o da casca cresce com o refino
// (com malha de 1 m, 40 % abaixo da média do primeiro metro; com 0,125 m, mais que o dobro dela).
public static partial class SlabChecks
{
    private readonly record struct CornerPart(int Shell, double Width, Vector3 ToLine);

    // Faixa de projeto no prolongamento de um lado do canto: as cascas de cada lado da linha, com pesos de soma 1.
    // Com Edge, a mesma faixa ao longo do próprio lado do canto, quando ele tem apoio: também ali o pico sobe com o refino.
    private sealed record CornerStrip(IReadOnlyList<List<CornerPart>> Sides, bool Edge = false)
    {
        public double Average(Func<int, Vector3, double> value) => Sides.Max(s => s.Sum(p => p.Width * value(p.Shell, p.ToLine)));
    }

    /// <summary>A laje tem algum canto de dentro (planta em L, T ou U).</summary>
    public static bool HasReentrantCorner(Plate plate) => Enumerable.Range(0, plate.Outline.Count).Any(i =>
    {
        var (before, corner, after) = (plate.Outline[(i + plate.Outline.Count - 1) % plate.Outline.Count], plate.Outline[i], plate.Outline[(i + 1) % plate.Outline.Count]);
        return Vector3.Dot(Vector3.Cross((corner - before).Normalized(), (after - corner).Normalized()), PlaneGeometry.Normal(plate.Outline)) < -0.1;
    });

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

                void Add(int id, CornerStrip strip)
                {
                    if (!result.TryGetValue(id, out var strips))
                        result[id] = strips = ([], []);
                    (alongX ? strips.X : strips.Y).Add(strip);
                }

                // O outro lado da mesma linha é o lado do canto: as cascas que encostam no apoio dele, no mesmo comprimento.
                var edge = all.Select(s => (s.Id, Width: new[] { 5e-4, -5e-4 }.Max(cut => Chord([.. s.Points.Select(p => (p.Along, p.Across + half))], cut, half)),
                        Step: toFace.GetValueOrDefault(s.Id)?.Where(v => Math.Abs(Vector3.Dot(v.Normalized(), n)) > 0.99 && Vector3.Dot(v, s.At) < 0).Select(v => (Vector3?)v).FirstOrDefault()))
                    .Where(x => x.Width > 1e-6 && x.Step is not null).ToList();
                if (edge.Count > 0 && edge.Sum(x => x.Width) is var covered)
                {
                    var strip = new CornerStrip([[.. edge.Select(x => new CornerPart(x.Id, x.Width / covered, x.Step!.Value))]], true);
                    foreach (var x in edge)
                        Add(x.Id, strip);
                }

                if (sides.Count < 2)
                    continue;
                var middle = new CornerStrip(sides);
                var within = all.Where(s => Math.Abs(Vector3.Dot(s.At, n)) < 2 * half && Math.Abs(Vector3.Dot(s.At, line)) < 2 * half).Select(s => s.Id);
                foreach (var id in within.Concat(sides.SelectMany(s => s).Select(p => p.Shell)).Distinct())
                    Add(id, middle);
            }
        }

        return result;
    }

    // Na faixa sem apoio a laje gira ao longo da linha, e o momento de torção do centro também vale nela; no apoio, não.
    private static Reacao.Solver.ShellForces AtCorner(CornerStrip strip, Reacao.Solver.ShellForces f, ShellElement shell, Vector3 step, Vector3 x) =>
        AtFace(f, shell, step, x) is var g && strip.Edge ? g : g with { Mxy = Along(f, shell, x).Mxy };

    // Passos até os apoios que ainda valem casca a casca na direção axis, perto de um canto: os dessa direção, menos os que a
    // faixa do lado do canto já tirou pela média. Sem canto, todos.
    private static IEnumerable<Vector3> StepsBeside(List<CornerStrip>? strips, int shell, IEnumerable<Vector3> steps, Vector3 axis) =>
        strips is not { Count: > 0 } ? steps : steps.Where(v => Math.Abs(Vector3.Dot(v.Normalized(), axis)) > 0.5
            && !strips.Any(x => x.Edge && x.Sides[0].Any(p => p.Shell == shell && Vector3.Dot(p.ToLine, v) > 0)));
}
