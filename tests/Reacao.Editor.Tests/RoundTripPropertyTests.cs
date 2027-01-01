using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Results;
using Reacao.Editor.Scene;
using Reacao.Interop.Ifc;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Galpões e prédios sorteados (sementes fixas), com molas, liberações, temperatura, recalque e cargas de todo tipo: gravar e
/// abrir, IFC e CSV dão os mesmos deslocamentos e esforços, e desfazer e refazer devolvem o mesmo arquivo.
/// </summary>
/// <remarks>REACAO_SEMENTES aumenta o número de modelos e REACAO_PRIMEIRA escolhe a primeira semente.</remarks>
public sealed class RoundTripPropertyTests(ITestOutputHelper output)
{
    private static readonly int First = int.TryParse(Environment.GetEnvironmentVariable("REACAO_PRIMEIRA"), out var f) ? f : 0;
    private static readonly int Seeds = int.TryParse(Environment.GetEnvironmentVariable("REACAO_SEMENTES"), out var n) ? n : 2;

    /// <summary>O modelo do sorteio da barra girada, com molas e as cargas que faltavam lá. O IFC não leva recalque, momento distribuído nem alongamento, e avisa.</summary>
    private static StructuralModel Model(int seed, bool ifc)
    {
        var doc = TransformPropertyTests.Loaded(seed).Doc;
        var r = new Random(seed + 2000);
        double U(double a, double b) => a + (b - a) * r.NextDouble();
        foreach (var id in ModelBridge.ToModel(doc).Supports.Select(s => s.Node.Id).Where(_ => r.Next(3) == 0).ToList())
            doc = DrawEdits.SetSupportsCustom([id], [false, true, true, false, true, false], [U(1e3, 1e5), 0, 0, U(1e2, 1e4), 0, U(1e2, 1e4)]).Apply(doc);
        var model = ModelBridge.ToModel(doc);

        foreach (var m in model.Members.Where(m => m.Behavior == MemberBehavior.Frame && m.AxialLimit == AxialLimit.None).ToList())
        {
            if (r.Next(6) > 0)
                continue;
            double Y() => r.Next(2) == 0 ? U(100, 1e5) : EndConnection.RigidStiffness;
            model.ReplaceMember(m.WithConnections(EndConnection.Rigid with { My = Y(), Mz = Y() }, m.ConnectionAtEnd with { My = Y() }));
        }

        // Seção editada à mão com o nome da do catálogo.
        var first = model.Members.First(m => m.Behavior == MemberBehavior.Frame);
        var x = first.Section;
        model.ReplaceMember(first.With(section: new Section(x.Name, x.Area * 2, x.InertiaY * 2, x.InertiaZ * 2, x.TorsionConstant, x.ShearAreaY, x.ShearAreaZ)));

        var q = model.LoadCases.Single(c => c.Name == "Q");
        foreach (var n in model.Nodes.Where(_ => r.Next(8) == 0))
            q.Add(new NodalLoad(n, U(-1, 1), U(-1, 1), U(-3, 3), U(-0.1, 0.1), U(-0.1, 0.1), U(-0.1, 0.1)));
        foreach (var m in model.Members.Where(m => m.Behavior == MemberBehavior.Frame && m.AxialLimit == AxialLimit.None))
        {
            switch (r.Next(ifc ? 12 : 16))
            {
                case 0: q.Add(new MemberUniformLoad(m, LoadDirection.GlobalZ, U(-1, 0), true)); break;
                case 1: q.Add(new MemberDistributedLoad(m, LoadDirection.GlobalX, U(-1, 1), U(-1, 1), 0, m.Length * U(0.2, 1))); break;
                case 2: q.Add(new MemberPointLoad(m, LoadDirection.GlobalY, U(-1, 1), m.Length * U(0, 1))); break;
                case 3: q.Add(new MemberPointMoment(m, LoadDirection.GlobalX, U(-0.1, 0.1), m.Length * U(0, 1))); break;
                case 4: q.Add(new MemberTemperatureLoad(m, U(-20, 20))); break;
                case 5: q.Add(new MemberUniformLoad(m, LoadDirection.LocalX, U(-1, 1))); break;
                case 12: q.Add(new MemberTemperatureLoad(m, U(-20, 20), U(-10, 10), U(-10, 10))); break;
                case 13: q.Add(new MemberDistributedMoment(m, LoadDirection.LocalZ, U(-0.1, 0.1), U(-0.1, 0.1))); break;
                case 14: q.Add(new MemberElongation(m, U(-1e-3, 1e-3))); break;
            }
        }

        if (!ifc && model.Supports.FirstOrDefault(s => s.Fixes[2]) is { } sinking)
            q.Add(new SupportDisplacement(sinking.Node, Uz: -0.005));
        return model;
    }

