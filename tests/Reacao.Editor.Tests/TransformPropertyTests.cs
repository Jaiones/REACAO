using Reacao.Editor.Catalog;
using Reacao.Codes.Design;
using Reacao.Core.Model;
using Reacao.Core.Preprocessing;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Results;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Galpões e prédios sorteados (sementes fixas) com cargas de gravidade, de pressão e em eixos locais: a cópia espelhada, a
/// cópia girada e as barras desenhadas ao contrário têm o mesmo aproveitamento da original, verificação por verificação.
/// </summary>
/// <remarks>REACAO_SEMENTES aumenta o número de modelos e REACAO_PRIMEIRA escolhe a primeira semente.</remarks>
public sealed class TransformPropertyTests(ITestOutputHelper output)
{
    private static readonly int First = int.TryParse(Environment.GetEnvironmentVariable("REACAO_PRIMEIRA"), out var f) ? f : 0;
    private static readonly int Seeds = int.TryParse(Environment.GetEnvironmentVariable("REACAO_SEMENTES"), out var n) ? n : 2;

    internal static (ModelDocument Doc, string Text) Loaded(int seed)
    {
        var m = seed % 2 == 0 ? GeneratorPropertyTests.Shed(seed) : GeneratorPropertyTests.Building(seed);
        var r = new Random(seed + 1000);
        double U(double a, double b) => a + (b - a) * r.NextDouble();
        var model = ModelBridge.ToModel(m.Doc);
        var g = new LoadCase("G", true) { Nature = LoadNature.Permanent };
        var q = new LoadCase("Q") { Nature = LoadNature.Variable };
        foreach (var p in model.LoadPanels)
        {
            if (Math.Abs(PlaneGeometry.Normal(p.Outline).Z) > 0.05)
                g.Add(new PanelLoad(p.Id, -0.3));
            q.Add(new PanelLoad(p.Id, U(-0.8, 0.8), LoadDirection.LocalZ));
        }

        foreach (var b in model.Members.Where(b => b.Behavior == MemberBehavior.Frame && b.AxialLimit == AxialLimit.None))
        {
            if (r.Next(3) > 0)
                continue;
            var at = b.Length * U(0, 1);
            switch (r.Next(5))
            {
                case 0: q.Add(new MemberUniformLoad(b, LoadDirection.LocalY, U(-0.3, 0.3))); break;
                case 1: q.Add(new MemberDistributedLoad(b, LoadDirection.LocalZ, U(-1, 1), U(-1, 1), at / 2, (at + b.Length) / 2)); break;
                case 2: q.Add(new MemberPointLoad(b, LoadDirection.LocalY, U(-0.5, 0.5), at)); break;
                case 3: q.Add(new MemberPointMoment(b, LoadDirection.LocalX, U(-0.02, 0.02), at)); break;
                default: q.Add(new MemberPointMoment(b, r.Next(2) == 0 ? LoadDirection.LocalY : LoadDirection.LocalZ, U(-0.3, 0.3), at)); break;
            }
        }

        model.AddLoadCase(g);
        model.AddLoadCase(q);
        model.AddCombination(new LoadCombination("ELU 1", [new(g, 1.25), new(q, 1.5)]));
        model.AddCombination(new LoadCombination("ELU 2", [new(g, 1), new(q, -1.4)]));
        return (ModelBridge.FromModel(model), m.Text);
    }

    [Fact]
    public void Copia_espelhada() => Each((d, r) =>
    {
        var a = 2 * Math.PI * r.NextDouble();
        return Copied(d, DrawEdits.Mirror(All(d), new Vec3(-300, -300, 0), new Vec3(Math.Cos(a), Math.Sin(a), 0)).Apply(d));
    });

    [Fact]
    public void Copia_girada() => Each((d, r) =>
        Copied(d, DrawEdits.PolarArray(All(d), new Vec3(-300, -300, 0), new Vec3(0, 0, 1), Math.PI * (0.2 + 1.6 * r.NextDouble()), 1).Apply(d)));

    [Fact]
    public void Barra_desenhada_ao_contrario() => Each((d, r) =>
    {
        var turned = d.Members.Keys.Where(_ => r.Next(2) == 0).ToHashSet();
        return (Check(d), Check(Reversed(d, turned)), d.Members.Keys.Select(id => (id, id)));
    });

