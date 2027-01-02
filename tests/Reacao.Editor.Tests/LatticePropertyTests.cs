using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Codes.Design;
using Reacao.Connections.Design;
using Reacao.Core.Model;
using Reacao.Editor.Catalog;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Results;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Treliças e torres geradas com medidas, padrões e perfis sorteados (sementes fixas): as reações equilibram as cargas, a
/// treliça com carga simétrica tem barras e nós de tubo (T, Y, K, KT) iguais nos dois lados, e a cópia espelhada, a girada e
/// as barras desenhadas ao contrário dão o mesmo aproveitamento nas barras e nos nós.
/// </summary>
/// <remarks>REACAO_SEMENTES aumenta o número de modelos e REACAO_PRIMEIRA escolhe a primeira semente.</remarks>
public sealed class LatticePropertyTests(ITestOutputHelper output)
{
    private static readonly int First = int.TryParse(Environment.GetEnvironmentVariable("REACAO_PRIMEIRA"), out var f) ? f : 28; // 28 e 32 têm banzo que dobra no nó
    private static readonly int Seeds = int.TryParse(Environment.GetEnvironmentVariable("REACAO_SEMENTES"), out var n) ? n : 5;

    private static Section S(string d) => ShedSweepTests.S(d);

    private static T Pick<T>(Random r, params T[] options) => options[r.Next(options.Length)];

    private static (ModelDocument Doc, bool Truss, string Text) Lattice(int seed)
    {
        var r = new Random(seed);
        double U(double a, double b, int digits = 1) => Math.Round(a + (b - a) * r.NextDouble(), digits);
        var steel = SteelGrades.A572Grade50.ToCoreMaterial();
        var (chord, web) = Pick(r, ("Tubo 100 x 100 x 6,35", "Tubo 60 x 60 x 3,00"), ("Tubo 100 x 100 x 6,35", "Tubo 50 x 50 x 3,00"), ("Tubo Ø 114,30 x 4,75", "Tubo Ø 60,30 x 3,00"),
            ("W 200 x 35,9", "Tubo 60 x 60 x 3,00"));
        ModelDocument doc;
        string text;
        var truss = r.Next(2) == 0;
        if (truss)
        {
            var (pattern, span, panels, end) = (Pick(r, TrussPattern.Pratt, TrussPattern.Howe, TrussPattern.Warren), U(8, 24), 2 * r.Next(2, 6), Pick(r, 0, U(0.8, 2)));
            var mid = Math.Max(end + Pick(r, 0, U(0.2, 1)), span / 14);
            var rigid = r.Next(2) == 0;
            doc = GeneratorEdits.Truss(new Vec3(0, 0, 6), pattern, span, panels, end, mid, false, S(chord), S(web), steel, straightTop: r.Next(2) == 0, rigid: rigid).Apply(ModelDocument.Empty());
            var free = doc.Nodes.Keys.Where(id => !doc.Supports.ContainsKey(id)).ToList();
            doc = DrawEdits.SetSupportsCustom(free, [false, true, false, false, false, false], [0, 0, 0, 0, 0, 0]).Apply(doc);
            doc = doc with { Space = ModelSpace.Space }; // as cópias saem do plano XZ da treliça gerada
            text = $"treliça {pattern} {span} m, {panels} painéis, {end}/{mid} m, rígida {rigid}";
        }
        else
        {
            var (sides, b, h, panels, bracing) = (r.Next(3, 5), U(1, 3), U(6, 20), r.Next(3, 8), Pick(r, TowerBracing.X, TowerBracing.Single, TowerBracing.K));
            var top = Math.Max(0.6, Math.Round(b * U(0.4, 1, 2), 2));
            doc = GeneratorEdits.Tower(new Vec3(0, 0, 0), sides, b, top, h, panels, bracing, S(chord), S(web), S(web), steel, Pick(r, SupportType.Pinned, SupportType.Fixed)).Apply(ModelDocument.Empty());
            text = $"torre {sides} lados, {b}/{top} × {h} m, {panels} painéis, {bracing}";
        }

        var model = ModelBridge.ToModel(doc);
        var (g, q, s) = (new LoadCase("G", true) { Nature = LoadNature.Permanent }, new LoadCase("Q") { Nature = LoadNature.Variable }, new LoadCase("S") { Nature = LoadNature.Variable });
        var (p, z) = (U(1, 20), model.Nodes.Max(n => n.Z));
        foreach (var n in model.Nodes.Where(n => truss ? n.Z > 6 + 1e-6 : n.Z > z - 1e-6))
        {
            s.Add(new NodalLoad(n, 0, 0, -p));
            q.Add(new NodalLoad(n, U(-2, 2), truss ? 0 : U(-2, 2), U(-p, p)));
        }

        model.AddLoadCase(g);
        model.AddLoadCase(s);
        model.AddLoadCase(q);
        model.AddCombination(new LoadCombination("ELU 1", [new(g, 1.25), new(s, 1.5)]));
        model.AddCombination(new LoadCombination("ELU 2", [new(g, 1), new(q, 1.4)]));
        model.AddCombination(new LoadCombination("ELU 3", [new(g, 1), new(q, -1.4)]));
        return (ModelBridge.FromModel(model), truss, $"{text}, {chord}, {web}");
    }

