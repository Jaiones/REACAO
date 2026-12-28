using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Results;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Recursos misturados numa estrutura pequena sorteada: laje inclinada com abertura sobre vigas inclinadas, pilar girado,
/// excentricidade nas pontas, mola na ligação e no apoio. O equilíbrio é somado por fora (força e momento), e a cópia
/// girada, a espelhada, as barras ao contrário e o arquivo aberto de volta dão os mesmos resultados.
/// </summary>
/// <remarks>REACAO_SEMENTES aumenta o número de modelos e REACAO_PRIMEIRA escolhe a primeira semente.</remarks>
public sealed class FeatureMixPropertyTests(ITestOutputHelper output)
{
    private static readonly int First = int.TryParse(Environment.GetEnvironmentVariable("REACAO_PRIMEIRA"), out var f) ? f : 1;
    private static readonly int Seeds = int.TryParse(Environment.GetEnvironmentVariable("REACAO_SEMENTES"), out var n) ? n : 12;
    private static readonly Material C30 = new("C30", 26_838_405, 25, 26_838_405 / 2.4) { Kind = MaterialKind.CastInPlaceConcrete };

    private sealed record Load(Vector3 Force, Vector3 At, Vector3 Moment);

    private static (StructuralModel Model, string Text) Build(int seed)
    {
        var r = new Random(seed);
        double U(double a, double b) => Math.Round(a + (b - a) * r.NextDouble(), 2);
        var (lx, ly, z, sx, sy) = (U(3, 7), U(3, 7), U(3, 5), r.Next(3) == 0 ? 0 : U(-0.4, 0.4), r.Next(2) == 0 ? 0 : U(-0.3, 0.3));
        double Z(double x, double y) => z + sx * x + sy * y;
        Vector3 P(double x, double y) => new(x, y, Z(x, y));
        var m = new StructuralModel();
        var tops = new[] { P(0, 0), P(lx, 0), P(lx, ly), P(0, ly) }.Select((p, i) => m.AddNode(i + 1, p.X, p.Y, p.Z)).ToList();
        var text = $"{lx} x {ly}, inclinações {sx} e {sy}";

        static Section Rectangle(double w, double h) => new($"{w * 100:0}x{h * 100:0}", w * h, w * h * h * h / 12, h * w * w * w / 12, 0.2 * Math.Pow(Math.Min(w, h), 3) * Math.Max(w, h))
        { Bounds = new SectionBounds(-w / 2, w / 2, -h / 2, h / 2) };
        Vector3 Offset(double most) => new(U(-most, most), U(-most, most), U(-most, most));
        var id = 0;
        foreach (var t in tops)
        {
            var foot = m.AddNode(10 + t.Id, t.X, t.Y, 0);
            var (spring, turn) = (U(1e3, 1e5), U(1e3, 1e5)); // iguais em X e Y: a mola global não gira com a cópia
            m.AddSupport(r.Next(3) == 0
                ? new Support(foot, [false, false, true, false, false, true], [spring, spring, 0, turn, turn, 0])
                : new Support(foot, [true, true, true, true, true, true]));
            var column = new Member(++id, foot, t, Rectangle(U(0.2, 0.5), U(0.2, 0.5)), C30) { RollAngle = U(0, 3) };
            m.AddMember(r.Next(2) == 0 ? column : column.With(placement: new SectionPlacement { GlobalOffsetAtStart = Offset(0.1), GlobalOffsetAtEnd = Offset(0.1), AffectsAnalysis = true }));
        }

        for (var i = 0; i < 4; i++)
        {
            var beam = new Member(++id, tops[i], tops[(i + 1) % 4], Rectangle(U(0.15, 0.3), U(0.3, 0.6)), C30);
            if (r.Next(2) == 0)
                beam = beam.With(placement: new SectionPlacement
                {
                    Point = r.Next(2) == 0 ? InsertionPoint.TopCenter : InsertionPoint.Centroid,
                    LocalOffsetAtStart = Offset(0.1), LocalOffsetAtEnd = Offset(0.1), AffectsAnalysis = r.Next(4) > 0,
                });
            else if (r.Next(2) == 0)
                beam = beam.WithConnections(EndConnection.Rigid with { My = U(100, 1e5) }, r.Next(2) == 0 ? EndConnection.Rigid : EndConnection.Rigid with { My = U(100, 1e5), Mz = U(100, 1e5) });
            m.AddMember(beam);
        }

        var hole = (X: lx * 0.3, Y: ly * 0.35, A: U(0.5, 1.2), B: U(0.5, 1.2));
        List<Vector3> Ring(double x0, double y0, double a, double b) => [P(x0, y0), P(x0 + a, y0), P(x0 + a, y0 + b), P(x0, y0 + b)];
        var opening = r.Next(3) > 0 ? Ring(hole.X, hole.Y, hole.A, hole.B) : null;
        m.SetPlate(new Plate(1, Ring(0, 0, lx, ly), U(0.08, 0.2), C30, 0.6) { Openings = opening is null ? null : [opening] });

        var q = new LoadCase("Q");
        q.Add(new PlatePressure(1, U(-8, -1), r.Next(2) == 0 ? ShellLoadDirection.LocalZ : ShellLoadDirection.GlobalZ));
        foreach (var b in m.Members.Where(_ => r.Next(2) == 0))
        {
            var (k, value) = (U(0.1, 0.9), U(-20, 20));
            var spread = b.Placement is not { AffectsAnalysis: true };
            switch (r.Next(4))
            {
                case 0:
                    q.Add(new MemberPointLoad(b, LoadDirection.GlobalX, value, b.Length * k));
                    break;
                case 1 when spread:
                    q.Add(new MemberUniformLoad(b, LoadDirection.LocalY, value));
                    break;
                case 2 when spread:
                    q.Add(new MemberUniformLoad(b, LoadDirection.GlobalZ, value));
                    break;
                default:
                    q.Add(new MemberPointMoment(b, LoadDirection.GlobalY, value, b.Length * k));
                    break;
            }
        }

        m.AddLoadCase(q);
        return (m, text);
    }