    [Fact]
    public void Gravar_e_abrir() => Each(seed =>
    {
        var model = Model(seed, false);
        var json = ModelFile.ToJson(model);
        var back = ModelFile.FromJson(json);
        return ModelFile.ToJson(back) == json ? Differences(model, back) : ["o arquivo gravado de novo é outro"];
    });

    [Fact]
    public void Csv() => Each(seed =>
    {
        var model = Model(seed, false);
        var read = ModelCsv.Read(ModelCsv.Write(model));
        return read.Model is { } back ? Differences(model, back) : read.Errors.Take(3).Select(e => $"linha {e.Line}: {e.Message}");
    });

    [Fact]
    public void Ifc() => Each(seed =>
    {
        var model = Model(seed, true);
        var file = IfcExporter.Export(model);
        var read = IfcImporter.Import(file.Text);
        return file.Warnings.Where(w => !w.StartsWith("Não exportados", StringComparison.Ordinal) && !w.StartsWith("Só o Reação lê de volta", StringComparison.Ordinal)).Concat(read.Warnings).Take(3).Concat(Differences(model, read.Model, 5e-3)); // a carga do pano vai em trapézios de mesma resultante e momento
    });

    [Fact]
    public void Desfazer_e_refazer() => Each(seed =>
    {
        var r = new Random(seed + 3000);
        double U(double a, double b) => a + (b - a) * r.NextDouble();
        var start = ModelBridge.FromModel(Model(seed, false));
        var history = new DocumentHistory(start);
        var states = new List<string> { Json(start) };
        for (var i = 0; i < 12; i++)
        {
            var d = history.Current;
            var some = d.Members.Keys.Where(_ => r.Next(6) == 0).ToList();
            var set = SelectionSet.Of(nodes: some.SelectMany(id => new[] { d.Members[id].Start.Id, d.Members[id].End.Id }).Distinct(), members: some, panels: d.LoadPanels.Keys.Where(_ => r.Next(4) == 0));
            EditCommand edit = r.Next(6) switch
            {
                0 => DrawEdits.Mirror(set, new Vec3(-50, 0, 0), new Vec3(0, 1, 0)),
                1 => DrawEdits.PolarArray(set, new Vec3(-50, 0, 0), new Vec3(0, 0, 1), 1, 1),
                2 => DrawEdits.Move(set, new Vec3(0.1, 0, 0)),
                3 => DrawEdits.Copy(set, new Vec3(0, 200, 0)),
                4 => ModelEdits.DeleteSelection(set),
                _ => ModelEdits.MoveNodes(set.Nodes, 0, 0, U(-0.05, 0.05)),
            };
            if (history.Execute(edit))
                states.Add(Json(history.Current));
        }

        var bad = new List<string>();
        for (var i = states.Count - 2; i >= 0; i--)
        {
            history.Undo();
            if (Json(history.Current) != states[i])
                bad.Add($"desfazer o passo {i + 1} não volta ao que era");
        }

        for (var i = 1; i < states.Count; i++)
        {
            history.Redo();
            if (Json(history.Current) != states[i])
                bad.Add($"refazer o passo {i} dá outro modelo");
        }

        return history.CanUndo && history.CanRedo ? [.. bad, "sobrou passo"] : bad;
    });

    private static string Json(ModelDocument d) => ModelFile.ToJson(ModelBridge.ToModel(d));