    /// <summary>Passarela gerada, com o piso, a multidão e o vento de lado; a multidão toda chega aos apoios.</summary>
    internal static (ModelDocument Doc, bool Truss, string Text) Walkway(int seed)
    {
        var r = new Random(seed);
        double U(double a, double b, int digits = 1) => Math.Round(a + (b - a) * r.NextDouble(), digits);
        var (pattern, span, panels, height, width) = (Pick(r, TrussPattern.Pratt, TrussPattern.Howe, TrussPattern.Warren), U(10, 30), 2 * r.Next(3, 7), U(1.2, 3), U(1.2, 4));
        var (chord, web) = Pick(r, ("Tubo Ø 139,70 x 6,35", "Tubo Ø 88,90 x 4,75"), ("Tubo 100 x 100 x 6,35", "Tubo 60 x 60 x 3,00"));
        var (deck, crowd, wind) = (U(0.5, 2), U(3, 5), U(0.1, 1));
        var doc = GeneratorEdits.Walkway(new Vec3(0, 0, 0), pattern, span, panels, height, width, S(chord), S(web), S("W 150 x 13,0"), SteelGrades.A572Grade50.ToCoreMaterial(), deck, crowd)
            .Apply(ModelDocument.Empty());
        // Em 1ª ordem: os perfis sorteados não são dimensionados, e a Warren sem montantes dobra o trecho do banzo de cima. Na
        // semente 48 (Tubo 100 x 100, trecho de 7 m) a flambagem no plano é real: o Motor mediu fator 0,3 a 0,38 na ELU 1 e a
        // verificação linear reprova o banzo a 397-528 %. A P-Delta do gerador fica no WalkwayGalleryTests, com os perfis da galeria.
        doc = doc with { Analysis = doc.Analysis with { PDelta = doc.Analysis.PDelta with { Enabled = false } } };
        var model = ModelBridge.ToModel(doc);
        var (g, q) = (model.LoadCases[0], model.LoadCases[1]);
        var loaded = q.UniformLoads.Sum(l => l.Value * l.Member.Length);
        Assert.Equal(-crowd * span * width, loaded, 6);
        var w = new LoadCase("V") { Nature = LoadNature.Variable };
        foreach (var n in model.Nodes.Where(n => n.Y < 1e-6))
            w.Add(new NodalLoad(n, 0, wind, 0));
        model.AddLoadCase(w);
        model.AddCombination(new LoadCombination("ELU 1", [new(g, 1.35), new(q, 1.5)]));
        model.AddCombination(new LoadCombination("ELU 2", [new(g, 1), new(w, 1.4)]));
        model.AddCombination(new LoadCombination("ELU 3", [new(g, 1.35), new(q, 0.9), new(w, -1.4)]));
        return (ModelBridge.FromModel(model), false, $"passarela {pattern} {span} × {width} × {height} m, {panels} painéis, piso {deck}, multidão {crowd}, vento {wind}, {chord}");
    }

