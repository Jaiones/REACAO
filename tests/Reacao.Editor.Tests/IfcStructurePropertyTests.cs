using Reacao.Core.Model;
using Reacao.Editor.Assistant;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Reacao.Interop.Ifc;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// "Propor estrutura" em plantas sorteadas: um retângulo repartido em cômodos por paredes de lado a lado, que param no eixo ou
/// na face da outra e saem de prumo até 8 mm, com portas, e um a três pavimentos, o de cima às vezes sem algumas paredes ou
/// recuado. As lajes somam a área da planta, a estrutura proposta calcula (nada solto), as reações somam o peso e nada desce
/// mais que um vão mal apoiado desceria.
/// </summary>
/// <remarks>REACAO_SEMENTES aumenta o número de plantas (o CI usa o padrão).</remarks>
public sealed class IfcStructurePropertyTests(ITestOutputHelper output)
{
    private static readonly int First = int.TryParse(Environment.GetEnvironmentVariable("REACAO_PRIMEIRA"), out var f) ? f : 0;
    private static readonly int Seeds = int.TryParse(Environment.GetEnvironmentVariable("REACAO_SEMENTES"), out var n) ? n : 3;

    private sealed record Wall(double X1, double Y1, double X2, double Y2, double T);

    internal static (IfcPlan Plan, IReadOnlyList<double> Areas, string Text) House(int seed)
    {
        var r = new Random(seed);
        double U(double a, double b, int digits = 2) => Math.Round(a + (b - a) * r.NextDouble(), digits);
        double Off() => r.Next(3) == 0 ? U(-0.008, 0.008, 4) : 0;
        var (w, l, room) = (U(5, 14), U(5, 12), U(3.5, 6));
        var (outer, inner) = (U(0.14, 0.25), U(0.14, 0.2));
        var walls = new List<Wall> { new(0, 0, w, 0, outer), new(w, 0, w, l, outer), new(w, l, 0, l, outer), new(0, l, 0, 0, outer) };
        void Cut(double x0, double y0, double x1, double y1)
        {
            if (Math.Max(x1 - x0, y1 - y0) <= room)
                return;
            // Para no eixo da outra parede ou na face dela.
            double End() => r.Next(2) * (inner / 2);
            if (x1 - x0 > y1 - y0)
            {
                var x = Math.Round(x0 + (x1 - x0) * U(0.3, 0.7), 2);
                walls.Add(new(x + Off(), y0 + End(), x + Off(), y1 - End(), inner));
                Cut(x0, y0, x, y1);
                Cut(x, y0, x1, y1);
            }
            else
            {
                var y = Math.Round(y0 + (y1 - y0) * U(0.3, 0.7), 2);
                walls.Add(new(x0 + End(), y + Off(), x1 - End(), y + Off(), inner));
                Cut(x0, y0, x1, y);
                Cut(x0, y, x1, y1);
            }
        }

        Cut(0, 0, w, l);
        var (floors, height) = (r.Next(1, 4), U(2.7, 3.2));
        var list = new List<IfcPlanWall>();
        var areas = new List<double>();
        for (var k = 0; k < floors; k++)
        {
            // Em cima, a planta pode perder paredes internas ou recuar uma fachada até o meio.
            var back = k > 0 && r.Next(3) == 0 ? U(0.4, 0.9) * w : w;
            areas.Add(back * l);
            var (here, up) = (walls.Take(4).ToList(), walls.Skip(4).Where(_ => k == 0 || r.Next(4) > 0));
            here = [new(0, 0, back, 0, outer), new(back, 0, back, l, outer), new(back, l, 0, l, outer), here[3]];
            // Fora a parede que ficaria colada na fachada recuada: entre as duas sobra fresta, sem laje.
            here.AddRange(up.Where(i => Math.Min(i.X1, i.X2) < back - 0.8).Select(i => i with { X1 = Math.Min(i.X1, back), X2 = Math.Min(i.X2, back) }));
            foreach (var i in here)
            {
                var len = double.Hypot(i.X2 - i.X1, i.Y2 - i.Y1);
                var door = len > 2 && r.Next(2) == 0 ? U(0.2, len - 1.2) : -1;
                list.Add(new IfcPlanWall("P" + k, null, i.X1, i.Y1, i.X2, i.Y2, i.T)
                {
                    Height = height,
                    Openings = door < 0 ? [] : [new IfcPlanOpening(door, door + 0.9, r.Next(2) == 0 ? 2.1 : height - 0.4)],
                });
            }
        }

        // Um terço das plantas fora dos eixos X e Y.
        var turn = r.Next(3) == 0 ? U(0.05, 1.5) : 0;
        (double X, double Y) T(double x, double y) => turn == 0 ? (x, y) : (x * Math.Cos(turn) - y * Math.Sin(turn), x * Math.Sin(turn) + y * Math.Cos(turn));
        list = list.Select(i => i with { X1 = T(i.X1, i.Y1).X, Y1 = T(i.X1, i.Y1).Y, X2 = T(i.X2, i.Y2).X, Y2 = T(i.X2, i.Y2).Y }).ToList();
        return (new IfcPlan([.. Enumerable.Range(0, floors).Select(k => new IfcPlanStorey("P" + k, k * height))], [], []) { Walls = list }, areas,
            $"{w} × {l} m, cômodos até {room} m, {floors} pavimentos de {height} m, {walls.Count} paredes de {outer} e {inner}, girada {turn} rad");
    }

