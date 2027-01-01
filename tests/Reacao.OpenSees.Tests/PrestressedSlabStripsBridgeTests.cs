using System.Text.Json;
using Reacao.Core.Model;
using Reacao.Core.Preprocessing;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Reacao.OpenSees;
using Xunit;

namespace Reacao.OpenSees.Tests;

/// <summary>
/// Momentos de cálculo da laje lisa protendida nas faixas de pilar e central (<see cref="SlabChecks.PrestressedUltimate"/>)
/// contra as cascas do OpenSees com a mesma malha ou metade do lado e o cabo de verdade: uma barra sem flexão por trecho, presa por braço rígido
/// à laje e encurtada até a força dele. Daí saem o momento da carga e o da protensão; o isostático P·e é tirado à mão, e o
/// que sobra, o hiperestático, é o que a seção resiste junto com a carga.
/// </summary>
[Trait("Category", OpenSeesAvailability.Category)]
public class PrestressedSlabStripsBridgeTests(ITestOutputHelper output) : BridgeTestBase(output)
{
    private const double Thickness = 0.20, Load = 9, Immediate = 0.05, LongTerm = 0.15;

    /// <summary>Momentos por casca (centro, lados, mx, my) em cada caso, no lugar do laço das análises.</summary>
    private const string Driver = """
        def _cascas(carga):  # a seção de placa do OpenSees tem o momento com o sinal trocado
            modelo('Linear', None, ())
            ops.timeSeries('Linear', 1)
            ops.pattern('Plain', 1, 1)
            carga()
            ops.constraints('Transformation')
            ops.numberer('RCM')
            ops.system('UmfPack')
            ops.algorithm('Linear')
            ops.integrator('LoadControl', 1.0)
            ops.analysis('Static')
            if ops.analyze(1) != 0: raise RuntimeError('a análise não fechou')
            linhas = []
            for e in ops.getEleTags():
                nos = ops.eleNodes(e)
                if len(nos) != 4: continue
                p = [ops.nodeCoord(n) for n in nos]
                s = ops.eleResponse(e, 'stresses')
                m = [-sum(s[8 * g + 3 + c] for g in range(4)) / 4 for c in (0, 1)]
                if abs(p[1][0] - p[0][0]) < abs(p[1][1] - p[0][1]): m.reverse()
                x, y = [c[0] for c in p], [c[1] for c in p]
                linhas.append([sum(x) / 4, sum(y) / 4, max(x) - min(x), max(y) - min(y)] + m)
            return linhas

        with open(SAIDA, 'w') as arquivo: json.dump([_cascas(carga_0), _cascas(carga_1)], arquivo)

        """;