    internal sealed record Outcome(ModelDocument Doc, Dictionary<int, MemberCheckResult> Bars, IReadOnlyList<TubeJointResult> Joints);

    internal static Outcome Check(ModelDocument doc, bool symmetric = false)
    {
        if (symmetric)
            doc = doc with { Combinations = doc.Combinations.RemoveAll(c => c.Name != "ELU 1") };
        var model = ModelBridge.ToModel(doc);
        var set = AnalysisRunner.Run(doc, 1);
        var errors = set.Messages.Where(m => m.Severity == MessageSeverity.Error).Select(m => m.Code + ": " + m.Text).ToList();
        Assert.True(errors.Count == 0, string.Join("; ", errors));
        foreach (var c in model.LoadCases)
        {
            var sum = c.NodalLoads.Aggregate(new Vector3(0, 0, c.UniformLoads.Sum(l => l.Value * l.Member.Length) + (c.IncludeSelfWeight ? -model.Members.Sum(m => m.Material.UnitWeight * m.Section.Area * m.Length) : 0)), (a, l) => a + new Vector3(l.Fx, l.Fy, l.Fz));
            var state = set.States.Single(x => x.Name == c.Name).State!;
            var reactions = model.Supports.Select(x => state.Reaction(x.Node.Id)).Aggregate(Vector3.Zero, (a, x) => a + new Vector3(x.Fx, x.Fy, x.Fz));
            Assert.True((sum + reactions).Length < 1e-6 * (1 + sum.Length), $"{c.Name}: cargas {sum} e reações {reactions}");
        }

        var forces = new ResultDesignForces(set);
        return new(doc, GroupOptimizer.Steel(model).Check(model, forces, model.Members.Select(m => m.Id).ToList()).ToDictionary(c => c.MemberId),
            TubeJoints.Check(model, forces, remedies: false));
    }

    /// <summary>As barras e os nós de tubo que mudam de aproveitamento entre os dois, com o par de cada um.</summary>
    private static IEnumerable<string> Differences(string what, Outcome a, Outcome b, Func<int, int> member, Func<int, int> node)
    {
        foreach (var (id, x) in a.Bars)
        {
            var y = b.Bars[member(id)];
            var (u, v) = (x.Checks.ToLookup(c => c.Id, c => c.Utilization), y.Checks.ToLookup(c => c.Id, c => c.Utilization));
            foreach (var k in u.Select(g => g.Key).Union(v.Select(g => g.Key)))
                if (Math.Abs(u[k].DefaultIfEmpty(-1).Max() - v[k].DefaultIfEmpty(-1).Max()) > 1e-4 * (1 + u[k].DefaultIfEmpty(-1).Max()))
                {
                    yield return $"{what}: barras {id} e {member(id)} ({a.Doc.Members[id].Design?.Role}, {a.Doc.Members[id].Section.Name}) {k}: {u[k].DefaultIfEmpty(-1).Max():0.0000} e {v[k].DefaultIfEmpty(-1).Max():0.0000}";
                    break;
                }
        }

        foreach (var x in a.Joints)
        {
            var (id, braces) = (x.Node, x.Braces.Select(member).ToHashSet());
            if (b.Joints.FirstOrDefault(j => j.Node == node(id) && braces.SetEquals(j.Braces)) is not { } y)
                yield return $"{what}: o nó de tubo {id} (barras {string.Join(", ", x.Braces)}) existe e o {node(id)} (barras {string.Join(", ", braces)}) não";
            else if (Math.Abs(x.Utilization - y.Utilization) > 1e-4 * (1 + x.Utilization))
                yield return $"{what}: nós de tubo {id} e {node(id)}: {x.Utilization:0.0000} ({x.Braces.Count}, {Worst(x)}) e {y.Utilization:0.0000} ({y.Braces.Count}, {Worst(y)})";
        }

        static string Worst(TubeJointResult j) => j.Trail.All().Where(t => t.Verdict is not null && t.Steps.Count == 0).MaxBy(t => t.Verdict!.Utilization)?.Title ?? j.Trail.Title;
    }

