using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Radiers sobre estacas sorteados (estacas fora de grade, um ou dois pilares girados, com força e momento) contra o
/// equilíbrio feito por fora: as reações das estacas equilibram a carga em força e momento, e o que cada verificação de
/// punção desconta é o que de fato cai dentro do contorno.
/// </summary>
/// <remarks>REACAO_SEMENTES aumenta o número de modelos e REACAO_PRIMEIRA escolhe a primeira semente.</remarks>
public sealed class PiledRaftPropertyTests(ITestOutputHelper output)
{
    private static readonly int First = int.TryParse(Environment.GetEnvironmentVariable("REACAO_PRIMEIRA"), out var f) ? f : 1;
    private static readonly int Seeds = int.TryParse(Environment.GetEnvironmentVariable("REACAO_SEMENTES"), out var n) ? n : 6;

    private static IEnumerable<string> Problems(int seed)
    {
        var r = new Random(seed);
        double U(double a, double b) => Math.Round(a + (b - a) * r.NextDouble(), 2);
        var c30 = new Material("C30", 26_838_405, 25, 26_838_405 / 2.4) { Kind = MaterialKind.CastInPlaceConcrete };
        var (lx, ly, h, diameter) = (U(4, 8), U(3, 6), U(0.4, 0.9), Math.Round(U(0.25, 0.5), 2));
        var m = new StructuralModel();
        m.SetPlate(new Plate(1, [new(0, 0, 0), new(lx, 0, 0), new(lx, ly, 0), new(0, ly, 0)], h, c30, 0.6) { LocalAxisX = new Vector3(1, 0, 0) });
        var piles = new List<Node>();
        var (nx, ny) = (r.Next(2, 4), r.Next(2, 4));
        for (var i = 0; i < nx; i++)
            for (var j = 0; j < ny; j++)
                piles.Add(m.AddNode(piles.Count + 1, Math.Round(0.4 + (lx - 0.8) * i / (nx - 1) + (i == 0 ? 1 : -1) * U(0, 0.3), 2), Math.Round(0.4 + (ly - 0.8) * j / (ny - 1) + (j == 0 ? 1 : -1) * U(0, 0.3), 2), 0));

        var q = new LoadCase("Q");
        var columns = new List<(Node Foot, double A, double B, double Angle, double N, double Mx, double My)>();
        for (var k = 0; k < r.Next(1, 3); k++)
        {
            var (a, b, angle, load, mx, my) = (U(0.2, 0.6), U(0.2, 0.6), r.Next(2) == 0 ? 0 : U(0, 3), U(300, 1500), U(-100, 100), U(-100, 100));
            var (x, y) = (Math.Round((k + 0.5) * lx / 2 + U(-0.3, 0.3), 2), Math.Round(ly / 2 + U(-0.5, 0.5), 2));
            var (foot, top) = (m.AddNode(50 + k, x, y, 0), m.AddNode(60 + k, x, y, 3));
            // Largura em y, altura em z: no pilar vertical o y local é o Y global e o z é o X, antes do giro.
            var section = new Section($"{a}x{b}", a * b, a * b * b * b / 12, b * a * a * a / 12, 0.1 * Math.Pow(Math.Min(a, b), 3) * Math.Max(a, b)) { Bounds = new SectionBounds(-a / 2, a / 2, -b / 2, b / 2) };
            m.AddMember(new Member(1 + k, foot, top, section, c30) { RollAngle = angle, Design = new MemberDesign { Role = MemberRole.Column } });
            q.Add(new NodalLoad(top, 0, 0, -load, mx, my, 0));
            columns.Add((foot, a, b, angle, load, mx, my));
        }

        m.AddLoadCase(q);
        m.AddCombination("ELS", (q, 1.0));
        m.AddCombination("ELU", (q, 1.4));
        var doc = PileGroupEdits.Set(new PileGroup(1, [.. piles.Select(p => p.Id)], diameter, 10, 0.8) { Capacity = 500 }, U(5e4, 3e5), 1e4).Apply(ModelBridge.FromModel(m));
        var model = ModelBridge.ToModel(doc);
        var set = AnalysisRunner.Run(doc, 1);
        var group = SlabChecks.PileGroups(model, set).Single();

        var total = columns.Sum(c => c.N);
        var rows = group.Piles.ToDictionary(p => p.Node);
        var (sum, sx, sy) = (group.Piles.Sum(p => p.Max!.Value), group.Piles.Sum(p => p.Max!.Value * p.X), group.Piles.Sum(p => p.Max!.Value * p.Y));
        // Momento em torno da origem: a carga em x gira em Y; o My da carga no topo comprime o lado +X.
        var (tx, ty) = (columns.Sum(c => c.N * c.Foot.X + c.My), columns.Sum(c => c.N * c.Foot.Y - c.Mx));
        // As cabeças têm rotação livre: só as forças verticais equilibram os momentos.
        if (Math.Abs(sum - total) > 1e-4 * total || Math.Abs(sx - tx) > 1e-3 * total || Math.Abs(sy - ty) > 1e-3 * total)
            yield return $"estacas somam {sum:0.0} kN, {sx:0.0} e {sy:0.0} kN·m; as cargas, {total:0.0}, {tx:0.0} e {ty:0.0}";

        if (group.Result.Checks.FirstOrDefault(c => c.Id == "PUNCAO_ESTACA") is { } punching)
        {
            var trail = punching.Trail.Symbols.ToDictionary(s => s.Name, s => s.Value);
            var radius = diameter / 2 + 2 * trail["d"];
            var own = group.Piles.Where(p => Math.Abs(p.Design!.Value - trail["Rd"]) < 1e-6).ToList();
            bool Matches(GroupPileRow p)
            {
                double Distance(double x, double y) => Math.Sqrt(Math.Pow(x - p.X, 2) + Math.Pow(y - p.Y, 2));
                var others = group.Piles.Where(o => o.Node != p.Node && Distance(o.X, o.Y) <= radius).Sum(o => Math.Max(o.Design!.Value, 0));
                var relief = columns.Where(c => Distance(c.Foot.X, c.Foot.Y) <= radius).Sum(c => 1.4 * c.N);
                return Math.Abs(trail["FSd"] - Math.Max(Math.Max(p.Design!.Value, 0) + others - relief, 0)) < 1e-3 * total;
            }

            if (own.Count == 0 || !own.Any(Matches))
                yield return $"punção da estaca: FSd {trail["FSd"]:0.0} kN não é a reação mais as vizinhas menos os pilares";
        }
        else
            yield return "sem punção das estacas";

        foreach (var c in SlabChecks.PunchingChecks(model, set))
        {
            var column = columns[c.Column - 1];
            var d = (h - 0.02 - 0.005 + h - 0.02 - 0.015) / 2; // só para reconhecer estaca em cima do contorno
            var (cos, sin) = (Math.Cos(column.Angle), Math.Sin(column.Angle));
            (double Clear, double R) At(Node p)
            {
                var (dx, dy) = (p.X - column.Foot.X, p.Y - column.Foot.Y);
                // y local gira de +Y para −X com o giro da seção (z = x × y).
                var (alongY, alongZ) = (Math.Abs(dy * cos - dx * sin), Math.Abs(-dx * cos - dy * sin));
                return (Math.Sqrt(Math.Pow(Math.Max(alongY - column.A / 2, 0), 2) + Math.Pow(Math.Max(alongZ - column.B / 2, 0), 2)), Math.Max(rows[p.Id].Design!.Value, 0));
            }

            var at = piles.Select(At).ToList();
            var (least, most) = (at.Where(p => p.Clear <= 2 * d - 0.08).Sum(p => p.R), at.Where(p => p.Clear <= 2 * d + 0.03).Sum(p => p.R));
            if (Math.Abs(c.Fsd - 1.4 * column.N) > 1e-3 * total)
                yield return $"pilar {c.Column}: FSd {c.Fsd:0.0} de {1.4 * column.N:0.0} kN";
            if (c.PileRelief < least - 1e-3 * total || c.PileRelief > most + 1e-3 * total)
                yield return $"pilar {c.Column} ({column.A} x {column.B}, giro {column.Angle}): alívio {c.PileRelief:0.0} fora de {least:0.0} a {most:0.0} kN";
        }
    }

    [Fact]
    public void Radier_estaqueado_em_equilibrio()
    {
        var failures = new System.Collections.Concurrent.ConcurrentBag<string>();
        Parallel.For(First, First + Seeds, new ParallelOptions { MaxDegreeOfParallelism = 4 }, seed =>
        {
            try
            {
                foreach (var e in Problems(seed))
                    failures.Add($"semente {seed}: {e}");
            }
            catch (Exception e)
            {
                failures.Add($"semente {seed}: {e.GetType().Name}: {e.Message} {e.StackTrace?.Split('\n').FirstOrDefault(l => l.Contains("Reacao."))?.Trim()}");
            }
        });
        foreach (var f in failures.Order())
            output.WriteLine(f);
        Assert.True(failures.IsEmpty, string.Join("\n", failures.Order().Take(40)));
    }
}