    /// <summary>
    /// As barras com o início e o fim trocados e o z local no lugar: o x e o y locais se invertem, e com eles as pontas, os
    /// travamentos, a posição e o sinal das cargas locais.
    /// </summary>
    internal static ModelDocument Reversed(ModelDocument d, HashSet<int> ids)
    {
        Member Turn(Member m)
        {
            // Na peça as posições contam do início da peça, que não muda de lugar.
            FlangeBracing? F(FlangeBracing? b) => PieceEdits.PieceOf(d, m.Id) is null && b?.BracePositions is { } p ? b with { BracePositions = p.Select(x => m.Length - x).Order().ToList() } : b;
            var axes = m.LocalAxes();
            var back = m.With(start: m.End, end: m.Start, rollAngle: 0);
            var plain = back.LocalAxes();
            double Dot(int row) => axes[2, 0] * plain[row, 0] + axes[2, 1] * plain[row, 1] + axes[2, 2] * plain[row, 2];
            back = back.With(rollAngle: Math.Atan2(-Dot(1), Dot(2))).WithConnections(m.ConnectionAtEnd, m.ConnectionAtStart);
            return m.Design?.LateralBuckling is { } l
                ? back.With(design: m.Design with { LateralBuckling = l with { Top = F(l.Top), Bottom = F(l.Bottom) } })
                : back;
        }

        var members = d.Members.SetItems(ids.Select(id => KeyValuePair.Create(id, Turn(d.Members[id]))));
        object Load(object load)
        {
            bool T(Member m) => ids.Contains(m.Id);
            static double S(LoadDirection x) => x is LoadDirection.LocalX or LoadDirection.LocalY ? -1 : 1;
            return load switch
            {
                MemberUniformLoad l when T(l.Member) => l with { Member = members[l.Member.Id], Value = l.Value * S(l.Direction) },
                MemberPointLoad l when T(l.Member) => l with { Member = members[l.Member.Id], Value = l.Value * S(l.Direction), Position = l.Member.Length - l.Position },
                MemberPointMoment l when T(l.Member) => l with { Member = members[l.Member.Id], Value = l.Value * S(l.Direction), Position = l.Member.Length - l.Position },
                MemberDistributedLoad l when T(l.Member) => l with
                {
                    Member = members[l.Member.Id], StartValue = l.EndValue * S(l.Direction), EndValue = l.StartValue * S(l.Direction),
                    StartPosition = l.Member.Length - (l.EndPosition ?? l.Member.Length), EndPosition = l.Member.Length - l.StartPosition,
                },
                _ => load,
            };
        }

        return d with { Members = members, LoadCases = [.. d.LoadCases.Select(c => c with { Loads = [.. c.Loads.Select(Load)] })] };
    }

    private static SelectionSet All(ModelDocument d) => SelectionSet.Of(nodes: d.Nodes.Keys, members: d.Members.Keys, panels: d.LoadPanels.Keys);

    /// <summary>Original e cópia no mesmo cálculo: as cópias entram na ordem das originais.</summary>
    private static (Dictionary<int, MemberCheckResult> A, Dictionary<int, MemberCheckResult> B, IEnumerable<(int, int)> Pairs) Copied(ModelDocument before, ModelDocument after)
    {
        var original = before.Members.Keys.Order().ToList();
        var copies = after.Members.Keys.Except(original).Order().ToList();
        Assert.Equal(original.Count, copies.Count);
        var checks = Check(after);
        return (checks, checks, original.Zip(copies));
    }

    private static Dictionary<int, MemberCheckResult> Check(ModelDocument doc)
    {
        var model = ModelBridge.ToModel(doc);
        var set = AnalysisRunner.Run(doc, 1);
        var errors = set.Messages.Where(m => m.Severity == MessageSeverity.Error).Select(m => m.Code + ": " + m.Text).ToList();
        Assert.True(errors.Count == 0, string.Join("; ", errors));
        return GroupOptimizer.Steel(model).Check(model, new ResultDesignForces(set), model.Members.Select(m => m.Id).ToList()).ToDictionary(c => c.MemberId);
    }

    private void Each(Func<ModelDocument, Random, (Dictionary<int, MemberCheckResult> A, Dictionary<int, MemberCheckResult> B, IEnumerable<(int, int)> Pairs)> run)
    {
        var failures = new System.Collections.Concurrent.ConcurrentBag<string>();
        Parallel.For(First, First + Seeds, new ParallelOptions { MaxDegreeOfParallelism = 4 }, seed =>
        {
            var text = "";
            try
            {
                (var doc, text) = Loaded(seed);
                var (a, b, pairs) = run(doc, new Random(seed));
                var bad = new List<string>();
                foreach (var (i, j) in pairs)
                {
                    var (x, y) = (a[i].Checks.ToLookup(c => c.Id, c => c.Utilization), b[j].Checks.ToLookup(c => c.Id, c => c.Utilization));
                    foreach (var id in x.Select(g => g.Key).Union(y.Select(g => g.Key)))
                    {
                        var (u, v) = (x[id].DefaultIfEmpty(-1).Max(), y[id].DefaultIfEmpty(-1).Max());
                        // A folga é do pano em duas direções, repartido por amostras que dependem do primeiro vértice.
                        if (Math.Abs(u - v) > 0.01 * Math.Max(u, v) + 0.003)
                            bad.Add($"barras {i} e {j} ({doc.Members[i].Design?.Role}, {doc.Members[i].Section.Name}) {id}: {u:0.0000} e {v:0.0000}");
                    }
                }

                foreach (var e in bad.Take(4))
                    failures.Add($"semente {seed} ({text}): {e} [{bad.Count}]");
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