    /// <summary>A resultante de cada carga, feita à mão pela geometria: força, ponto e momento.</summary>
    private static IEnumerable<Load> Applied(StructuralModel m)
    {
        // As cargas da barra andam no eixo dela: com excentricidade no cálculo, no eixo deslocado (nas vigas, todas no contorno
        // da laje, só no plano dela: ADR 0284).
        Vector3 At(Member b, double position)
        {
            var (o0, o1) = b.Placement is { AffectsAnalysis: true } pl ? pl.AxisOffsets(b, b.Section.Bounds) : (Vector3.Zero, Vector3.Zero);
            if (Math.Abs(b.Start.X - b.End.X) + Math.Abs(b.Start.Y - b.End.Y) > 1e-6)
            {
                var n = PlaneGeometry.Normal(m.Plates.Single().Outline);
                (o0, o1) = (o0 - n * Vector3.Dot(o0, n), o1 - n * Vector3.Dot(o1, n));
            }

            var (p0, p1) = (b.StartPoint, b.EndPoint);
            var (a, c) = (new Vector3(p0.X, p0.Y, p0.Z) + o0, new Vector3(p1.X, p1.Y, p1.Z) + o1);
            return a + (c - a) * (position / b.Length);
        }

        static Vector3 Middle(IReadOnlyList<Vector3> ring) => ring.Aggregate(Vector3.Zero, (a, p) => a + p) * (1.0 / ring.Count);
        foreach (var load in ModelBridge.FromModel(m).LoadCases.Single().Loads)
            switch (load)
            {
                case PlatePressure p:
                    var plate = m.FindPlate(p.Plate)!;
                    var way = p.Direction == ShellLoadDirection.LocalZ ? PlaneGeometry.Normal(plate.Outline) : new Vector3(0, 0, 1);
                    yield return new(way * (p.Value * PlaneGeometry.Area(plate.Outline)), Middle(plate.Outline), Vector3.Zero);
                    foreach (var hole in plate.Openings ?? [])
                        yield return new(way * (-p.Value * PlaneGeometry.Area(hole)), Middle(hole), Vector3.Zero);
                    break;
                case MemberPointLoad l:
                    yield return new(new(l.Value, 0, 0), At(l.Member, l.Position), Vector3.Zero);
                    break;
                case MemberUniformLoad l:
                    var axes = l.Member.LocalAxes();
                    var row = l.Direction == LoadDirection.LocalY ? new Vector3(axes[1, 0], axes[1, 1], axes[1, 2]) : new Vector3(0, 0, 1);
                    yield return new(row * (l.Value * l.Member.Length), At(l.Member, l.Member.Length / 2), Vector3.Zero);
                    break;
                case MemberPointMoment l:
                    yield return new(Vector3.Zero, Vector3.Zero, new(0, l.Value, 0));
                    break;
                default:
                    throw new InvalidOperationException(load.GetType().Name);
            }
    }