    /// <summary>Deslocamentos dos nós e esforços no meio das barras dos dois modelos, caso a caso.</summary>
    private static IEnumerable<string> Differences(StructuralModel a, StructuralModel b, double tolerance = 1e-5)
    {
        // Os pares do X e os diafragmas não vão no IFC e no CSV (a exportação avisa), e mudam o cálculo.
        if (b.Diaphragms.Count == 0)
            foreach (var c in a.Diaphragms)
                b.AddDiaphragm(c.Name, [.. c.Nodes.Select(n => b.GetNode(n.Id))]);
        if (b.EqualConstraints.Count == 0)
            foreach (var c in a.EqualConstraints)
                b.AddEqualConstraint(c.Name, c.Dofs, [.. c.Nodes.Select(n => b.GetNode(n.Id))]);
        foreach (var p in a.BracingPairs.Where(p => !b.BracingPairs.Contains(p)))
            b.AddBracingPair(p.MemberA, p.MemberB);
        var (x, y) = (AnalysisRunner.Run(ModelBridge.FromModel(a), 1, secondOrder: false), AnalysisRunner.Run(ModelBridge.FromModel(b), 1, secondOrder: false));
        foreach (var m in x.Messages.Concat(y.Messages).Where(m => m.Severity == MessageSeverity.Error))
            yield return $"{m.Code}: {m.Text}";
        if (a.Nodes.Count != b.Nodes.Count || a.Members.Count != b.Members.Count || x.States.Count != y.States.Count)
        {
            yield return $"{a.Nodes.Count} nós, {a.Members.Count} barras e {x.States.Count} estados viraram {b.Nodes.Count}, {b.Members.Count} e {y.States.Count}";
            yield break;
        }

        foreach (var s in x.States)
        {
            if (s.State is null)
                continue; // envoltória
            if (s.State is not { } p || y.States.SingleOrDefault(t => t.Name == s.Name)?.State is not { } q)
            {
                yield return $"estado {s.Name} falta";
                continue;
            }

            var most = a.Nodes.Max(n => p.Displacement(n.Id) is var u ? Math.Abs(u.Ux) + Math.Abs(u.Uy) + Math.Abs(u.Uz) : 0);
            foreach (var n in a.Nodes)
            {
                var (u, v) = (p.Displacement(n.Id), q.Displacement(n.Id));
                if (Math.Abs(u.Ux - v.Ux) + Math.Abs(u.Uy - v.Uy) + Math.Abs(u.Uz - v.Uz) > tolerance * most)
                {
                    yield return $"{s.Name}, nó {n.Id}: ({u.Ux:g6}; {u.Uy:g6}; {u.Uz:g6}) e ({v.Ux:g6}; {v.Uy:g6}; {v.Uz:g6})";
                    break;
                }
            }

            static double[] F(Reacao.Solver.InternalForces f) => [f.N, f.Vy, f.Vz, f.T, f.My, f.Mz];
            var top = a.Members.Max(m => F(p.InternalForcesAt(m.Id, m.Length * 0.4)).Max(Math.Abs));
            foreach (var m in a.Members)
            {
                var (u, v) = (F(p.InternalForcesAt(m.Id, m.Length * 0.4)), F(q.InternalForcesAt(m.Id, m.Length * 0.4)));
                if (u.Zip(v).Any(t => Math.Abs(t.First - t.Second) > 5 * tolerance * top))
                {
                    yield return $"{s.Name}, barra {m.Id}: {string.Join(" ", u.Select(t => t.ToString("g5")))} e {string.Join(" ", v.Select(t => t.ToString("g5")))}";
                    break;
                }
            }
        }
    }

    private void Each(Func<int, IEnumerable<string>> run)
    {
        var failures = new System.Collections.Concurrent.ConcurrentBag<string>();
        Parallel.For(First, First + Seeds, new ParallelOptions { MaxDegreeOfParallelism = 4 }, seed =>
        {
            try
            {
                foreach (var e in run(seed).Take(6))
                    failures.Add($"semente {seed}: {e}");
            }
            catch (Exception e)
            {
                failures.Add($"semente {seed}: {e.GetType().Name}: {e.Message} {e.StackTrace?.Split('\n').FirstOrDefault(l => l.Contains("Reacao."))?.Trim()}");
            }
        });
        foreach (var f in failures.Order())
            output.WriteLine(f);
        Assert.True(failures.IsEmpty, string.Join("\n", failures.Order().Take(60)));
    }
}