    [Theory]
    [InlineData(8, 8, 6, 6, 0.5, 0.5, 1e-3)] // mesma malha: confere a conta das faixas
    [InlineData(8, 8, 6, 6, 0.5, 0.25, 0.05)] // malha fina: confere a malha de 0,5 m (sobre o pilar, até 4,2% a mais)
    [InlineData(8, 6, 6, 5, 0.5, 0.25, 0.10)] // divisa da faixa no meio de uma casca, que entra inteira
    public async Task Faixas_de_pilar_e_central(double x1, double x2, double y1, double y2, double mesh, double fine, double tolerance)
    {
        var (xs, ys) = (new[] { 0, x1, x1 + x2 }, new[] { 0, y1, y1 + y2 });
        var document = Slab(xs, ys, mesh, "P");
        var set = AnalysisRunner.Run(ModelBridge.FromModel(document), 1, Token);
        var rows = SlabChecks.PrestressedUltimate(document, set);

        // Os cabos saem do caso P (carga equivalente) e voltam como barras encurtadas.
        var model = AnalysisModel.Build(Slab(xs, ys, fine, "fora")).Model;
        var (gravity, tendonCase) = (model.LoadCases.Single(c => c.Name == "G"), model.LoadCases.Single(c => c.Name == "P"));
        AddWires(model, tendonCase, document.Plates.Single().Tendons!);
        var export = OpenSeesExporter.Export(model, new EngineAnalysis[] { new StaticAnalysis(gravity), new StaticAnalysis(tendonCase) });
        Assert.True(export.Supported, "Exportação bloqueada: " + string.Join(" | ", export.Blocking.Select(d => d.Message)));
        Assert.EndsWith("_executa()\n", export.Script!);
        var run = await OpenSeesRunner.RunAsync(OpenSeesAvailability.Require(), export.Script![..^"_executa()\n".Length] + Driver.ReplaceLineEndings("\n"), cancellationToken: Token);
        Assert.True(run.Succeeded, string.Join(" | ", run.Diagnostics.Select(d => d.Message)));
        var shells = JsonDocument.Parse(run.ResultJson!).RootElement.EnumerateArray()
            .Select(c => c.EnumerateArray().Select(r => r.EnumerateArray().Select(v => v.GetDouble()).ToArray()).ToArray()).ToArray();

        Assert.Contains(rows, r => r.Strip == "central");
        var grid = set.Model!.Shells.SelectMany(s => s.Nodes).ToList();
        var lines = new[] { 0, 1 }.Select(axis => grid.Select(n => Math.Round(axis == 0 ? n.X : n.Y, 6)).Distinct().Order().ToArray()).ToArray();
        foreach (var row in rows.OrderBy(r => r.Direction).ThenBy(r => r.From))
        {
            var (along, across) = row.Direction == 'x' ? (0, 1) : (1, 0);
            // A fila de cascas do Reação em volta da estação (a malha refina junto aos pilares) e a média das filas da malha
            // fina dentro dela.
            var (low, high) = (lines[along].Last(v => v < row.Station), lines[along].First(v => v > row.Station));
            double Moment(double[][] state) => state
                .Where(s => s[across] > row.From && s[across] < row.To)
                .Sum(s => s[4 + along] * s[2 + across] * Math.Max(0, Math.Min(high, s[along] + s[2 + along] / 2) - Math.Max(low, s[along] - s[2 + along] / 2))) / (high - low);
            // Cabo na divisa de duas faixas: metade para cada uma.
            var edge = (row.Direction == 'x' ? ys : xs)[^1];
            double Share(double c) => c < row.From - 1e-6 || c > row.To + 1e-6 ? 0
                : (row.From > 0 && c < row.From + 1e-6) || (row.To < edge && c > row.To - 1e-6) ? 0.5 : 1;
            var isostatic = document.Plates.Single().Tendons!.Where(t => Along(t.Path[1] - t.Path[0], along))
                .Sum(t => Share(Coordinate(t.Path[0], across)) * t.JackingForce * (1 - Immediate) * Eccentricity(t, along, row.Station));
            var (load, tendon) = (Moment(shells[0]), Moment(shells[1]));
            var expected = (1.4 * load + 0.9 * (tendon - isostatic) * (1 - LongTerm)) * (row.Top ? -1 : 1) / (row.To - row.From);
            Output.WriteLine($"{row.Direction} {row.Strip} {row.From:F2}–{row.To:F2} em {row.Station:F2} {(row.Top ? "negativo" : "positivo")}: Md {row.Md / row.Width:F2} × {expected:F2} kN·m/m ({row.Md / row.Width / expected - 1:P1}); carga {1.4 * load:F1}, cabo {tendon:F1}, isostático {isostatic:F1}, miso {row.Miso:F1}");
            // Junto ao pilar de borda e onde carga e cabo se anulam o momento é pequeno: a diferença conta sobre 35 kN·m/m
            // (junto ao pilar de canto a malha de 0,5 m dá 9,3 contra 5,9 na de 0,25 m: a favor da segurança).
            Assert.True(Math.Abs(row.Md / row.Width - expected) < tolerance * Math.Max(expected, 35), $"{row.Direction} {row.From}–{row.To} em {row.Station}");
        }
    }

    private static double Coordinate(Vector3 v, int axis) => axis == 0 ? v.X : v.Y;

    private static bool Along(Vector3 d, int axis) => Math.Abs(Coordinate(d, axis)) > Math.Abs(Coordinate(d, 1 - axis));

    private static double Eccentricity(SlabTendon t, int axis, double station)
    {
        var i = Enumerable.Range(0, t.Path.Count - 1).First(i => Coordinate(t.Path[i + 1], axis) >= station);
        var (a, b) = (Coordinate(t.Path[i], axis), Coordinate(t.Path[i + 1], axis));
        return t.Eccentricities[i] + (station - a) / (b - a) * (t.Eccentricities[i + 1] - t.Eccentricities[i]);
    }