    private static Reacao.Solver.IResultState Solve(StructuralModel m)
    {
        var set = AnalysisRunner.Run(ModelBridge.FromModel(m), 1);
        var errors = set.Messages.Where(x => x.Severity == MessageSeverity.Error).Select(x => $"{x.Code}: {x.Text}").ToList();
        return errors.Count == 0 && set.States.FirstOrDefault(s => s.Name == "Q")?.State is { } state ? state : throw new InvalidOperationException(string.Join("; ", errors));
    }

    [Fact]
    public void Equilibrio_e_copias()
    {
        var failures = new System.Collections.Concurrent.ConcurrentBag<string>();
        Parallel.For(First, First + Seeds, new ParallelOptions { MaxDegreeOfParallelism = 4 }, seed =>
        {
            var text = "";
            try
            {
                (var m, text) = Build(seed);
                foreach (var e in Check(m, seed).Take(4))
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

    private static IEnumerable<string> Check(StructuralModel m, int seed)
    {
        var state = Solve(m);
        foreach (var e in Balance("modelo", m, state))
            yield return e;

        var json = ModelFile.ToJson(m);
        foreach (var e in Same("arquivo aberto de volta", m, state, ModelFile.FromJson(json), n => n, v => v))
            yield return e;

        // Laje fora do esquadro com abertura: malha de triângulos, que não é simétrica no espelho.
        var o = m.Plates.First().Outline;
        var triangles = m.Plates.First().Openings is { Count: > 0 } && Math.Abs(Vector3.Dot(o[1] - o[0], o[2] - o[1])) > 1e-6;
        var doc = ModelBridge.FromModel(m);
        var all = SelectionSet.Of(nodes: doc.Nodes.Keys, members: doc.Members.Keys, plates: doc.Plates.Keys);
        var angle = 0.3 + new Random(seed).NextDouble() * 2.5;
        var (cos, sin) = (Math.Cos(angle), Math.Sin(angle));
        // As cargas em eixo global não giram com a cópia: por isso a cópia sozinha, com as cargas viradas aqui.
        foreach (var (name, edit, turn) in new (string, EditCommand, Func<Vector3, Vector3>)[]
        {
            ("cópia girada", DrawEdits.PolarArray(all, new Vec3(-50, 0, 0), new Vec3(0, 0, 1), angle, 1), v => new(v.X * cos - v.Y * sin, v.X * sin + v.Y * cos, v.Z)),
            ("cópia espelhada", DrawEdits.Mirror(all, new Vec3(-50, 0, 0), new Vec3(1, 0, 0)), v => new(-v.X, v.Y, v.Z)),
        })
        {
            var copied = edit.Apply(doc);
            var nodes = doc.Nodes.Keys.Order().Zip(copied.Nodes.Keys.Except(doc.Nodes.Keys).Order()).ToDictionary(p => p.First, p => p.Second);
            var alone = ModelEdits.DeleteSelection(all).Apply(copied);
            var mirror = name == "cópia espelhada";
            // Força em X e momento em Y globais: decompostos nos eixos novos.
            var loads = alone.LoadCases[0].Loads.SelectMany(load => load switch
            {
                MemberPointLoad { Direction: LoadDirection.GlobalX } l => turn(new(l.Value, 0, 0)) is var v
                    ? new object[] { l with { Value = v.X }, l with { Direction = LoadDirection.GlobalY, Value = v.Y } } : [],
                MemberPointMoment { Direction: LoadDirection.GlobalY } l => (turn(new(0, l.Value, 0)) * (mirror ? -1 : 1)) is var v
                    ? [l with { Direction = LoadDirection.GlobalX, Value = v.X }, l with { Direction = LoadDirection.GlobalY, Value = v.Y }] : [],
                _ => [load],
            });
            alone = alone with { LoadCases = [alone.LoadCases[0] with { Loads = [.. loads.Where(l => l is not (MemberPointLoad { Value: 0 } or MemberPointMoment { Value: 0 }))] }] };
            foreach (var e in Same(name, m, state, ModelBridge.ToModel(alone), n => nodes[n], turn, mirror && triangles ? 0.12 : 2e-3))
                yield return e;
        }

        // Pavimento copiado para outro pé-direito e depois editado: uma viga some, as cargas mudam de lugar.
        if (DrawEdits.Stories(doc) is [var story])
        {
            var r = new Random(seed);
            var tall = DrawEdits.CopyStory(story, [new Story("2", story.Elevation + 2.5 + 2 * r.NextDouble(), story.Elevation)], false).Apply(doc);
            Assert.Equal(2 * doc.LoadCases[0].Loads.Count, tall.LoadCases[0].Loads.Count);
            var beams = tall.Members.Values.Where(b => Math.Abs(b.StartPoint.Z - b.EndPoint.Z) < 1e-6).Select(b => b.Id).Order().ToList();
            tall = ModelEdits.DeleteSelection(SelectionSet.Of(members: [beams[r.Next(beams.Count)]])).Apply(tall);
            var top = ModelBridge.ToModel(tall);
            foreach (var e in Balance("pavimento copiado", top, Solve(top)))
                yield return e;
        }

        foreach (var e in Same("barras ao contrário", m, state, ModelBridge.ToModel(Reversed(doc)), n => n, v => v))
            yield return e;
    }

    /// <summary>Cargas mais reações dão força e momento nulos.</summary>
    private static IEnumerable<string> Balance(string what, StructuralModel m, Reacao.Solver.IResultState state)
    {
        var applied = Applied(m).ToList();
        var (force, moment) = (Vector3.Zero, Vector3.Zero);
        foreach (var l in applied)
            (force, moment) = (force + l.Force, moment + Vector3.Cross(l.At, l.Force) + l.Moment);
        var size = applied.Sum(l => l.Force.Length * 5 + l.Moment.Length);
        foreach (var s in m.Supports)
        {
            var x = state.Reaction(s.Node.Id);
            var f = new Vector3(x.Fx, x.Fy, x.Fz);
            (force, moment) = (force + f, moment + Vector3.Cross(new(s.Node.X, s.Node.Y, s.Node.Z), f) + new Vector3(x.Mx, x.My, x.Mz));
        }

        if (force.Length > 1e-6 * size)
            yield return $"{what}: sobra a força ({force.X:g4}; {force.Y:g4}; {force.Z:g4}) kN de {size:g4}";
        if (moment.Length > 1e-5 * size)
            yield return $"{what}: sobra o momento ({moment.X:g4}; {moment.Y:g4}; {moment.Z:g4}) kN·m de {size:g4}";
    }

    private static ModelDocument Reversed(ModelDocument d)
    {
        var next = TransformPropertyTests.Reversed(d, [.. d.Members.Keys]);
        static Vector3 FlipY(Vector3 v) => new(-v.X, -v.Y, v.Z);
        return next with
        {
            Members = next.Members.SetItems(next.Members.Values.Where(m => m.Placement is not null).Select(m => KeyValuePair.Create(m.Id, m.With(placement: d.Members[m.Id].Placement! with
            {
                LocalOffsetAtStart = FlipY(d.Members[m.Id].Placement!.LocalOffsetAtEnd), LocalOffsetAtEnd = FlipY(d.Members[m.Id].Placement!.LocalOffsetAtStart),
                GlobalOffsetAtStart = d.Members[m.Id].Placement!.GlobalOffsetAtEnd, GlobalOffsetAtEnd = d.Members[m.Id].Placement!.GlobalOffsetAtStart,
            })))),
        };
    }

    private static IEnumerable<string> Same(string what, StructuralModel a, Reacao.Solver.IResultState x, StructuralModel b, Func<int, int> node, Func<Vector3, Vector3> turn, double tolerance = 2e-3)
    {
        var y = Solve(b);
        Vector3 D(Reacao.Solver.IResultState s, int id) => s.Displacement(id) is var u ? new(u.Ux, u.Uy, u.Uz) : default;
        var most = a.Nodes.Max(n => D(x, n.Id).Length);
        foreach (var n in a.Nodes)
        {
            var (u, v) = (turn(D(x, n.Id)), D(y, node(n.Id)));
            if ((u - v).Length > tolerance * most)
            {
                yield return $"{what}: nó {n.Id} anda ({u.X * 1000:g5}; {u.Y * 1000:g5}; {u.Z * 1000:g5}) e ({v.X * 1000:g5}; {v.Y * 1000:g5}; {v.Z * 1000:g5}) mm";
                yield break;
            }
        }
    }
}