    private static IEnumerable<string> Problems(int seed, ModelDocument doc, bool truss)
    {
        var r = new Random(seed + 5000);
        var a = Check(doc);
        foreach (var (id, c) in a.Bars)
            if (c.Checks.Count == 0 && c.Notes.Count == 0)
                yield return $"barra {id} fora da verificação sem aviso";

        var turned = doc.Members.Keys.Where(_ => r.Next(2) == 0).ToHashSet();
        foreach (var e in Differences("ao contrário", a, Check(TransformPropertyTests.Reversed(doc, turned)), i => i, i => i).Take(3))
            yield return e;

        var all = SelectionSet.Of(nodes: doc.Nodes.Keys, members: doc.Members.Keys);
        var angle = 2 * Math.PI * r.NextDouble();
        foreach (var (name, edit) in new[]
        {
            // A treliça tem os nós presos em Y global: espelha e gira só nos eixos.
            ("espelhada", DrawEdits.Mirror(all, new Vec3(-60, -60, 0), truss ? new Vec3(1, 0, 0) : new Vec3(Math.Cos(angle), Math.Sin(angle), 0))),
            ("girada", DrawEdits.PolarArray(all, new Vec3(-60, -60, 0), new Vec3(0, 0, 1), truss ? Math.PI : angle, 1)),
        })
        {
            var both = edit.Apply(doc);
            var (bars, nodes) = (both.Members.Keys.Except(doc.Members.Keys).Order().ToList(), both.Nodes.Keys.Except(doc.Nodes.Keys).Order().ToList());
            var (m, n) = (doc.Members.Keys.Order().Zip(bars).ToDictionary(x => x.First, x => x.Second), doc.Nodes.Keys.Order().Zip(nodes).ToDictionary(x => x.First, x => x.Second));
            // A carga em eixo global fica na mesma direção: compara com a carga vertical, igual nos dois.
            var o = Check(both, symmetric: true);
            foreach (var e in Differences(name, o with { Bars = o.Bars.Where(x => m.ContainsKey(x.Key)).ToDictionary(), Joints = o.Joints.Where(x => n.ContainsKey(x.Node)).ToList() }, o, i => m[i], i => n[i]).Take(3))
                yield return e;
        }

        if (!truss)
            yield break;
        var s = Check(doc, symmetric: true);
        var (min, max) = (doc.Nodes.Values.Min(n => n.X), doc.Nodes.Values.Max(n => n.X));
        var mirror = doc.Nodes.Values.ToDictionary(n => n.Id, n => doc.Nodes.Values.Single(o => Math.Abs(o.X - (min + max - n.X)) < 1e-4 && Math.Abs(o.Z - n.Z) < 1e-4).Id);
        int Other(int id)
        {
            var (i, j) = (mirror[doc.Members[id].Start.Id], mirror[doc.Members[id].End.Id]);
            return doc.Members.Values.Single(o => o.Start.Id == i && o.End.Id == j || o.Start.Id == j && o.End.Id == i).Id;
        }

        foreach (var e in Differences("os dois lados", s, s, Other, i => mirror[i]).Take(3))
            yield return e;
    }

    [Fact]
    public void Trelica_e_torre_sorteadas() => Each(Lattice);

    [Fact]
    public void Passarela_sorteada() => Each(Walkway);

    private void Each(Func<int, (ModelDocument, bool, string)> make)
    {
        var failures = new System.Collections.Concurrent.ConcurrentBag<string>();
        Parallel.For(First, First + Seeds, new ParallelOptions { MaxDegreeOfParallelism = 4 }, seed =>
        {
            var text = "";
            try
            {
                (var doc, var truss, text) = make(seed);
                foreach (var e in Problems(seed, doc, truss).Take(8))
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