    private static void AddWires(StructuralModel model, LoadCase load, IReadOnlyList<SlabTendon> tendons)
    {
        var (wire, section) = (new Material("cabo", 1, 0, 1), new Section("cabo", 1, 1e-6, 1e-6, 1e-6));
        var (nextNode, nextMember) = (model.Nodes.Max(n => n.Id), model.Members.Max(m => m.Id));
        var arms = new Dictionary<Node, List<Node>>();
        foreach (var t in tendons)
        {
            Node? previous = null;
            for (var i = 0; i < t.Path.Count; i++)
            {
                var slab = model.Nodes.MinBy(n => (new Vector3(n.X, n.Y, n.Z) - t.Path[i]).Length)!;
                var end = t.Eccentricities[i] == 0 ? slab : model.AddNode(++nextNode, t.Path[i].X, t.Path[i].Y, t.Path[i].Z + t.Eccentricities[i]);
                if (end != slab)
                {
                    (arms.TryGetValue(slab, out var list) ? list : arms[slab] = []).Add(end);
                }

                if (previous is not null)
                {
                    var member = model.AddMember(new Member(++nextMember, previous, end, section, wire));
                    load.Add(new MemberElongation(member, -t.JackingForce * (1 - Immediate) * member.Length)); // EA = 1
                }

                previous = end;
            }
        }

        foreach (var (slab, ends) in arms)
        {
            model.AddRigidBody($"cabo {slab.Id}", ends.Prepend(slab).ToArray());
        }
    }

    /// <summary>
    /// Laje lisa de dois por dois vãos com nove pilares 40 × 40 de 3 m engastados embaixo. Cabos em x concentrados nas filas
    /// de pilares e em y distribuídos a cada metro, em parábolas: no alto sobre os pilares, embaixo no meio do vão, no
    /// centro da laje nas bordas.
    /// </summary>
    private static StructuralModel Slab(double[] xs, double[] ys, double mesh, string tendonCase)
    {
        var concrete = new Material("C35", 28e6, 25, 28e6 / 2.4) { Kind = MaterialKind.CastInPlaceConcrete };
        var model = new StructuralModel();
        const double c = 0.4;
        var section = new Section("40x40", c * c, Math.Pow(c, 4) / 12, Math.Pow(c, 4) / 12, 0.141 * Math.Pow(c, 4)) { Bounds = new SectionBounds(-c / 2, c / 2, -c / 2, c / 2) };
        foreach (var x in xs)
        foreach (var y in ys)
        {
            var id = model.Members.Count + 1;
            var (foot, head) = (model.AddNode(2 * id - 1, x, y, 0), model.AddNode(2 * id, x, y, 3));
            model.AddSupport(Support.Fixed(foot));
            model.AddMember(new Member(id, foot, head, section, concrete) { Design = new MemberDesign { Role = MemberRole.Column } });
        }

        SlabTendon Tendon(string name, double[] spans, double force, Func<double, Vector3> at)
        {
            var points = Enumerable.Range(0, (int)Math.Round(spans[^1] / 0.5) + 1).Select(i => 0.5 * i).ToList();
            double Drape(double s)
            {
                var span = s <= spans[1] ? 0 : 1;
                var u = (s - spans[span]) / (spans[span + 1] - spans[span]); // de 0 a 1 no vão
                var chord = 0.06 * (span == 0 ? u : 1 - u);
                return Math.Round(chord - 4 * 0.09 * u * (1 - u), 9);
            }

            return new SlabTendon(name, points.Select(at).ToList(), points.Select(Drape).ToList(), force, tendonCase)
            {
                Friction = 0, Wobble = 0, ElasticShortening = Immediate, LongTermLosses = LongTerm, Area = force / 1.2e6,
            };
        }

        var tendons = ys.Select((y, i) => Tendon($"x{i}", xs, i == 1 ? 1500 : 750, s => new Vector3(s, y, 3)))
            .Concat(Enumerable.Range(0, (int)xs[^1]).Select(i => Tendon($"y{i}", ys, 200, s => new Vector3(i + 0.5, s, 3)))).ToArray();
        model.SetPlate(new Plate(1, new Vector3[] { new(0, 0, 3), new(xs[^1], 0, 3), new(xs[^1], ys[^1], 3), new(0, ys[^1], 3) }, Thickness, concrete, mesh) { LocalAxisX = new Vector3(1, 0, 0), Tendons = tendons });
        var gravity = model.AddLoadCase(new LoadCase("G") { Nature = LoadNature.Permanent }.Add(new PlatePressure(1, -Load, ShellLoadDirection.GlobalZ)));
        var prestress = model.AddLoadCase(new LoadCase("P"));
        if (tendonCase != "P")
        {
            model.AddLoadCase(new LoadCase(tendonCase));
        }

        model.AddCombination("ELU", (gravity, 1.4), (prestress, 0.9));
        return model;
    }
}