    private static IEnumerable<string> Problems(int seed, IfcPlan plan, IReadOnlyList<double> areas)
    {
        var r = new Random(seed + 9000);
        var (pre, span) = (r.Next(3) > 0, Math.Round(4 + 3 * r.NextDouble(), 1));
        var layout = IfcStructureLayout.Propose(plan, maxSpan: span, spanFor: pre ? IfcStructureProposal.SpanFor : null);
        var ops = IfcStructureProposal.Build(ModelDocument.Empty(), layout, pre ? IfcStructureChoice.Concrete : IfcStructureChoice.Steel, pre).Operations;
        for (var k = 0; k < areas.Count; k++)
        {
            var slabs = layout.Slabs.Where(s => s.Storey == "P" + k).Sum(s => Area(s.Outline));
            // A fachada recuada vai para a prumada dos pilares de baixo, até 0,3 m.
            var moved = k > 0 && areas[k] < areas[0] ? 0.3 * Math.Sqrt(areas[0] * 2) : 0;
            if (Math.Abs(slabs - areas[k]) > 0.02 * areas[k] + moved)
                yield return $"P{k}: lajes somam {slabs:0.00} m² numa planta de {areas[k]:0.00} m²";
        }

        foreach (var b in layout.Beams.Where(b => b.Length > span + 0.3))
            yield return $"viga de {b.Length:0.00} m acima do vão máximo de {span} m";

        var d = ModelDocument.Empty();
        foreach (var op in ops)
            d = op.ToEdit(d).Apply(d);
        var model = ModelBridge.ToModel(d);
        var weight = model.Members.Sum(m => m.Material.UnitWeight * m.Section.Area * m.Length)
            + ops.OfType<PlateOp>().Sum(p => 25 * p.Espessura * Area([.. p.Contorno.Select(c => (c[0], c[1]))]));
        var (g, h) = (new LoadCase("G", true) { Nature = LoadNature.Permanent }, new LoadCase("H") { Nature = LoadNature.Variable });
        foreach (var c in layout.Columns)
            if (model.Nodes.FirstOrDefault(n => Math.Abs(n.X - c.X) < 1e-3 && Math.Abs(n.Y - c.Y) < 1e-3 && Math.Abs(n.Z - c.Top) < 1e-3) is { } top)
                h.Add(new NodalLoad(top, 0.1, 0.1, 0));
        model.AddLoadCase(g);
        model.AddLoadCase(h);
        model.AddCombination(new LoadCombination("ELU", [new(g, 1.4), new(h, 1.4)]));
        var set = AnalysisRunner.Run(ModelBridge.FromModel(model), 1, TestContext.Current.CancellationToken);
        foreach (var m in set.Messages.Where(m => m.Severity == MessageSeverity.Error || m.Text.Contains("sobre", StringComparison.Ordinal) && m.Code.Contains("NO_", StringComparison.Ordinal)))
            yield return $"{m.Code}: {m.Text}";
        if (set.States.SingleOrDefault(s => s.Name == "G")?.State is not { } state)
            yield break;
        var up = model.Supports.Sum(s => state.Reaction(s.Node.Id).Fz);
        // O concreto comum a laje e viga conta uma vez só (SharedSelfWeightTests confere o volume).
        weight -= set.Model!.LoadCases.Single(c => c.Name == "G").DistributedLoads.Sum(l => l.StartValue * (l.EndPosition!.Value - l.StartPosition));
        if (Math.Abs(up - weight) > 0.02 * weight)
            yield return $"reações {up:0.0} kN e peso {weight:0.0} kN";
        var (node, uz) = model.Nodes.Select(n => (n, state.Displacement(n.Id).Uz)).MinBy(x => x.Uz);
        if (uz < -0.03)
            yield return $"desce {-uz * 1000:0} mm em ({node.X:0.00}; {node.Y:0.00}; {node.Z:0.00}) só com o peso próprio";
        var side = model.Nodes.Max(n => set.States.Single(s => s.Name == "H").State!.Displacement(n.Id) is var u ? double.Hypot(u.Ux, u.Uy) : 0);
        if (side > 0.01)
            yield return $"anda {side * 1000:0} mm de lado com 0,1 kN por pilar";
    }

    private static double Area(IReadOnlyList<(double X, double Y)> o) =>
        Math.Abs(Enumerable.Range(0, o.Count).Sum(i => o[i].X * o[(i + 1) % o.Count].Y - o[(i + 1) % o.Count].X * o[i].Y)) / 2;

    [Fact]
    public void Planta_sorteada()
    {
        var failures = new System.Collections.Concurrent.ConcurrentBag<string>();
        Parallel.For(First, First + Seeds, new ParallelOptions { MaxDegreeOfParallelism = 4 }, seed =>
        {
            var text = "";
            try
            {
                (var plan, var areas, text) = House(seed);
                foreach (var e in Problems(seed, plan, areas).Take(6))
                    failures.Add($"semente {seed} ({text}): {e}");
            }
            catch (Exception e)
            {
                failures.Add($"semente {seed} ({text}): {e.GetType().Name}: {e.Message} {e.StackTrace?.Split('\n').FirstOrDefault(l => l.Contains("Reacao."))?.Trim()}");
            }
        });
        foreach (var f in failures.Order())
            output.WriteLine(f);
        Assert.True(failures.IsEmpty, string.Join("\n", failures.Order().Take(60)));
    }
}
